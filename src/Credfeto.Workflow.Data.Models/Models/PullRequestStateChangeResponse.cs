using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Board is what a reopen did to the pull request's Workflow board card; it is only given when one was reopened
[DebuggerDisplay("{PullRequest}: {Outcome}")]
public sealed record PullRequestStateChangeResponse(
    string PullRequest,
    string Outcome,
    Uri Url,
    ReopenBoardStatus? Board = null
);
