using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Production.Domain;

// production_bom_snapshot — one row per captured BOM line: the material list a Released order
// carries onto the floor ("released order freezes critical engineering revisions for execution").
// Written once, by the release, from the pinned style version's Released BOM; no endpoint updates
// or deletes it (a correction is a new order — ProductionOrder).
public class ProductionBomSnapshot : TenantEntity
{
    public Guid ProductionOrderId { get; set; }
    public int LineNo { get; set; }
    // Provenance: the BOM the line was captured from (pdm.bom — a stored reference, no navigation).
    public Guid SourceBomId { get; set; }
    public Guid MaterialId { get; set; }
    public decimal QtyPerUnit { get; set; }
    public string UomCode { get; set; } = null!;
    public decimal WastePct { get; set; }
    // Fixed at the capture: QtyPerUnit × the order's PlannedQty × (1 + WastePct / 100) — see
    // ProductionBomMath. Later edits to the order cannot move it (a Released order is final).
    public decimal RequiredQty { get; set; }
}
