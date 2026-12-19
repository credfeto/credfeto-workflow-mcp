using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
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

public sealed class IssueServiceViewCommentsTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 16;
    private const string INCOMPLETE = "could not read all the comments of credfeto/credfeto-workflow-mcp#16";
    private const string ISSUE_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/16";
    private const string CREATED = "2026-01-02T03:04:05Z";
    private const string UPDATED = "2026-01-03T04:05:06Z";

    private const string COMMENTS_URI =
        GitHubServices.ApiBaseUrl + "repos/credfeto/credfeto-workflow-mcp/issues/16/comments";

    private static string Issue(int comments, string extra = "")
    {
        return "{\"title\":\"Fingerprint input\",\"state\":\"open\","
            + extra
            + "\"comments\":"
            + comments.ToString(CultureInfo.InvariantCulture)
            + ",\"html_url\":\""
            + ISSUE_URL
            + "\"}";
    }

    private static string Comment(
        long id,
        string login = "alice",
        string type = "User",
        string? association = "OWNER",
        string createdAt = CREATED,
        string? updatedAt = UPDATED,
        string? body = "Hello"
    )
    {
        string idText = id.ToString(CultureInfo.InvariantCulture);

        return "{\"id\":"
            + idText
            + ",\"user\":{\"login\":\""
            + login
            + "\",\"type\":\""
            + type
            + "\"}"
            + (association is null ? string.Empty : ",\"author_association\":\"" + association + "\"")
            + ",\"created_at\":\""
            + createdAt
            + "\""
            + (updatedAt is null ? string.Empty : ",\"updated_at\":\"" + updatedAt + "\"")
            + ",\"html_url\":\""
            + ISSUE_URL
            + "#issuecomment-"
            + idText
            + "\""
            + (body is null ? string.Empty : ",\"body\":\"" + JsonEncodedText.Encode(body) + "\"")
            + "}";
    }

    private static string Page(IEnumerable<string> comments)
    {
        return "[" + string.Join(separator: ',', values: comments) + "]";
    }

    private static string Page(params string[] comments)
    {
        return Page((IEnumerable<string>)comments);
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static Func<int, HttpResponseMessage> Serve(string issue, string comments)
    {
        return index =>
            index switch
            {
                0 => Responses.Json(issue),
                1 => Responses.Json(comments),
                _ => Unexpected(index),
            };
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

    private async Task<IssueViewResponse> ViewAsync(
        RecordingHttpMessageHandler upstream,
        bool includeComments = true,
        string? since = null,
        string? author = null
    )
    {
        return await this.CreateService(upstream)
            .ViewAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                includeComments: includeComments,
                since: since,
                author: author,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<IssueViewResponse> ServedViewAsync(
        string issue,
        string comments,
        bool includeComments = true,
        string? since = null,
        string? author = null
    )
    {
        using RecordingHttpMessageHandler upstream = new(Serve(issue: issue, comments: comments));

        return await this.ViewAsync(upstream: upstream, includeComments: includeComments, since: since, author: author);
    }

    private async Task<IReadOnlyList<IssueViewComment>> ServedAsync(
        string issue,
        string comments,
        string? since = null,
        string? author = null
    )
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: issue,
            comments: comments,
            since: since,
            author: author
        );

        return Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments);
    }

    private async Task AssertRejectedAsync(string? since, string? author, string parameterName)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ViewAsync(upstream: upstream, since: since, author: author)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static IReadOnlyList<string> Ids(IReadOnlyList<IssueViewComment> comments)
    {
        return [.. comments.Select(comment => comment.Id)];
    }

    private async Task AssertIncompleteAsync(string issue, string comments)
    {
        using RecordingHttpMessageHandler upstream = new(Serve(issue: issue, comments: comments));

        IssueCommentsIncompleteException exception = await Assert.ThrowsAsync<IssueCommentsIncompleteException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: INCOMPLETE, actual: exception.Message);
    }

    [Fact]
    public async Task CommentsAreReturnedOldestFirstWithTheirEditTimesAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(2),
            comments: Page(
                Comment(1),
                Comment(
                    id: 2,
                    login: "bob",
                    association: "COLLABORATOR",
                    updatedAt: "2026-02-03T04:05:06Z",
                    body: "Bye"
                )
            )
        );

        Assert.Equal(
            expected:
            [
                new IssueViewComment(
                    Id: "1",
                    Author: "alice",
                    Association: "OWNER",
                    CreatedAt: CREATED,
                    UpdatedAt: UPDATED,
                    Body: "Hello"
                ),
                new IssueViewComment(
                    Id: "2",
                    Author: "bob",
                    Association: "COLLABORATOR",
                    CreatedAt: CREATED,
                    UpdatedAt: "2026-02-03T04:05:06Z",
                    Body: "Bye"
                ),
            ],
            actual: comments
        );
    }

    [Theory]
    [InlineData("OWNER")]
    [InlineData("COLLABORATOR")]
    [InlineData("CONTRIBUTOR")]
    [InlineData("NONE")]
    public async Task AssociationIsReturnedAsGitHubReportsItAsync(string association)
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, association: association))
        );

        Assert.Equal(expected: association, actual: Assert.Single(comments).Association);
    }

    [Fact]
    public async Task AssociationWithLineBreakIsFlattenedAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, association: "OWNER\\nNONE"))
        );

        Assert.Equal(expected: "OWNER NONE", actual: Assert.Single(comments).Association);
    }

    [Fact]
    public Task MissingAssociationIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(id: 1, association: null)));
    }

    [Fact]
    public async Task MilestoneIsReturnedWithTheCommentsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            Serve(
                issue: Issue(comments: 1, extra: "\"milestone\":{\"title\":\"Phase 2\"},"),
                comments: Page(Comment(1))
            )
        );

        IssueViewResponse response = await this.ViewAsync(upstream);

        Assert.Equal(expected: "Phase 2", actual: response.Milestone);
        _ = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments));
    }

    [Fact]
    public async Task BodyIsReturnedWholeAndUnmodifiedAsync()
    {
        string body =
            "first\r\nsecond\u001b[31m\u2028third\n"
            + string.Join(separator: '\n', values: Enumerable.Range(start: 1, count: 600))
            + "\n\n";

        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, body: body))
        );

        Assert.Equal(expected: body, actual: Assert.Single(comments).Body);
    }

    [Fact]
    public async Task EmptyBodyIsReturnedAsEmptyAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, body: string.Empty))
        );

        Assert.Equal(expected: string.Empty, actual: Assert.Single(comments).Body);
    }

    [Fact]
    public async Task BotIsReportedAsAppAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, login: "github-actions[bot]", type: "Bot"))
        );

        Assert.Equal(expected: "app/github-actions", actual: Assert.Single(comments).Author);
    }

    [Fact]
    public async Task DeletedAccountHasEmptyAuthorAsync()
    {
        string comment = Mutate(
            source: Comment(1),
            from: "\"user\":{\"login\":\"alice\",\"type\":\"User\"}",
            to: "\"user\":null"
        );

        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(issue: Issue(1), comments: Page(comment));

        Assert.Equal(expected: string.Empty, actual: Assert.Single(comments).Author);
    }

    [Fact]
    public async Task OnlyTheMostRecentHundredAreReturnedAcrossPagesAsync()
    {
        const string next = COMMENTS_URI + "?per_page=100&page=2";
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(Issue(150)),
                1 => Responses.Json(
                    json: Page(Enumerable.Range(start: 1, count: 100).Select(id => Comment(id))),
                    nextLink: "<" + next + ">; rel=\"next\""
                ),
                2 => Responses.Json(Page(Enumerable.Range(start: 101, count: 50).Select(id => Comment(id)))),
                _ => Unexpected(index),
            }
        );

        IssueViewResponse response = await this.ViewAsync(upstream);

        IReadOnlyList<IssueViewComment> comments = Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(
            response.Comments
        );
        Assert.Equal(expected: 100, actual: comments.Count);
        Assert.Equal(expected: "51", actual: comments[0].Id);
        Assert.Equal(expected: "150", actual: comments[^1].Id);
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 100, Matched: 150, Total: 150, Omitted: 50),
            actual: response.CommentsSummary
        );
        Assert.Equal(expected: new(COMMENTS_URI + "?per_page=100"), actual: upstream.Requests[1].RequestUri);
        Assert.Equal(expected: new(next), actual: upstream.Requests[2].RequestUri);
    }

    [Fact]
    public async Task ExactlyAHundredCommentsAreAllReturnedAsync()
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: Issue(100),
            comments: Page(Enumerable.Range(start: 1, count: 100).Select(id => Comment(id)))
        );

        IReadOnlyList<IssueViewComment> comments = Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(
            response.Comments
        );
        Assert.Equal(expected: "1", actual: comments[0].Id);
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 100, Matched: 100, Total: 100, Omitted: 0),
            actual: response.CommentsSummary
        );
    }

    [Fact]
    public async Task IssueWithNoCommentsIsEmptyAsync()
    {
        IssueViewResponse response = await this.ServedViewAsync(issue: Issue(0), comments: Page());

        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments));
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 0, Matched: 0, Total: 0, Omitted: 0),
            actual: response.CommentsSummary
        );
    }

    [Fact]
    public async Task CommentsAreNotReadWhenNotAskedForAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(Issue(1)) : Unexpected(index)
        );

        IssueViewResponse response = await this.ViewAsync(upstream: upstream, includeComments: false);

        Assert.Null(response.Comments);
        Assert.Null(response.CommentsSummary);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task SinceKeepsCommentsCreatedAtOrAfterItAsync()
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: Issue(3),
            comments: Page(
                Comment(id: 1, createdAt: "2026-01-02T03:04:04Z"),
                Comment(id: 2, createdAt: "2026-01-02T03:04:05Z"),
                Comment(id: 3, createdAt: "2026-01-02T03:04:06Z")
            ),
            since: "2026-01-02T03:04:05Z"
        );

        Assert.Equal(
            expected: ["2", "3"],
            actual: Ids(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments))
        );
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 2, Matched: 2, Total: 3, Omitted: 0),
            actual: response.CommentsSummary
        );
    }

    [Fact]
    public async Task AuthorIsMatchedCaseInsensitivelyAsync()
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: Issue(3),
            comments: Page(Comment(id: 1, login: "Alice"), Comment(id: 2, login: "bob"), Comment(id: 3)),
            author: "ALICE"
        );

        Assert.Equal(
            expected: ["1", "3"],
            actual: Ids(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments))
        );
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 2, Matched: 2, Total: 3, Omitted: 0),
            actual: response.CommentsSummary
        );
    }

    [Fact]
    public async Task BotIsMatchedAsAppAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(2),
            comments: Page(Comment(id: 1, login: "dependabot[bot]", type: "Bot"), Comment(id: 2)),
            author: "app/Dependabot"
        );

        IssueViewComment comment = Assert.Single(comments);
        Assert.Equal(expected: "1", actual: comment.Id);
        Assert.Equal(expected: "app/dependabot", actual: comment.Author);
    }

    [Fact]
    public async Task SinceAndAuthorMustBothMatchAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(3),
            comments: Page(
                Comment(id: 1, createdAt: "2026-01-01T00:00:00Z"),
                Comment(id: 2, login: "bob", createdAt: "2026-01-05T00:00:00Z"),
                Comment(id: 3, createdAt: "2026-01-05T00:00:00Z")
            ),
            since: "2026-01-02T00:00:00Z",
            author: "alice"
        );

        Assert.Equal(expected: "3", actual: Assert.Single(comments).Id);
    }

    [Fact]
    public async Task FilterKeepsTheMostRecentHundredMatchesAsync()
    {
        const string next = COMMENTS_URI + "?per_page=100&page=2";
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(Issue(220)),
                1 => Responses.Json(json: Comments(start: 1, count: 100), nextLink: "<" + next + ">; rel=\"next\""),
                2 => Responses.Json(Comments(start: 101, count: 120)),
                _ => Unexpected(index),
            }
        );

        IssueViewResponse response = await this.ViewAsync(upstream: upstream, author: "alice");

        IReadOnlyList<IssueViewComment> comments = Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(
            response.Comments
        );
        Assert.Equal(expected: "21", actual: comments[0].Id);
        Assert.Equal(expected: "219", actual: comments[^1].Id);
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 100, Matched: 110, Total: 220, Omitted: 10),
            actual: response.CommentsSummary
        );

        static string Comments(int start, int count)
        {
            // Odd ids are alice's and even ids bob's, so half of the comments match
            return Page(
                Enumerable
                    .Range(start: start, count: count)
                    .Select(id => Comment(id: id, login: id % 2 == 1 ? "alice" : "bob"))
            );
        }
    }

    [Theory]
    [InlineData("2026-01-02T03:04:05Z", null)]
    [InlineData(null, "alice")]
    public async Task FilterReturnsCommentsWithoutTheCommentsFlagAsync(string? since, string? author)
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: Issue(1),
            comments: Page(Comment(1)),
            includeComments: false,
            since: since,
            author: author
        );

        Assert.Equal(
            expected: "1",
            actual: Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments)).Id
        );
        Assert.Equal(
            expected: new IssueCommentsSummary(Printed: 1, Matched: 1, Total: 1, Omitted: 0),
            actual: response.CommentsSummary
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-01-02")]
    [InlineData("2026-01-02T03:04:05")]
    [InlineData("2026-01-02T03:04:05+01:00")]
    [InlineData("2026-13-02T03:04:05Z")]
    [InlineData("yesterday")]
    public Task MalformedSinceIsRejectedBeforeAnyRequestAsync(string since)
    {
        return this.AssertRejectedAsync(since: since, author: null, parameterName: "since");
    }

    [Theory]
    [InlineData("")]
    [InlineData("-alice")]
    [InlineData("alice bob")]
    [InlineData("app/")]
    [InlineData("app/dependabot[bot]")]
    [InlineData("dependabot[bot]")]
    public Task MalformedAuthorIsRejectedBeforeAnyRequestAsync(string author)
    {
        return this.AssertRejectedAsync(since: null, author: author, parameterName: "author");
    }

    [Fact]
    public async Task OtherAccountTypeIsPrefixedAsync()
    {
        IReadOnlyList<IssueViewComment> comments = await this.ServedAsync(
            issue: Issue(1),
            comments: Page(Comment(id: 1, login: "acme", type: "Organization"))
        );

        Assert.Equal(expected: "organization/acme", actual: Assert.Single(comments).Author);
    }

    [Theory]
    [InlineData(10001)]
    [InlineData(-1)]
    public async Task CommentCountOutOfRangeIsIncompleteBeforeReadingCommentsAsync(int count)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(Issue(count)) : Unexpected(index)
        );

        IssueCommentsIncompleteException exception = await Assert.ThrowsAsync<IssueCommentsIncompleteException>(() =>
            this.ViewAsync(upstream)
        );

        Assert.Equal(expected: INCOMPLETE, actual: exception.Message);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public Task FewerCommentsThanTheIssueCountIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(2), comments: Page(Comment(1)));
    }

    [Fact]
    public Task MoreCommentsThanTheIssueCountIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(1), Comment(2)));
    }

    [Fact]
    public Task MissingEditTimeIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(id: 1, updatedAt: null)));
    }

    [Theory]
    [InlineData("2026-01-03")]
    [InlineData("2026-01-03T04:05:06+01:00")]
    [InlineData("later")]
    public Task MalformedEditTimeIsIncompleteAsync(string updatedAt)
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(id: 1, updatedAt: updatedAt)));
    }

    [Fact]
    public Task MalformedCreationTimeIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(id: 1, createdAt: "earlier")));
    }

    [Fact]
    public Task MissingBodyIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: Page(Comment(id: 1, body: null)));
    }

    [Fact]
    public Task MissingIdIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(
            issue: Issue(1),
            comments: Page(Mutate(source: Comment(1), from: "\"id\":1,", to: string.Empty))
        );
    }

    [Fact]
    public Task NullCommentIsIncompleteAsync()
    {
        return this.AssertIncompleteAsync(issue: Issue(1), comments: "[null]");
    }

    [Fact]
    public async Task PullRequestIsReadWithItsCommentsAsync()
    {
        IssueViewResponse response = await this.ServedViewAsync(
            issue: Issue(comments: 1, extra: "\"pull_request\":{},"),
            comments: Page(Comment(1))
        );

        Assert.Equal(expected: "Fingerprint input", actual: response.Title);
        Assert.Equal(
            expected: "1",
            actual: Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IssueViewComment>>(response.Comments)).Id
        );
    }

    private static string Mutate(string source, string from, string to)
    {
        Assert.Contains(expectedSubstring: from, actualString: source, comparisonType: StringComparison.Ordinal);

        return source.Replace(oldValue: from, newValue: to, comparisonType: StringComparison.Ordinal);
    }
}
