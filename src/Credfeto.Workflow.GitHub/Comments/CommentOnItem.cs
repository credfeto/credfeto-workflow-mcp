using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Comments;

// Viewing and editing a comment both read it by its id and then hold it to the issue or pull request the caller named,
// so a comment id cannot be used to reach a comment on some other item
internal static class CommentOnItem
{
    public const string COMMENT_ID_PARAMETER = "commentId";

    public static string CommentId(string commentId)
    {
        return GitHubNames.CommentId(value: commentId, parameterName: COMMENT_ID_PARAMETER);
    }

    // Throws HttpRequestException or GitHubInvalidResponseException when the comment cannot be read, and
    // ParameterValidationException when it is on another issue or pull request
    public static async ValueTask<IssueCommentResponse> ReadAsync(
        IGitHubRestClient restClient,
        string validRepository,
        string validCommentId,
        int number,
        CancellationToken cancellationToken
    )
    {
        IssueCommentResponse response = await restClient.GetAsync(
            relativeUri: $"repos/{validRepository}/issues/comments/{validCommentId}",
            responseTypeInfo: GitHubJsonContext.Default.IssueCommentResponse,
            cancellationToken: cancellationToken
        );

        if (
            response.Id is not { } id
            || !StringComparer.Ordinal.Equals(x: id.ToString(CultureInfo.InvariantCulture), y: validCommentId)
        )
        {
            throw new GitHubInvalidResponseException("GitHub answered with a different comment");
        }

        if (
            !CreatedItemUrl.TryParse(
                pattern: CommentUrls.Issue(),
                url: response.IssueUrl ?? string.Empty,
                out _,
                out int itemNumber
            )
        )
        {
            throw new GitHubInvalidResponseException("GitHub did not say which issue or pull request has the comment");
        }

        return itemNumber == number
            ? response
            : throw ParameterValidationException.For(
                parameterName: COMMENT_ID_PARAMETER,
                rule: "must be a comment on the given issue or pull request"
            );
    }

    // Throws HttpRequestException or GitHubInvalidResponseException when the issue cannot be read
    public static async ValueTask<bool> IsPullRequestAsync(
        IGitHubRestClient restClient,
        string validRepository,
        int number,
        CancellationToken cancellationToken
    )
    {
        IssueResponse response = await restClient.GetAsync(
            relativeUri: $"repos/{validRepository}/issues/{number.ToString(CultureInfo.InvariantCulture)}",
            responseTypeInfo: GitHubJsonContext.Default.IssueResponse,
            cancellationToken: cancellationToken
        );

        return IssueKind.IsPullRequest(issue: number, response: response);
    }

    public static bool IsGitHubFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }
}
