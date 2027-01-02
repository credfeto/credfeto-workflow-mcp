using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("Repository={Repository}")]
internal sealed record UpdateRepositoryPayload(
    [property: JsonPropertyName("repository")] ProjectsEnableRepository? Repository
);
