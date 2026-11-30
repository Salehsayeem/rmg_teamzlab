using Rmg.BuildingBlocks.Common;

namespace Rmg.Modules.Costing.Contracts;

/// <summary>The costing module's API surface as consumed by its controllers (Controller → Service layering).</summary>
public interface ICostingApi
{
    Task<CostSheetDto> CreateCostSheetAsync(Guid tenantId, string actor, CostSheetCreateRequest request, CancellationToken ct = default);
    Task<CostSheetDto> SubmitCostSheetAsync(Guid tenantId, Guid sheetId, string actor, CancellationToken ct = default);
    Task<CostSheetDto> ApproveCostSheetAsync(Guid tenantId, Guid sheetId, string actor, CostSheetApproveRequest request, CancellationToken ct = default);
    Task<(CostSheetDto[] Sheets, PageMeta Meta)> ListCostSheetsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default);
    Task<CostSheetDto?> FindCostSheetAsync(Guid tenantId, Guid id, CancellationToken ct = default);
}
