using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Payload={UpdateProjectV2}")]
internal sealed record UpdateProjectMutationData(
    [property: JsonPropertyName("updateProjectV2")] UpdateProjectPayload? UpdateProjectV2
);
