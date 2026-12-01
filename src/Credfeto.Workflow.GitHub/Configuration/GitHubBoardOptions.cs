using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Configuration;

// A class rather than a record, so no generated ToString can ever print the token
[DebuggerDisplay("IsConfigured: {IsConfigured}")]
public sealed class GitHubBoardOptions
{
    // Used only to put a newly created issue or pull request on the Workflow board as Not Started when the caller's
    // token cannot, and to create the board when the repository has none
    public string? Token { get; set; }

    // The users granted write access to a Workflow board the server creates; nobody is granted it when this is empty
    public IReadOnlyList<string> Writers { get; set; } = [];

    public bool IsConfigured => this.Token is not null;
}
