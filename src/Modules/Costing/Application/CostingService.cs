using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Costing.Contracts;
using Rmg.Modules.Costing.Domain;

namespace Rmg.Modules.Costing.Application;

// Persistence seam for cost sheets — same change-set-only discipline as IBomRepository: writers
// stage, the service interleaves audit + outbox, one SaveAsync commits everything atomically.
public interface ICostingRepository
{
    Task<CostSheet[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct);
    Task<CostSheet?> FindAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<CostSheet?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<CostSheetLine[]> LinesForAsync(Guid tenantId, IReadOnlyList<Guid> sheetIds, CancellationToken ct);
    Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct);
    Task AddAsync(CostSheet sheet, CostSheetLine[] lines, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    // Cross-module raw reads — pdm tables and the tenant policy flag (ruling W2-b).
    Task<CostStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct);
    Task<bool> ReleasedBomExistsAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct);
    Task<bool> MaterialExistsAsync(Guid tenantId, Guid materialId, CancellationToken ct);
    Task<bool> UomExistsAsync(string uomCode, CancellationToken ct);
    Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct);
}

// Cross-module raw read model (pdm.style_version); property name maps the SQL column alias —
// SqlQuery<T> binds it positionally (OrderRepository pattern).
public sealed class CostStyleVersionRef
{
    public string Status { get; set; } = null!;
}

// Cost sheet authoring (plan ruling R-CST-3: lines ride the create — no add/edit-line endpoints;
// correction = a new sheet). Capture validates shape (400 VALIDATION_FAILED per-field), the
// quantity/sam > 0 domain rule (422 QTY_POSITIVE per-field), duplicate code (422
// COSTING_CODE_TAKEN, unique index + race backstop), the style version Approved gate (422
// STYLE_VERSION_NOT_APPROVED) and its Released BOM prerequisite (422 NO_RELEASED_BOM), and per-line
// material/UOM existence (422 COSTING_LINE_MATERIAL_INVALID / COSTING_LINE_INVALID_UOM). Amounts
// and totals are server-derived (R-CST-5), never client-set. Every command emits one outbox + one
// audit row in the same transaction; submit/approve lifecycle lives in Task 3 of the plan.
public sealed class CostingService(ICostingRepository sheets, IAuditWriter audit, IOutboxWriter outbox) : ICostingApi
{
    public const string SheetChangedEvent = "cst.costing.sheet.changed.v1";

    public async Task<CostSheetDto> CreateCostSheetAsync(Guid tenantId, string actor, CostSheetCreateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var code = request.Code?.Trim();
        var currency = request.Currency?.Trim();
        if (string.IsNullOrEmpty(code)) errors["code"] = ["Code is required."];
        if (request.StyleVersionId == Guid.Empty) errors["styleVersionId"] = ["Style version is required."];
        if (string.IsNullOrEmpty(currency)) errors["currency"] = ["Currency is required."];
        else if (currency.Length != 3) errors["currency"] = ["Currency must be a 3-letter ISO 4217 code."];
        if (request.QuotedPrice < 0) errors["quotedPrice"] = ["Quoted price must be zero or greater."];
        if (request.OverheadPct < 0 || request.OverheadPct > 100)
            errors["overheadPct"] = ["Overhead must be between 0 and 100."];
        if (request.CommissionPct < 0 || request.CommissionPct > 100)
            errors["commissionPct"] = ["Commission must be between 0 and 100."];

        var lineInputs = request.Lines ?? [];
        if (lineInputs.Length == 0) errors["lines"] = ["A costing sheet needs at least one line."];

        // A non-positive quantity/SAM is a domain rule (DB CHECKs are the backstop): 422
        // QTY_POSITIVE per-field, exactly like BOM lines and order sizes. Missing required fields
        // per head are shape problems handled above.
        var qtyErrors = new Dictionary<string, string[]>();
        for (var i = 0; i < lineInputs.Length; i++)
        {
            var line = lineInputs[i];
            var head = line.CostHead?.Trim();
            if (head is not ("Material" or "Labor" or "Other"))
            {
                errors[$"lines[{i}].costHead"] = ["Cost head must be Material, Labor or Other."];
                continue;
            }

            if (head == "Material")
            {
                if (line.MaterialId is null || line.MaterialId == Guid.Empty)
                    errors[$"lines[{i}].materialId"] = ["Material lines need a material."];
                if (string.IsNullOrWhiteSpace(line.UomCode)) errors[$"lines[{i}].uomCode"] = ["Material lines need a UOM."];
                if (line.Qty is null) errors[$"lines[{i}].qty"] = ["Material lines need a quantity."];
                else RequirePositive(qtyErrors, i, "qty", line.Qty);
            }
            else if (head == "Labor")
            {
                if (line.SamMinutes is null) errors[$"lines[{i}].samMinutes"] = ["Labor lines need SAM minutes."];
                else RequirePositive(qtyErrors, i, "samMinutes", line.SamMinutes);
            }
            else
            {
                if (line.Qty is null) errors[$"lines[{i}].qty"] = ["Other lines need a quantity."];
                else RequirePositive(qtyErrors, i, "qty", line.Qty);
            }

            if (line.Rate < 0) errors[$"lines[{i}].rate"] = ["Rate must be zero or greater."];
        }

        if (errors.Count > 0) throw new ValidationProblem(errors);
        if (qtyErrors.Count > 0)
            throw new RmgProblemException("QTY_POSITIVE", "Invalid quantity.", 422, qtyErrors);

        if (await sheets.CodeExistsAsync(tenantId, code!, ct))
            throw new BusinessRuleProblem("COSTING_CODE_TAKEN", $"Costing sheet code '{code}' already exists.");

        // The pinned source revision: must exist (404 — unknown or another tenant's id,
        // indistinguishable by design), be Approved, and carry a Released BOM.
        var version = await sheets.StyleVersionStatusAsync(tenantId, request.StyleVersionId, ct)
            ?? throw new NotFoundProblem();
        if (version.Status != "Approved")
            throw new BusinessRuleProblem("STYLE_VERSION_NOT_APPROVED",
                $"Style version is {version.Status}; costing pins Approved revisions only.");
        if (!await sheets.ReleasedBomExistsAsync(tenantId, request.StyleVersionId, ct))
            throw new BusinessRuleProblem("NO_RELEASED_BOM",
                "Costing needs a Released BOM on the style version (material roll-up prerequisite).");

        // Per-line master data resolution against pdm (material, UOM) — Material lines only.
        for (var i = 0; i < lineInputs.Length; i++)
        {
            var line = lineInputs[i];
            if (line.CostHead?.Trim() != "Material") continue;
            if (!await sheets.MaterialExistsAsync(tenantId, line.MaterialId!.Value, ct))
                throw new RmgProblemException("COSTING_LINE_MATERIAL_INVALID", "Unknown material.", 422,
                    new Dictionary<string, string[]> { [$"lines[{i}].materialId"] = [line.MaterialId!.Value.ToString()] });
            if (!await sheets.UomExistsAsync(line.UomCode!.Trim(), ct))
                throw new RmgProblemException("COSTING_LINE_INVALID_UOM", "Unknown UOM.", 422,
                    new Dictionary<string, string[]> { [$"lines[{i}].uomCode"] = [line.UomCode!.Trim()] });
        }

        var now = DateTime.UtcNow;
        var sheet = new CostSheet
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code!,
            StyleVersionId = request.StyleVersionId,
            Currency = currency!,
            QuotedPrice = request.QuotedPrice,
            OverheadPct = request.OverheadPct,
            CommissionPct = request.CommissionPct,
            Status = "Draft", // command semantics: create lands in Draft at revision 1
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        };
        var lines = lineInputs.Select((input, i) =>
        {
            var head = input.CostHead!.Trim();
            var basis = head == "Labor" ? input.SamMinutes ?? 0m : input.Qty ?? 0m;
            return new CostSheetLine
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                CostSheetId = sheet.Id,
                LineNo = i + 1,
                CostHead = head,
                MaterialId = head == "Material" ? input.MaterialId : null,
                Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
                SamMinutes = head == "Labor" ? input.SamMinutes : null,
                Qty = head is "Material" or "Other" ? input.Qty : null,
                UomCode = head == "Material" ? input.UomCode!.Trim() : null,
                Rate = input.Rate,
                Amount = basis * input.Rate, // derived at the write, never client-set (R-CST-5)
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = actor,
            };
        }).ToArray();

        // No navigations between the aggregates — FK columns set by hand (baseline NOT NULLs too).
        await sheets.AddAsync(sheet, lines, ct);
        await audit.WriteAsync("cst.costing.create", "cst.costing_sheet", sheet.Id, null,
            new { sheet.Code, sheet.StyleVersionId, sheet.Currency, sheet.QuotedPrice, sheet.Status, lines = lines.Length });
        await outbox.EnqueueAsync(SheetChangedEvent,
            new { sheetId = sheet.Id, code = sheet.Code, status = sheet.Status, lineCount = lines.Length },
            sheet.Id);
        await SaveAsync(ct);

        return await AssembleAsync(tenantId, [sheet], ct) is [var dto]
            ? dto
            : throw new InvalidOperationException("Created cost sheet vanished.");
    }

    // Submit: the maker's hand-off — Draft → Submitted only (state guard in the entity; NO_LINES
    // when a legacy sheet has none). No revision guard: submitting is not the money moment.
    public async Task<CostSheetDto> SubmitCostSheetAsync(Guid tenantId, Guid sheetId, string actor, CancellationToken ct = default)
    {
        var sheet = await sheets.FindTrackedAsync(tenantId, sheetId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        var lines = await sheets.LinesForAsync(tenantId, [sheet.Id], ct);
        var statusBefore = sheet.Status;
        var now = DateTime.UtcNow;
        sheet.Submit(lines.Length); // InvalidStateProblem outside Draft, NO_LINES without lines
        Touch(sheet, now, actor);

        await audit.WriteAsync("cst.costing.submit", "cst.costing_sheet", sheet.Id,
            new { status = statusBefore }, new { status = sheet.Status });
        await outbox.EnqueueAsync(SheetChangedEvent,
            new { sheetId = sheet.Id, code = sheet.Code, status = sheet.Status, lineCount = lines.Length },
            sheet.Id);
        await SaveAsync(ct);

        return await AssembleAsync(tenantId, [sheet], ct) is [var dto]
            ? dto
            : throw new InvalidOperationException("Submitted sheet vanished.");
    }

    // Approve: the money moment (mirror of ConfirmOrderAsync's guard order) — maker-checker, then
    // the revision guard (409), then the entity's Submitted-only + floor guards (422). The floor
    // total is computed from the current lines: the sheet cannot approve below its own cost.
    public async Task<CostSheetDto> ApproveCostSheetAsync(Guid tenantId, Guid sheetId, string actor, CostSheetApproveRequest request, CancellationToken ct = default)
    {
        var sheet = await sheets.FindTrackedAsync(tenantId, sheetId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        // Maker-checker (tenant policy flag): when on, the creator cannot approve their own sheet.
        if (await sheets.RequireMakerCheckerAsync(tenantId, ct) && sheet.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot approve this sheet.");

        // The caller's expected revision must match: a stale caller stands in a concurrent writer.
        if (sheet.Revision != request.ExpectedRevision)
            throw new RevisionConflictProblem("COSTING_REVISION_CONFLICT",
                $"expected revision {request.ExpectedRevision}, current {sheet.Revision}.");

        var lines = await sheets.LinesForAsync(tenantId, [sheet.Id], ct);
        var total = CostingMath.Compute(
            lines.Select(l => l.Amount).ToArray(), sheet.OverheadPct, sheet.CommissionPct, sheet.QuotedPrice).TotalCost;
        var statusBefore = sheet.Status;
        var now = DateTime.UtcNow;
        sheet.Approve(sheet.QuotedPrice, total); // InvalidStateProblem outside Submitted; QUOTE_BELOW_FLOOR under the floor
        Touch(sheet, now, actor);

        await audit.WriteAsync("cst.costing.approve", "cst.costing_sheet", sheet.Id,
            new { status = statusBefore }, new { status = sheet.Status, totalCost = total });
        await outbox.EnqueueAsync(SheetChangedEvent,
            new { sheetId = sheet.Id, code = sheet.Code, status = sheet.Status, lineCount = lines.Length },
            sheet.Id);
        await SaveAsync(ct);

        return await AssembleAsync(tenantId, [sheet], ct) is [var dto]
            ? dto
            : throw new InvalidOperationException("Approved sheet vanished.");
    }

    public async Task<(CostSheetDto[] Sheets, PageMeta Meta)> ListCostSheetsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default)
    {
        // Keyset pagination on the tenant-scoped code: the cursor is the last page's last code.
        var (size, afterCode) = Page.Normalize(pageSize, cursor);
        var rows = await sheets.ListPageAsync(tenantId, size + 1, afterCode, ct);
        var page = rows.Take(size).ToArray();
        string? nextCursor = rows.Length > size ? page[^1].Code : null;

        var dtos = await AssembleAsync(tenantId, page, ct);
        return (dtos, new PageMeta(size, nextCursor, null));
    }

    public async Task<CostSheetDto?> FindCostSheetAsync(Guid tenantId, Guid id, CancellationToken ct = default)
    {
        var sheet = await sheets.FindAsync(tenantId, id, ct);
        if (sheet is null) return null; // unknown or other tenant's id — indistinguishable by design
        return (await AssembleAsync(tenantId, [sheet], ct)) is [var dto] ? dto : null;
    }

    private async Task<CostSheetDto[]> AssembleAsync(Guid tenantId, IReadOnlyList<CostSheet> rows, CancellationToken ct)
    {
        var lines = await sheets.LinesForAsync(tenantId, rows.Select(s => s.Id).ToArray(), ct);
        var bySheet = lines.GroupBy(l => l.CostSheetId).ToDictionary(g => g.Key, g => g.ToArray());
        return rows.Select(s => ToDto(s, bySheet.GetValueOrDefault(s.Id, []))).ToArray();
    }

    private static CostSheetDto ToDto(CostSheet sheet, IReadOnlyList<CostSheetLine> lines)
    {
        var lineDtos = lines
            .Select(l => new CostLineDto(l.Id, l.LineNo, l.CostHead, l.MaterialId, l.Description, l.SamMinutes, l.Qty, l.UomCode, l.Rate, l.Amount))
            .ToArray();
        var totals = CostingMath.Compute(
            lineDtos.Select(l => l.Amount).ToArray(), sheet.OverheadPct, sheet.CommissionPct, sheet.QuotedPrice);
        return new CostSheetDto(sheet.Id, sheet.Code, sheet.StyleVersionId, sheet.Currency, sheet.QuotedPrice,
            sheet.OverheadPct, sheet.CommissionPct, sheet.Status, sheet.Revision, lineDtos, totals);
    }

    // The written aggregate carries the TenantEntity baseline — bump on every successful write.
    private static void Touch(Rmg.BuildingBlocks.Tenancy.TenantEntity entity, DateTime now, string actor)
    {
        entity.Revision += 1;
        entity.UpdatedAtUtc = now;
        entity.UpdatedBy = actor;
    }

    // Callers collect missing-required as a shape error in `errors`; this guards present-but-
    // nonpositive values as the QTY_POSITIVE domain rule (DB CHECKs are the backstop).
    private static void RequirePositive(Dictionary<string, string[]> qtyErrors, int index, string field, decimal? value)
    {
        if (value <= 0m)
            qtyErrors[$"lines[{index}].{field}"] = ["Quantity must be greater than zero."];
    }

    // xmin optimistic concurrency: a lost race surfaces as DbUpdateConcurrencyException → 409
    // COSTING_REVISION_CONFLICT (ConflictProblem status, aggregate-specific stable code).
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await sheets.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RmgProblemException("COSTING_REVISION_CONFLICT", "Conflict.", 409,
                Detail: "The costing sheet was modified by someone else — reload and retry.");
        }
    }
}
