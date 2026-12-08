using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Editing;

// An assignee is how a worker claims an item, but GitHub only lets an account with write access set assignees, so an
// account contributing to a public repository from a fork cannot claim anything with its own token. For a login listed
// in GitHub:Claim:Allowed, and only on a public repository, the board token adds the assignee instead, as it does for
// the board. The refusal of an item assigned to another user has already run by the time this is reached
internal static class AssignOverride
{
    private const string NEEDS_COMMENT =
        "GitHub only lets an account without write access be assigned once it has commented on the item, so comment "
        + "on it first";

    // Written is the caller's own write. A write that only asked for the assignee and was refused, or one whose
    // assignee GitHub dropped, is retried for the assignee alone with the board token; anything else is answered as is
    public static async ValueTask<EditWrite> ApplyAsync(
        AssignOverrideServices services,
        EditRequest request,
        string? login,
        bool assigneeOnly,
        EditWrite written,
        CancellationToken cancellationToken
    )
    {
        bool refused = written.Outcome == EditWriteOutcome.Rejected && assigneeOnly;

        if (
            !request.AssignSelf
            || login is null
            || written.Outcome != EditWriteOutcome.NotAssigned && !refused
            || !await CanOverrideAsync(
                services: services,
                repository: request.Repository,
                login: login,
                cancellationToken: cancellationToken
            )
        )
        {
            return written;
        }

        IReadOnlyList<string> assignees;

        try
        {
            assignees = await services.Writer.AddAssigneeAsync(
                repository: request.Repository,
                issue: request.Number,
                login: login,
                cancellationToken: cancellationToken
            );
        }
        catch (AssigneeWriteException)
        {
            return NotAssigned(written: written, login: login, why: "the server's board token could not assign it");
        }

        // GitHub answers an assignee it cannot assign as a success and leaves it out, so only the answer shows whether
        // it took
        return ItemEdit.IsAssigned(assignees: assignees, login: login)
            ? new(
                Outcome: EditWriteOutcome.Edited,
                Reason: $"{login} was assigned with the server's board token",
                Labels: written.Labels
            )
            : NotAssigned(written: written, login: login, why: NEEDS_COMMENT);
    }

    // The allowlist is checked first, so a caller who is not on it never costs a visibility read. A visibility that
    // cannot be read is treated as not public, so the board token never assigns anyone on a private or internal one
    private static async ValueTask<bool> CanOverrideAsync(
        AssignOverrideServices services,
        string repository,
        string login,
        CancellationToken cancellationToken
    )
    {
        if (!GitHubNames.IsLogin(login) || !services.Writer.IsAllowed(login))
        {
            return false;
        }

        try
        {
            RepositoryVisibility visibility = await services.Visibility.GetVisibilityAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            return visibility == RepositoryVisibility.PUBLIC;
        }
        catch (RepositoryVisibilityLookupFailedException)
        {
            return false;
        }
    }

    // The outcome of the caller's own write is kept, so a refused write still reports nothing edited
    private static EditWrite NotAssigned(EditWrite written, string login, string why)
    {
        return written with { Reason = $"{login} was not assigned: {why}" };
    }
}
