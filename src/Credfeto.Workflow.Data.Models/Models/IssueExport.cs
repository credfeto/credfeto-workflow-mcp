using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Issue keeps the exact shape issue_view returns; Comments is every comment, oldest first
[DebuggerDisplay("{Issue.Issue}: {Comments.Count} comments")]
public sealed record IssueExport(IssueViewResponse Issue, IReadOnlyList<IssueViewComment> Comments);
