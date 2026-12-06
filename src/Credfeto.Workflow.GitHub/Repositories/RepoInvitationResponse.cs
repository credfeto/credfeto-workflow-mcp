using System;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

// Every member is nullable because GitHub's answer is checked rather than trusted
[DebuggerDisplay("{Id}: Expired={Expired}")]
internal sealed record RepoInvitationResponse(
    [property: JsonPropertyName("id")] long? Id,
    [property: JsonPropertyName("repository")] RepoInvitationRepositoryResponse? Repository,
    [property: JsonPropertyName("inviter")] RepoInvitationUserResponse? Inviter,
    [property: JsonPropertyName("permissions")] string? Permissions,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("expired")] bool? Expired
);
