using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Payload={CreateProjectV2}")]
internal sealed record CreateProjectMutationData(
    [property: JsonPropertyName("createProjectV2")] CreateProjectPayload? CreateProjectV2
);
