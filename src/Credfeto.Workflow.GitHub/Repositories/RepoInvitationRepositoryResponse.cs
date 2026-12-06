using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{FullName}")]
internal sealed record RepoInvitationRepositoryResponse(
    [property: JsonPropertyName("full_name")] string? FullName,
    [property: JsonPropertyName("owner")] RepoInvitationUserResponse? Owner
);
