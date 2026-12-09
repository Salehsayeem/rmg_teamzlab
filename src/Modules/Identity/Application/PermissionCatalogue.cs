namespace Rmg.Modules.Identity.Application;

/// <summary>Spec §5 permission catalogue and the pilot role grant sets — the single source shared by
/// database seeding (Seeder) and runtime tenant provisioning (Organization's ProvisioningService).
/// Values moved verbatim from Seeder; the seed-grant tests keep asserting through Seeder's
/// delegating Permissions property.</summary>
public static class PermissionCatalogue
{
    // Spec §5 catalogue — module.resource.action.
    public static IReadOnlyList<(string Code, string Description)> Entries { get; } =
    [
        ("org.read", "View organization data"),
        ("org.settings.manage", "Manage tenant settings"),
        ("iam.user.read", "View users"),
        ("iam.user.manage", "Manage users and role assignments"),
        ("pdm.material.read", "View materials"),
        ("pdm.material.create", "Create materials"),
        ("pdm.material.edit", "Edit materials"),
        ("pdm.style.read", "View styles"),
        ("pdm.style.create", "Create styles"),
        ("pdm.style.edit", "Edit styles"),
        ("pdm.style.approve", "Approve styles"),
        ("pdm.bom.read", "View BOMs"),
        ("pdm.bom.create", "Create BOMs"),
        ("pdm.bom.edit", "Edit BOMs"),
        ("pdm.bom.approve", "Approve (release) BOMs"),
        ("ord.buyer.read", "View buyers"),
        ("ord.buyer.create", "Create buyers"),
        ("ord.buyer.manage", "Manage buyer profiles"),
        ("ord.order.read", "View customer orders"),
        ("ord.order.create", "Create customer orders"),
        ("ord.order.edit", "Edit customer orders"),
        ("ord.order.confirm", "Confirm customer orders"),
        ("cst.costing.read", "View costing sheets"),
        ("cst.costing.create", "Create costing sheets"),
        ("cst.costing.edit", "Edit costing sheets"),
        ("cst.costing.approve", "Approve costing sheets"),
        ("smp.round.read", "View sampling rounds"),
        ("smp.round.create", "Create sampling rounds"),
        ("smp.round.edit", "Edit sampling rounds"),
        ("smp.round.approve", "Approve sampling rounds"),
        ("eng.order.read", "View production orders"),
        ("eng.order.create", "Create production orders"),
        ("eng.order.edit", "Edit production orders"),
        ("eng.order.release", "Release production orders"),
        ("shp.shipment.read", "View shipments"),
        ("shp.shipment.create", "Create shipments"),
        ("shp.shipment.edit", "Edit shipments"),
        ("shp.shipment.dispatch", "Dispatch shipments"),
        ("audit.read", "View audit trail"),
    ];

    public static IReadOnlyList<string> AllCodes { get; } = Entries.Select(e => e.Code).ToArray();

    /// <summary>Quick-login grant sets (pilot demo roles); Admin keeps the full catalogue.</summary>
    public static IReadOnlyDictionary<string, string[]> GrantSets { get; } = new Dictionary<string, string[]>
    {
        ["Admin"] = AllCodes.ToArray(),
        ["Merchandiser"] =
        [
            "org.read", "pdm.material.read", "pdm.material.create", "pdm.material.edit", "pdm.style.read", "pdm.style.create",
            "pdm.style.edit", "pdm.bom.read", "pdm.bom.create", "pdm.bom.edit",
            "ord.buyer.read", "ord.buyer.create", "ord.buyer.manage",
            "ord.order.read", "ord.order.create", "ord.order.edit", "ord.order.confirm",
            "cst.costing.read", "cst.costing.create", "cst.costing.edit",
            "smp.round.read", "smp.round.create", "smp.round.edit",
            "eng.order.read", "eng.order.create", "eng.order.edit",
            "shp.shipment.read", "shp.shipment.create", "shp.shipment.edit",
            "audit.read",
        ],
        ["Approver"] =
        [
            "org.read", "pdm.material.read", "pdm.style.read", "pdm.bom.read",
            "pdm.style.approve", "pdm.bom.approve",
            "ord.buyer.read", "ord.order.read", "ord.order.confirm",
            "cst.costing.read", "cst.costing.approve",
            "smp.round.read", "smp.round.approve",
            "eng.order.read", "eng.order.release",
            "shp.shipment.read", "shp.shipment.dispatch",
            "audit.read",
        ],
    };
}
