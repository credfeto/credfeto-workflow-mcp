using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Comments;

public sealed class CommentAddService : ICommentAddService
{
    private readonly ILeakChecker _leakChecker;

    private readonly IGitHubRestClient _restClient;

    public CommentAddService(IGitHubRestClient restClient, ILeakChecker leakChecker)
    {
        this._restClient = restClient;
        this._leakChecker = leakChecker;
    }

    public ValueTask<CommentAddResult> AddAsync(
        string repository,
        int? pullRequest,
        int? issue,
        string body,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        int number = CommentArguments.TargetNumber(pullRequest: pullRequest, issue: issue);

        CommentArguments.CheckBodyIsVisible(body);

        return this.CheckAndPostAsync(
            validRepository: validRepository,
            number: number,
            body: body,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<CommentAddResult> AddToIssueAsync(
        string repository,
        int? issue,
        string body,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        int number = CommentArguments.IssueNumber(issue);
        CommentArguments.CheckBodyIsVisible(body);

        return this.CheckIssueAndPostAsync(
            validRepository: validRepository,
            number: number,
            body: body,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<CommentAddResult> CheckIssueAndPostAsync(
        string validRepository,
        int number,
        string body,
        CancellationToken cancellationToken
    )
    {
        string issueNumber = number.ToString(CultureInfo.InvariantCulture);
        IssueResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{validRepository}/issues/{issueNumber}",
                responseTypeInfo: GitHubJsonContext.Default.IssueResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            // Nothing has been sent that could create a comment, so whatever went wrong it was not posted
            return Failed(
                outcome: CommentAddOutcome.NotPosted,
                message: $"could not check that {validRepository}#{issueNumber} is an issue, so the comment was not posted: {GitHubHttpFailure.Describe(exception)}"
            );
        }

        return IssueKind.IsPullRequest(issue: number, response: response)
            ? throw CommentArguments.NotAnIssue()
            : await this.CheckAndPostAsync(
                validRepository: validRepository,
                number: number,
                body: body,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<CommentAddResult> CheckAndPostAsync(
        string validRepository,
        int number,
        string body,
        CancellationToken cancellationToken
    )
    {
        CommentBodyRefusal? refusal = await CommentArguments.CheckBodyAsync(
            leakChecker: this._leakChecker,
            validRepository: validRepository,
            body: body,
            cancellationToken: cancellationToken
        );

        if (refusal is not null)
        {
            return Refused(rule: refusal.Rule, lineNumber: refusal.LineNumber);
        }

        return await this.PostAsync(
            validRepository: validRepository,
            number: number,
            body: body,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<CommentAddResult> PostAsync(
        string validRepository,
        int number,
        string body,
        CancellationToken cancellationToken
    )
    {
        string issueNumber = number.ToString(CultureInfo.InvariantCulture);
        string reference = $"{validRepository}#{issueNumber}";
        IssueCommentResponse posted;

        try
        {
            posted = await this._restClient.PostAsync(
                relativeUri: $"repos/{validRepository}/issues/{issueNumber}/comments",
                body: new IssueCommentCreateRequest(Body: body),
                requestTypeInfo: GitHubJsonContext.Default.IssueCommentCreateRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueCommentResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (GitHubHttpFailure.IsRejected(exception.StatusCode))
        {
            return Failed(
                outcome: CommentAddOutcome.NotPosted,
                message: $"could not post the comment on {reference}: {GitHubHttpFailure.Describe(exception)}"
            );
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            // The request was sent and never retried, so GitHub may have stored the comment without the answer arriving
            return Failed(
                outcome: CommentAddOutcome.MayHaveBeenPosted,
                message: $"could not post the comment on {reference}, which may have been posted ({GitHubHttpFailure.Describe(exception)}); read the comments before posting again"
            );
        }

        // GitHub answers a comment on a pull request made through its issue number with the pull request URL, so
        // either form is accepted whichever was asked for
        if (
            !CreatedItemUrl.TryParse(
                pattern: CommentUrls.Html(),
                url: posted.HtmlUrl ?? string.Empty,
                out Uri? url,
                out int urlNumber
            )
            || urlNumber != number
        )
        {
            return Failed(
                outcome: CommentAddOutcome.MayHaveBeenPosted,
                message: $"unexpected result for the comment, which may have been posted on {reference}"
            );
        }

        return new(
            Outcome: CommentAddOutcome.Posted,
            Message: $"the comment was posted on {reference}",
            Url: url,
            Rule: null,
            LineNumber: null
        );
    }

    // The body is never echoed back: only the rule and, for a rule that applies to one line, the line are reported
    private static CommentAddResult Refused(string rule, int? lineNumber)
    {
        string line = lineNumber is { } value
            ? $" (line {value.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;

        return new(
            Outcome: CommentAddOutcome.Refused,
            Message: $"body refused: {rule}{line}",
            Url: null,
            Rule: rule,
            LineNumber: lineNumber
        );
    }

    private static CommentAddResult Failed(CommentAddOutcome outcome, string message)
    {
        return new(Outcome: outcome, Message: message, Url: null, Rule: null, LineNumber: null);
    }
}
