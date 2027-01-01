namespace Rmg.Modules.Organization.Contracts;

// org.tenant settings contract (spec 2026-12-08). Code is identity — read-only here, never updatable.
public sealed record TenantDto(Guid Id, string Code, string Name, string DefaultLocale, bool RequireMakerChecker);

// Nullable on purpose: null means the field was OMITTED, which the service rejects (a plain bool
// would bind an omitted field to false and silently switch maker-checker off).
public sealed record TenantUpdateRequest(string Name, string DefaultLocale, bool? RequireMakerChecker);
