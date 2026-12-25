using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Dependabot;

[DebuggerDisplay("State={State}, DismissedReason={DismissedReason}")]
internal sealed record DependabotAlertDismissRequest(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("dismissed_reason")] string DismissedReason,
    [property: JsonPropertyName("dismissed_comment")] string DismissedComment
);
