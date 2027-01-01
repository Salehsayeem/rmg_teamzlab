namespace Rmg.BuildingBlocks.Common;

// Global search (GET /api/v1/search). A module contributes its records by registering an
// ISearchSource in its own composition root — the module keeps owning its tables, the
// orchestrator only fans out. Kind is a stable wire key; the web maps it to a route and a label.
public sealed record SearchHit(Guid Id, string Code, string Title, string? Status);

public interface ISearchSource
{
    // Wire key naming this kind of record ("buyers", "styles", …) — also the group key on the wire.
    string Kind { get; }

    // The read permission a caller needs before this source is queried at all.
    string RequiredPermission { get; }

    // Case-insensitive substring match on the kind's code/title columns, ordered by code, at
    // most `take` rows. `query` arrives trimmed and lower-cased; the source lowers its columns.
    Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct);
}

public sealed record SearchHitDto(Guid Id, string Code, string Title, string? Status);
public sealed record SearchGroupDto(string Kind, SearchHitDto[] Hits);
public sealed record SearchResultsDto(string Query, SearchGroupDto[] Groups);

public interface ISearchApi
{
    Task<SearchResultsDto> SearchAsync(
        Guid tenantId, IReadOnlySet<string> permissions, string? query, int? limit, CancellationToken ct);
}

// Fan-out over the registered sources. A kind the caller cannot read is skipped before any query
// runs, so it is absent from the response — never present and empty (no existence leak).
public sealed class SearchService(IEnumerable<ISearchSource> sources) : ISearchApi
{
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 100;
    public const int DefaultLimit = 5;
    public const int MaxLimit = 10;

    public async Task<SearchResultsDto> SearchAsync(
        Guid tenantId, IReadOnlySet<string> permissions, string? query, int? limit, CancellationToken ct)
    {
        var text = query?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < MinQueryLength)
            throw new ValidationProblem(new Dictionary<string, string[]>
            {
                ["q"] = [$"Type at least {MinQueryLength} characters to search."],
            });
        if (text.Length > MaxQueryLength)
            throw new ValidationProblem(new Dictionary<string, string[]>
            {
                ["q"] = [$"Search text must be {MaxQueryLength} characters or fewer."],
            });
        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var needle = text.ToLowerInvariant();

        var groups = new List<SearchGroupDto>();
        foreach (var source in sources)
        {
            if (!permissions.Contains(source.RequiredPermission)) continue;
            var hits = await source.SearchAsync(tenantId, needle, take, ct);
            if (hits.Length > 0)
                groups.Add(new SearchGroupDto(source.Kind,
                    hits.Select(h => new SearchHitDto(h.Id, h.Code, h.Title, h.Status)).ToArray()));
        }
        return new SearchResultsDto(text, groups.ToArray());
    }
}
