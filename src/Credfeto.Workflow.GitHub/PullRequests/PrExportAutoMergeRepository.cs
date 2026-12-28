using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("PullRequest={PullRequest}")]
internal sealed record PrExportAutoMergeRepository(
    [property: JsonPropertyName("pullRequest")] PrExportAutoMergePullRequest? PullRequest
);
