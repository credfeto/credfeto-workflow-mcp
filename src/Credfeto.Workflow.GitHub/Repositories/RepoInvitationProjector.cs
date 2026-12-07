using System;
using System.Globalization;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Repositories;

internal static class RepoInvitationProjector
{
    private const string NO_PERMISSION = "-";

    public static RepoInvitation Project(RepoInvitationResponse? invitation)
    {
        if (invitation?.Id is not { } id || id <= 0)
        {
            throw new GitHubInvalidResponseException("GitHub returned a repository invitation without a valid id");
        }

        string repository = Repository(invitation.Repository);

        // The login is not echoed in the error, since it failed validation and could carry anything
        if (invitation.Inviter?.Login is not { } inviter || !GitHubNames.IsLogin(inviter))
        {
            throw new GitHubInvalidResponseException("GitHub returned a repository invitation without a valid inviter");
        }

        if (invitation.CreatedAt is not { } createdAt || invitation.Expired is not { } expired)
        {
            throw new GitHubInvalidResponseException("GitHub returned a repository invitation without its dates");
        }

        return new(
            Id: id.ToString(CultureInfo.InvariantCulture),
            Repository: repository,
            Inviter: inviter,
            Permission: Permission(invitation.Permissions),
            CreatedAt: createdAt,
            Expired: expired
        );
    }

    public static string Owner(RepoInvitation invitation)
    {
        return invitation.Repository[..invitation.Repository.IndexOf('/', StringComparison.Ordinal)];
    }

    private static string Repository(RepoInvitationRepositoryResponse? repository)
    {
        string? fullName = repository?.FullName;
        string? owner = repository?.Owner?.Login;

        // The repository must be owner/name with the owner GitHub names, so the owner filter cannot be fooled
        if (
            fullName is null
            || owner is null
            || !GitHubNames.IsLogin(owner)
            || !fullName.StartsWith(value: owner + "/", comparisonType: StringComparison.Ordinal)
            || !IsRepositoryName(fullName.AsSpan(owner.Length + 1))
        )
        {
            throw new GitHubInvalidResponseException(
                "GitHub returned a repository invitation without a valid repository"
            );
        }

        return fullName;
    }

    private static bool IsRepositoryName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
        {
            return false;
        }

        foreach (char character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string Permission(string? permission)
    {
        return string.IsNullOrWhiteSpace(permission) ? NO_PERMISSION : UpstreamText.ReplaceLineBreaking(permission);
    }
}
