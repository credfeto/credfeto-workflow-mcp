using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Issues;

[DebuggerDisplay("{Repository}: Blocked={Blocked}, Comments={Comments.Count}")]
internal sealed record IssueThreadContent(string Repository, bool Blocked, IReadOnlyList<IssueThreadComment> Comments);
