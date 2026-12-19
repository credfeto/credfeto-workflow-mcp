using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Comments;

[DebuggerDisplay("{Rule} (line {LineNumber})")]
internal sealed record CommentBodyRefusal(string Rule, int? LineNumber);
