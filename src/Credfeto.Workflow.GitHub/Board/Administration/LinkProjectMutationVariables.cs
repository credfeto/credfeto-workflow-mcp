using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("{Project}: {Repository}")]
internal sealed record LinkProjectMutationVariables(
    [property: JsonPropertyName("p")] string Project,
    [property: JsonPropertyName("r")] string Repository
);
