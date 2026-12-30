using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<WorkflowProjectCardKind>))]
public enum WorkflowProjectCardKind
{
    Issue,
    PullRequest,
    DraftIssue,
    Redacted,
}
