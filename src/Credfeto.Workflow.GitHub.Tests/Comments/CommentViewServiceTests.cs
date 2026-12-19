using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Comments;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Comments;

public sealed class CommentViewServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int NUMBER = 31;
    private const string ITEM = REPOSITORY + "#31";
    private const string COMMENT_ID = "99";
    private const string BODY = "## Summary\\n\\nThe comment text.";

    private const string HTML_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99";
    private const string API_ISSUE_URL = "https://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/31";

    private const string ISSUE_JSON =
        "{\"id\":1,\"title\":\"t\",\"html_url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/31\"}";

    private const string READ_FAILED = "could not read the comment 99 in " + REPOSITORY + ": ";

    private static readonly Uri CommentUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/comments/99"
    );

    private static readonly Uri IssueUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/31");

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static HttpResponseMessage Throw(string message)
    {
        throw new HttpRequestException(message);
    }

    private static string CommentJson(
        string id = COMMENT_ID,
        string user = "{\"login\":\"credfeto\",\"type\":\"User\"}",
        string issueUrl = "\"" + API_ISSUE_URL + "\"",
        string htmlUrl = "\"" + HTML_URL + "\"",
        string createdAt = "\"2026-01-02T03:04:05Z\"",
        string body = "\"" + BODY + "\""
    )
    {
        return "{\"id\":"
            + id
            + ",\"user\":"
            + user
            + ",\"author_association\":\"OWNER\",\"created_at\":"
            + createdAt
            + ",\"updated_at\":\"2026-01-03T04:05:06Z\",\"html_url\":"
            + htmlUrl
            + ",\"issue_url\":"
            + issueUrl
            + ",\"body\":"
            + body
            + "}";
    }

    private static RecordingHttpMessageHandler Reading(Func<HttpResponseMessage> read)
    {
        return new(index =>
            index switch
            {
                0 => read(),
                _ => Unexpected(index),
            }
        );
    }

    private static RecordingHttpMessageHandler ReadingJson(string json)
    {
        return Reading(() => Responses.Json(json));
    }

    private CommentViewService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: rest);
    }

    private async Task<CommentViewResult> ViewAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string commentId = COMMENT_ID,
        int? pullRequest = null,
        int? issue = NUMBER
    )
    {
        return await this.CreateService(upstream)
            .ViewAsync(
                repository: repository,
                commentId: commentId,
                pullRequest: pullRequest,
                issue: issue,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<CommentViewResult> ViewOnIssueAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string commentId = COMMENT_ID,
        int? issue = NUMBER
    )
    {
        return await this.CreateService(upstream)
            .ViewOnIssueAsync(
                repository: repository,
                commentId: commentId,
                issue: issue,
                cancellationToken: this.CancellationToken()
            );
    }

    private static CommentViewResult Expected(string author = "credfeto", string url = HTML_URL)
    {
        return new(
            Item: ITEM,
            Id: COMMENT_ID,
            Author: author,
            Association: "OWNER",
            CreatedAt: "2026-01-02T03:04:05Z",
            UpdatedAt: "2026-01-03T04:05:06Z",
            Url: new(url),
            Body: "## Summary\n\nThe comment text."
        );
    }

    private static void AssertSingleRead(RecordingHttpMessageHandler upstream)
    {
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
        Assert.Equal(expected: CommentUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task CommentOnTheIssueIsReturnedWholeAsync()
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson());

        CommentViewResult result = await this.ViewAsync(upstream);

        Assert.Equal(expected: Expected(), actual: result);
        AssertSingleRead(upstream);
    }

    [Fact]
    public async Task CommentOnThePullRequestIsReturnedAsync()
    {
        const string pullUrl = "https://github.com/credfeto/credfeto-workflow-mcp/pull/31#issuecomment-99";
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(htmlUrl: "\"" + pullUrl + "\""));

        CommentViewResult result = await this.ViewAsync(upstream: upstream, pullRequest: NUMBER, issue: null);

        Assert.Equal(expected: Expected(url: pullUrl), actual: result);
        AssertSingleRead(upstream);
    }

    [Fact]
    public async Task CommentIdWithLeadingZerosIsReadByItsNumberAsync()
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson());

        CommentViewResult result = await this.ViewAsync(upstream: upstream, commentId: "0099");

        Assert.Equal(expected: Expected(), actual: result);
        AssertSingleRead(upstream);
    }

    [Theory]
    [InlineData("{\"login\":\"dependabot[bot]\",\"type\":\"Bot\"}", "app/dependabot")]
    [InlineData("{\"login\":\"acme\",\"type\":\"Organization\"}", "organization/acme")]
    [InlineData("null", "")]
    public async Task AuthorIsNamedAsTheCommentListNamesItAsync(string user, string author)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(user: user));

        CommentViewResult result = await this.ViewAsync(upstream);

        Assert.Equal(expected: Expected(author: author), actual: result);
    }

    [Theory]
    [InlineData("https://github.example.com/api/v3/repos/credfeto/credfeto-workflow-mcp/issues/31")]
    [InlineData("https://github-proxy.example:8443/repos/credfeto/renamed/issues/31")]
    public async Task HostPathAndRepositoryOfTheIssueUrlAreNotComparedAsync(string issueUrl)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(issueUrl: "\"" + issueUrl + "\""));

        CommentViewResult result = await this.ViewAsync(upstream);

        Assert.Equal(expected: Expected(), actual: result);
    }

    [Theory]
    [InlineData(null, 32)]
    [InlineData(32, null)]
    public async Task CommentOnAnotherItemIsRefusedAsync(int? pullRequest, int? issue)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson());

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewAsync(upstream: upstream, pullRequest: pullRequest, issue: issue)
        );

        Assert.Equal(expected: "commentId", actual: exception.ParameterName);
        Assert.Equal(expected: "must be a comment on the given issue or pull request", actual: exception.Rule);
        AssertSingleRead(upstream);
    }

    [Fact]
    public async Task MissingCommentIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Reading(() => Responses.Status(HttpStatusCode.NotFound));

        CommentNotFoundException exception = await Assert.ThrowsAsync<CommentNotFoundException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: "the comment 99 was not found in " + REPOSITORY, actual: exception.Message);
        AssertSingleRead(upstream);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedReadIsReportedWithItsStatusAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Reading(() => Responses.Status(statusCode));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(
            expected: READ_FAILED
                + "GitHub answered with status "
                + ((int)statusCode).ToString(CultureInfo.InvariantCulture),
            actual: exception.Message
        );
    }

    [Fact]
    public async Task ReadRequestFailureIsReportedWithoutItsDetailAsync()
    {
        using RecordingHttpMessageHandler upstream = Reading(static () => Throw("connection reset with secret detail"));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: READ_FAILED + "the request to GitHub failed", actual: exception.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"id\":98,\"issue_url\":\"" + API_ISSUE_URL + "\"}")]
    [InlineData("{\"issue_url\":\"" + API_ISSUE_URL + "\"}")]
    public async Task UnreadableAnswerIsReportedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(json);

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: READ_FAILED + "the answer from GitHub could not be read", actual: exception.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"https://api.github.com/repos/credfeto/credfeto-workflow-mcp/pulls/31\"")]
    [InlineData("\"https://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/0\"")]
    [InlineData("\"http://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/31\"")]
    [InlineData("\"https://api.github.com/credfeto/credfeto-workflow-mcp/issues/31\"")]
    [InlineData("\"https://api.github.com/repos/credfeto/credfeto-workflow-mcp/issues/31\\n\"")]
    public async Task MissingOrMalformedIssueUrlIsReportedAsync(string issueUrl)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(issueUrl: issueUrl));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: READ_FAILED + "the answer from GitHub could not be read", actual: exception.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"https://github.com/credfeto/credfeto-workflow-mcp/issues/32#issuecomment-99\"")]
    [InlineData("\"javascript:alert(1)\"")]
    [InlineData("\"https://github.com/credfeto/credfeto-workflow-mcp/issues/31\"")]
    public async Task UnexpectedCommentLinkIsReportedAsync(string htmlUrl)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(htmlUrl: htmlUrl));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: READ_FAILED + "the answer from GitHub could not be read", actual: exception.Message);
    }

    [Theory]
    [InlineData("null", "\"" + BODY + "\"")]
    [InlineData("\"yesterday\"", "\"" + BODY + "\"")]
    [InlineData("\"2026-01-02T03:04:05Z\"", "null")]
    public async Task IncompleteCommentIsReportedAsync(string createdAt, string body)
    {
        using RecordingHttpMessageHandler upstream = ReadingJson(CommentJson(createdAt: createdAt, body: body));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: READ_FAILED + "the answer from GitHub could not be read", actual: exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("12345678901234567890")]
    public async Task InvalidCommentIdIsRefusedWithoutCallingGitHubAsync(string commentId)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewAsync(upstream: upstream, commentId: commentId)
        );

        Assert.Equal(expected: "commentId", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(31, 31, "pr")]
    [InlineData(null, null, "pr")]
    [InlineData(0, null, "pr")]
    [InlineData(null, -1, "issue")]
    public async Task InvalidTargetIsRefusedWithoutCallingGitHubAsync(
        int? pullRequest,
        int? issue,
        string parameterName
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewAsync(upstream: upstream, pullRequest: pullRequest, issue: issue)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    public async Task InvalidRepositoryIsRefusedWithoutCallingGitHubAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewAsync(upstream: upstream, repository: repository)
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static RecordingHttpMessageHandler IssueLookupThen(Func<HttpResponseMessage> lookup)
    {
        return new(index =>
            index switch
            {
                0 => lookup(),
                1 => Responses.Json(CommentJson()),
                _ => Unexpected(index),
            }
        );
    }

    [Fact]
    public async Task IssueOnlyCommentIsReadAfterTheIssueIsCheckedAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThen(() => Responses.Json(ISSUE_JSON));

        CommentViewResult result = await this.ViewOnIssueAsync(upstream);

        Assert.Equal(expected: Expected(), actual: result);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: IssueUri, actual: upstream.Requests[0].RequestUri);
        Assert.Equal(expected: CommentUri, actual: upstream.Requests[1].RequestUri);
    }

    [Fact]
    public async Task IssueOnlyCommentOnAPullRequestIsRefusedBeforeReadingAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThen(() =>
            Responses.Json(
                "{\"id\":1,\"title\":\"t\",\"html_url\":\"https://github.com/credfeto/credfeto-workflow-mcp/pull/31\"}"
            )
        );

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewOnIssueAsync(upstream)
        );

        Assert.Equal(expected: "issue", actual: exception.ParameterName);
        Assert.Equal(expected: "must be an issue, not a pull request", actual: exception.Rule);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: IssueUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task IssueOnlyCommentIsNotReadWhenTheLookupFailsAsync()
    {
        using RecordingHttpMessageHandler upstream = IssueLookupThen(() => Responses.Status(HttpStatusCode.NotFound));

        CommentViewFailedException exception = await Assert.ThrowsAsync<CommentViewFailedException>(() =>
            this.ViewOnIssueAsync(upstream)
        );

        Assert.Equal(
            expected: "could not check that " + ITEM + " is an issue: GitHub answered with status 404",
            actual: exception.Message
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData(null, "99", "issue")]
    [InlineData(0, "99", "issue")]
    [InlineData(31, "x", "commentId")]
    public async Task IssueOnlyCommentIsValidatedWithoutCallingGitHubAsync(
        int? issue,
        string commentId,
        string parameterName
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewOnIssueAsync(upstream: upstream, commentId: commentId, issue: issue)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task IssueOnlyRepositoryIsValidatedWithoutCallingGitHubAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewOnIssueAsync(upstream: upstream, repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }
}
