using System;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Issues;

// The login and association are as GitHub returned them; callers replace line-breaking characters before returning them
[DebuggerDisplay("{Login}: {Association} at {CreatedAt}")]
internal sealed record IssueThreadComment(string CreatedAt, string Login, string Association, string Body, Uri Url);
