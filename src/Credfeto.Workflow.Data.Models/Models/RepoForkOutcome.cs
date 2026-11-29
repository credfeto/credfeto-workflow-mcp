using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RepoForkOutcome>))]
public enum RepoForkOutcome
{
    Created,
    Existing,
    Refused,
    NotFound,
}
