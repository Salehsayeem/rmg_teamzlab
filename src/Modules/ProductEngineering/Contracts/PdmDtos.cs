namespace Rmg.Modules.ProductEngineering.Contracts;

// pdm.uom read contract — global reference data (no tenant fields).
public sealed record UomDto(string Code, string Name);

// pdm.material read/create/update contract; Category mirrors the nullable column.
public sealed record MaterialDto(Guid Id, string Code, string Name, string? Category, string BaseUomCode, int Revision);

public sealed record MaterialCreateRequest(string Code, string Name, string? Category, string BaseUomCode);

// Code is immutable post-create.
public sealed record MaterialUpdateRequest(string Name, string? Category, string BaseUomCode, int ExpectedRevision);

// pdm.style read/create contract (Task 12) — detail carries versions with their variant matrix.
public sealed record StyleVariantInput(string ColorCode, string SizeCode);
public sealed record StyleCreateRequest(string Code, string Name, string? Season, string? Category, Guid BuyerId, StyleVariantInput[]? Variants);

// Code/season/category are immutable post-create; the Draft-only master edit moves name + buyer.
public sealed record StyleUpdateRequest(string? Name, Guid BuyerId, int ExpectedRevision);
public sealed record StyleVariantDto(Guid Id, string ColorCode, string SizeCode);
public sealed record StyleVersionDto(Guid Id, int Version, string Status, DateTime? ApprovedAtUtc, StyleVariantDto[] Variants);
public sealed record StyleDto(Guid Id, string Code, string Name, string? Season, string? Category, Guid BuyerId, string Status, int Revision, StyleVersionDto[] Versions);

// pdm.bom read/create contract (Task 13) — detail carries the line grid.
public sealed record BomCreateRequest(Guid StyleVersionId);
public sealed record BomLineAddRequest(Guid MaterialId, decimal QtyPerUnit, string UomCode, decimal? WastePct);

// Draft-only line edit; the line's own revision guards the write (each line is a small aggregate).
public sealed record BomLineUpdateRequest(Guid MaterialId, decimal QtyPerUnit, string UomCode, decimal? WastePct, int ExpectedRevision);
public sealed record BomLineDto(Guid Id, Guid MaterialId, decimal QtyPerUnit, string UomCode, decimal WastePct, int Revision);
public sealed record BomDto(Guid Id, Guid StyleVersionId, string Status, int Revision, BomLineDto[] Lines);
