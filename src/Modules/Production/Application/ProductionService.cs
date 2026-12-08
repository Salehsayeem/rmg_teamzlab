using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Production.Contracts;
using Rmg.Modules.Production.Domain;

namespace Rmg.Modules.Production.Application;

// Persistence seam for production orders — same change-set-only discipline as ISamplingRepository:
// writers stage, the service interleaves audit + outbox, one SaveAsync commits atomically.
public interface IProductionRepository
{
    Task<ProductionOrder[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct);
    Task<ProductionOrder?> FindAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<ProductionOrder?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct);
    Task AddAsync(ProductionOrder order, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<EngStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct);
    Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct);
}

// Cross-module raw read model (pdm.style_version) — SqlQuery<T> binds the alias positionally.
public sealed class EngStyleVersionRef
{
    public string Status { get; set; } = null!;
}

// Production orders (plan rulings R-ENG-1..7): create validates shape (400 per-field — code,
// version, positive plannedQty, non-empty due date, due ≥ order date; junk facilityId/dates are
// per-field errors), duplicate code (422 ENG_ORDER_CODE_TAKEN, unique index + race backstop) and
// the style version Approved gate (404 unknown / 422 STYLE_VERSION_NOT_APPROVED — you produce an
// approved design; no BOM snapshot in the pilot, R-ENG-1: the pinned version's released BOM is the
// engineering reference). Release is the single decision command: Draft→Released, final (no
// reverse/cancel in pilot — R-ENG-3), maker-checker-guarded (the creator cannot release their own
// order when the tenant flag is on), NOT revision-guarded (xmin backstop). Every command emits one
// outbox row (eng.production.order.release.changed.v1) + one audit row (eng.production_order) in
// the same transaction.
public sealed class ProductionService(IProductionRepository orders, IAuditWriter audit, IOutboxWriter outbox) : IProductionApi
{
    public const string OrderChangedEvent = "eng.production.order.release.changed.v1";

    public async Task<ProductionOrderDto> CreateProductionOrderAsync(Guid tenantId, string actor, ProductionOrderCreateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var code = request.Code?.Trim();
        if (string.IsNullOrEmpty(code)) errors["code"] = ["Code is required."];
        if (request.StyleVersionId == Guid.Empty) errors["styleVersionId"] = ["Style version is required."];
        if (request.PlannedQty <= 0) errors["plannedQty"] = ["Planned quantity must be greater than zero."];
        if (request.OrderDate == default) errors["orderDate"] = ["Order date is required."];
        if (request.DueDate == default) errors["dueDate"] = ["Due date is required."];
        else if (request.OrderDate != default && request.DueDate < request.OrderDate)
            errors["dueDate"] = ["Due date must be on or after the order date."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        if (await orders.CodeExistsAsync(tenantId, code!, ct))
            throw new BusinessRuleProblem("ENG_ORDER_CODE_TAKEN", $"Production order code '{code}' already exists.");

        var version = await orders.StyleVersionStatusAsync(tenantId, request.StyleVersionId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's version — indistinguishable by design
        if (version.Status != "Approved")
            throw new BusinessRuleProblem("STYLE_VERSION_NOT_APPROVED",
                $"Style version is {version.Status}; production pins Approved revisions only.");

        var now = DateTime.UtcNow;
        var order = new ProductionOrder
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code!,
            StyleVersionId = request.StyleVersionId,
            FacilityId = request.FacilityId, // stored + echoed only; not a query boundary in the pilot (see ProductionController)
            PlannedQty = request.PlannedQty,
            OrderDate = request.OrderDate,
            DueDate = request.DueDate,
            Status = "Draft", // command semantics: create lands in Draft at revision 1
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        };

        await orders.AddAsync(order, ct);
        await audit.WriteAsync("eng.production_order.create", "eng.production_order", order.Id, null,
            new { order.Code, order.StyleVersionId, order.FacilityId, order.PlannedQty, order.OrderDate, order.DueDate, order.Status });
        await outbox.EnqueueAsync(OrderChangedEvent,
            new { orderId = order.Id, code = order.Code, status = order.Status },
            order.Id);
        await SaveAsync(ct);

        return ToDto(order);
    }

    /// <summary>Draft-only field edit (version/facility/qty/dates; code immutable) reusing the create
    /// validations; the expected-revision compare answers a concurrent edit with 409
    /// ENG_ORDER_REVISION_CONFLICT (the xmin token is the race backstop), audit + outbox ride the commit.</summary>
    public async Task<ProductionOrderDto> UpdateProductionOrderAsync(Guid tenantId, Guid orderId, string actor, ProductionOrderUpdateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.StyleVersionId == Guid.Empty) errors["styleVersionId"] = ["Style version is required."];
        if (request.PlannedQty <= 0) errors["plannedQty"] = ["Planned quantity must be greater than zero."];
        if (request.OrderDate == default) errors["orderDate"] = ["Order date is required."];
        if (request.DueDate == default) errors["dueDate"] = ["Due date is required."];
        else if (request.OrderDate != default && request.DueDate < request.OrderDate)
            errors["dueDate"] = ["Due date must be on or after the order date."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        var order = await orders.FindTrackedAsync(tenantId, orderId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        // State before revision: a stale page on a non-Draft order is 422 INVALID_STATE, not 409.
        if (order.Status != "Draft")
            throw new InvalidStateProblem($"Production order is {order.Status}; only Draft orders can be edited.");
        if (order.Revision != request.ExpectedRevision)
            throw new RevisionConflictProblem("ENG_ORDER_REVISION_CONFLICT");

        var version = await orders.StyleVersionStatusAsync(tenantId, request.StyleVersionId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's version — indistinguishable by design
        if (version.Status != "Approved")
            throw new BusinessRuleProblem("STYLE_VERSION_NOT_APPROVED",
                $"Style version is {version.Status}; production pins Approved revisions only.");

        var now = DateTime.UtcNow;
        var before = new { order.StyleVersionId, order.FacilityId, order.PlannedQty, order.OrderDate, order.DueDate };
        order.Edit(request.StyleVersionId, request.FacilityId, request.PlannedQty, request.OrderDate, request.DueDate, actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("eng.production_order.update", "eng.production_order", order.Id, before,
            new { order.StyleVersionId, order.FacilityId, order.PlannedQty, order.OrderDate, order.DueDate });
        await outbox.EnqueueAsync(OrderChangedEvent,
            new { orderId = order.Id, code = order.Code, status = order.Status },
            order.Id);
        await SaveAsync(ct);

        return ToDto(order);
    }

    // Release: the decision — maker-checker-guarded (the creator cannot release their own order when
    // the tenant flag is on), Draft-only, xmin-backstopped. NOT revision-guarded (R-ENG-3).
    public async Task<ProductionOrderDto> ReleaseProductionOrderAsync(Guid tenantId, Guid orderId, string actor, CancellationToken ct = default)
    {
        var order = await orders.FindTrackedAsync(tenantId, orderId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        if (await orders.RequireMakerCheckerAsync(tenantId, ct) && order.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot release this order.");

        var statusBefore = order.Status;
        var now = DateTime.UtcNow;
        order.Release(actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("eng.production_order.release", "eng.production_order", order.Id,
            new { status = statusBefore }, new { status = order.Status, order.ReleasedAtUtc });
        await outbox.EnqueueAsync(OrderChangedEvent,
            new { orderId = order.Id, code = order.Code, status = order.Status },
            order.Id);
        await SaveAsync(ct);

        return ToDto(order);
    }

    public async Task<(ProductionOrderDto[] Orders, PageMeta Meta)> ListProductionOrdersAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default)
    {
        // Keyset pagination on the tenant-scoped code: the cursor is the last page's last code.
        var (size, afterCode) = Page.Normalize(pageSize, cursor);
        var rows = await orders.ListPageAsync(tenantId, size + 1, afterCode, ct);
        var page = rows.Take(size).ToArray();
        string? nextCursor = rows.Length > size ? page[^1].Code : null;
        return (page.Select(ToDto).ToArray(), new PageMeta(size, nextCursor, null));
    }

    public async Task<ProductionOrderDto?> FindProductionOrderAsync(Guid tenantId, Guid id, CancellationToken ct = default)
    {
        var order = await orders.FindAsync(tenantId, id, ct);
        return order is null ? null : ToDto(order); // unknown or other tenant's id — indistinguishable
    }

    private static ProductionOrderDto ToDto(ProductionOrder order) =>
        new(order.Id, order.Code, order.StyleVersionId, order.FacilityId, order.PlannedQty, order.OrderDate,
            order.DueDate, order.Status, order.Revision, order.ReleasedAtUtc);

    // xmin optimistic concurrency: a lost race surfaces as DbUpdateConcurrencyException → 409
    // ENG_ORDER_REVISION_CONFLICT (aggregate-specific stable code).
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await orders.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RmgProblemException("ENG_ORDER_REVISION_CONFLICT", "Conflict.", 409,
                Detail: "The production order was modified by someone else — reload and retry.");
        }
    }
}
