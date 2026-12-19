using System.Diagnostics;
using System.Globalization;

namespace Credfeto.Workflow.GitHub.Comments;

[DebuggerDisplay("{Reference} comment {CommentId}")]
internal sealed record CommentTarget(string Repository, string CommentId, int Number, bool IssueOnly)
{
    public string Reference => $"{this.Repository}#{this.Number.ToString(CultureInfo.InvariantCulture)}";
}
