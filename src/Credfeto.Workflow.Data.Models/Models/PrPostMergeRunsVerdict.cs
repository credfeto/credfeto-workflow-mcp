using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PrPostMergeRunsVerdict>))]
public enum PrPostMergeRunsVerdict
{
    Passed,
    Failed,
    Pending,
    NoRuns,
}
