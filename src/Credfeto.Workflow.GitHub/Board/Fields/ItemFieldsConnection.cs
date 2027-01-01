using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("PageInfo={PageInfo}")]
internal sealed record ItemFieldsConnection(
    [property: JsonPropertyName("nodes")] IReadOnlyList<ItemFieldNode?>? Nodes,
    [property: JsonPropertyName("pageInfo")] ProjectsPageInfo? PageInfo
);
