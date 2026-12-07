using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Repositories;

public sealed class RepoInvitationService : IRepoInvitationService
{
    private const int MAX_INVITATIONS = 1000;

    private const string RULE_OWNER = "owner";
    private const string RULE_EXPIRED = "expired";

    private readonly IGitHubRestClient _restClient;

    public RepoInvitationService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    public ValueTask<RepoInvitationListResponse> ListAsync(string owner, CancellationToken cancellationToken)
    {
        string validOwner = GitHubNames.Owner(value: owner, parameterName: nameof(owner));

        return this.ListValidAsync(validOwner: validOwner, cancellationToken: cancellationToken);
    }

    public ValueTask<RepoInvitationAcceptResult> AcceptAsync(
        string owner,
        string id,
        CancellationToken cancellationToken
    )
    {
        string validOwner = GitHubNames.Owner(value: owner, parameterName: nameof(owner));
        string validId = GitHubNames.CommentId(value: id, parameterName: nameof(id));

        return this.AcceptValidAsync(validOwner: validOwner, validId: validId, cancellationToken: cancellationToken);
    }

    private async ValueTask<RepoInvitationListResponse> ListValidAsync(
        string validOwner,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<RepoInvitation> invitations = await this.ReadAllAsync(cancellationToken);

        return new(
            Owner: validOwner,
            Invitations:
            [
                .. invitations
                    .Where(invitation => IsForOwner(invitation: invitation, owner: validOwner))
                    .OrderBy(keySelector: invitation => invitation.Repository, comparer: StringComparer.Ordinal),
            ]
        );
    }

    private async ValueTask<RepoInvitationAcceptResult> AcceptValidAsync(
        string validOwner,
        string validId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<RepoInvitation> invitations = await this.ReadAllAsync(cancellationToken);
        RepoInvitation? invitation = invitations.FirstOrDefault(candidate =>
            StringComparer.Ordinal.Equals(x: candidate.Id, y: validId)
        );

        if (invitation is null)
        {
            return NotFound(validId);
        }

        if (!IsForOwner(invitation: invitation, owner: validOwner))
        {
            return Refused(
                invitation: invitation,
                rule: RULE_OWNER,
                message: $"invitation {validId} is for a repository of another owner, not {validOwner}, so it was left alone"
            );
        }

        if (invitation.Expired)
        {
            return Refused(
                invitation: invitation,
                rule: RULE_EXPIRED,
                message: $"invitation {validId} to {invitation.Repository} has expired; the owner must send a new one"
            );
        }

        return await this.PatchAsync(invitation: invitation, cancellationToken: cancellationToken);
    }

    private async ValueTask<RepoInvitationAcceptResult> PatchAsync(
        RepoInvitation invitation,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await this._restClient.PatchAsync(
                relativeUri: $"user/repository_invitations/{invitation.Id}",
                cancellationToken: cancellationToken
            );

            return new(
                Outcome: RepoInvitationAcceptOutcome.Accepted,
                Message: $"Accepted invitation {invitation.Id} to {invitation.Repository}",
                Repository: invitation.Repository,
                Rule: null
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Accepted or withdrawn between the read and the accept
            return NotFound(invitation.Id);
        }
        catch (HttpRequestException exception)
        {
            throw new RepoInvitationFailedException(
                message: $"could not accept invitation {invitation.Id} to {invitation.Repository}",
                innerException: exception
            );
        }
    }

    private async ValueTask<IReadOnlyList<RepoInvitation>> ReadAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<RepoInvitationResponse?> invitations = await this._restClient.GetAllPagesAsync(
                relativeUri: "user/repository_invitations?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.RepoInvitationResponseArray,
                cancellationToken: cancellationToken
            );

            // Reading only part of the invitations would silently hide the rest, so too many is refused
            if (invitations.Count > MAX_INVITATIONS)
            {
                throw new RepoInvitationFailedException(
                    $"the caller has more than {MAX_INVITATIONS} repository invitations, so none is listed"
                );
            }

            return [.. invitations.Select(RepoInvitationProjector.Project)];
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new RepoInvitationFailedException(
                message: "could not list the caller's repository invitations",
                innerException: exception
            );
        }
    }

    private static bool IsForOwner(RepoInvitation invitation, string owner)
    {
        // GitHub logins are case-insensitive
        return StringComparer.OrdinalIgnoreCase.Equals(x: RepoInvitationProjector.Owner(invitation), y: owner);
    }

    private static RepoInvitationAcceptResult NotFound(string id)
    {
        return new(
            Outcome: RepoInvitationAcceptOutcome.NotFound,
            Message: $"the caller has no repository invitation {id}",
            Repository: null,
            Rule: null
        );
    }

    private static RepoInvitationAcceptResult Refused(RepoInvitation invitation, string rule, string message)
    {
        return new(
            Outcome: RepoInvitationAcceptOutcome.Refused,
            Message: message,
            Repository: invitation.Repository,
            Rule: rule
        );
    }
}
