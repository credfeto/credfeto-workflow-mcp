using System.Linq;
using System.Text.Json.Nodes;

namespace Credfeto.Workflow.GitHub.Export;

// Reading GraphQL answers held as JSON nodes: anything missing or of another kind reads as null
internal static class ExportJson
{
    public static JsonNode? Field(JsonNode? node, string name)
    {
        return node is JsonObject item && item.TryGetPropertyValue(propertyName: name, out JsonNode? value)
            ? value
            : null;
    }

    public static JsonNode? Path(JsonNode? node, params string[] names)
    {
        return names.Aggregate(seed: node, func: static (current, name) => Field(node: current, name: name));
    }

    public static string? TextAt(JsonNode? node, params string[] names)
    {
        JsonNode? value = Path(node: node, names: names);

        return Text(value);
    }

    public static int? IntegerAt(JsonNode? node, params string[] names)
    {
        JsonNode? value = Path(node: node, names: names);

        return Integer(value);
    }

    public static bool? BooleanAt(JsonNode? node, params string[] names)
    {
        JsonNode? value = Path(node: node, names: names);

        return Boolean(value);
    }

    public static string? Text(JsonNode? node)
    {
        return node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
    }

    public static int? Integer(JsonNode? node)
    {
        return node is JsonValue value && value.TryGetValue(out int number) ? number : null;
    }

    public static bool? Boolean(JsonNode? node)
    {
        return node is JsonValue value && value.TryGetValue(out bool flag) ? flag : null;
    }
}
