namespace Rmg.Modules.Costing.Contracts;

// CST cost-sheet endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record CostLineInput(string CostHead, Guid MaterialId, string? Description, decimal? SamMinutes, decimal? Qty, string? UomCode, decimal Rate);

public sealed record CostSheetCreateRequest(string? Code, Guid StyleVersionId, string? Currency, decimal QuotedPrice, decimal OverheadPct, decimal CommissionPct, CostLineInput[]? Lines);

public sealed record CostSheetApproveRequest(int ExpectedRevision);

// Read contract — Amount and every total are server-derived (never echoed from a client).
public sealed record CostLineDto(Guid Id, int LineNo, string CostHead, Guid? MaterialId, string? Description, decimal? SamMinutes, decimal? Qty, string? UomCode, decimal Rate, decimal Amount);

public sealed record CostTotalsDto(decimal DirectCost, decimal OverheadAmount, decimal CommissionAmount, decimal TotalCost, decimal QuotedPrice, decimal MarginAmount, decimal? MarginPct);

public sealed record CostSheetDto(Guid Id, string Code, Guid StyleVersionId, string Currency, decimal QuotedPrice, decimal OverheadPct, decimal CommissionPct, string Status, int Revision, CostLineDto[] Lines, CostTotalsDto Totals);
