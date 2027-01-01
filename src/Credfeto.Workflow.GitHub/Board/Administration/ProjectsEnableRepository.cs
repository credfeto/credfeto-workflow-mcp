using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("{Id}: {HasProjectsEnabled}")]
internal sealed record ProjectsEnableRepository(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("hasProjectsEnabled")] bool? HasProjectsEnabled
);
