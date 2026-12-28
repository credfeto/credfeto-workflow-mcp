using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// View and Comments keep the exact shapes pr_view and pr_comments return, so a caller can read either from the export;
// AutoMergeRequest is null when auto-merge is off
[DebuggerDisplay("{View.Pr}")]
public sealed record PullRequestExport(
    PullRequestView View,
    PullRequestComments Comments,
    PullRequestAutoMergeRequest? AutoMergeRequest
);
