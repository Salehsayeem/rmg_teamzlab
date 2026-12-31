using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Shipment.Domain;

// shipment_line — one packed size of a consignment's pack list: (order line, color, size) ×
// cartons × units per carton. order_line_id points at ord.order_line through a raw-SQL composite
// FK (ruling W2-b: no EF navigation across modules); the service checks the line and the cell
// against the shipment's own customer order. Qty is derived at the write — cartons × units per
// carton — never client-supplied, on the same numeric(18,0) type the order's size quantities use.
public class ShipmentLine : TenantEntity
{
    public Guid ShipmentId { get; set; }
    public int LineNo { get; set; }
    public Guid OrderLineId { get; set; }
    public string ColorCode { get; set; } = null!;
    public string SizeCode { get; set; } = null!;
    public int Cartons { get; set; }
    public int UnitsPerCarton { get; set; }
    public decimal Qty { get; set; }
}
