using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RepoSyncOutcome>))]
public enum RepoSyncOutcome
{
    Synced,
    UpToDate,
    Refused,
    NotFound,
}
