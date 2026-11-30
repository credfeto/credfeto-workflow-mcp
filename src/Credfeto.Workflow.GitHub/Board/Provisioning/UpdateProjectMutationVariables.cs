using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Project}: {Description}")]
internal sealed record UpdateProjectMutationVariables(
    [property: JsonPropertyName("p")] string Project,
    [property: JsonPropertyName("d")] string Description
);
