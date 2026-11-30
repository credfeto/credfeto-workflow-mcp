using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Id} Owner={Owner}")]
internal sealed record RepositoryIdsNode(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("owner")] GraphQlNode? Owner
);
