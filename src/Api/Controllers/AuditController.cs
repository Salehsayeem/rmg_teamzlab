using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Api.Controllers;

// Wave 1 audit viewer: read-only trail listing. audit.read gates the route; rows are pinned to the
// caller's tenant by an explicit predicate (audit_event carries no global query filter — the reader
// is tenant-aware by parameter, not by the context-rooted filter).
[ApiController]
[Authorize]
[Route("api/v1/audit")]
public sealed class AuditController(IAuditEventReader reader, ITenantContext tenant) : ControllerBase
{
    [HttpGet("events")]
    [RequirePerm("audit.read")]
    public async Task<ActionResult<Envelope<AuditEventDto[]>>> Events(
        [FromQuery] int pageSize, [FromQuery] string? cursor,
        [FromQuery] string? entityType, [FromQuery] string? entityId,
        CancellationToken ct)
    {
        var page = await reader.ListAsync(tenant.TenantId!.Value, pageSize, cursor, entityType, entityId, ct);
        return Ok(Envelope<AuditEventDto[]>.Of([.. page.Events], page.Meta));
    }
}
