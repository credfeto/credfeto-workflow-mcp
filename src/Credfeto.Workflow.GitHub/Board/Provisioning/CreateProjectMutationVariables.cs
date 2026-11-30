using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Title} Owner={OwnerId} Repository={RepositoryId}")]
internal sealed record CreateProjectMutationVariables(
    [property: JsonPropertyName("ownerId")] string OwnerId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("repoId")] string RepositoryId
);
