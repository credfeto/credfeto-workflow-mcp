using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Workflow}")]
internal sealed record DeleteWorkflowMutationVariables([property: JsonPropertyName("w")] string Workflow);
