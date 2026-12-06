using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The head branch, the repositories and the author are null when GitHub did not report them; the head repository is
// also null when it has been deleted
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{HeadSha} into {BaseBranch}")]
internal readonly record struct PullRequestReadyState(
    string NodeId,
    bool Open,
    bool Draft,
    string HeadSha,
    string BaseBranch,
    IReadOnlyList<string> Labels,
    string? HeadBranch,
    string? HeadRepository,
    string? BaseRepository,
    string? AuthorLogin,
    string? AuthorType
);
