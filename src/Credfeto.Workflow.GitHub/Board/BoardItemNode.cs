using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board;

// Every member is nullable so an incomplete node is reported by the reader's own checks rather than failing the page;
// only the project card listing asks for the item id, so it is absent from every other board read
[DebuggerDisplay("Id={Id}, Type={Type}, Content={Content}, Legacy={Legacy}, Status={Status}")]
internal sealed record BoardItemNode(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("content")] BoardItemContent? Content,
    [property: JsonPropertyName("legacy")] BoardFieldValue? Legacy,
    [property: JsonPropertyName("status")] BoardFieldValue? Status
);
