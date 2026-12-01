using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Name} ({Id}) {Color}")]
internal sealed record SetupOptionNode(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("color")] string? Color,
    [property: JsonPropertyName("description")] string? Description
);
