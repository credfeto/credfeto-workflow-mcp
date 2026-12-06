using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.PullRequests;

// HeadMoved is set when auto-merge was not tried because the head moved or could not be read again; Failure when it
// was tried and failed
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("HeadMoved: {HeadMoved}")]
internal readonly record struct PullRequestAutoMergeWrite(bool HeadMoved, PullRequestWriteFailure? Failure)
{
    public const string HEAD_MOVED_REASON =
        "the head changed or could not be read again, so auto-merge was not turned on";
}
