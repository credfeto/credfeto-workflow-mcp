using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("Text={Text}, Number={Number}, Option={SingleSelectOptionId}")]
internal sealed record FieldValueInput(
    [property: JsonPropertyName("text"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    [property: JsonPropertyName("number"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Number,
    [property: JsonPropertyName("singleSelectOptionId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? SingleSelectOptionId
);
