using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board;

// Nullable so a payload without the setting is refused rather than read as disabled
[DebuggerDisplay("HasProjectsEnabled={HasProjectsEnabled}")]
internal sealed record ProjectsStatusRepository(
    [property: JsonPropertyName("hasProjectsEnabled")] bool? HasProjectsEnabled
);
