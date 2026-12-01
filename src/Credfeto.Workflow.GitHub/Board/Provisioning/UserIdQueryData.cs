using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("User={User}")]
internal sealed record UserIdQueryData([property: JsonPropertyName("user")] GraphQlNode? User);
