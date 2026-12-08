using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Configuration;

[DebuggerDisplay("Allowed: {Allowed.Count}")]
public sealed class GitHubClaimOptions
{
    // The logins the board token assigns on a public repository when GitHub refuses or drops their own assignSelf, as
    // they have no write access; nobody is when this is empty
    public IReadOnlyList<string> Allowed { get; set; } = [];
}
