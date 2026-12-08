using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;

namespace Credfeto.Workflow.GitHub.Editing;

// The write of an edit, plus the claim label when the caller asked to be assigned but GitHub will not assign it, or the
// removal of the caller's own claim label when it asked to unclaim. The label is only ever written with the board
// token, for the signed-in account's own login, and only on a public repository. The reason of a claim outcome is the
// whole message after the item's reference
internal static class ClaimingEdit
{
    private static readonly ClaimPlan NoClaim = new(Claimant: string.Empty, CanClaim: false, ClaimInstead: false);

    public static async ValueTask<EditWrite> WriteAsync<TResponse>(
        ClaimServices claims,
        IGitHubRestClient restClient,
        EditRequest request,
        EditState state,
        string? login,
        PriorityChange priority,
        EditAnswer<TResponse> answer,
        CancellationToken cancellationToken
    )
    {
        ClaimPlan plan = await PlanAsync(
            claims: claims,
            restClient: restClient,
            request: request,
            state: state,
            login: login,
            cancellationToken: cancellationToken
        );

        string? assignee = request.AssignSelf && !plan.ClaimInstead ? login : null;
        bool writes =
            request.Title is not null
            || request.Body is not null
            || priority.Labels is not null
            || assignee is not null;

        IReadOnlyList<string>? assignees = assignee is null
            ? null
            : ItemEdit.WithAssignee(assignees: state.Assignees, login: assignee);

        EditWrite written = writes
            ? await ItemEdit.WriteAsync(
                restClient: restClient,
                request: request,
                login: assignee,
                assignees: assignees,
                labels: priority.Labels,
                responseTypeInfo: answer.TypeInfo,
                responseNumber: answer.Number,
                responseAssignees: answer.Assignees,
                responseLabels: answer.Labels,
                cancellationToken: cancellationToken
            )
            : new(Outcome: EditWriteOutcome.Edited, Reason: string.Empty, Labels: state.Labels);

        return await AfterWriteAsync(
            claims: claims,
            request: request,
            state: state,
            login: login,
            plan: plan,
            written: written,
            edited: writes,
            cancellationToken: cancellationToken
        );
    }

    private static async ValueTask<ClaimPlan> PlanAsync(
        ClaimServices claims,
        IGitHubRestClient restClient,
        EditRequest request,
        EditState state,
        string? login,
        CancellationToken cancellationToken
    )
    {
        if (!request.AssignSelf || login is null || ItemEdit.IsAssigned(assignees: state.Assignees, login: login))
        {
            return NoClaim;
        }

        if (
            !await ItemClaim.CanClaimAsync(
                claims: claims,
                repository: request.Repository,
                login: login,
                cancellationToken: cancellationToken
            )
        )
        {
            return NoClaim;
        }

        bool cannotBeAssigned = await ItemClaim.CannotBeAssignedAsync(
            restClient: restClient,
            repository: request.Repository,
            login: login,
            cancellationToken: cancellationToken
        );

        return new(Claimant: login, CanClaim: true, ClaimInstead: cannotBeAssigned);
    }

    private static ValueTask<EditWrite> AfterWriteAsync(
        ClaimServices claims,
        EditRequest request,
        EditState state,
        string? login,
        ClaimPlan plan,
        EditWrite written,
        bool edited,
        CancellationToken cancellationToken
    )
    {
        // GitHub can also leave out an assignee the assignees check said it would take
        bool claimWanted =
            written.Outcome == EditWriteOutcome.Edited && plan.ClaimInstead
            || written.Outcome == EditWriteOutcome.NotAssigned && plan.CanClaim;

        if (claimWanted)
        {
            return ClaimAsync(
                claims: claims,
                request: request,
                login: plan.Claimant,
                written: written,
                edited: edited,
                cancellationToken: cancellationToken
            );
        }

        return
            written.Outcome == EditWriteOutcome.Edited
            && request.Unclaim
            && login is not null
            && ItemClaim.HoldsClaim(labels: state.Labels, login: login)
            ? UnclaimAsync(
                claims: claims,
                request: request,
                login: login,
                written: written,
                edited: edited,
                cancellationToken: cancellationToken
            )
            : ValueTask.FromResult(written);
    }

    private static async ValueTask<EditWrite> ClaimAsync(
        ClaimServices claims,
        EditRequest request,
        string login,
        EditWrite written,
        bool edited,
        CancellationToken cancellationToken
    )
    {
        string label = ItemClaim.LabelFor(login);
        IReadOnlyList<string> labels;

        try
        {
            labels = await claims.Writer.AddAsync(
                repository: request.Repository,
                issue: request.Number,
                label: label,
                cancellationToken: cancellationToken
            );
        }
        catch (LabelWriteException)
        {
            return ClaimFailed(login: login, label: label, edited: edited, labels: written.Labels);
        }

        if (!ItemClaim.HoldsClaim(labels: labels, login: login))
        {
            return ClaimFailed(login: login, label: label, edited: edited, labels: labels);
        }

        string done = edited ? "was edited and claimed" : "was claimed";

        return new(
            Outcome: EditWriteOutcome.Claimed,
            Reason: $"{done} with the label '{label}', as {login} cannot be assigned in the repository",
            Labels: labels
        );
    }

    private static EditWrite ClaimFailed(string login, string label, bool edited, IReadOnlyList<string> labels)
    {
        string done = edited ? "was edited but" : "was not edited:";

        return new(
            Outcome: EditWriteOutcome.ClaimFailed,
            Reason: $"{done} {login} was not assigned, as it cannot be assigned in the repository, and the label "
                + $"'{label}' could not be added with the board token",
            Labels: labels
        );
    }

    private static async ValueTask<EditWrite> UnclaimAsync(
        ClaimServices claims,
        EditRequest request,
        string login,
        EditWrite written,
        bool edited,
        CancellationToken cancellationToken
    )
    {
        string label = ItemClaim.LabelFor(login);

        if (
            !claims.Writer.IsConfigured
            || !await ItemClaim.IsPublicAsync(
                claims: claims,
                repository: request.Repository,
                cancellationToken: cancellationToken
            )
        )
        {
            return UnclaimFailed(
                label: label,
                edited: edited,
                why: "claim labels are only removed on a public repository, with the board token",
                labels: written.Labels
            );
        }

        try
        {
            IReadOnlyList<string> labels = await claims.Writer.RemoveAsync(
                repository: request.Repository,
                issue: request.Number,
                label: label,
                cancellationToken: cancellationToken
            );

            string done = edited ? "was edited and had" : "had";

            return new(
                Outcome: EditWriteOutcome.Unclaimed,
                Reason: $"{done} its label '{label}' removed",
                Labels: labels
            );
        }
        catch (LabelWriteException)
        {
            return UnclaimFailed(
                label: label,
                edited: edited,
                why: "it could not be removed with the board token",
                labels: written.Labels
            );
        }
    }

    private static EditWrite UnclaimFailed(string label, bool edited, string why, IReadOnlyList<string> labels)
    {
        string done = edited ? "was edited but" : "was not edited:";

        return new(
            Outcome: EditWriteOutcome.UnclaimFailed,
            Reason: $"{done} the label '{label}' was not removed, as {why}",
            Labels: labels
        );
    }
}
