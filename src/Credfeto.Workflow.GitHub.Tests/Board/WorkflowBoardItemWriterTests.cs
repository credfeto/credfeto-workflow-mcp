using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Board;

public sealed class WorkflowBoardItemWriterTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string PROJECT_ID = "PVT_a";
    private const string FRESH_PROJECT_ID = "PVT_b";
    private const string CONTENT_ID = "I_kwDOA";
    private const string ITEM_ID = "PVTI_a";
    private const string FRESH_ITEM_ID = "PVTI_b";
    private const string FIELD = "Priority";
    private const int NUMBER = 7;

    private const string ITEM_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/7";

    private const string STALE = "Could not resolve to a node with the global id of 'PVT_a'";

    private static readonly WorkflowProject Project = new(ProjectNodeId: PROJECT_ID, Number: 1, Owner: "credfeto");
    private static readonly WorkflowProject FreshProject = new(
        ProjectNodeId: FRESH_PROJECT_ID,
        Number: 2,
        Owner: "credfeto"
    );

    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IRepositoryProjectCache _cache;
    private readonly ILeakChecker _leakChecker;

    public WorkflowBoardItemWriterTests()
    {
        this._boardResolver = GetSubstitute<IWorkflowBoardResolver>();
        this._cache = GetSubstitute<IRepositoryProjectCache>();
        this._leakChecker = GetSubstitute<ILeakChecker>();

        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(Project, FreshProject);
    }

    [Fact]
    public async Task AnIssueIsAddedAndItsItemIdCachedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => WorkItem(),
                1 => Added(ITEM_ID),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowItemAddResult result = await this.AddAsync(upstream: upstream, pr: null, issue: NUMBER);

        Assert.Equal(expected: new Uri(ITEM_URL), actual: result.ItemUrl);
        Assert.Equal(expected: 1, actual: result.ProjectNumber);
        Assert.Equal(expected: ITEM_ID, actual: result.ItemId);
        Assert.Contains(
            expectedSubstring: "item:issue(number:$n)",
            actualString: Query(upstream: upstream, index: 0),
            comparisonType: StringComparison.Ordinal
        );
        AssertVariable(upstream: upstream, index: 1, name: "p", expected: PROJECT_ID);
        AssertVariable(upstream: upstream, index: 1, name: "c", expected: CONTENT_ID);
        this._cache.Received(1)
            .SetItemId(repository: REPOSITORY, kind: WorkItemKind.ISSUE, number: NUMBER, itemId: ITEM_ID);
    }

    [Fact]
    public async Task APullRequestIsLookedUpAsAPullRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? WorkItem() : Added(ITEM_ID));

        WorkflowItemAddResult result = await this.AddAsync(upstream: upstream, pr: NUMBER, issue: null);

        Assert.Equal(
            expected: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/pull/7"),
            actual: result.ItemUrl
        );
        Assert.Contains(
            expectedSubstring: "item:pullRequest(number:$n)",
            actualString: Query(upstream: upstream, index: 0),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(1, 2)]
    [InlineData(0, null)]
    [InlineData(null, -1)]
    public async Task AnInvalidWorkItemIsRefusedBeforeAnyRequestAsync(int? pr, int? issue)
    {
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.AddAsync(upstream: upstream, pr: pr, issue: issue)
        );

        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnUnknownIssueIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Error(message: "Could not resolve to an Issue with the number of 7.", type: "NOT_FOUND")
        );

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );

        Assert.Equal(expected: ITEM_URL + " was not found, or the caller cannot see it", actual: exception.Message);
    }

    [Fact]
    public async Task AMissingPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("""{"data":{"repository":{"item":null}}}""")
        );

        _ = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.AddAsync(upstream: upstream, pr: NUMBER, issue: null)
        );
    }

    [Fact]
    public async Task AnUnknownRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Error(
                message: "Could not resolve to a Repository with the name 'credfeto/credfeto-workflow-mcp'.",
                type: "NOT_FOUND"
            )
        );

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );

        Assert.Equal(
            expected: "the repository " + REPOSITORY + " was not found, or the caller cannot see it",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AStaleCachedBoardIsResolvedAgainOnceAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => WorkItem(),
                1 => Error(message: STALE, type: "NOT_FOUND"),
                2 => Added(FRESH_ITEM_ID),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowItemAddResult result = await this.AddAsync(upstream: upstream, pr: null, issue: NUMBER);

        Assert.Equal(expected: 2, actual: result.ProjectNumber);
        Assert.Equal(expected: FRESH_ITEM_ID, actual: result.ItemId);
        AssertVariable(upstream: upstream, index: 2, name: "p", expected: FRESH_PROJECT_ID);
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task ABoardStillStaleAfterOneRetryIsReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? WorkItem() : Error(message: STALE, type: "NOT_FOUND")
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );

        Assert.Equal(expected: "could not add " + ITEM_URL + " to the Workflow board", actual: exception.Message);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("FORBIDDEN")]
    [InlineData("INSUFFICIENT_SCOPES")]
    public async Task APermissionFailureIsReportedAsSuchAsync(string type)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? WorkItem() : Error(message: "Resource not accessible by integration", type: type)
        );

        WorkflowBoardPermissionException exception = await Assert.ThrowsAsync<WorkflowBoardPermissionException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );

        Assert.Equal(
            expected: "GitHub refused the caller's token permission to add " + ITEM_URL + " to the Workflow board",
            actual: exception.Message
        );
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AnInvalidAddedItemIdIsAFailedWriteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? WorkItem() : Added("not valid!"));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task AnInvalidContentIdIsAFailedWriteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => WorkItem(id: "bad id"));

        _ = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, pr: null, issue: NUMBER)
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ASingleSelectOptionIsSetByNameOnTheCachedItemAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Fields(),
                1 => Updated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: " priority ",
            value: new(Text: null, Number: null, Option: "high")
        );

        Assert.Equal(expected: FIELD, actual: result.Field);
        Assert.Equal(expected: "High", actual: result.Value);
        Assert.Equal(expected: ITEM_ID, actual: result.ItemId);
        AssertVariable(upstream: upstream, index: 0, name: "p", expected: PROJECT_ID);
        AssertVariable(upstream: upstream, index: 1, name: "i", expected: ITEM_ID);
        AssertVariable(upstream: upstream, index: 1, name: "f", expected: "PVTSSF_p");
        JsonElement value = Variables(upstream: upstream, index: 1).GetProperty("v");
        Assert.Equal(expected: "opt_high", actual: value.GetProperty("singleSelectOptionId").GetString());
        Assert.False(value.TryGetProperty(propertyName: "text", value: out _), userMessage: "only the option is sent");
    }

    [Fact]
    public async Task ATextFieldIsSetAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? Fields() : Updated());

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: "Notes",
            value: new(Text: "some notes", Number: null, Option: null)
        );

        Assert.Equal(expected: "some notes", actual: result.Value);
        JsonElement value = Variables(upstream: upstream, index: 1).GetProperty("v");
        Assert.Equal(expected: "some notes", actual: value.GetProperty("text").GetString());
        Assert.False(value.TryGetProperty(propertyName: "number", value: out _), userMessage: "only the text is sent");
    }

    [Fact]
    public async Task ANumberFieldIsSetAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? Fields() : Updated());

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: "Estimate",
            value: new(Text: null, Number: 2.5, Option: null)
        );

        Assert.Equal(expected: "2.5", actual: result.Value);
        Assert.Equal(
            expected: 2.5,
            actual: Variables(upstream: upstream, index: 1).GetProperty("v").GetProperty("number").GetDouble()
        );
    }

    [Theory]
    [InlineData("Status")]
    [InlineData("status")]
    [InlineData(" STATUS ")]
    [InlineData("Workflow Status")]
    [InlineData("workflow status")]
    public async Task TheStatusFieldIsRefusedBeforeAnyRequestAsync(string field)
    {
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        WorkflowFieldRefusedException exception = await Assert.ThrowsAsync<WorkflowFieldRefusedException>(() =>
            this.SetAsync(upstream: upstream, field: field, value: new(Text: null, Number: null, Option: "Development"))
        );

        Assert.EndsWith(
            expectedEndString: "field holds the workflow status, which this tool never sets; use workflow_status_set",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("approved")]
    [InlineData(" APPROVED ")]
    public async Task TheHumanOnlyStateIsRefusedOnAnyFieldBeforeAnyRequestAsync(string option)
    {
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        WorkflowFieldRefusedException exception = await Assert.ThrowsAsync<WorkflowFieldRefusedException>(() =>
            this.SetAsync(upstream: upstream, field: "Stage", value: new(Text: null, Number: null, Option: option))
        );

        Assert.Equal(expected: "only a human can move an item to Approved, on the board", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("a", 1.0, null)]
    [InlineData("a", null, "b")]
    [InlineData(null, double.NaN, null)]
    [InlineData(null, double.PositiveInfinity, null)]
    [InlineData(null, null, " ")]
    public async Task AnInvalidValueIsRefusedBeforeAnyRequestAsync(string? text, double? number, string? option)
    {
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: text, Number: number, Option: option))
        );

        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnEmptyFieldNameIsRefusedBeforeAnyRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.SetAsync(upstream: upstream, field: " ", value: new(Text: "a", Number: null, Option: null))
        );

        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ARefusedTextIsNeverSentAsync()
    {
        this._leakChecker.CheckValue(subject: LeakSubject.TEXT, value: "leaky")
            .Returns(new LeakRefusal(Subject: LeakSubject.TEXT, Rule: LeakRule.HOST_PATH, LineNumber: null));
        using RecordingHttpMessageHandler upstream = new(_ => throw new InvalidOperationException("no request"));

        WorkflowFieldRefusedException exception = await Assert.ThrowsAsync<WorkflowFieldRefusedException>(() =>
            this.SetAsync(upstream: upstream, field: "Notes", value: new(Text: "leaky", Number: null, Option: null))
        );

        Assert.StartsWith(
            expectedStartString: "the text was refused: ",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "leaky",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnUnknownFieldIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Fields());

        WorkflowFieldNotFoundException exception = await Assert.ThrowsAsync<WorkflowFieldNotFoundException>(() =>
            this.SetAsync(upstream: upstream, field: "Colour", value: new(Text: "red", Number: null, Option: null))
        );

        Assert.Equal(
            expected: "project 1 linked to " + REPOSITORY + " has no field named Colour",
            actual: exception.Message
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AnUnknownOptionIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Fields());

        WorkflowFieldOptionNotFoundException exception = await Assert.ThrowsAsync<WorkflowFieldOptionNotFoundException>(
            () =>
                this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: null, Number: null, Option: "Urgent"))
        );

        Assert.Equal(expected: "the Priority field has no option named Urgent", actual: exception.Message);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AnUnsupportedFieldTypeIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Fields());

        WorkflowFieldRefusedException exception = await Assert.ThrowsAsync<WorkflowFieldRefusedException>(() =>
            this.SetAsync(upstream: upstream, field: "Due", value: new(Text: "tomorrow", Number: null, Option: null))
        );

        Assert.Equal(
            expected: "the Due field is not a text, number or single-select field, so it cannot be set",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("Notes", null, "x")]
    [InlineData("Estimate", "x", null)]
    [InlineData(FIELD, "x", null)]
    public async Task AValueOfTheWrongKindIsRefusedAsync(string field, string? text, string? option)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Fields());

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.SetAsync(upstream: upstream, field: field, value: new(Text: text, Number: null, Option: option))
        );

        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AStaleCachedBoardIsResolvedAgainBeforeTheFieldIsSetAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Error(message: STALE, type: "NOT_FOUND"),
                1 => Fields(),
                2 => Updated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: FIELD,
            value: new(Text: null, Number: null, Option: "High")
        );

        Assert.Equal(expected: 2, actual: result.ProjectNumber);
        AssertVariable(upstream: upstream, index: 1, name: "p", expected: FRESH_PROJECT_ID);
        AssertVariable(upstream: upstream, index: 2, name: "p", expected: FRESH_PROJECT_ID);
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task ADeletedCachedBoardIsResolvedAgainBeforeTheFieldIsSetAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("""{"data":{"node":null}}"""),
                1 => Fields(),
                2 => Updated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: FIELD,
            value: new(Text: null, Number: null, Option: "High")
        );

        Assert.Equal(expected: 2, actual: result.ProjectNumber);
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task ABoardStillMissingAfterOneRetryIsAFailedWriteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("""{"data":{"node":null}}"""));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: null, Number: null, Option: "High"))
        );

        Assert.Equal(expected: "could not set the Priority of " + ITEM_URL, actual: exception.Message);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AStaleCachedItemIsAddedAgainOnceAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Fields(),
                1 => Error(message: "Could not resolve to a node with the global id of 'PVTI_a'", type: "NOT_FOUND"),
                2 => WorkItem(),
                3 => Added(FRESH_ITEM_ID),
                4 => Updated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: FIELD,
            value: new(Text: null, Number: null, Option: "High")
        );

        Assert.Equal(expected: FRESH_ITEM_ID, actual: result.ItemId);
        AssertVariable(upstream: upstream, index: 4, name: "i", expected: FRESH_ITEM_ID);
        this._cache.Received(1).Invalidate(REPOSITORY);
        this._cache.Received(1)
            .SetItemId(repository: REPOSITORY, kind: WorkItemKind.ISSUE, number: NUMBER, itemId: FRESH_ITEM_ID);
    }

    [Fact]
    public async Task AnItemNotOnTheBoardIsAddedBeforeTheFieldIsSetAsync()
    {
        this._cache.GetItemId(repository: REPOSITORY, kind: WorkItemKind.ISSUE, number: NUMBER).Returns((string?)null);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Fields(),
                1 => WorkItem(),
                2 => Added(ITEM_ID),
                3 => Updated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowFieldSetResult result = await this.SetAsync(
            upstream: upstream,
            field: FIELD,
            value: new(Text: null, Number: null, Option: "High")
        );

        Assert.Equal(expected: ITEM_ID, actual: result.ItemId);
        this._cache.DidNotReceive().Invalidate(Arg.Any<string>());
    }

    [Fact]
    public async Task APermissionFailureSettingTheFieldIsReportedAsSuchAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Fields() : Error(message: "Resource not accessible by integration", type: "FORBIDDEN")
        );

        WorkflowBoardPermissionException exception = await Assert.ThrowsAsync<WorkflowBoardPermissionException>(() =>
            this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: null, Number: null, Option: "High"))
        );

        Assert.Equal(
            expected: "GitHub refused the caller's token permission to set the Priority of " + ITEM_URL,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnUnconfirmedUpdateIsAFailedWriteAsync()
    {
        this.CacheItem(ITEM_ID);
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Fields() : Responses.Json("""{"data":{"updateProjectV2ItemFieldValue":null}}""")
        );

        _ = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: null, Number: null, Option: "High"))
        );
    }

    [Theory]
    [InlineData("""{"data":{"node":{"fields":{"nodes":[],"pageInfo":{"hasNextPage":true,"endCursor":"c"}}}}}""")]
    [InlineData("""{"data":{"node":{"fields":null}}}""")]
    [InlineData(
        """{"data":{"node":{"fields":{"nodes":[{"id":"bad id","name":"Priority","dataType":"TEXT"}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}"""
    )]
    public async Task AnIncompleteOrInvalidFieldListIsAFailedWriteAsync(string fields)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(fields));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.SetAsync(upstream: upstream, field: FIELD, value: new(Text: "x", Number: null, Option: null))
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    private void CacheItem(string itemId)
    {
        this._cache.GetItemId(repository: REPOSITORY, kind: WorkItemKind.ISSUE, number: NUMBER).Returns(itemId);
    }

    private async Task<WorkflowItemAddResult> AddAsync(RecordingHttpMessageHandler upstream, int? pr, int? issue)
    {
        return await this.CreateWriter(upstream)
            .AddItemAsync(
                repository: REPOSITORY,
                pullRequest: pr,
                issue: issue,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<WorkflowFieldSetResult> SetAsync(
        RecordingHttpMessageHandler upstream,
        string field,
        WorkflowFieldValue value
    )
    {
        return await this.CreateWriter(upstream)
            .SetFieldAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: NUMBER,
                field: field,
                value: value,
                cancellationToken: this.CancellationToken()
            );
    }

    private WorkflowBoardItemWriter CreateWriter(HttpMessageHandler upstream)
    {
        return new(
            graphQlClient: new GitHubGraphQlClient(
                httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
                options: GitHubOptionsWith(),
                logger: this.GetTypedLogger<GitHubGraphQlClient>()
            ),
            boardResolver: this._boardResolver,
            cache: this._cache,
            leakChecker: this._leakChecker
        );
    }

    private static string Query(RecordingHttpMessageHandler upstream, int index)
    {
        using JsonDocument body = JsonDocument.Parse(upstream.Requests[index].Body ?? string.Empty);

        return body.RootElement.GetProperty("query").GetString() ?? string.Empty;
    }

    private static JsonElement Variables(RecordingHttpMessageHandler upstream, int index)
    {
        using JsonDocument body = JsonDocument.Parse(upstream.Requests[index].Body ?? string.Empty);

        return body.RootElement.GetProperty("variables").Clone();
    }

    private static void AssertVariable(RecordingHttpMessageHandler upstream, int index, string name, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: Variables(upstream: upstream, index: index).GetProperty(name).GetString()
        );
    }

    private static HttpResponseMessage WorkItem(string id = CONTENT_ID)
    {
        return Responses.Json("{\"data\":{\"repository\":{\"item\":{\"id\":\"" + id + "\"}}}}");
    }

    private static HttpResponseMessage Added(string itemId)
    {
        return Responses.Json("{\"data\":{\"addProjectV2ItemById\":{\"item\":{\"id\":\"" + itemId + "\"}}}}");
    }

    private static HttpResponseMessage Updated()
    {
        return Responses.Json("""{"data":{"updateProjectV2ItemFieldValue":{"projectV2Item":{"id":"PVTI_a"}}}}""");
    }

    private static HttpResponseMessage Fields()
    {
        return Responses.Json(
            """
            {"data":{"node":{"fields":{"nodes":[
              {"id":"PVTSSF_s","name":"Status","dataType":"SINGLE_SELECT","options":[{"id":"opt_dev","name":"Development"}]},
              {"id":"PVTSSF_p","name":"Priority","dataType":"SINGLE_SELECT","options":[{"id":"opt_high","name":"High"},{"id":"opt_low","name":"Low"},null]},
              {"id":"PVTF_n","name":"Notes","dataType":"TEXT"},
              {"id":"PVTF_e","name":"Estimate","dataType":"NUMBER"},
              {"id":"PVTF_d","name":"Due","dataType":"DATE"},
              null
            ],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}
            """
        );
    }

    private static HttpResponseMessage Error(string message, string type)
    {
        return Responses.Json(
            "{\"errors\":[{\"type\":\"" + type + "\",\"message\":\"" + message + "\"}],\"data\":null}"
        );
    }
}
