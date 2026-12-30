using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Board is what the reopen did to the issue's Workflow board card; it is only given when the issue was reopened
[DebuggerDisplay("{Issue}: {Outcome}")]
public sealed record IssueReopenResponse(string Issue, string Outcome, Uri Url, ReopenBoardStatus? Board = null);
