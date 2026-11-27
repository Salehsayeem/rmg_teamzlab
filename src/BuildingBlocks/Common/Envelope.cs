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
        // Non-dictionary meta (e.g. PageMeta) spreads its properties into the envelope meta — no
        // meta.meta double-nest. Keys are camelCased here because the pipeline's serializer does not
        // apply its property-naming policy to dictionary keys.
        _ => meta.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name), p => p.GetValue(meta))
    };
}
