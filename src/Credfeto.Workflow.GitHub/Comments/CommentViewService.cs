using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;

namespace Credfeto.Workflow.GitHub.Comments;

public sealed class CommentViewService : ICommentViewService
{
    private readonly IGitHubRestClient _restClient;

    public CommentViewService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    public ValueTask<CommentViewResult> ViewAsync(
        string repository,
        string commentId,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validCommentId = CommentOnItem.CommentId(commentId);
        int number = CommentArguments.TargetNumber(pullRequest: pullRequest, issue: issue);

        return this.ReadAsync(
            validRepository: validRepository,
            validCommentId: validCommentId,
            number: number,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<CommentViewResult> ViewOnIssueAsync(
        string repository,
        string commentId,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validCommentId = CommentOnItem.CommentId(commentId);
        int number = CommentArguments.IssueNumber(issue);

        return this.CheckIssueAndReadAsync(
            validRepository: validRepository,
            validCommentId: validCommentId,
            number: number,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<CommentViewResult> CheckIssueAndReadAsync(
        string validRepository,
        string validCommentId,
        int number,
        CancellationToken cancellationToken
    )
    {
        bool isPullRequest;

        try
        {
            isPullRequest = await CommentOnItem.IsPullRequestAsync(
                restClient: this._restClient,
                validRepository: validRepository,
                number: number,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (CommentOnItem.IsGitHubFailure(exception))
        {
            throw new CommentViewFailedException(
                message: $"could not check that {validRepository}#{number.ToString(CultureInfo.InvariantCulture)} is an issue: {GitHubHttpFailure.Describe(exception)}",
                innerException: exception
            );
        }

        return isPullRequest
            ? throw CommentArguments.NotAnIssue()
            : await this.ReadAsync(
                validRepository: validRepository,
                validCommentId: validCommentId,
                number: number,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<CommentViewResult> ReadAsync(
        string validRepository,
        string validCommentId,
        int number,
        CancellationToken cancellationToken
    )
    {
        string item = $"{validRepository}#{number.ToString(CultureInfo.InvariantCulture)}";

        try
        {
            IssueCommentResponse response = await CommentOnItem.ReadAsync(
                restClient: this._restClient,
                validRepository: validRepository,
                validCommentId: validCommentId,
                number: number,
                cancellationToken: cancellationToken
            );

            return Project(item: item, number: number, response: response);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new CommentNotFoundException(
                message: $"the comment {validCommentId} was not found in {validRepository}",
                innerException: exception
            );
        }
        catch (Exception exception)
            when (CommentOnItem.IsGitHubFailure(exception) || exception is IssueCommentsIncompleteException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new CommentViewFailedException(
                message: $"could not read the comment {validCommentId} in {validRepository}: {GitHubHttpFailure.Describe(exception)}",
                innerException: exception
            );
        }
    }

    private static CommentViewResult Project(string item, int number, IssueCommentResponse response)
    {
        IssueViewComment comment = new IssueCommentsProjector(item).ProjectWhole([response])[0];

        // The link is checked to be one to a comment on the item, so it cannot be passed on as a link to anywhere else
        if (
            !CreatedItemUrl.TryParse(
                pattern: CommentUrls.Html(),
                url: response.HtmlUrl ?? string.Empty,
                out Uri? url,
                out int urlNumber
            )
            || urlNumber != number
        )
        {
            throw new GitHubInvalidResponseException("GitHub answered with an unexpected link for the comment");
        }

        return new(
            Item: item,
            Id: comment.Id,
            Author: comment.Author,
            Association: comment.Association,
            CreatedAt: comment.CreatedAt,
            UpdatedAt: comment.UpdatedAt,
            Url: url,
            Body: comment.Body
        );
    }
}
