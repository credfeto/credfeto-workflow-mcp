using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Comments;

[DebuggerDisplay("Length={Body.Length}")]
internal sealed record CommentEditRequest([property: JsonPropertyName("body")] string Body);
