using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrExportServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int PULL_REQUEST = 41;
    private const string REFERENCE = REPOSITORY + "#41";
    private const string INCOMPLETE = "the pull request " + REFERENCE + " could not be read completely";
    private const string ENABLED_AT = "2026-01-03T04:05:06Z";

    private const string EMPTY_CONNECTION =
        """{"totalCount":0,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[]}""";

    private const string COMMENT =
        "{\"fullDatabaseId\":\"1\",\"author\":null,\"authorAssociation\":\"NONE\",\"createdAt\":\"2026-01-01T00:00:00Z\",\"isMinimized\":false,\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/pull/41#issuecomment-1\",\"body\":\"hello\\n\",\"updatedAt\":\"2026-01-01T00:00:00Z\"}";

    private static readonly PullRequestComments NoComments = new(
        Pr: REFERENCE,
        ReviewDecision: "APPROVED",
        Comments: [],
        Reviews: [],
        Threads: [],
        Summary: new(Comments: 0, Reviews: 0, ReviewsEmpty: 0, Threads: 0, Unresolved: 0, Inline: 0)
    );

    private readonly IPullRequestCommentsReader _comments;
    private readonly IPullRequestService _view;

    public PrExportServiceTests()
    {
        this._view = GetSubstitute<IPullRequestService>();
        this._comments = GetSubstitute<IPullRequestCommentsReader>();

        this.GivenView("on");
        this._comments.ReadAsync(
                repository: Arg.Any<string>(),
                pullRequest: Arg.Any<int>(),
                exactBodies: Arg.Any<bool>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(NoComments);
    }

    [Fact]
    public async Task ExportCombinesTheViewTheCommentsAndTheAutoMergeRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => AutoMerge(Request(Actor("User", "alice"))));

        PullRequestExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: "on", actual: export.View.AutoMerge);
        Assert.Same(expected: NoComments, actual: export.Comments);
        Assert.Equal(
            expected: new PullRequestAutoMergeRequest(EnabledAt: ENABLED_AT, MergeMethod: "SQUASH", EnabledBy: "alice"),
            actual: export.AutoMergeRequest
        );

        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Contains(expectedSubstring: "autoMergeRequest", actualString: request.Body, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"o\":\"credfeto\"", actualString: request.Body, StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "\"r\":\"credfeto-workflow-mcp\"",
            actualString: request.Body,
            StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "\"n\":41", actualString: request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportReadsEveryViewFieldAndExactCommentBodiesAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => AutoMerge(Request(Actor("User", "alice"))));

        _ = await this.ExportAsync(upstream);

        await this
            ._view.Received(1)
            .ViewAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                fields: PullRequestViewFields.All,
                cancellationToken: Arg.Any<CancellationToken>()
            );
        await this
            ._comments.Received(1)
            .ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                exactBodies: true,
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData("Bot", "dependabot", "app/dependabot")]
    [InlineData("Mannequin", "ghost", "mannequin/ghost")]
    [InlineData("User", "alice", "alice")]
    public async Task EnabledByIsNamedLikeACommentAuthorAsync(string type, string login, string expected)
    {
        using RecordingHttpMessageHandler upstream = new(_ => AutoMerge(Request(Actor(type, login))));

        PullRequestExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: expected, actual: export.AutoMergeRequest?.EnabledBy);
    }

    [Fact]
    public async Task DeletedEnablerIsAnEmptyAuthorAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => AutoMerge(Request("null")));

        PullRequestExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: string.Empty, actual: export.AutoMergeRequest?.EnabledBy);
    }

    [Fact]
    public async Task AutoMergeOffHasNoAutoMergeRequestAsync()
    {
        this.GivenView("off");
        using RecordingHttpMessageHandler upstream = new(static _ => AutoMerge("null"));

        PullRequestExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: "off", actual: export.View.AutoMerge);
        Assert.Null(export.AutoMergeRequest);
    }

    [Fact]
    public async Task LineBreaksInTheMergeMethodAreFlattenedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            AutoMerge(Request(Actor("User", "alice"), mergeMethod: "\"SQUASH\\nforged\""))
        );

        PullRequestExport export = await this.ExportAsync(upstream);

        string mergeMethod = Assert.IsType<string>(export.AutoMergeRequest?.MergeMethod);
        Assert.DoesNotContain(expectedSubstring: "\n", actualString: mergeMethod, StringComparison.Ordinal);
        Assert.StartsWith(expectedStartString: "SQUASH", actualString: mergeMethod, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("on", false)]
    [InlineData("off", true)]
    public async Task ViewAndAutoMergeRequestThatDisagreeAreIncompleteAsync(string autoMerge, bool requested)
    {
        this.GivenView(autoMerge);
        string autoMergeRequest = requested ? Request(Actor("User", "alice")) : "null";
        using RecordingHttpMessageHandler upstream = new(_ => AutoMerge(autoMergeRequest));

        await this.ExportIncompleteAsync(upstream);
    }

    [Theory]
    [InlineData("null", "\"SQUASH\"")]
    [InlineData("\"\"", "\"SQUASH\"")]
    [InlineData("\"" + ENABLED_AT + "\"", "null")]
    [InlineData("\"" + ENABLED_AT + "\"", "\"\"")]
    public async Task MissingAutoMergeValuesAreIncompleteAsync(string enabledAt, string mergeMethod)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            AutoMerge(Request(Actor("User", "alice"), enabledAt: enabledAt, mergeMethod: mergeMethod))
        );

        await this.ExportIncompleteAsync(upstream);
    }

    [Theory]
    [InlineData("""{"__typename":null,"login":"alice"}""")]
    [InlineData("""{"__typename":"User","login":null}""")]
    [InlineData("""{"__typename":"","login":"alice"}""")]
    [InlineData("""{"__typename":"User","login":""}""")]
    public async Task IncompleteEnablerIsIncompleteAsync(string enabledBy)
    {
        using RecordingHttpMessageHandler upstream = new(_ => AutoMerge(Request(enabledBy)));

        await this.ExportIncompleteAsync(upstream);
    }

    [Theory]
    [InlineData("""{"data":{"repository":null}}""")]
    [InlineData("""{"data":{"repository":{"pullRequest":null}}}""")]
    public async Task MissingPullRequestDataIsIncompleteAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(json));

        await this.ExportIncompleteAsync(upstream);
    }

    [Fact]
    public async Task PullRequestMissingFromTheAutoMergeReadIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.Json(
                """{"errors":[{"message":"Could not resolve to a PullRequest with the number of 41."}],"data":null}"""
            )
        );

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Equal(expected: "pull request " + REFERENCE + " was not found", actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task OtherGraphQlErrorIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.Json("""{"errors":[{"message":"Something went wrong"}],"data":null}""")
        );

        PullRequestViewFailedException exception = await this.ExportIncompleteAsync(upstream);

        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task UnreadableBodyIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Html("<html></html>"));

        PullRequestViewFailedException exception = await this.ExportIncompleteAsync(upstream);

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task HttpFailureIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        PullRequestViewFailedException exception = await this.ExportIncompleteAsync(upstream);

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ViewFailureStopsTheExportBeforeAnythingElseIsReadAsync()
    {
        PullRequestNotFoundException notFound = new("pull request " + REFERENCE + " was not found");
        this._view.ViewAsync(
                repository: Arg.Any<string>(),
                pullRequest: Arg.Any<int>(),
                fields: Arg.Any<IReadOnlyList<string>?>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(notFound);
        using RecordingHttpMessageHandler upstream = new(static _ => AutoMerge("null"));

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Same(expected: notFound, actual: exception);
        Assert.Empty(upstream.Requests);
        await this
            ._comments.DidNotReceiveWithAnyArgs()
            .ReadAsync(
                repository: default!,
                pullRequest: default,
                exactBodies: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task EveryCommentIsExportedAcrossPagesAsync()
    {
        this.GivenView("off");
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => CommentsPage(totalCount: 150, count: 100, hasNextPage: true, endCursor: "cursor-1"),
                1 => CommentsPage(totalCount: 150, count: 50, hasNextPage: false, endCursor: null),
                _ => AutoMerge("null"),
            }
        );

        PullRequestExport export = await this.ExportWithRealCommentsAsync(upstream);

        Assert.Equal(expected: 150, actual: export.Comments.Comments.Count);
        Assert.All(collection: export.Comments.Comments, action: static comment =>
        {
            Assert.Equal(expected: string.Empty, actual: comment.Author);
            Assert.Equal(expected: "NONE", actual: comment.Association);
            Assert.Equal(expected: "hello\n", actual: comment.Body);
        });
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        Assert.Contains(
            expectedSubstring: "cursor-1",
            actualString: upstream.Requests[1].Body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task CommentsBeyondThePageCapAreIncompleteRatherThanTruncatedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            CommentsPage(
                totalCount: 100_000,
                count: 100,
                hasNextPage: true,
                endCursor: "cursor-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)
            )
        );

        PullRequestCommentsIncompleteException exception =
            await Assert.ThrowsAsync<PullRequestCommentsIncompleteException>(() =>
                this.ExportWithRealCommentsAsync(upstream).AsTask()
            );

        Assert.Equal(expected: "could not read all the comments of " + REFERENCE, actual: exception.Message);
        Assert.Equal(expected: 100, actual: upstream.Requests.Count);
    }

    private static string Actor(string type, string login)
    {
        return "{\"__typename\":\"" + type + "\",\"login\":\"" + login + "\"}";
    }

    private static string Request(
        string enabledBy,
        string enabledAt = "\"" + ENABLED_AT + "\"",
        string mergeMethod = "\"SQUASH\""
    )
    {
        return "{\"enabledAt\":" + enabledAt + ",\"mergeMethod\":" + mergeMethod + ",\"enabledBy\":" + enabledBy + "}";
    }

    private static HttpResponseMessage AutoMerge(string autoMergeRequest)
    {
        return Responses.Json(
            "{\"data\":{\"repository\":{\"pullRequest\":{\"autoMergeRequest\":" + autoMergeRequest + "}}}}"
        );
    }

    private static HttpResponseMessage CommentsPage(int totalCount, int count, bool hasNextPage, string? endCursor)
    {
        string cursor = endCursor is null ? "null" : "\"" + endCursor + "\"";
        string comments =
            "{\"totalCount\":"
            + totalCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ",\"pageInfo\":{\"hasNextPage\":"
            + (hasNextPage ? "true" : "false")
            + ",\"endCursor\":"
            + cursor
            + "},\"nodes\":["
            + string.Join(separator: ',', values: Enumerable.Repeat(element: COMMENT, count: count))
            + "]}";

        return Responses.Json(
            "{\"data\":{\"repository\":{\"pullRequest\":{\"reviewDecision\":\"APPROVED\",\"comments\":"
                + comments
                + ",\"reviews\":"
                + EMPTY_CONNECTION
                + ",\"reviewThreads\":"
                + EMPTY_CONNECTION
                + "}}}}"
        );
    }

    private void GivenView(string autoMerge)
    {
        this._view.ViewAsync(
                repository: Arg.Any<string>(),
                pullRequest: Arg.Any<int>(),
                fields: Arg.Any<IReadOnlyList<string>?>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(
                new PullRequestView(
                    Pr: REFERENCE,
                    State: "OPEN",
                    Draft: "no",
                    Title: "Export",
                    Url: null,
                    Base: "main",
                    Head: "feat/262-full-export-tool",
                    HeadSha: null,
                    AutoMerge: autoMerge,
                    ReviewDecision: "APPROVED",
                    MergeState: null,
                    Mergeable: null,
                    CreatedAt: null,
                    MergedAt: null,
                    MergeCommit: null,
                    Labels: null,
                    Assignees: null,
                    Author: null,
                    CommitAuthors: null,
                    ChangedFiles: null,
                    Files: null,
                    Body: null
                )
            );
    }

    private GitHubGraphQlClient CreateClient(HttpMessageHandler upstream)
    {
        return new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubGraphQlClient>()
        );
    }

    private async Task<PullRequestViewFailedException> ExportIncompleteAsync(HttpMessageHandler upstream)
    {
        PullRequestViewFailedException exception = await Assert.ThrowsAsync<PullRequestViewFailedException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Equal(expected: INCOMPLETE, actual: exception.Message);

        return exception;
    }

    private ValueTask<PullRequestExport> ExportAsync(HttpMessageHandler upstream)
    {
        PrExportService service = new(
            viewService: this._view,
            commentsReader: this._comments,
            graphQlClient: this.CreateClient(upstream)
        );

        return service.ExportAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    private ValueTask<PullRequestExport> ExportWithRealCommentsAsync(HttpMessageHandler upstream)
    {
        GitHubGraphQlClient client = this.CreateClient(upstream);
        PrExportService service = new(
            viewService: this._view,
            commentsReader: new PullRequestCommentsReader(graphQlClient: client),
            graphQlClient: client
        );

        return service.ExportAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }
}
