using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("Payload={LinkProjectV2ToRepository}")]
internal sealed record LinkProjectMutationData(
    [property: JsonPropertyName("linkProjectV2ToRepository")] LinkProjectPayload? LinkProjectV2ToRepository
);
