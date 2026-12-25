using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RunIdKind>))]
public enum RunIdKind
{
    Run,
    Job,
}
