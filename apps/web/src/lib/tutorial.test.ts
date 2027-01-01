import { describe, expect, it } from "vitest";
import { CAPABILITY_GROUPS, capabilitiesFor, JOURNEY, stepAccess } from "./tutorial";

// A sample role for the logic below, not the demo Merchandiser: the catalogue gives that role
// every step's read grant (and cst.costing.create), so no seeded sign-in reaches "none".
const MERCHANDISER = [
  "org.read", "pdm.style.read", "pdm.style.create", "pdm.bom.read", "pdm.bom.create",
  "ord.buyer.read", "ord.buyer.create", "ord.order.read", "ord.order.create", "ord.order.confirm",
];

describe("JOURNEY", () => {
  it("numbers its screens 1..10 in flow order, framed by an introduction and a wrap-up", () => {
    expect(JOURNEY.map((step) => step.number)).toEqual([null, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, null]);
    expect(new Set(JOURNEY.map((step) => step.id)).size).toBe(JOURNEY.length);
  });

  it("gives every numbered step a screen and the two grants that decide access", () => {
    for (const step of JOURNEY.filter((s) => s.number !== null)) {
      expect(step.href, step.id).toMatch(/^\/[a-z]+$/);
      expect(step.readPerm, step.id).toBeDefined();
      expect(step.doPerm, step.id).toBeDefined();
    }
  });
});

describe("stepAccess", () => {
  const byId = (id: (typeof JOURNEY)[number]["id"]) => JOURNEY.find((step) => step.id === id)!;

  it("is 'do' when the role holds the step's grant", () => {
    expect(stepAccess(MERCHANDISER, byId("buyer"))).toBe("do");
    expect(stepAccess(MERCHANDISER, byId("confirm"))).toBe("do");
  });

  it("is 'view' when the role can open the screen but not perform the step", () => {
    expect(stepAccess(MERCHANDISER, byId("approve"))).toBe("view");
    expect(stepAccess(MERCHANDISER, byId("costing"))).toBe("none"); // no cst.costing.read either
    expect(stepAccess([...MERCHANDISER, "cst.costing.read"], byId("costing"))).toBe("view");
  });

  it("belongs to everyone for the introduction and the wrap-up", () => {
    expect(stepAccess([], byId("welcome"))).toBe("do");
    expect(stepAccess([], byId("done"))).toBe("do");
  });
});

describe("capabilitiesFor", () => {
  it("lists the held capabilities in catalogue order", () => {
    expect(capabilitiesFor(["ord.order.confirm", "iam.user.manage", "org.read"])).toEqual([
      "manageUsers",
      "facilities",
      "confirmOrders",
    ]);
  });

  it("is empty for a role that holds nothing", () => {
    expect(capabilitiesFor([])).toEqual([]);
  });

  it("lists every grant a journey step is performed by, so 'Your role' never misses one", () => {
    const listed = new Set(CAPABILITY_GROUPS.flatMap((group) => group.capabilities.map((cap) => cap.perm)));
    for (const step of JOURNEY) {
      if (step.doPerm) expect(listed.has(step.doPerm), step.doPerm).toBe(true);
    }
  });
});
