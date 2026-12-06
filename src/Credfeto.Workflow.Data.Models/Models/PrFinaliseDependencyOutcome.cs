using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<PrFinaliseDependencyOutcome>))]
public enum PrFinaliseDependencyOutcome
{
    Finalised,
    Refused,
    NotFound,
    NotFinalised,
    MayHaveBeenFinalised,
}
