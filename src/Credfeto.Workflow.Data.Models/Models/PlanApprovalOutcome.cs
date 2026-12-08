using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PlanApprovalOutcome>))]
public enum PlanApprovalOutcome
{
    NotApproved,
    Approved,
}
