using Rmg.BuildingBlocks.Common;

namespace Rmg.Modules.Shipment.Contracts;

/// <summary>The shipment module's API surface as consumed by its controllers (Controller → Service layering).</summary>
public interface IShipmentApi
{
    Task<ShipmentDto> CreateShipmentAsync(Guid tenantId, string actor, ShipmentCreateRequest request, CancellationToken ct = default);
    Task<ShipmentDto> UpdateShipmentAsync(Guid tenantId, Guid shipmentId, string actor, ShipmentUpdateRequest request, CancellationToken ct = default);
    Task<ShipmentDto> DispatchShipmentAsync(Guid tenantId, Guid shipmentId, string actor, CancellationToken ct = default);
    Task<ShipmentDto> DeliverShipmentAsync(Guid tenantId, Guid shipmentId, string actor, CancellationToken ct = default);
    Task<(ShipmentDto[] Shipments, PageMeta Meta)> ListShipmentsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default);
    Task<ShipmentDto?> FindShipmentAsync(Guid tenantId, Guid id, CancellationToken ct = default);
    // Pack list (plan ruling R-SHP-1): null = unknown or another tenant's shipment, indistinguishable by design.
    Task<ShipmentPackListDto?> FindPackListAsync(Guid tenantId, Guid shipmentId, CancellationToken ct = default);
    Task<ShipmentPackListDto> UpdatePackListAsync(Guid tenantId, Guid shipmentId, string actor, ShipmentPackListUpdateRequest request, CancellationToken ct = default);
}
