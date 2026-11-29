using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Workflow.Mcp.Arguments;

public sealed class ToolParameters
{
    private readonly FrozenSet<string> _accepted;
    private readonly string _acceptedDescription;
    private readonly IReadOnlyList<string> _required;

    private ToolParameters(IReadOnlyList<string> accepted, IReadOnlyList<string> required)
    {
        this._accepted = accepted.ToFrozenSet(StringComparer.Ordinal);
        this._acceptedDescription =
            accepted.Count == 0
                ? "this tool takes no parameters"
                : "this tool takes: " + string.Join(separator: ", ", values: accepted);
        this._required = required;
    }

    public static ToolParameters FromSchema(JsonElement schema)
    {
        return new(
            accepted: [.. PropertyNames(schema).Order(StringComparer.Ordinal)],
            required: [.. RequiredNames(schema).Order(StringComparer.Ordinal)]
        );
    }

    // Names are compared exactly, as the server binds them, so a differently cased name is reported as unknown
    public IReadOnlyList<string> ProblemsWith(IEnumerable<string> argumentNames)
    {
        FrozenSet<string> given = argumentNames.ToFrozenSet(StringComparer.Ordinal);

        return
        [
            .. this
                ._required.Where(name => !given.Contains(name))
                .Select(static name => "Missing required parameter " + name),
            .. given
                .Where(name => !this._accepted.Contains(name))
                .Order(StringComparer.Ordinal)
                .Select(name => "Unknown parameter " + name + "; " + this._acceptedDescription),
        ];
    }

    private static IEnumerable<string> PropertyNames(JsonElement schema)
    {
        if (
            schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty(propertyName: "properties", value: out JsonElement properties)
            || properties.ValueKind != JsonValueKind.Object
        )
        {
            return [];
        }

        return properties.EnumerateObject().Select(static property => property.Name);
    }

    private static IEnumerable<string> RequiredNames(JsonElement schema)
    {
        if (
            schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty(propertyName: "required", value: out JsonElement required)
            || required.ValueKind != JsonValueKind.Array
        )
        {
            return [];
        }

        return required
            .EnumerateArray()
            .Where(static name => name.ValueKind == JsonValueKind.String)
            .Select(static name => name.GetString() ?? string.Empty);
    }
}
