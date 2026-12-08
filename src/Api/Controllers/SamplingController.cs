using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Sampling.Contracts;

namespace Rmg.Api.Controllers;

// Sampling pilot slice: the sampling-round command surface (backend-only wave — screens come later
// per the owner's ordering). The module API is ctor-injected from the DI composition root
// (SamplingConfig.AddSamplingApi, applied in Program.cs) — BomsController discipline.
[ApiController]
[Authorize]
[Route("api/v1/smp")]
public sealed class SamplingController(ISamplingApi api, ITenantContext tenant) : ControllerBase
{
    [HttpGet("sampling-rounds")]
    [RequirePerm("smp.round.read")]
    public async Task<IActionResult> SamplingRounds(int pageSize = 20, string? cursor = null, CancellationToken ct = default)
    {
        var (rounds, meta) = await api.ListSamplingRoundsAsync(tenant.TenantId!.Value, pageSize, cursor, ct);
        return Ok(Envelope<SamplingRoundDto[]>.Of(rounds, meta));
    }

    // Another tenant's id is filtered out — indistinguishable from a missing row: 404 NOT_FOUND.
    [HttpGet("sampling-rounds/{id:guid}")]
    [RequirePerm("smp.round.read")]
    public async Task<IActionResult> SamplingRound(Guid id, CancellationToken ct) =>
        Ok(Envelope<SamplingRoundDto>.Of(await api.FindSamplingRoundAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    [HttpPost("sampling-rounds")]
    [RequirePerm("smp.round.create")]
    public async Task<IActionResult> CreateSamplingRound([FromBody] SamplingRoundCreateRequest request, CancellationToken ct)
    {
        var round = await api.CreateSamplingRoundAsync(tenant.TenantId!.Value, Actor, request, ct);
        return StatusCode(StatusCodes.Status201Created, Envelope<SamplingRoundDto>.Of(round));
    }

    [HttpPut("sampling-rounds/{id:guid}")]
    [RequirePerm("smp.round.edit")]
    public async Task<IActionResult> UpdateSamplingRound(Guid id, [FromBody] SamplingRoundUpdateRequest request, CancellationToken ct)
    {
        var round = await api.UpdateSamplingRoundAsync(tenant.TenantId!.Value, id, Actor, request, ct);
        return Ok(Envelope<SamplingRoundDto>.Of(round));
    }

    [HttpPost("sampling-rounds/{id:guid}/send")]
    [RequirePerm("smp.round.edit")]
    public async Task<IActionResult> SendSamplingRound(Guid id, CancellationToken ct) =>
        Ok(Envelope<SamplingRoundDto>.Of(await api.SendSamplingRoundAsync(tenant.TenantId!.Value, id, Actor, ct)));

    // Decisions (approve/reject) are smp.round.approve-gated; no [Idempotent] — decisions are
    // xmin-guarded only (ruling R-SMP-5); reject carries a reason body.
    [HttpPost("sampling-rounds/{id:guid}/approve")]
    [RequirePerm("smp.round.approve")]
    public async Task<IActionResult> ApproveSamplingRound(Guid id, CancellationToken ct) =>
        Ok(Envelope<SamplingRoundDto>.Of(await api.ApproveSamplingRoundAsync(tenant.TenantId!.Value, id, Actor, ct)));

    [HttpPost("sampling-rounds/{id:guid}/reject")]
    [RequirePerm("smp.round.approve")]
    public async Task<IActionResult> RejectSamplingRound(Guid id, [FromBody] SamplingRoundRejectRequest request, CancellationToken ct) =>
        Ok(Envelope<SamplingRoundDto>.Of(await api.RejectSamplingRoundAsync(tenant.TenantId!.Value, id, Actor, request, ct)));

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "smp-api";
}
