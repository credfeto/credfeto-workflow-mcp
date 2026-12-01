using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Nodes={Nodes}")]
internal sealed record SetupFieldsConnection(
    [property: JsonPropertyName("nodes")] IReadOnlyList<SetupFieldNode?>? Nodes
);
