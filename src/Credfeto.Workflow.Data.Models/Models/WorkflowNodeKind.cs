using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<WorkflowNodeKind>))]
public enum WorkflowNodeKind
{
    Issue,
    PullRequest,
    Project,
}
