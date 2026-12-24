using System.Text.Json;

namespace BBDownT.Core.Util;

internal static class JsonFields
{
    internal static bool TryGet(JsonElement node, string property, JsonValueKind kind, out JsonElement value)
    {
        value = default;
        return node.ValueKind == JsonValueKind.Object
            && node.TryGetProperty(property, out value)
            && value.ValueKind == kind;
    }

    internal static string ReadText(JsonElement node, string property)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(property, out var value)
            && value.ValueKind != JsonValueKind.Null ? value.ToString() : "";

    internal static double ReadNumber(JsonElement node, string property)
        => TryGet(node, property, JsonValueKind.Number, out var value) ? value.GetDouble() : 0;
}
