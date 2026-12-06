using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RepoInvitationAcceptOutcome>))]
public enum RepoInvitationAcceptOutcome
{
    Accepted,
    Refused,
    NotFound,
}
