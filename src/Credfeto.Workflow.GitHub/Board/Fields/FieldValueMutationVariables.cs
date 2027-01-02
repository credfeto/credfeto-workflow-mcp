using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("{Project}: {Item} {Field}")]
internal sealed record FieldValueMutationVariables(
    [property: JsonPropertyName("p")] string Project,
    [property: JsonPropertyName("i")] string Item,
    [property: JsonPropertyName("f")] string Field,
    [property: JsonPropertyName("v")] FieldValueInput Value
);
