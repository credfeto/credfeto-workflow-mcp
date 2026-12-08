using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Uses the server's board token to assign an allowlisted caller whose own assignment GitHub refused or dropped. It
// never decides whether the override applies: the edit does
public interface IAssigneeFallbackWriter
{
    // Whether the login is listed in GitHub:Claim:Allowed and the board token is set; logins ignore case
    bool IsAllowed(string login);

    // Adds the login to the issue's assignees, keeping the others, and answers with the assignees the issue has
    // afterwards, as GitHub leaves out an assignee it cannot assign without an error
    ValueTask<IReadOnlyList<string>> AddAssigneeAsync(
        string repository,
        int issue,
        string login,
        CancellationToken cancellationToken
    );
}
