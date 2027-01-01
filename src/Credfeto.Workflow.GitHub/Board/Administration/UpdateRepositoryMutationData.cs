using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("Payload={UpdateRepository}")]
internal sealed record UpdateRepositoryMutationData(
    [property: JsonPropertyName("updateRepository")] UpdateRepositoryPayload? UpdateRepository
);
