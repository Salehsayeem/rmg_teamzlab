using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Api.Controllers;

// Global search: one query string against every module's ISearchSource (each module registers
// its own sources — Search.cs). No single permission code: every kind is gated by its module's
// read permission, and a kind the caller cannot read is skipped before any query runs, so the
// response only ever lists what the caller may read.
[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class SearchController(ISearchApi api, ITenantContext tenant) : ControllerBase
{
    [HttpGet("search")]
    public async Task<IActionResult> Search(string? q, int? limit = null, CancellationToken ct = default)
    {
        // The JWT's perm claims are the caller's permissions — the same claims PermissionHandler reads.
        var permissions = User.Claims.Where(c => c.Type == "perm").Select(c => c.Value).ToHashSet();
        var results = await api.SearchAsync(tenant.TenantId!.Value, permissions, q, limit, ct);
        return Ok(Envelope<SearchResultsDto>.Of(results));
    }
}
