using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Export;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Export;

public sealed class ItemFieldExportServiceTests : ItemFieldExportTestBase
{
    private const string NOT_FOUND =
        """{"errors":[{"type":"NOT_FOUND","path":["repository"],"message":"Could not resolve to an item."}],"data":null}""";

    private static readonly string[] ListFields =
    [
        "assignees",
        "closingIssuesReferences",
        "comments",
        "commits",
        "files",
        "labels",
        "reviewRequests",
        "reviews",
    ];

    public static TheoryData<string, Type> UpstreamFailures =>
        new()
        {
            { """{"errors":[{"type":"FORBIDDEN","message":"no"}],"data":null}""", typeof(GitHubGraphQlException) },
            { """{"errors":[{"message":"Something went wrong"}],"data":null}""", typeof(GitHubGraphQlException) },
            { "<html></html>", typeof(GitHubInvalidResponseException) },
            { "502", typeof(HttpRequestException) },
        };

    [Fact]
    public async Task ThePullRequestIsAskedForTheFieldsByNumberAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json(PullRequest("\"title\":\"t\",\"labels\":" + EMPTY_LIST))
        );

        _ = await this.ExportPullRequestAsync(upstream, "title", "labels");

        string body = Assert.IsType<string>(Assert.Single(upstream.Requests).Body);
        Assert.Contains(
            expectedSubstring: "repository(owner:$owner,name:$repo){pullRequest(number:$number){title labels(first:100){nodes{id name description color} pageInfo{hasNextPage endCursor}totalCount}}}",
            actualString: body,
            StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"variables\":{\"owner\":\"credfeto\",\"repo\":\"credfeto-workflow-mcp\",\"number\":275}",
            actualString: body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheIssueIsAskedForAsAnIssueOrAPullRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Issue("\"title\":\"t\"")));

        JsonObject export = await this.ExportIssueAsync(upstream, "title");

        AssertJson(expected: """{"title":"t"}""", actual: export.ToJsonString());
        string body = Assert.IsType<string>(Assert.Single(upstream.Requests).Body);
        Assert.Contains(
            expectedSubstring: "issueOrPullRequest(number:$number){...on Issue{title} ...on PullRequest{title}}",
            actualString: body,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnIssuesListsAreReadToTheEndAsync()
    {
        const string comment = """{"id":"IC_1","author":null,"body":"hi","reactionGroups":[],"url":""}""";
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                Issue("\"comments\":" + Page(nodes: Repeat(node: comment, count: 100), total: 101, next: "c1")),
                Issue("\"comments\":" + Page(nodes: [comment], total: 101))
            )
        );

        JsonObject export = await this.ExportIssueAsync(upstream, "comments");

        Assert.Equal(expected: 101, actual: Assert.IsType<JsonArray>(export["comments"]).Count);
        string page = Assert.IsType<string>(upstream.Requests[1].Body);
        Assert.Contains(
            expectedSubstring: "...on Issue{comments(first:100,after:$after)",
            actualString: page,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task FieldsAreGivenInNameOrderAndOnceEachAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json(PullRequest("\"title\":\"t\",\"state\":\"OPEN\",\"body\":\"b\",\"author\":null"))
        );

        JsonObject export = await this.ExportPullRequestAsync(upstream, "title", "state", "body", "title", "author");

        Assert.Equal(
            expected: ["author", "body", "state", "title"],
            actual: export.Select(static property => property.Key),
            comparer: StringComparer.Ordinal
        );
        string body = Assert.IsType<string>(Assert.Single(upstream.Requests).Body);
        Assert.Contains(
            expectedSubstring: "{title state body author{login ...on User{id name}}}",
            actualString: body,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("credfeto")]
    [InlineData("")]
    public async Task AnInvalidRepositoryIsRefusedBeforeAnyReadAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"title\":\"t\"")));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.Service(upstream)
                .ExportPullRequestAsync(
                    repository: repository,
                    pullRequest: NUMBER,
                    fields: ["title"],
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ANumberBelowOneIsRefusedAsync(int number)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"title\":\"t\"")));
        ItemFieldExportService service = this.Service(upstream);

        ParameterValidationException pullRequest = await Assert.ThrowsAsync<ParameterValidationException>(async () =>
            await service.ExportPullRequestAsync(
                repository: REPOSITORY,
                pullRequest: number,
                fields: ["title"],
                cancellationToken: this.CancellationToken()
            )
        );
        ParameterValidationException issue = await Assert.ThrowsAsync<ParameterValidationException>(async () =>
            await service.ExportIssueAsync(
                repository: REPOSITORY,
                issue: number,
                fields: ["title"],
                cancellationToken: this.CancellationToken()
            )
        );

        Assert.Equal(expected: "pullRequest", actual: pullRequest.ParameterName);
        Assert.Equal(expected: "issue", actual: issue.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("title,nope")]
    [InlineData("Title")]
    public async Task FieldsThatAreNotPullRequestFieldsAreRefusedAsync(string? names)
    {
        IReadOnlyList<string>? fields = names?.Split(separator: ',', options: StringSplitOptions.RemoveEmptyEntries);
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"title\":\"t\"")));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.Service(upstream)
                .ExportPullRequestAsync(
                    repository: REPOSITORY,
                    pullRequest: NUMBER,
                    fields: fields,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: "fields", actual: exception.ParameterName);
        Assert.Contains(
            expectedSubstring: "statusCheckRollup",
            actualString: exception.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("isDraft")]
    [InlineData("statusCheckRollup")]
    [InlineData("reviews")]
    public async Task PullRequestOnlyFieldsAreRefusedForAnIssueAsync(string field)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Issue("\"title\":\"t\"")));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ExportIssueAsync(upstream, field)
        );

        Assert.Equal(
            expected: "Parameter 'fields' is not valid: it must only contain assignees, author, body, comments, labels, milestone, number, state, title, url",
            actual: exception.Message
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AMissingPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(NOT_FOUND));

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.ExportPullRequestAsync(upstream, "title")
        );

        Assert.Equal(expected: "pull request " + REFERENCE + " was not found", actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AMissingIssueIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(NOT_FOUND));

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.ExportIssueAsync(upstream, "title")
        );

        Assert.Equal(expected: "issue " + REFERENCE + " was not found", actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Theory]
    [MemberData(nameof(UpstreamFailures))]
    public async Task AFailedReadIsIncompleteAsync(string answer, Type inner)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Failure(answer));

        PullRequestViewFailedException exception = await this.PullRequestIncompleteAsync(upstream, "title");

        Assert.IsType(expectedType: inner, @object: exception.InnerException);
    }

    [Theory]
    [MemberData(nameof(UpstreamFailures))]
    public async Task AFailedIssueReadIsIncompleteAsync(string answer, Type inner)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Failure(answer));

        IssueViewFailedException exception = await Assert.ThrowsAsync<IssueViewFailedException>(() =>
            this.ExportIssueAsync(upstream, "title")
        );

        Assert.Equal(expected: ISSUE_INCOMPLETE, actual: exception.Message);
        Assert.IsType(expectedType: inner, @object: exception.InnerException);
    }

    [Theory]
    [InlineData("""{"data":{"repository":null}}""")]
    [InlineData("""{"data":{"repository":{"pullRequest":null}}}""")]
    [InlineData("""{"data":{"repository":{"pullRequest":"text"}}}""")]
    [InlineData("""{"data":[]}""")]
    public async Task AnAnswerWithoutThePullRequestIsIncompleteAsync(string answer)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(answer));

        PullRequestViewFailedException exception = await this.PullRequestIncompleteAsync(upstream, "title");

        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task AnAnswerWithoutTheIssueIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("""{"data":{"repository":{"issueOrPullRequest":null}}}""")
        );

        IssueViewFailedException exception = await Assert.ThrowsAsync<IssueViewFailedException>(() =>
            this.ExportIssueAsync(upstream, "labels")
        );

        Assert.Equal(expected: ISSUE_INCOMPLETE, actual: exception.Message);
    }

    [Fact]
    public async Task AnIssueListThatIsNotWholeIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Issue("\"labels\":null")));

        IssueViewFailedException exception = await Assert.ThrowsAsync<IssueViewFailedException>(() =>
            this.ExportIssueAsync(upstream, "labels")
        );

        Assert.Equal(expected: ISSUE_INCOMPLETE, actual: exception.Message);
    }

    [Fact]
    public async Task EveryPullRequestFieldCanBeAskedForInOneCallAsync()
    {
        IReadOnlyList<string> fields =
        [
            "assignees",
            "author",
            "autoMergeRequest",
            "baseRefName",
            "body",
            "closingIssuesReferences",
            "comments",
            "commits",
            "files",
            "headRefName",
            "headRefOid",
            "isCrossRepository",
            "isDraft",
            "labels",
            "mergeStateStatus",
            "mergeable",
            "milestone",
            "number",
            "reviewDecision",
            "reviewRequests",
            "reviews",
            "state",
            "statusCheckRollup",
            "title",
            "url",
        ];
        string lists = string.Join(
            separator: ',',
            values: ListFields.Select(static field => Quoted(field) + ":" + EMPTY_LIST)
        );
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json(PullRequest(lists + ",\"statusCheckRollup\":{\"nodes\":[]}"))
        );

        JsonObject export = await this.ExportPullRequestAsync(upstream, [.. fields]);

        Assert.Equal(
            expected: fields,
            actual: export.Select(static property => property.Key),
            comparer: StringComparer.Ordinal
        );
        _ = Assert.Single(upstream.Requests);
    }

    private static HttpResponseMessage Failure(string answer)
    {
        return answer switch
        {
            "502" => Responses.Status(HttpStatusCode.BadGateway),
            "<html></html>" => Responses.Html(answer),
            _ => Responses.Json(answer),
        };
    }
}
