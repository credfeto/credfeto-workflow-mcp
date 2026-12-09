using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Configuration;

[DebuggerDisplay("IgnoredLogins: {IgnoredLogins.Count}, PrCreatorLogin: {PrCreatorLogin}")]
public sealed class GitHubApprovalOptions
{
    public const string DefaultPrCreatorLogin = "prpixie";

    // The environment variable that names the login that opens pull requests for agents, whose comments never approve
    public const string PrCreatorLoginKey = "PR_CREATOR_LOGIN";

    // Further automation logins whose comments never approve a plan; set in server configuration, never by a caller
    public IReadOnlyList<string> IgnoredLogins { get; set; } = [];

    // Unset, empty or whitespace means the default login
    public string? PrCreatorLogin { get; set; }

    public string EffectivePrCreatorLogin =>
        string.IsNullOrWhiteSpace(this.PrCreatorLogin) ? DefaultPrCreatorLogin : this.PrCreatorLogin.Trim();
}
