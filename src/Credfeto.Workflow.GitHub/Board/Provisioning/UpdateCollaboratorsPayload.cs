using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

// Only the payload's presence is checked; the mutation id is asked for because a payload must select a field
[DebuggerDisplay("{ClientMutationId}")]
internal sealed record UpdateCollaboratorsPayload(
    [property: JsonPropertyName("clientMutationId")] string? ClientMutationId
);
