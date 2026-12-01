using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Deleted={DeletedWorkflowId}")]
internal sealed record DeleteWorkflowPayload(
    [property: JsonPropertyName("deletedWorkflowId")] string? DeletedWorkflowId
);
