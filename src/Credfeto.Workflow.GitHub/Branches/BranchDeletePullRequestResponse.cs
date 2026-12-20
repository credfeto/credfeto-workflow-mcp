using System.Diagnostics;
using System.Text.Json.Serialization;
using Credfeto.Workflow.GitHub.PullRequests;

namespace Credfeto.Workflow.GitHub.Branches;

// The head repository tells a pull request from this repository apart from a fork's with the same branch name
[DebuggerDisplay("Number={Number}, State={State}")]
internal sealed record BranchDeletePullRequestResponse(
    [property: JsonPropertyName("number")] int? Number,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("head")] PullRequestListRefResponse? Head
);
