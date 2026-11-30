using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Payload={DeleteProjectV2Workflow}")]
internal sealed record DeleteWorkflowMutationData(
    [property: JsonPropertyName("deleteProjectV2Workflow")] DeleteWorkflowPayload? DeleteProjectV2Workflow
);
