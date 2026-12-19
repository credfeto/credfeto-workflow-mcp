using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

[JsonConverter(typeof(JsonStringEnumConverter<CommentEditOutcome>))]
public enum CommentEditOutcome
{
    Edited,
    Refused,
    NotEdited,
    MayHaveBeenEdited,
}
