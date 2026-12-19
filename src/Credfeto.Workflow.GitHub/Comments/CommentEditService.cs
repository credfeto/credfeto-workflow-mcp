using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Editing;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Comments;

public sealed class CommentEditService : ICommentEditService
{
    private const string NOT_CALLERS_COMMENT_RULE = "not the caller's comment";

    private const string PLAN_COMMENT_RULE = "plan comment";

    private readonly ILeakChecker _leakChecker;

    private readonly IGitHubRestClient _restClient;

    public CommentEditService(IGitHubRestClient restClient, ILeakChecker leakChecker)
    {
        this._restClient = restClient;
        this._leakChecker = leakChecker;
    }

    public ValueTask<CommentEditResult> EditAsync(
        string repository,
        string commentId,
        int? pullRequest,
        int? issue,
        string body,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validCommentId = CommentOnItem.CommentId(commentId);
        int number = CommentArguments.TargetNumber(pullRequest: pullRequest, issue: issue);
        CommentArguments.CheckBodyIsVisible(body);

        return this.CheckAndEditAsync(
            target: new(Repository: validRepository, CommentId: validCommentId, Number: number, IssueOnly: false),
            body: body,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<CommentEditResult> EditOnIssueAsync(
        string repository,
        string commentId,
        int? issue,
        string body,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validCommentId = CommentOnItem.CommentId(commentId);
        int number = CommentArguments.IssueNumber(issue);
        CommentArguments.CheckBodyIsVisible(body);

        return this.CheckAndEditAsync(
            target: new(Repository: validRepository, CommentId: validCommentId, Number: number, IssueOnly: true),
            body: body,
            cancellationToken: cancellationToken
        );
    }

    // The new body is checked before anything is read, so a body that would be refused never costs a GitHub call
    private async ValueTask<CommentEditResult> CheckAndEditAsync(
        CommentTarget target,
        string body,
        CancellationToken cancellationToken
    )
    {
        CommentBodyRefusal? refusal = await CommentArguments.CheckBodyAsync(
            leakChecker: this._leakChecker,
            validRepository: target.Repository,
            body: body,
            cancellationToken: cancellationToken
        );

        if (refusal is not null)
        {
            return Refused(message: "body refused", rule: refusal.Rule, lineNumber: refusal.LineNumber);
        }

        if (target.IssueOnly)
        {
            bool isPullRequest;

            try
            {
                isPullRequest = await CommentOnItem.IsPullRequestAsync(
                    restClient: this._restClient,
                    validRepository: target.Repository,
                    number: target.Number,
                    cancellationToken: cancellationToken
                );
            }
            catch (Exception exception) when (CommentOnItem.IsGitHubFailure(exception))
            {
                return NotEdited(
                    $"could not check that {target.Reference} is an issue, so the comment was not edited: {GitHubHttpFailure.Describe(exception)}"
                );
            }

            if (isPullRequest)
            {
                throw CommentArguments.NotAnIssue();
            }
        }

        return await this.ReadAndEditAsync(target: target, body: body, cancellationToken: cancellationToken);
    }

    private async ValueTask<CommentEditResult> ReadAndEditAsync(
        CommentTarget target,
        string body,
        CancellationToken cancellationToken
    )
    {
        IssueCommentResponse existing;

        try
        {
            existing = await CommentOnItem.ReadAsync(
                restClient: this._restClient,
                validRepository: target.Repository,
                validCommentId: target.CommentId,
                number: target.Number,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (CommentOnItem.IsGitHubFailure(exception))
        {
            return NotEdited(
                $"could not read the comment {target.CommentId} in {target.Repository}, so it was not edited: {GitHubHttpFailure.Describe(exception)}"
            );
        }

        if (existing.Body is not { } existingBody)
        {
            return NotEdited(
                $"could not read the comment {target.CommentId} in {target.Repository}, so it was not edited: the answer from GitHub could not be read"
            );
        }

        string? login = await ItemEdit.ReadLoginAsync(
            restClient: this._restClient,
            cancellationToken: cancellationToken
        );

        if (login is null)
        {
            return NotEdited($"could not read the signed-in account, so the comment {target.CommentId} was not edited");
        }

        // Logins are not case-sensitive on GitHub; a comment whose author's account was deleted is no one's
        if (existing.User?.Login is not { } author || !StringComparer.OrdinalIgnoreCase.Equals(x: author, y: login))
        {
            return Refused(message: "comment refused", rule: NOT_CALLERS_COMMENT_RULE, lineNumber: null);
        }

        // A plan is what a human approves, so changing it after it was posted would change what was approved
        if (PlanHeading.IsPresent(existingBody))
        {
            return Refused(message: "comment refused", rule: PLAN_COMMENT_RULE, lineNumber: null);
        }

        return await this.PatchAsync(target: target, body: body, cancellationToken: cancellationToken);
    }

    private async ValueTask<CommentEditResult> PatchAsync(
        CommentTarget target,
        string body,
        CancellationToken cancellationToken
    )
    {
        IssueCommentResponse edited;

        try
        {
            edited = await this._restClient.PatchAsync(
                relativeUri: $"repos/{target.Repository}/issues/comments/{target.CommentId}",
                body: new CommentEditRequest(Body: body),
                requestTypeInfo: GitHubJsonContext.Default.CommentEditRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueCommentResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (GitHubHttpFailure.IsRejected(exception.StatusCode))
        {
            return NotEdited(
                $"could not edit the comment {target.CommentId} on {target.Reference}: {GitHubHttpFailure.Describe(exception)}"
            );
        }
        catch (Exception exception) when (CommentOnItem.IsGitHubFailure(exception))
        {
            // The request was sent and never retried, so GitHub may have stored the edit without the answer arriving
            return Failed(
                outcome: CommentEditOutcome.MayHaveBeenEdited,
                message: $"could not edit the comment {target.CommentId} on {target.Reference}, which may have been edited ({GitHubHttpFailure.Describe(exception)}); read the comment before editing again"
            );
        }

        if (
            edited.Id is not { } id
            || !StringComparer.Ordinal.Equals(x: id.ToString(CultureInfo.InvariantCulture), y: target.CommentId)
            || !CreatedItemUrl.TryParse(
                pattern: CommentUrls.Html(),
                url: edited.HtmlUrl ?? string.Empty,
                out Uri? url,
                out int urlNumber
            )
            || urlNumber != target.Number
        )
        {
            return Failed(
                outcome: CommentEditOutcome.MayHaveBeenEdited,
                message: $"unexpected result for the comment {target.CommentId}, which may have been edited on {target.Reference}"
            );
        }

        return new(
            Outcome: CommentEditOutcome.Edited,
            Message: $"the comment {target.CommentId} was edited on {target.Reference}",
            Url: url,
            Rule: null,
            LineNumber: null
        );
    }

    // Neither body is ever echoed back: only the rule and, for a rule that applies to one line, the line are reported
    private static CommentEditResult Refused(string message, string rule, int? lineNumber)
    {
        string line = lineNumber is { } value
            ? $" (line {value.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;

        return new(
            Outcome: CommentEditOutcome.Refused,
            Message: $"{message}: {rule}{line}",
            Url: null,
            Rule: rule,
            LineNumber: lineNumber
        );
    }

    // GitHub still holds the comment as it was, so it can be edited again without reading it first
    private static CommentEditResult NotEdited(string message)
    {
        return Failed(outcome: CommentEditOutcome.NotEdited, message: message);
    }

    private static CommentEditResult Failed(CommentEditOutcome outcome, string message)
    {
        return new(Outcome: outcome, Message: message, Url: null, Rule: null, LineNumber: null);
    }
}
