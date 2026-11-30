using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Payload={UpdateProjectV2Collaborators}")]
internal sealed record UpdateCollaboratorsMutationData(
    [property: JsonPropertyName("updateProjectV2Collaborators")]
        UpdateCollaboratorsPayload? UpdateProjectV2Collaborators
);
