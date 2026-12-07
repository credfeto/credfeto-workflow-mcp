using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{Login}")]
internal sealed record RepoInvitationUserResponse([property: JsonPropertyName("login")] string? Login);
