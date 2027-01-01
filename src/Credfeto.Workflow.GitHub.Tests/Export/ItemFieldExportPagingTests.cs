using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Export;

// Every list is read to the end, or the export fails rather than return part of it
public sealed class ItemFieldExportPagingTests : ItemFieldExportTestBase
{
    private const string CHECK =
        """{"__typename":"StatusContext","context":"ci","state":"SUCCESS","targetUrl":null,"createdAt":null}""";

    public static TheoryData<string, string> ListNodes =>
        new()
        {
            { "assignees", """{"id":"U_1","login":"alice","name":"Alice","databaseId":5}""" },
            { "labels", """{"id":"LA_1","name":"bug","description":"","color":"d73a4a"}""" },
            { "comments", """{"id":"IC_1","author":null,"body":"hi","reactionGroups":[],"url":""}""" },
            { "reviews", """{"id":"PRR_1","author":null,"body":"","state":"COMMENTED","commit":null}""" },
            { "reviewRequests", """{"requestedReviewer":{"__typename":"User","login":"alice"}}""" },
            { "files", """{"additions":1,"deletions":0,"path":"a.txt","changeType":"ADDED"}""" },
            { "commits", """{"commit":{"authors":{"nodes":[],"totalCount":0},"oid":"abc123"}}""" },
            { "closingIssuesReferences", """{"id":"I_1","number":1,"url":"u","repository":null}""" },
        };

    [Theory]
    [MemberData(nameof(ListNodes))]
    public async Task EveryPageOfAListIsReadAsync(string field, string node)
    {
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                PullRequest(Quoted(field) + ":" + Page(nodes: Repeat(node: node, count: 100), total: 101, next: "c1")),
                PullRequest(Quoted(field) + ":" + Page(nodes: [node], total: 101))
            )
        );

        JsonObject export = await this.ExportPullRequestAsync(upstream, field);

        Assert.Equal(expected: 101, actual: Assert.IsType<JsonArray>(export[field]).Count);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        string page = Assert.IsType<string>(upstream.Requests[1].Body);
        Assert.Contains(
            expectedSubstring: field + "(first:100,after:$after)",
            actualString: page,
            StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "\"after\":\"c1\"", actualString: page, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"number\":275", actualString: page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"totalCount":2,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[{"id":"1"}]}""")]
    [InlineData(
        """{"totalCount":1,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[{"id":"1"},{"id":"2"}]}"""
    )]
    [InlineData("""{"totalCount":-1,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[]}""")]
    [InlineData("""{"totalCount":1,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[null]}""")]
    [InlineData("""{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[]}""")]
    [InlineData("""{"totalCount":0,"nodes":[]}""")]
    [InlineData("""{"totalCount":0,"pageInfo":{"hasNextPage":false,"endCursor":null}}""")]
    [InlineData("""{"totalCount":2,"pageInfo":{"hasNextPage":true,"endCursor":"c1"},"nodes":[{"id":"1"}]}""")]
    [InlineData("null")]
    public async Task AListThatIsNotWholeFailsTheExportAsync(string labels)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"labels\":" + labels)));

        _ = await this.PullRequestIncompleteAsync(upstream, "labels");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a cursor!")]
    public async Task AFullPageWithoutAUsableCursorFailsTheExportAsync(string? cursor)
    {
        string pageInfo = cursor is null ? "null" : Quoted(cursor);
        string labels =
            "{\"totalCount\":101,\"pageInfo\":{\"hasNextPage\":true,\"endCursor\":"
            + pageInfo
            + "},\"nodes\":["
            + string.Join(separator: ',', values: Repeat(node: """{"id":"1"}""", count: 100))
            + "]}";
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"labels\":" + labels)));

        _ = await this.PullRequestIncompleteAsync(upstream, "labels");
    }

    [Fact]
    public async Task ARepeatedCursorFailsTheExportAsync()
    {
        string page = Page(nodes: Repeat(node: """{"id":"1"}""", count: 100), total: 300, next: "c1");
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"labels\":" + page)));

        _ = await this.PullRequestIncompleteAsync(upstream, "labels");

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ATotalThatMovesBetweenPagesFailsTheExportAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                PullRequest(
                    "\"labels\":" + Page(nodes: Repeat(node: """{"id":"1"}""", count: 100), total: 101, next: "c1")
                ),
                PullRequest("\"labels\":" + Page(nodes: ["""{"id":"2"}"""], total: 102))
            )
        );

        _ = await this.PullRequestIncompleteAsync(upstream, "labels");
    }

    [Fact]
    public async Task AMissingPageFailsTheExportAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                PullRequest(
                    "\"labels\":" + Page(nodes: Repeat(node: """{"id":"1"}""", count: 100), total: 101, next: "c1")
                ),
                PullRequest("\"labels\":null")
            )
        );

        _ = await this.PullRequestIncompleteAsync(upstream, "labels");
    }

    [Theory]
    [InlineData("""{"nodes":[{"name":"a"}],"totalCount":2}""")]
    [InlineData("""{"nodes":[null],"totalCount":1}""")]
    [InlineData("""{"totalCount":0}""")]
    [InlineData("null")]
    public async Task ACommitWithAuthorsLeftOutFailsTheExportAsync(string authors)
    {
        string commits = List("{\"commit\":{\"authors\":" + authors + ",\"oid\":\"abc123\"}}");
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"commits\":" + commits)));

        _ = await this.PullRequestIncompleteAsync(upstream, "commits");
    }

    [Fact]
    public async Task EveryPageOfTheHeadCommitsChecksIsReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                PullRequest(
                    "\"statusCheckRollup\":"
                        + Rollup(Page(nodes: Repeat(node: CHECK, count: 100), total: 101, next: "c1"))
                ),
                PullRequest("\"statusCheckRollup\":" + Rollup(Page(nodes: [CHECK], total: 101)))
            )
        );

        JsonObject export = await this.ExportPullRequestAsync(upstream, "statusCheckRollup");

        JsonArray checks = Assert.IsType<JsonArray>(export["statusCheckRollup"]);
        Assert.Equal(expected: 101, actual: checks.Count);
        string page = Assert.IsType<string>(upstream.Requests[1].Body);
        Assert.Contains(
            expectedSubstring: "statusCheckRollup:commits(last:1){nodes{commit{oid statusCheckRollup{contexts(first:100,after:$after)",
            actualString: page,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(
        """{"nodes":[{"commit":{"oid":"def456","statusCheckRollup":{"contexts":{"totalCount":101,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[]}}}}]}"""
    )]
    [InlineData("""{"nodes":[]}""")]
    [InlineData("""{"nodes":[{"commit":{"oid":"abc123","statusCheckRollup":null}}]}""")]
    public async Task AHeadThatMovesWhileTheChecksArePagedFailsTheExportAsync(string secondPage)
    {
        using RecordingHttpMessageHandler upstream = new(
            InTurn(
                PullRequest(
                    "\"statusCheckRollup\":"
                        + Rollup(Page(nodes: Repeat(node: CHECK, count: 100), total: 101, next: "c1"))
                ),
                PullRequest("\"statusCheckRollup\":" + secondPage)
            )
        );

        _ = await this.PullRequestIncompleteAsync(upstream, "statusCheckRollup");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"nodes":null}""")]
    [InlineData(
        """{"nodes":[{"commit":{"oid":"a","statusCheckRollup":null}},{"commit":{"oid":"b","statusCheckRollup":null}}]}"""
    )]
    [InlineData("""{"nodes":[{"commit":null}]}""")]
    [InlineData("""{"nodes":[{"commit":{"oid":null,"statusCheckRollup":null}}]}""")]
    [InlineData("""{"nodes":[{"commit":{"oid":"abc123","statusCheckRollup":{"contexts":null}}}]}""")]
    public async Task HeadCommitChecksThatCannotBeReadFailTheExportAsync(string rollup)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json(PullRequest("\"statusCheckRollup\":" + rollup))
        );

        _ = await this.PullRequestIncompleteAsync(upstream, "statusCheckRollup");
    }

    [Fact]
    public async Task ListsNotAskedForAreNotReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest("\"title\":\"t\"")));

        JsonObject export = await this.ExportPullRequestAsync(upstream, "title");

        Assert.Equal(
            expected: ["title"],
            actual: export.Select(static property => property.Key),
            comparer: StringComparer.Ordinal
        );
        _ = Assert.Single(upstream.Requests);
    }
}
