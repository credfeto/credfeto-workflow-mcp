using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Project}")]
internal sealed record ProjectSetupQueryVariables([property: JsonPropertyName("p")] string Project);
