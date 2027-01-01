/**
 * SHP shipment read + write models, mirroring the API contracts
 * (src/Modules/Shipment/Contracts/ShpDtos.cs) — camelCase as serialized.
 */

export type ShipmentDto = {
  id: string;
  code: string;
  customerOrderId: string;
  facilityId: string | null;
  cartons: number;
  shipmentDate: string;
  carrier: string | null;
  consignmentNo: string | null;
  status: "Draft" | "Dispatched" | "Delivered" | string;
  revision: number;
  dispatchedAtUtc: string | null;
  deliveredAtUtc: string | null;
};

export type ShipmentCreateRequest = {
  code?: string | null;
  customerOrderId: string;
  facilityId?: string | null;
  cartons: number;
  shipmentDate: string;
  carrier?: string | null;
  consignmentNo?: string | null;
};

/** One packed size of a consignment's pack list. */
export type ShipmentPackLineDto = {
  id: string;
  lineNo: number;
  orderLineId: string;
  colorCode: string;
  sizeCode: string;
  cartons: number;
  unitsPerCarton: number;
  /** Derived by the API: cartons × units per carton. */
  qty: number;
};

/** One ordered size of the shipment's customer order, with what is still open on the order. */
export type ShipmentPackOptionDto = {
  orderLineId: string;
  orderLineNo: number;
  styleCode: string;
  colorCode: string;
  sizeCode: string;
  orderedQty: number;
  /** Quantity on the order's OTHER shipments, whatever their status. */
  allocatedQty: number;
  /** orderedQty − allocatedQty. */
  remainingQty: number;
};

/** GET/PUT /shp/shipments/{id}/pack-list — the lines plus every size the editor may offer. */
export type ShipmentPackListDto = {
  shipmentId: string;
  revision: number;
  status: ShipmentDto["status"];
  lines: ShipmentPackLineDto[];
  options: ShipmentPackOptionDto[];
};

export type ShipmentPackLineInput = {
  orderLineId: string;
  colorCode: string;
  sizeCode: string;
  cartons: number;
  unitsPerCarton: number;
};
