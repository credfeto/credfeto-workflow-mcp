using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Login}")]
internal sealed record UserIdQueryVariables([property: JsonPropertyName("l")] string Login);
