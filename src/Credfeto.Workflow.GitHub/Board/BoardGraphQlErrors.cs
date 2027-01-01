using System;
using System.Linq;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;

namespace Credfeto.Workflow.GitHub.Board;

// The GraphQL client surfaces only the error messages and types, so each failure is recognised by its fixed text
internal static class BoardGraphQlErrors
{
    // A cached board or item id that GitHub no longer resolves, because the board or item was deleted or replaced
    private const string STALE_NODE = "Could not resolve to a node";

    private const string REPOSITORY_NOT_FOUND = "Could not resolve to a Repository";
    private const string ISSUE_NOT_FOUND = "Could not resolve to an Issue with the number";
    private const string PULL_REQUEST_NOT_FOUND = "Could not resolve to a PullRequest with the number";
    private const string USER_NOT_FOUND = "Could not resolve to a User";

    private const string FORBIDDEN = "FORBIDDEN";
    private const string INSUFFICIENT_SCOPES = "INSUFFICIENT_SCOPES";
    private const string NOT_FOUND = "NOT_FOUND";

    public static bool IsStale(GitHubGraphQlException exception)
    {
        return HasError(exception: exception, text: STALE_NODE);
    }

    public static bool IsRepositoryNotFound(GitHubGraphQlException exception)
    {
        return HasError(exception: exception, text: REPOSITORY_NOT_FOUND);
    }

    public static bool IsWorkItemNotFound(GitHubGraphQlException exception)
    {
        return HasError(exception: exception, text: ISSUE_NOT_FOUND)
            || HasError(exception: exception, text: PULL_REQUEST_NOT_FOUND);
    }

    public static bool IsUserNotFound(GitHubGraphQlException exception)
    {
        return HasError(exception: exception, text: USER_NOT_FOUND)
            || exception.ErrorTypes.Contains(value: NOT_FOUND, comparer: StringComparer.Ordinal);
    }

    public static bool IsRefused(GitHubGraphQlException exception)
    {
        return exception.ErrorTypes.Any(static type =>
            StringComparer.Ordinal.Equals(x: type, y: FORBIDDEN)
            || StringComparer.Ordinal.Equals(x: type, y: INSUFFICIENT_SCOPES)
        );
    }

    private static bool HasError(GitHubGraphQlException exception, string text)
    {
        return exception.Errors.Any(error => error.Contains(value: text, comparisonType: StringComparison.Ordinal));
    }
}
