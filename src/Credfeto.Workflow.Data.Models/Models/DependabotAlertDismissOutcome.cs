using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<DependabotAlertDismissOutcome>))]
public enum DependabotAlertDismissOutcome
{
    Dismissed,
    AlreadyDismissed,
    AlreadyFixed,
    NotFound,
    NoPermission,
    PackageMismatch,
}
