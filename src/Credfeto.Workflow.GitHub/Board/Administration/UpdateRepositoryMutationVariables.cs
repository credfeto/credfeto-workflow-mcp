using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("{Repository}")]
internal sealed record UpdateRepositoryMutationVariables([property: JsonPropertyName("r")] string Repository);
