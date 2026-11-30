using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

// An option sent with its id keeps that id, and every item already set to it, so only new options are sent without one
[DebuggerDisplay("{Name} ({Id}) {Color}")]
internal sealed record StatusOptionInput(
    [property: JsonPropertyName("id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("color")] string Color,
    [property: JsonPropertyName("description")] string Description
);
