using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Uses the server's board token to add or remove the claim label of a caller GitHub will not let be assigned, so the
// caller's claim on an item is still visible. It never decides whether a claim is allowed: the edit does
public interface IClaimLabelWriter
{
    // Whether the board token is set, without which no claim label can be written
    bool IsConfigured { get; }

    // Whether the login is listed in GitHub:Claim:Allowed and the board token is set; logins ignore case
    bool IsAllowed(string login);

    // Creates the label in the repository when it lacks it, then adds it to the issue, keeping the others; answers
    // with the labels the issue has afterwards
    ValueTask<IReadOnlyList<string>> AddAsync(
        string repository,
        int issue,
        string label,
        CancellationToken cancellationToken
    );

    // Removes the label from the issue; answers with the labels the issue has afterwards
    ValueTask<IReadOnlyList<string>> RemoveAsync(
        string repository,
        int issue,
        string label,
        CancellationToken cancellationToken
    );
}
