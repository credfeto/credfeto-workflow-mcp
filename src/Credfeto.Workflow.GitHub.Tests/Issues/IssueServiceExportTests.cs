using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Issues;

public sealed class IssueServiceExportTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 16;
    private const string REFERENCE = REPOSITORY + "#16";
    private const string INCOMPLETE = "could not read all the comments of " + REFERENCE;
    private const string ISSUE_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/16";
    private const string CREATED = "2026-01-02T03:04:05Z";
    private const string UPDATED = "2026-01-03T04:05:06Z";

    private const string COMMENTS_URI =
        GitHubServices.ApiBaseUrl + "repos/credfeto/credfeto-workflow-mcp/issues/16/comments";

    [Fact]
    public async Task EveryCommentIsExportedAcrossPagesOldestFirstAsync()
    {
        const string next = COMMENTS_URI + "?per_page=100&page=2";
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json(Issue(150)),
                1 => Responses.Json(json: Comments(start: 1, count: 100), nextLink: "<" + next + ">; rel=\"next\""),
                2 => Responses.Json(Comments(start: 101, count: 50)),
                _ => Unexpected(index),
            }
        );

        IssueExport export = await this.ExportAsync(upstream);

        Assert.Equal(
            expected: Enumerable.Range(start: 1, count: 150).Select(id => id.ToString(CultureInfo.InvariantCulture)),
            actual: export.Comments.Select(comment => comment.Id),
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: new(next), actual: upstream.Requests[2].RequestUri);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task IssueIsExportedWithItsCommentsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json(Issue(1)),
                1 => Responses.Json("[" + Comment(id: 7, body: "Hello\\n") + "]"),
                _ => Unexpected(index),
            }
        );

        IssueExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: REFERENCE, actual: export.Issue.Issue);
        Assert.Equal(expected: "Fingerprint input", actual: export.Issue.Title);
        Assert.Null(export.Issue.Comments);
        Assert.Equal(
            expected:
            [
                new IssueViewComment(
                    Id: "7",
                    Author: "alice",
                    Association: "OWNER",
                    CreatedAt: CREATED,
                    UpdatedAt: UPDATED,
                    Body: "Hello\n"
                ),
            ],
            actual: export.Comments
        );
    }

    [Fact]
    public async Task DeletedAccountHasEmptyAuthorAsync()
    {
        string comment = Comment(id: 1)
            .Replace(
                oldValue: "\"user\":{\"login\":\"alice\",\"type\":\"User\"}",
                newValue: "\"user\":null",
                comparisonType: StringComparison.Ordinal
            );
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(Issue(1)),
                1 => Responses.Json("[" + comment + "]"),
                _ => Unexpected(index),
            }
        );

        IssueExport export = await this.ExportAsync(upstream);

        Assert.Equal(expected: string.Empty, actual: Assert.Single(export.Comments).Author);
    }

    [Theory]
    [InlineData(10001)]
    [InlineData(-1)]
    public async Task CommentCountBeyondTheCapIsIncompleteRatherThanTruncatedAsync(int count)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(Issue(count)) : Unexpected(index)
        );

        IssueCommentsIncompleteException exception = await Assert.ThrowsAsync<IssueCommentsIncompleteException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Equal(expected: INCOMPLETE, actual: exception.Message);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task FewerCommentsThanTheIssueCountIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json(Issue(2)),
                1 => Responses.Json("[" + Comment(id: 1) + "]"),
                _ => Unexpected(index),
            }
        );

        IssueCommentsIncompleteException exception = await Assert.ThrowsAsync<IssueCommentsIncompleteException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Equal(expected: INCOMPLETE, actual: exception.Message);
    }

    [Fact]
    public async Task MissingIssueIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.NotFound));

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.ExportAsync(upstream).AsTask()
        );

        Assert.Equal(expected: "issue " + REFERENCE + " was not found", actual: exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task IssueNumberMustBePositiveAsync(int issue)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateService(upstream)
                .ExportAsync(repository: REPOSITORY, issue: issue, cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Equal(expected: "issue", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    [InlineData("credfeto/credfeto-workflow-mcp/extra")]
    public async Task MalformedRepositoryIsRejectedBeforeAnyRequestAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateService(upstream)
                .ExportAsync(repository: repository, issue: ISSUE, cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static string Issue(int comments)
    {
        return "{\"title\":\"Fingerprint input\",\"state\":\"open\",\"comments\":"
            + comments.ToString(CultureInfo.InvariantCulture)
            + ",\"html_url\":\""
            + ISSUE_URL
            + "\"}";
    }

    private static string Comment(long id, string body = "Hello")
    {
        string idText = id.ToString(CultureInfo.InvariantCulture);

        return "{\"id\":"
            + idText
            + ",\"user\":{\"login\":\"alice\",\"type\":\"User\"},\"author_association\":\"OWNER\",\"created_at\":\""
            + CREATED
            + "\",\"updated_at\":\""
            + UPDATED
            + "\",\"html_url\":\""
            + ISSUE_URL
            + "#issuecomment-"
            + idText
            + "\",\"body\":\""
            + body
            + "\"}";
    }

    private static string Comments(int start, int count)
    {
        IEnumerable<string> comments = Enumerable.Range(start: start, count: count).Select(id => Comment(id));

        return "[" + string.Join(separator: ',', values: comments) + "]";
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private IssueService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: rest, leakChecker: GetSubstitute<ILeakChecker>());
    }

    private ValueTask<IssueExport> ExportAsync(RecordingHttpMessageHandler upstream)
    {
        return this.CreateService(upstream)
            .ExportAsync(repository: REPOSITORY, issue: ISSUE, cancellationToken: this.CancellationToken());
    }
}
