using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Sampling.Contracts;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.Modules.Sampling.Application;

// Persistence seam for sampling rounds — same change-set-only discipline as ICostingRepository:
// writers stage, the service interleaves audit + outbox, one SaveAsync commits atomically.
public interface ISamplingRepository
{
    Task<SamplingRound[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct);
    Task<SamplingRound?> FindAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<SamplingRound?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct);
    Task AddAsync(SamplingRound round, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<SmpStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct);
    Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct);
}

// Cross-module raw read model (pdm.style_version) — SqlQuery<T> binds the alias positionally.
public sealed class SmpStyleVersionRef
{
    public string Status { get; set; } = null!;
}

// Sampling rounds (plan rulings R-SMP-1..7): create validates shape (400 per-field; junk round
// type is a field error), duplicate code (422 SMP_ROUND_CODE_TAKEN, unique index + race backstop)
// and the style version Approved gate (404 unknown / 422 STYLE_VERSION_NOT_APPROVED — you sample an
// approved design; no BOM prerequisite, unlike costing). Send moves Draft→Sent; approve/reject are
// decision commands (maker-checker-guarded, NOT revision-guarded — R-SMP-5) and reject needs a
// reason (400 field error; the entity's REJECT_REASON_REQUIRED backstop is the last defence).
// Every command emits one outbox row (smp.sampling.round.changed.v1) + one audit row
// (smp.sampling_round) in the same transaction.
public sealed class SamplingService(ISamplingRepository rounds, IAuditWriter audit, IOutboxWriter outbox) : ISamplingApi
{
    public const string RoundChangedEvent = "smp.sampling.round.changed.v1";

    private static readonly string[] RoundTypes = ["Proto", "Fit", "SizeSet", "PreProduction", "Shipment"];

    public async Task<SamplingRoundDto> CreateSamplingRoundAsync(Guid tenantId, string actor, SamplingRoundCreateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var code = request.Code?.Trim();
        var roundType = request.RoundType?.Trim();
        if (string.IsNullOrEmpty(code)) errors["code"] = ["Code is required."];
        if (request.StyleVersionId == Guid.Empty) errors["styleVersionId"] = ["Style version is required."];
        if (string.IsNullOrEmpty(roundType)) errors["roundType"] = ["Round type is required."];
        else if (!RoundTypes.Contains(roundType))
            errors["roundType"] = ["Round type must be Proto, Fit, SizeSet, PreProduction or Shipment."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        if (await rounds.CodeExistsAsync(tenantId, code!, ct))
            throw new BusinessRuleProblem("SMP_ROUND_CODE_TAKEN", $"Sampling round code '{code}' already exists.");

        var version = await rounds.StyleVersionStatusAsync(tenantId, request.StyleVersionId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's version — indistinguishable by design
        if (version.Status != "Approved")
            throw new BusinessRuleProblem("STYLE_VERSION_NOT_APPROVED",
                $"Style version is {version.Status}; sampling pins Approved revisions only.");

        var now = DateTime.UtcNow;
        var round = new SamplingRound
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code!,
            StyleVersionId = request.StyleVersionId,
            RoundType = roundType!,
            RequestedAtUtc = now,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Status = "Draft", // command semantics: create lands in Draft at revision 1
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        };

        await rounds.AddAsync(round, ct);
        await audit.WriteAsync("smp.sampling.create", "smp.sampling_round", round.Id, null,
            new { round.Code, round.StyleVersionId, round.RoundType, round.Status });
        await outbox.EnqueueAsync(RoundChangedEvent,
            new { roundId = round.Id, code = round.Code, roundType = round.RoundType, status = round.Status },
            round.Id);
        await SaveAsync(ct);

        return ToDto(round);
    }

    /// <summary>Draft-only field edit (style version/round type/notes; code immutable) reusing the
    /// create validations; the expected-revision compare answers a concurrent edit with 409
    /// SMP_ROUND_REVISION_CONFLICT (the xmin token is the race backstop), audit + outbox ride the commit.</summary>
    public async Task<SamplingRoundDto> UpdateSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, SamplingRoundUpdateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var roundType = request.RoundType?.Trim();
        if (request.StyleVersionId == Guid.Empty) errors["styleVersionId"] = ["Style version is required."];
        if (string.IsNullOrEmpty(roundType)) errors["roundType"] = ["Round type is required."];
        else if (!RoundTypes.Contains(roundType))
            errors["roundType"] = ["Round type must be Proto, Fit, SizeSet, PreProduction or Shipment."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        var round = await rounds.FindTrackedAsync(tenantId, roundId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        // State before revision: a stale page on a non-Draft round is 422 INVALID_STATE, not 409.
        if (round.Status != "Draft")
            throw new InvalidStateProblem($"Sampling round is {round.Status}; only Draft rounds can be edited.");
        if (round.Revision != request.ExpectedRevision)
            throw new RevisionConflictProblem("SMP_ROUND_REVISION_CONFLICT");

        var version = await rounds.StyleVersionStatusAsync(tenantId, request.StyleVersionId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's version — indistinguishable by design
        if (version.Status != "Approved")
            throw new BusinessRuleProblem("STYLE_VERSION_NOT_APPROVED",
                $"Style version is {version.Status}; sampling pins Approved revisions only.");

        var now = DateTime.UtcNow;
        var before = new { round.StyleVersionId, round.RoundType, round.Notes };
        round.Edit(request.StyleVersionId, roundType!, string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("smp.sampling.update", "smp.sampling_round", round.Id, before,
            new { round.StyleVersionId, round.RoundType, round.Notes });
        await outbox.EnqueueAsync(RoundChangedEvent,
            new { roundId = round.Id, code = round.Code, roundType = round.RoundType, status = round.Status },
            round.Id);
        await SaveAsync(ct);

        return ToDto(round);
    }

    // Send: the preparer's dispatch — Draft→Sent only, not maker-checker-guarded and NOT
    // revision-guarded (a dispatch is not a decision; R-SMP-5).
    public async Task<SamplingRoundDto> SendSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, CancellationToken ct = default)
    {
        var round = await rounds.FindTrackedAsync(tenantId, roundId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        var statusBefore = round.Status;
        var now = DateTime.UtcNow;
        round.Send(actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("smp.sampling.send", "smp.sampling_round", round.Id,
            new { status = statusBefore }, new { status = round.Status, round.SentAtUtc });
        await outbox.EnqueueAsync(RoundChangedEvent,
            new { roundId = round.Id, code = round.Code, roundType = round.RoundType, status = round.Status },
            round.Id);
        await SaveAsync(ct);

        return ToDto(round);
    }

    // Approve: a decision — maker-checker-guarded (the creator cannot decide their own round when
    // the tenant flag is on), Sent-only, xmin-backstopped. NOT revision-guarded (R-SMP-5).
    public async Task<SamplingRoundDto> ApproveSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, CancellationToken ct = default)
    {
        var round = await rounds.FindTrackedAsync(tenantId, roundId, ct)
            ?? throw new NotFoundProblem();

        if (await rounds.RequireMakerCheckerAsync(tenantId, ct) && round.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot approve this round.");

        var statusBefore = round.Status;
        var now = DateTime.UtcNow;
        round.Approve(actor, now); // InvalidStateProblem outside Sent

        await audit.WriteAsync("smp.sampling.approve", "smp.sampling_round", round.Id,
            new { status = statusBefore }, new { status = round.Status, round.DecisionAtUtc });
        await outbox.EnqueueAsync(RoundChangedEvent,
            new { roundId = round.Id, code = round.Code, roundType = round.RoundType, status = round.Status },
            round.Id);
        await SaveAsync(ct);

        return ToDto(round);
    }

    // Reject: the second decision — same gating as approve, plus a mandatory reason (400 field
    // error; the entity's REJECT_REASON_REQUIRED backstop is the last defence).
    public async Task<SamplingRoundDto> RejectSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, SamplingRoundRejectRequest request, CancellationToken ct = default)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationProblem(new Dictionary<string, string[]> { ["reason"] = ["A rejection needs a reason."] });

        var round = await rounds.FindTrackedAsync(tenantId, roundId, ct)
            ?? throw new NotFoundProblem();

        if (await rounds.RequireMakerCheckerAsync(tenantId, ct) && round.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot reject this round.");

        var statusBefore = round.Status;
        var now = DateTime.UtcNow;
        round.Reject(actor, reason!, now); // InvalidStateProblem outside Sent

        await audit.WriteAsync("smp.sampling.reject", "smp.sampling_round", round.Id,
            new { status = statusBefore }, new { status = round.Status, round.DecisionAtUtc },
            reason: round.RejectReason);
        await outbox.EnqueueAsync(RoundChangedEvent,
            new { roundId = round.Id, code = round.Code, roundType = round.RoundType, status = round.Status },
            round.Id);
        await SaveAsync(ct);

        return ToDto(round);
    }

    public async Task<(SamplingRoundDto[] Rounds, PageMeta Meta)> ListSamplingRoundsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default)
    {
        // Keyset pagination on the tenant-scoped code: the cursor is the last page's last code.
        var (size, afterCode) = Page.Normalize(pageSize, cursor);
        var rows = await rounds.ListPageAsync(tenantId, size + 1, afterCode, ct);
        var page = rows.Take(size).ToArray();
        string? nextCursor = rows.Length > size ? page[^1].Code : null;
        return (page.Select(ToDto).ToArray(), new PageMeta(size, nextCursor, null));
    }

    public async Task<SamplingRoundDto?> FindSamplingRoundAsync(Guid tenantId, Guid id, CancellationToken ct = default)
    {
        var round = await rounds.FindAsync(tenantId, id, ct);
        return round is null ? null : ToDto(round); // unknown or other tenant's id — indistinguishable
    }

    private static SamplingRoundDto ToDto(SamplingRound round) =>
        new(round.Id, round.Code, round.StyleVersionId, round.RoundType, round.Status, round.Revision,
            round.RequestedAtUtc, round.SentAtUtc, round.DecisionAtUtc, round.Notes, round.RejectReason);

    // xmin optimistic concurrency: a lost race surfaces as DbUpdateConcurrencyException → 409
    // SMP_ROUND_REVISION_CONFLICT (aggregate-specific stable code).
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await rounds.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RmgProblemException("SMP_ROUND_REVISION_CONFLICT", "Conflict.", 409,
                Detail: "The sampling round was modified by someone else — reload and retry.");
        }
    }
}
