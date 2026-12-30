using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PrAutoMergeOutcome>))]
public enum PrAutoMergeOutcome
{
    Merged,
    Queued,
    AutoMergeOn,
    Refused,
    NotFound,
    NotArmed,
    MayHaveBeenWritten,
}
