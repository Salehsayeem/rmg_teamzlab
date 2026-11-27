namespace Rmg.BuildingBlocks.Common;

// R-1: every success response is { data, meta }; nothing else.
public sealed record Envelope<T>(T Data, Dictionary<string, object>? Meta)
{
    public static Envelope<T> Of(T data, object? meta = null) => new(data, AsMeta(meta));

    private static Dictionary<string, object>? AsMeta(object? meta) => meta switch
    {
        null => null,
        Dictionary<string, object> dict => dict,
        // Accepted shapes: Dictionary<string, object> (pass-through) or a non-dictionary
        // like PageMeta (wrapped under a "meta" key). A Dictionary<string, string> is NOT
        // Dictionary<string, object>, so it wraps as garbage meta, and a primitive/string
        // wraps verbatim — no such callers may exist (all callers pass PageMeta or dict).
        _ => new Dictionary<string, object> { ["meta"] = meta }
    };
}
