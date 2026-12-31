using Rmg.BuildingBlocks.Common;

namespace Rmg.Modules.Production.Contracts;

/// <summary>The production module's API surface as consumed by its controllers (Controller → Service layering).</summary>
public interface IProductionApi
{
    Task<ProductionOrderDto> CreateProductionOrderAsync(Guid tenantId, string actor, ProductionOrderCreateRequest request, CancellationToken ct = default);
    Task<ProductionOrderDto> UpdateProductionOrderAsync(Guid tenantId, Guid orderId, string actor, ProductionOrderUpdateRequest request, CancellationToken ct = default);
    Task<ProductionOrderDto> ReleaseProductionOrderAsync(Guid tenantId, Guid orderId, string actor, CancellationToken ct = default);
    Task<(ProductionOrderDto[] Orders, PageMeta Meta)> ListProductionOrdersAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default);
    Task<ProductionOrderDto?> FindProductionOrderAsync(Guid tenantId, Guid id, CancellationToken ct = default);
    /// <summary>The order's material list; null for an unknown id or another tenant's (indistinguishable by design).</summary>
    Task<ProductionBomDto?> FindProductionOrderBomAsync(Guid tenantId, Guid id, CancellationToken ct = default);
}
