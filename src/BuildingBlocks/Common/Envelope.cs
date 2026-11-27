using System.Reflection;
using System.Text.Json;

namespace Rmg.BuildingBlocks.Common;

// R-1: every success response is { data, meta }; nothing else.
public sealed record Envelope<T>(T Data, Dictionary<string, object>? Meta)
{
    public static Envelope<T> Of(T data, object? meta = null) => new(data, AsMeta(meta));

    private static Dictionary<string, object>? AsMeta(object? meta) => meta switch
    {
        null => null,
        Dictionary<string, object> dict => dict,
        // Accepted meta shapes: Dictionary<string, object> (pass-through) or a non-dictionary
        // like PageMeta, which spreads its properties here — no meta.meta double-nest; keys are
        // camelCased because the pipeline's serializer does not apply its naming policy to
        // dictionary keys. Exotic shapes have no callers — everything passes null, a
        // Dictionary<string,object>, PageMeta, or an anonymous object (spreads like PageMeta).
        // For future callers: a primitive yields an empty meta, and a string or
        // Dictionary<string,string> throws on its indexer (500).
        _ => meta.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name), p => p.GetValue(meta))
    };
}
