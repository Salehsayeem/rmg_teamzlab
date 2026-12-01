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
