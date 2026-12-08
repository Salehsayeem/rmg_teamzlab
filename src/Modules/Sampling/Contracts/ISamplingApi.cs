using Rmg.BuildingBlocks.Common;

namespace Rmg.Modules.Sampling.Contracts;

/// <summary>The sampling module's API surface as consumed by its controllers (Controller → Service layering).</summary>
public interface ISamplingApi
{
    Task<SamplingRoundDto> CreateSamplingRoundAsync(Guid tenantId, string actor, SamplingRoundCreateRequest request, CancellationToken ct = default);
    Task<SamplingRoundDto> UpdateSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, SamplingRoundUpdateRequest request, CancellationToken ct = default);
    Task<SamplingRoundDto> SendSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, CancellationToken ct = default);
    Task<SamplingRoundDto> ApproveSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, CancellationToken ct = default);
    Task<SamplingRoundDto> RejectSamplingRoundAsync(Guid tenantId, Guid roundId, string actor, SamplingRoundRejectRequest request, CancellationToken ct = default);
    Task<(SamplingRoundDto[] Rounds, PageMeta Meta)> ListSamplingRoundsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default);
    Task<SamplingRoundDto?> FindSamplingRoundAsync(Guid tenantId, Guid id, CancellationToken ct = default);
}
