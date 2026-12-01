using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Fields={Fields} Workflows={Workflows}")]
internal sealed record ProjectSetupNode(
    [property: JsonPropertyName("fields")] SetupFieldsConnection? Fields,
    [property: JsonPropertyName("workflows")] ProjectWorkflowsConnection? Workflows
);
