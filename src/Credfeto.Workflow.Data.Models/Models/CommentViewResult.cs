using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Author is empty when the account that wrote the comment has been deleted
[DebuggerDisplay("{Item} {Id} by {Author}")]
public sealed record CommentViewResult(
    string Item,
    string Id,
    string Author,
    string Association,
    string CreatedAt,
    string UpdatedAt,
    Uri Url,
    string Body
);
