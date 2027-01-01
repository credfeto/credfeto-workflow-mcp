using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("{Name} {DataType}")]
internal sealed record ItemFieldNode(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("dataType")] string? DataType,
    [property: JsonPropertyName("options")] IReadOnlyList<ItemFieldOptionNode?>? Options
);
