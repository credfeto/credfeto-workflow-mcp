using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{UserId} {Role}")]
internal sealed record CollaboratorInput(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("role")] string Role
);
