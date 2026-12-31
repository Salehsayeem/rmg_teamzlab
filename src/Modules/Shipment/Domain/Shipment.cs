using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Shipment.Domain;

// shipment — one consignment of finished goods handed to a carrier against a customer order.
// Draft → Dispatched → Delivered, final (Delivered closes the row: nothing un-sets it).
public class Shipment : TenantEntity
{
    public string Code { get; set; } = null!;
    public Guid CustomerOrderId { get; set; }
    public Guid? FacilityId { get; set; }

    // Carton count in whole units; > 0 is enforced by the service and a DB CHECK — not guarded
    // here, matching the module's validate-at-boundary shape.
    public int Cartons { get; set; }
    public DateOnly ShipmentDate { get; set; }
    public string? Carrier { get; set; }
    public string? ConsignmentNo { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime? DispatchedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }

    // Write-side state machine: Draft→Dispatched only (the cartons are handed to the carrier).
    public void Dispatch(string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Shipment is {Status}; only Draft shipments can be dispatched.");
        Status = "Dispatched";
        DispatchedAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Dispatched→Delivered: the consignment reached the customer. Final — no method un-sets it.
    public void Deliver(string actor, DateTime nowUtc)
    {
        if (Status != "Dispatched")
            throw new InvalidStateProblem($"Shipment is {Status}; only Dispatched shipments can be delivered.");
        Status = "Delivered";
        DeliveredAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Field edits (order/facility/cartons/date/carrier/consignment) are authoring-time: once
    // dispatched the cartons are with the carrier (Dispatched/Delivered frozen). Code is
    // immutable identity.
    public void Edit(Guid customerOrderId, Guid? facilityId, int cartons, DateOnly shipmentDate, string? carrier, string? consignmentNo, string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Shipment is {Status}; only Draft shipments can be edited.");
        CustomerOrderId = customerOrderId;
        FacilityId = facilityId;
        Cartons = cartons;
        ShipmentDate = shipmentDate;
        Carrier = carrier;
        ConsignmentNo = consignmentNo;
        Touch(actor, nowUtc);
    }

    // The pack list is authoring-time like the field edits: a Draft shipment's lines may be
    // replaced; once dispatched the packed contents are with the carrier (Dispatched/Delivered
    // frozen). The caller swaps the line rows; this guards the state and bumps the revision the
    // write is guarded on.
    public void ReplacePackList(string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Shipment is {Status}; only Draft shipments can be edited.");
        Touch(actor, nowUtc);
    }

    private void Touch(string actor, DateTime nowUtc)
    {
        Revision += 1;
        UpdatedAtUtc = nowUtc;
        UpdatedBy = actor;
    }
}
