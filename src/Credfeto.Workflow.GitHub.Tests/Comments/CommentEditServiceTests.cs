using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Comments;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Leaks;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Comments;

// Every fake credential is built from fragments so this file is not itself flagged by secret scanners or push
// protection. The real leak checker is used, so each refusal is the one the rules give
public sealed class CommentEditServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int NUMBER = 31;
    private const string REFERENCE = REPOSITORY + "#31";
    private const string COMMENT_ID = "99";
    private const string NEW_BODY = "The replacement text.";
    private const string OLD_BODY = "The original text.";
    private const string SECRET = "gh" + "p_abcdef";

    private const string ISSUE_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99";
    private const string PULL_URL = "https://github.com/credfeto/credfeto-workflow-mcp/pull/31#issuecomment-99";
    private const string API_ISSUE_URL = "https://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/31";

    private const string ISSUE_JSON =
        "{\"id\":1,\"title\":\"t\",\"html_url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/31\"}";

    private const string PULL_REQUEST_JSON =
        "{\"id\":1,\"title\":\"t\",\"html_url\":\"https://github.com/credfeto/credfeto-workflow-mcp/pull/31\"}";

    private const string USER_JSON = "{\"login\":\"credfeto\"}";

    private const string NOT_READ = "could not read the comment 99 in " + REPOSITORY + ", so it was not edited: ";

    private const string UNEXPECTED_RESULT =
        "unexpected result for the comment 99, which may have been edited on " + REFERENCE;

    private static readonly Uri CommentUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/comments/99"
    );

    private static readonly Uri UserUri = new(GitHubServices.ApiBaseUrl + "user");

    private static readonly Uri IssueUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/31");

    private readonly IRepositoryVisibilityLookup _visibilityLookup;

    public CommentEditServiceTests()
    {
        this._visibilityLookup = GetSubstitute<IRepositoryVisibilityLookup>();
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static HttpResponseMessage Throw(string message)
    {
        throw new HttpRequestException(message);
    }

    private static string CommentJson(
        string user = "{\"login\":\"credfeto\",\"type\":\"User\"}",
        string issueUrl = API_ISSUE_URL,
        string body = "\"" + OLD_BODY + "\""
    )
    {
        return "{\"id\":99,\"user\":"
            + user
            + ",\"author_association\":\"OWNER\",\"created_at\":\"2026-01-02T03:04:05Z\","
            + "\"updated_at\":\"2026-01-02T03:04:05Z\",\"html_url\":\""
            + ISSUE_URL
            + "\",\"issue_url\":\""
            + issueUrl
            + "\",\"body\":"
            + body
            + "}";
    }

    private static string EditedJson(string htmlUrl = ISSUE_URL)
    {
        return "{\"id\":99,\"html_url\":\"" + htmlUrl + "\",\"body\":\"" + NEW_BODY + "\"}";
    }

    private static RecordingHttpMessageHandler Editing(
        Func<HttpResponseMessage> patch,
        string comment = "",
        string user = USER_JSON
    )
    {
        string existing = comment.Length == 0 ? CommentJson() : comment;

        return new(index =>
            index switch
            {
                0 => Responses.Json(existing),
                1 => Responses.Json(user),
                2 => patch(),
                _ => Unexpected(index),
            }
        );
    }

    private static RecordingHttpMessageHandler EditedAt(string htmlUrl = ISSUE_URL)
    {
        return Editing(() => Responses.Json(EditedJson(htmlUrl)));
    }

    private static RecordingHttpMessageHandler ReadingOnly(string comment, string user = USER_JSON)
    {
        return Editing(patch: () => Unexpected(2), comment: comment, user: user);
    }

    private CommentEditService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        LeakChecker leakChecker = new(
            visibilityLookup: this._visibilityLookup,
            options: Options.Create(new WorkflowOptions { PrivateOwners = "secretorg" })
        );

        return new(restClient: rest, leakChecker: leakChecker);
    }

    private async Task<CommentEditResult> EditAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string commentId = COMMENT_ID,
        int? pullRequest = null,
        int? issue = NUMBER,
        string body = NEW_BODY
    )
    {
        return await this.CreateService(upstream)
            .EditAsync(
                repository: repository,
                commentId: commentId,
                pullRequest: pullRequest,
                issue: issue,
                body: body,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<CommentEditResult> EditOnIssueAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string commentId = COMMENT_ID,
        int? issue = NUMBER,
        string body = NEW_BODY
    )
    {
        return await this.CreateService(upstream)
            .EditOnIssueAsync(
                repository: repository,
                commentId: commentId,
                issue: issue,
                body: body,
                cancellationToken: this.CancellationToken()
            );
    }

    private static void AssertEdited(CommentEditResult result, string url = ISSUE_URL)
    {
        Assert.Equal(
            expected: new CommentEditResult(
                Outcome: CommentEditOutcome.Edited,
                Message: "the comment 99 was edited on " + REFERENCE,
                Url: new(url),
                Rule: null,
                LineNumber: null
            ),
            actual: result
        );
    }

    private static void AssertRefused(CommentEditResult result, string message, string rule, int? line)
    {
        string lineText = line is { } number
            ? " (line " + number.ToString(CultureInfo.InvariantCulture) + ")"
            : string.Empty;

        Assert.Equal(
            expected: new CommentEditResult(
                Outcome: CommentEditOutcome.Refused,
                Message: message + ": " + rule + lineText,
                Url: null,
                Rule: rule,
                LineNumber: line
            ),
            actual: result
        );
    }

    private static void AssertFailed(CommentEditResult result, CommentEditOutcome outcome, string message)
    {
        Assert.Equal(
            expected: new CommentEditResult(
                Outcome: outcome,
                Message: message,
                Url: null,
                Rule: null,
                LineNumber: null
            ),
            actual: result
        );
    }

    private static void AssertMayHaveBeenEdited(CommentEditResult result, string reason)
    {
        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.MayHaveBeenEdited,
            message: "could not edit the comment 99 on "
                + REFERENCE
                + ", which may have been edited ("
                + reason
                + "); read the comment before editing again"
        );
    }

    private static void AssertReadThenPatched(RecordingHttpMessageHandler upstream)
    {
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertRead(upstream: upstream, index: 0);
        Assert.Equal(expected: HttpMethod.Get, actual: upstream.Requests[1].Method);
        Assert.Equal(expected: UserUri, actual: upstream.Requests[1].RequestUri);
        AssertPatch(upstream.Requests[2]);
    }

    private static void AssertRead(RecordingHttpMessageHandler upstream, int index)
    {
        Assert.Equal(expected: HttpMethod.Get, actual: upstream.Requests[index].Method);
        Assert.Equal(expected: CommentUri, actual: upstream.Requests[index].RequestUri);
    }

    private static void AssertPatch(RecordedRequest request)
    {
        Assert.Equal(expected: HttpMethod.Patch, actual: request.Method);
        Assert.Equal(expected: CommentUri, actual: request.RequestUri);
        Assert.Equal(expected: "{\"body\":\"" + NEW_BODY + "\"}", actual: request.Body);
    }

    private static void AssertNotPatched(RecordingHttpMessageHandler upstream)
    {
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertRead(upstream: upstream, index: 0);
        Assert.Equal(expected: UserUri, actual: upstream.Requests[1].RequestUri);
    }

    private static void AssertNoBodyEchoed(CommentEditResult result)
    {
        string text = result.ToString();
        Assert.DoesNotContain(
            expectedSubstring: NEW_BODY,
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: OLD_BODY,
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task OwnCommentOnTheIssueIsEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = EditedAt();

        CommentEditResult result = await this.EditAsync(upstream);

        AssertEdited(result);
        AssertReadThenPatched(upstream);
        AssertNoBodyEchoed(result);
        await this.ReceivedNoLookupsAsync();
    }

    [Fact]
    public async Task OwnCommentOnThePullRequestIsEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = EditedAt(PULL_URL);

        CommentEditResult result = await this.EditAsync(upstream: upstream, pullRequest: NUMBER, issue: null);

        AssertEdited(result: result, url: PULL_URL);
        AssertReadThenPatched(upstream);
    }

    [Fact]
    public async Task CommentIdWithLeadingZerosIsEditedByItsNumberAsync()
    {
        using RecordingHttpMessageHandler upstream = EditedAt();

        CommentEditResult result = await this.EditAsync(upstream: upstream, commentId: "0099");

        AssertEdited(result);
        AssertReadThenPatched(upstream);
    }

    [Fact]
    public async Task LoginIsComparedWithoutCaseAsync()
    {
        using RecordingHttpMessageHandler upstream = Editing(
            patch: () => Responses.Json(EditedJson()),
            comment: CommentJson(user: "{\"login\":\"CredFeto\",\"type\":\"User\"}")
        );

        CommentEditResult result = await this.EditAsync(upstream);

        AssertEdited(result);
        AssertReadThenPatched(upstream);
    }

    [Theory]
    [InlineData("{\"login\":\"someone-else\",\"type\":\"User\"}")]
    [InlineData("{\"login\":\"credfeto[bot]\",\"type\":\"Bot\"}")]
    [InlineData("{\"type\":\"User\"}")]
    [InlineData("null")]
    public async Task CommentByAnyoneElseIsRefusedWithoutEditingAsync(string user)
    {
        using RecordingHttpMessageHandler upstream = ReadingOnly(CommentJson(user: user));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertRefused(result: result, message: "comment refused", rule: "not the caller's comment", line: null);
        AssertNotPatched(upstream);
        AssertNoBodyEchoed(result);
    }

    [Theory]
    [InlineData("\"## Implementation Plan\\n\\n### Files to change\"")]
    [InlineData("\"Intro\\n## Implementation Plan\\nmore\"")]
    public async Task PlanCommentIsRefusedWithoutEditingAsync(string body)
    {
        using RecordingHttpMessageHandler upstream = ReadingOnly(CommentJson(body: body));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertRefused(result: result, message: "comment refused", rule: "plan comment", line: null);
        AssertNotPatched(upstream);
    }

    [Fact]
    public async Task CommentQuotingThePlanHeadingIsEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = Editing(
            patch: () => Responses.Json(EditedJson()),
            comment: CommentJson(body: "\"> ## Implementation Plan\\nsee above\"")
        );

        CommentEditResult result = await this.EditAsync(upstream);

        AssertEdited(result);
        AssertReadThenPatched(upstream);
    }

    [Fact]
    public async Task CommentOnAnotherItemIsRefusedWithoutEditingAsync()
    {
        using RecordingHttpMessageHandler upstream = ReadingOnly(
            CommentJson(issueUrl: "https://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/32")
        );

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditAsync(upstream)
        );

        Assert.Equal(expected: "commentId", actual: exception.ParameterName);
        Assert.Equal(expected: "must be a comment on the given issue or pull request", actual: exception.Rule);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: CommentUri, actual: request.RequestUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedReadIsNotEditedAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Status(statusCode),
                _ => Unexpected(index),
            }
        );

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: NOT_READ
                + "GitHub answered with status "
                + ((int)statusCode).ToString(CultureInfo.InvariantCulture)
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"id\":98,\"issue_url\":\"" + API_ISSUE_URL + "\",\"body\":\"x\"}")]
    [InlineData("{\"id\":99,\"body\":\"x\"}")]
    [InlineData("{\"id\":99,\"issue_url\":\"https://api.github.com/repos/credfeto/x/pulls/31\",\"body\":\"x\"}")]
    [InlineData("{\"id\":99,\"issue_url\":\"" + API_ISSUE_URL + "\"}")]
    [InlineData("{\"id\":99,\"issue_url\":\"" + API_ISSUE_URL + "\",\"body\":null}")]
    public async Task UnreadableCommentIsNotEditedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = ReadingOnly(json);

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: NOT_READ + "the answer from GitHub could not be read"
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ReadRequestFailureIsNotEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Throw("connection reset with secret detail"),
                _ => Unexpected(index),
            }
        );

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: NOT_READ + "the request to GitHub failed"
        );
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public async Task UnknownSignedInAccountIsNotEditedAsync(string user)
    {
        using RecordingHttpMessageHandler upstream = ReadingOnly(comment: CommentJson(), user: user);

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: "could not read the signed-in account, so the comment 99 was not edited"
        );
        AssertNotPatched(upstream);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task RejectedEditIsNotEditedAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Editing(() => Responses.Status(statusCode));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: "could not edit the comment 99 on "
                + REFERENCE
                + ": GitHub answered with status "
                + ((int)statusCode).ToString(CultureInfo.InvariantCulture)
        );
        AssertReadThenPatched(upstream);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task FailedEditMayHaveBeenEditedAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Editing(() => Responses.Status(statusCode));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertMayHaveBeenEdited(
            result: result,
            reason: "GitHub answered with status " + ((int)statusCode).ToString(CultureInfo.InvariantCulture)
        );
        AssertReadThenPatched(upstream);
    }

    [Fact]
    public async Task EditRequestFailureMayHaveBeenEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = Editing(static () => Throw("connection reset with secret detail"));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertMayHaveBeenEdited(result: result, reason: "the request to GitHub failed");
    }

    [Fact]
    public async Task UnreadableEditAnswerMayHaveBeenEditedAsync()
    {
        using RecordingHttpMessageHandler upstream = Editing(static () => Responses.Json("not json"));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertMayHaveBeenEdited(result: result, reason: "the answer from GitHub could not be read");
    }

    [Theory]
    [InlineData("""{"html_url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99"}""")]
    [InlineData(
        """{"id":98,"html_url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99"}"""
    )]
    [InlineData("""{"id":99}""")]
    [InlineData("""{"id":99,"html_url":""}""")]
    [InlineData(
        """{"id":99,"html_url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/32#issuecomment-99"}"""
    )]
    [InlineData("""{"id":99,"html_url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/31"}""")]
    [InlineData(
        """{"id":99,"html_url":"http://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99"}"""
    )]
    public async Task UnexpectedEditAnswerMayHaveBeenEditedAsync(string edited)
    {
        using RecordingHttpMessageHandler upstream = Editing(() => Responses.Json(edited));

        CommentEditResult result = await this.EditAsync(upstream);

        AssertFailed(result: result, outcome: CommentEditOutcome.MayHaveBeenEdited, message: UNEXPECTED_RESULT);
        AssertReadThenPatched(upstream);
    }

    [Fact]
    public async Task LeakIsRefusedWithItsLineWithoutCallingGitHubAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        CommentEditResult result = await this.EditAsync(upstream: upstream, body: "line one\ntoken " + SECRET);

        AssertRefused(result: result, message: "body refused", rule: "token", line: 2);
        Assert.DoesNotContain(
            expectedSubstring: SECRET,
            actualString: result.ToString(),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task PrivateRepositoryReferenceIsRefusedWithoutCallingGitHubAsync()
    {
        Configure(
            call: this._visibilityLookup.GetVisibilityAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            ),
            visibility: RepositoryVisibility.PUBLIC
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        CommentEditResult result = await this.EditAsync(upstream: upstream, body: "line one\nsee secretorg/hidden#3");

        AssertRefused(result: result, message: "body refused", rule: "private repository", line: 2);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ApprovalKeywordIsRefusedWithoutCallingGitHubAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        CommentEditResult result = await this.EditAsync(upstream: upstream, body: "Thanks.\n\nLGTM");

        AssertRefused(result: result, message: "body refused", rule: "approval keyword", line: 3);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task LeakCheckRunsBeforeTheApprovalKeywordRefusalAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        CommentEditResult result = await this.EditAsync(upstream: upstream, body: "approved\nsee /tmp/x");

        AssertRefused(result: result, message: "body refused", rule: "host path", line: 2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t\n")]
    public async Task EmptyBodyIsRefusedWithoutCallingGitHubAsync(string body)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditAsync(upstream: upstream, body: body)
        );

        Assert.Equal(expected: "body", actual: exception.ParameterName);
        Assert.Equal(expected: "the body is empty", actual: exception.Rule);
        Assert.Empty(upstream.Requests);
        await this.ReceivedNoLookupsAsync();
    }

    [Theory]
    [InlineData("", "commentId")]
    [InlineData("0", "commentId")]
    [InlineData("abc", "commentId")]
    public async Task InvalidCommentIdIsRefusedWithoutCallingGitHubAsync(string commentId, string parameterName)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditAsync(upstream: upstream, commentId: commentId)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(31, 31, "pr")]
    [InlineData(null, null, "pr")]
    [InlineData(null, 0, "issue")]
    public async Task InvalidTargetIsRefusedWithoutCallingGitHubAsync(
        int? pullRequest,
        int? issue,
        string parameterName
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditAsync(upstream: upstream, pullRequest: pullRequest, issue: issue)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task InvalidRepositoryIsRefusedWithoutCallingGitHubAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditAsync(upstream: upstream, repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static RecordingHttpMessageHandler IssueLookupThenEdit(Func<HttpResponseMessage> lookup)
    {
        return new(index =>
            index switch
            {
                0 => lookup(),
                1 => Responses.Json(CommentJson()),
                2 => Responses.Json(USER_JSON),
                3 => Responses.Json(EditedJson()),
                _ => Unexpected(index),
            }
        );
    }

    [Fact]
    public async Task IssueOnlyCommentIsEditedAfterTheIssueIsCheckedAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThenEdit(() => Responses.Json(ISSUE_JSON));

        CommentEditResult result = await this.EditOnIssueAsync(upstream);

        AssertEdited(result);
        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
        Assert.Equal(expected: IssueUri, actual: upstream.Requests[0].RequestUri);
        AssertRead(upstream: upstream, index: 1);
        Assert.Equal(expected: UserUri, actual: upstream.Requests[2].RequestUri);
        AssertPatch(upstream.Requests[3]);
    }

    [Fact]
    public async Task IssueOnlyCommentOnAPullRequestIsRefusedBeforeReadingAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThenEdit(() => Responses.Json(PULL_REQUEST_JSON));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditOnIssueAsync(upstream)
        );

        Assert.Equal(expected: "issue", actual: exception.ParameterName);
        Assert.Equal(expected: "must be an issue, not a pull request", actual: exception.Rule);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: IssueUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task IssueOnlyCommentIsNotEditedWhenTheLookupFailsAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThenEdit(() =>
            Responses.Status(HttpStatusCode.InternalServerError)
        );

        CommentEditResult result = await this.EditOnIssueAsync(upstream);

        AssertFailed(
            result: result,
            outcome: CommentEditOutcome.NotEdited,
            message: "could not check that "
                + REFERENCE
                + " is an issue, so the comment was not edited: GitHub answered with status 500"
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task IssueOnlyBodyIsCheckedBeforeTheIssueLookupAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        CommentEditResult result = await this.EditOnIssueAsync(upstream: upstream, body: "Approved");

        AssertRefused(result: result, message: "body refused", rule: "approval keyword", line: 1);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("credfeto", "99", 31, "", "repository")]
    [InlineData(REPOSITORY, "x", 31, NEW_BODY, "commentId")]
    [InlineData(REPOSITORY, "99", null, NEW_BODY, "issue")]
    [InlineData(REPOSITORY, "99", 0, NEW_BODY, "issue")]
    [InlineData(REPOSITORY, "99", 31, " ", "body")]
    public async Task IssueOnlyArgumentsAreValidatedWithoutCallingGitHubAsync(
        string repository,
        string commentId,
        int? issue,
        string body,
        string parameterName
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EditOnIssueAsync(
                upstream: upstream,
                repository: repository,
                commentId: commentId,
                issue: issue,
                body: body
            )
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static void Configure(ValueTask<RepositoryVisibility> call, RepositoryVisibility visibility)
    {
        _ = call.Returns(_ => ValueTask.FromResult(visibility));
    }

    private ValueTask<RepositoryVisibility> ReceivedNoLookupsAsync()
    {
        return this
            ._visibilityLookup.DidNotReceive()
            .GetVisibilityAsync(repository: Arg.Any<string>(), cancellationToken: Arg.Any<CancellationToken>());
    }
}
