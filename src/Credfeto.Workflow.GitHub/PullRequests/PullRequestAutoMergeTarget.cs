using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The pull request to turn auto-merge on for, and the head whose checks were judged
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Repository}#{Number} at {HeadSha}")]
internal readonly record struct PullRequestAutoMergeTarget(
    string Repository,
    int Number,
    string NodeId,
    string HeadSha
);
