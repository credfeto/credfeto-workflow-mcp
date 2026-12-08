using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Configuration;

[DebuggerDisplay("Allowed: {Allowed.Count}")]
public sealed class GitHubClaimOptions
{
    // The logins that may claim an item on a public repository with a claim label, written with the board token, when
    // GitHub will not let them be assigned; nobody may when this is empty
    public IReadOnlyList<string> Allowed { get; set; } = [];
}
