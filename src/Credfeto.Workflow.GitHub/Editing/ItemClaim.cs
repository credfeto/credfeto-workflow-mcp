using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Editing;

// GitHub only assigns an account with access to the repository, so an account that contributes to a public repository
// from a fork cannot claim an item by being assigned. An allowlisted one claims it with a label naming it instead,
// which the orchestrator honours like an assignee. Labels and logins are not case-sensitive on GitHub
internal static class ItemClaim
{
    public const string LABEL_PREFIX = "claimed-by:";

    private const string MEDIA_TYPE = "application/vnd.github+json";

    public static string LabelFor(string login)
    {
        return LABEL_PREFIX + login;
    }

    public static bool HoldsClaim(IReadOnlyList<string> labels, string login)
    {
        return labels.Contains(value: LabelFor(login), comparer: StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsClaimedByAnother(IReadOnlyList<string> labels, string login)
    {
        string own = LabelFor(login);

        return labels.Any(label => IsClaimLabel(label) && !StringComparer.OrdinalIgnoreCase.Equals(x: label, y: own));
    }

    private static bool IsClaimLabel(string label)
    {
        return label.Length > LABEL_PREFIX.Length
            && label.StartsWith(value: LABEL_PREFIX, comparisonType: StringComparison.OrdinalIgnoreCase);
    }

    // Only an allowlisted caller, with the board token set, may claim, and only on a public repository
    public static async ValueTask<bool> CanClaimAsync(
        ClaimServices claims,
        string repository,
        string login,
        CancellationToken cancellationToken
    )
    {
        return GitHubNames.IsLogin(login)
            && claims.Writer.IsAllowed(login)
            && await IsPublicAsync(claims: claims, repository: repository, cancellationToken: cancellationToken);
    }

    // A visibility that cannot be read is treated as not public, so a claim label is never written on a private or
    // internal repository
    public static async ValueTask<bool> IsPublicAsync(
        ClaimServices claims,
        string repository,
        CancellationToken cancellationToken
    )
    {
        try
        {
            RepositoryVisibility visibility = await claims.Visibility.GetVisibilityAsync(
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

    // GitHub answers 204 for a login that can be assigned and 404 for one that cannot; any other failure leaves it to
    // the write, whose answer shows whether the assignee was kept
    public static async ValueTask<bool> CannotBeAssignedAsync(
        IGitHubRestClient restClient,
        string repository,
        string login,
        CancellationToken cancellationToken
    )
    {
        try
        {
            _ = await restClient.GetTextAsync(
                relativeUri: $"repos/{repository}/assignees/{Uri.EscapeDataString(login)}",
                mediaType: MEDIA_TYPE,
                cancellationToken: cancellationToken
            );

            return false;
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return true;
        }
        catch (Exception exception) when (ItemEdit.IsGitHubFailure(exception))
        {
            return false;
        }
    }
}
