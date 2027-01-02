using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("{Id}")]
internal sealed record LinkTargetRepository(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("owner")] LinkTargetOwner? Owner
);
