using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Node={Node}")]
internal sealed record ProjectSetupQueryData([property: JsonPropertyName("node")] ProjectSetupNode? Node);
