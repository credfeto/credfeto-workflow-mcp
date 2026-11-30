using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Payload={UpdateProjectV2Field}")]
internal sealed record UpdateFieldMutationData(
    [property: JsonPropertyName("updateProjectV2Field")] UpdateFieldPayload? UpdateProjectV2Field
);
