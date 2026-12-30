using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Board;

public sealed class WorkflowBoardOperationsTests : GitHubClientTestBase
{
    private const string OWNER = "credfeto";
    private const string REPO = "credfeto-workflow-mcp";
    private const string REPOSITORY = OWNER + "/" + REPO;
    private const string PROJECT_ID = "PVT_a";
    private const string OTHER_PROJECT_ID = "PVT_b";
    private const string ITEM_ID = "PVTI_a";
    private const string NODE_ID = "I_kwDOA";
    private const int NUMBER = 7;

    private const string LIST_FAILED = "could not list the projects of credfeto/credfeto-workflow-mcp";

    private const string REPOSITORY_NOT_FOUND =
        "the repository credfeto/credfeto-workflow-mcp was not found, or the caller cannot see it";

    private const string NO_REQUEST = "no request";

    [Fact]
    public async Task EveryLinkedProjectIsListedWithItsCardsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsPage(
                    nodes:
                    [
                        Project(),
                        Project(
                            id: OTHER_PROJECT_ID,
                            number: 2,
                            title: "Other",
                            closed: "true",
                            resourcePath: "/orgs/funfair/projects/2"
                        ),
                    ]
                ),
                1 => CardsPage(nodes: [Card()]),
                2 => CardsPage(nodes: []),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Equal(expected: REPOSITORY, actual: result.Repository);
        Assert.Equal(expected: 2, actual: result.Projects.Count);

        WorkflowProjectSummary first = result.Projects[0];
        Assert.Equal(expected: PROJECT_ID, actual: first.Id);
        Assert.Equal(expected: 1, actual: first.Number);
        Assert.Equal(expected: "Workflow", actual: first.Title);
        Assert.False(condition: first.Closed, userMessage: "the first project should be open");
        Assert.Equal(expected: OWNER, actual: first.Owner);
        Assert.Equal(
            expected: new WorkflowProjectCard(
                ItemId: ITEM_ID,
                Kind: WorkflowProjectCardKind.Issue,
                Repository: REPOSITORY,
                Number: 5,
                Status: "Development"
            ),
            actual: Assert.Single(first.Cards)
        );

        WorkflowProjectSummary second = result.Projects[1];
        Assert.Equal(expected: OTHER_PROJECT_ID, actual: second.Id);
        Assert.Equal(expected: 2, actual: second.Number);
        Assert.Equal(expected: "Other", actual: second.Title);
        Assert.True(condition: second.Closed, userMessage: "the second project should be closed");
        Assert.Equal(expected: "funfair", actual: second.Owner);
        Assert.Empty(second.Cards);

        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertProjectsRequest(upstream: upstream, index: 0, after: null);
        AssertCardsRequest(upstream: upstream, index: 1, project: PROJECT_ID, cursor: null);
        AssertCardsRequest(upstream: upstream, index: 2, project: OTHER_PROJECT_ID, cursor: null);
    }

    [Fact]
    public async Task NoLinkedProjectsIsAnEmptyListAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsPage(nodes: []));

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Empty(result.Projects);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task MissingAndNullNodesAreSkippedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsPage(nodes: ["null", Project()]),
                1 => CardsPage(nodes: ["null", Card()]),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        WorkflowProjectSummary project = Assert.Single(result.Projects);
        _ = Assert.Single(project.Cards);
    }

    [Fact]
    public async Task NullNodeListsAreEmptyAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(
                    "{\"data\":{\"repository\":{\"projectsV2\":{\"nodes\":null,\"pageInfo\":"
                        + PageInfo(hasNextPage: false, endCursor: null)
                        + "}}}}"
                ),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Empty(result.Projects);
    }

    [Fact]
    public async Task NullCardListIsEmptyAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsPage(nodes: [Project()]),
                1 => Responses.Json(
                    "{\"data\":{\"node\":{\"items\":{\"nodes\":null,\"pageInfo\":"
                        + PageInfo(hasNextPage: false, endCursor: null)
                        + "}}}}"
                ),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Empty(Assert.Single(result.Projects).Cards);
    }

    [Fact]
    public async Task EveryProjectPageIsReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                // Every project page is read before the cards of any project
                0 => ProjectsPage(nodes: [Project()], hasNextPage: true, endCursor: "projects-1"),
                1 => ProjectsPage(nodes: [Project(id: OTHER_PROJECT_ID, number: 2)]),
                2 => CardsPage(nodes: []),
                3 => CardsPage(nodes: []),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Equal(
            expected: [PROJECT_ID, OTHER_PROJECT_ID],
            actual: result.Projects.Select(static p => p.Id),
            comparer: StringComparer.Ordinal
        );
        AssertProjectsRequest(upstream: upstream, index: 0, after: null);
        AssertProjectsRequest(upstream: upstream, index: 1, after: "projects-1");
        AssertCardsRequest(upstream: upstream, index: 2, project: PROJECT_ID, cursor: null);
        AssertCardsRequest(upstream: upstream, index: 3, project: OTHER_PROJECT_ID, cursor: null);
    }

    [Fact]
    public async Task EveryCardPageIsReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsPage(nodes: [Project()]),
                1 => CardsPage(nodes: [Card(id: "PVTI_1")], hasNextPage: true, endCursor: "cards-1"),
                2 => CardsPage(nodes: [Card(id: "PVTI_2")]),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Equal(
            expected: ["PVTI_1", "PVTI_2"],
            actual: Assert.Single(result.Projects).Cards.Select(static c => c.ItemId),
            comparer: StringComparer.Ordinal
        );
        AssertCardsRequest(upstream: upstream, index: 1, project: PROJECT_ID, cursor: null);
        AssertCardsRequest(upstream: upstream, index: 2, project: PROJECT_ID, cursor: "cards-1");
    }

    [Fact]
    public async Task ExactlyTheProjectPageCapIsReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index < 99 ? ProjectsPage(nodes: [], hasNextPage: true, endCursor: Cursor(index)) : ProjectsPage(nodes: [])
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Empty(result.Projects);
        Assert.Equal(expected: 100, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task OverTheProjectPageCapIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            ProjectsPage(nodes: [], hasNextPage: true, endCursor: Cursor(index))
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message);
        AssertIncomplete(exception);
        Assert.Equal(expected: 100, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AMissingProjectCursorIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            ProjectsPage(nodes: [], hasNextPage: true, endCursor: null)
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        AssertIncomplete(exception);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ARepeatedProjectCursorIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            ProjectsPage(nodes: [], hasNextPage: true, endCursor: "same")
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        AssertIncomplete(exception);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ARepeatedCardCursorIsIncompleteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project()]) : CardsPage(nodes: [], hasNextPage: true, endCursor: "same")
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        AssertIncomplete(exception);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("{\"data\":{\"repository\":{\"projectsV2\":null}}}")]
    [InlineData("{\"data\":{\"repository\":{\"projectsV2\":{\"nodes\":[],\"pageInfo\":null}}}}")]
    public async Task AnIncompleteProjectPageIsFailedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(json));

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        AssertIncomplete(exception);
    }

    [Theory]
    [InlineData("{\"data\":{\"node\":null}}")]
    [InlineData("{\"data\":{\"node\":{\"items\":null}}}")]
    [InlineData("{\"data\":{\"node\":{\"items\":{\"nodes\":[],\"pageInfo\":null}}}}")]
    public async Task AnIncompleteCardPageIsFailedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project()]) : Responses.Json(json)
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        AssertIncomplete(exception);
    }

    [Fact]
    public async Task ANullRepositoryIsNotFoundWhenListingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("{\"data\":{\"repository\":null}}"));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.ListAsync(upstream)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task AnUnresolvedRepositoryIsNotFoundWhenListingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => RepositoryError());

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.ListAsync(upstream)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AnotherGraphQlErrorIsFailedWhenListingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => OtherError());

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task HttpFailureIsFailedWhenListingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task AnUnreadableResponseIsFailedWhenListingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Html("<html></html>"));

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Theory]
    [InlineData("null", "1", "\"/users/credfeto/projects/1\"")]
    [InlineData("\"not a node id\"", "1", "\"/users/credfeto/projects/1\"")]
    [InlineData("\"PVT_a\"", "null", "\"/users/credfeto/projects/1\"")]
    [InlineData("\"PVT_a\"", "1", "null")]
    [InlineData("\"PVT_a\"", "1", "\"/somewhere/else\"")]
    public async Task AnInvalidProjectIsRefusedWithoutReadingItsCardsAsync(string id, string number, string path)
    {
        string node =
            "{\"id\":"
            + id
            + ",\"number\":"
            + number
            + ",\"title\":\"Workflow\",\"closed\":false,\"resourcePath\":"
            + path
            + "}";
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsPage(nodes: [node]));

        _ = await Assert.ThrowsAsync<WorkflowBoardInvalidException>(() => this.ListAsync(upstream));

        _ = Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    public async Task AProjectWithoutATitleIsFailedAsync(string title)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project(title: title, rawTitle: true)]) : CardsPage(nodes: [])
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        Assert.Equal(
            expected: "GitHub returned a project without a title",
            actual: Assert.IsType<GitHubInvalidResponseException>(exception.InnerException).Message
        );
    }

    [Fact]
    public async Task AProjectWithoutItsClosedFlagIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project(closed: "null")]) : CardsPage(nodes: [])
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        Assert.Equal(
            expected: "GitHub returned a project without its closed flag",
            actual: Assert.IsType<GitHubInvalidResponseException>(exception.InnerException).Message
        );
    }

    [Fact]
    public async Task AProjectTitleIsKeptOnOneLineAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project(title: "a\\nb")]) : CardsPage(nodes: [])
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        Assert.Equal(expected: "a b", actual: Assert.Single(result.Projects).Title);
    }

    [Theory]
    [InlineData("ISSUE", WorkflowProjectCardKind.Issue)]
    [InlineData("PULL_REQUEST", WorkflowProjectCardKind.PullRequest)]
    [InlineData("DRAFT_ISSUE", WorkflowProjectCardKind.DraftIssue)]
    [InlineData("REDACTED", WorkflowProjectCardKind.Redacted)]
    public async Task EachCardTypeIsMappedAsync(string type, WorkflowProjectCardKind expected)
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(Card(type: "\"" + type + "\""));

        Assert.Equal(expected: expected, actual: card.Kind);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"issue\"")]
    [InlineData("\"SOMETHING_NEW\"")]
    public async Task AnUnknownCardTypeIsFailedAsync(string type)
    {
        GitHubInvalidResponseException exception = await this.ReadInvalidCardAsync(Card(type: type));

        Assert.Equal(expected: "GitHub returned a project card of an unknown type", actual: exception.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"not a node id\"")]
    [InlineData("\"PVTI_a\\n\"")]
    public async Task ACardWithoutAValidIdIsFailedAsync(string id)
    {
        GitHubInvalidResponseException exception = await this.ReadInvalidCardAsync(Card(id: id, rawId: true));

        Assert.Equal(expected: "GitHub returned a project card without a valid id", actual: exception.Message);
    }

    [Fact]
    public async Task ADraftCardHasNoRepositoryNumberOrStatusAsync()
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(type: "\"DRAFT_ISSUE\"", content: "{}", status: "{}")
        );

        Assert.Equal(
            expected: new WorkflowProjectCard(
                ItemId: ITEM_ID,
                Kind: WorkflowProjectCardKind.DraftIssue,
                Repository: null,
                Number: null,
                Status: null
            ),
            actual: card
        );
    }

    [Fact]
    public async Task ACardWithoutContentOrStatusHasNoRepositoryNumberOrStatusAsync()
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(type: "\"REDACTED\"", content: "null", status: "null")
        );

        Assert.Null(card.Repository);
        Assert.Null(card.Number);
        Assert.Null(card.Status);
    }

    [Fact]
    public async Task EmptyCardTextIsLeftOutAsync()
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(content: "{\"number\":5,\"repository\":{\"nameWithOwner\":\"\"}}", status: "{\"name\":\"\"}")
        );

        Assert.Null(card.Repository);
        Assert.Null(card.Status);
        Assert.Equal(expected: 5, actual: card.Number);
    }

    [Fact]
    public async Task CardTextIsKeptOnOneLineAsync()
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(
                content: "{\"number\":5,\"repository\":{\"nameWithOwner\":\"a\\u0001b\"}}",
                status: "{\"name\":\"c\\nd\"}"
            )
        );

        Assert.Equal(expected: "a b", actual: card.Repository);
        Assert.Equal(expected: "c d", actual: card.Status);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("null")]
    public async Task ACardNumberThatIsNotAboveZeroIsLeftOutAsync(string number)
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(content: "{\"number\":" + number + ",\"repository\":{\"nameWithOwner\":\"" + REPOSITORY + "\"}}")
        );

        Assert.Null(card.Number);
        Assert.Equal(expected: REPOSITORY, actual: card.Repository);
    }

    [Fact]
    public async Task ACardNumberOfOneIsKeptAsync()
    {
        WorkflowProjectCard card = await this.ReadSingleCardAsync(
            Card(content: "{\"number\":1,\"repository\":{\"nameWithOwner\":\"" + REPOSITORY + "\"}}")
        );

        Assert.Equal(expected: 1, actual: card.Number);
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    [InlineData("credfeto/a/b")]
    public async Task AnInvalidRepositoryIsRejectedWithoutListingAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => throw new InvalidOperationException(NO_REQUEST));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ListAsync(upstream: upstream, repository: repository)
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnIssueNodeIdIsReadWithTheIssueQueryAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => WorkItem(NODE_ID));

        WorkflowNodeIdResult result = await this.NodeIdAsync(upstream: upstream, issue: NUMBER);

        Assert.Equal(
            expected: new WorkflowNodeIdResult(
                Repository: REPOSITORY,
                Kind: WorkflowNodeKind.Issue,
                Number: NUMBER,
                NodeId: NODE_ID
            ),
            actual: result
        );
        AssertWorkItemRequest(
            upstream: upstream,
            query: "query($o:String!,$r:String!,$n:Int!){repository(owner:$o,name:$r){item:issue(number:$n){id}}}"
        );
    }

    [Fact]
    public async Task APullRequestNodeIdIsReadWithThePullRequestQueryAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => WorkItem("PR_kwDOA"));

        WorkflowNodeIdResult result = await this.NodeIdAsync(upstream: upstream, pr: NUMBER);

        Assert.Equal(
            expected: new WorkflowNodeIdResult(
                Repository: REPOSITORY,
                Kind: WorkflowNodeKind.PullRequest,
                Number: NUMBER,
                NodeId: "PR_kwDOA"
            ),
            actual: result
        );
        AssertWorkItemRequest(
            upstream: upstream,
            query: "query($o:String!,$r:String!,$n:Int!){repository(owner:$o,name:$r){item:pullRequest(number:$n){id}}}"
        );
    }

    [Fact]
    public async Task AProjectNodeIdIsFoundAmongTheLinkedProjectsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsPage(nodes: [Project()], hasNextPage: true, endCursor: "projects-1"),
                1 => ProjectsPage(nodes: [Project(id: OTHER_PROJECT_ID, number: 2)]),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowNodeIdResult result = await this.NodeIdAsync(upstream: upstream, project: 2);

        Assert.Equal(
            expected: new WorkflowNodeIdResult(
                Repository: REPOSITORY,
                Kind: WorkflowNodeKind.Project,
                Number: 2,
                NodeId: OTHER_PROJECT_ID
            ),
            actual: result
        );
        AssertProjectsRequest(upstream: upstream, index: 0, after: null);
        AssertProjectsRequest(upstream: upstream, index: 1, after: "projects-1");
    }

    [Fact]
    public async Task AProjectThatIsNotLinkedIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsPage(nodes: [Project()]));

        WorkflowProjectNotFoundException exception = await Assert.ThrowsAsync<WorkflowProjectNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, project: 9)
        );

        Assert.Equal(
            expected: "project 9 linked to credfeto/credfeto-workflow-mcp was not found, or the caller cannot see it",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task ALinkedProjectWithAnInvalidIdIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsPage(nodes: [Project(id: "not a node id")]));

        WorkflowNodeIdFailedException exception = await Assert.ThrowsAsync<WorkflowNodeIdFailedException>(() =>
            this.NodeIdAsync(upstream: upstream, project: 1)
        );

        Assert.Equal(
            expected: "could not look up the node id of project 1 linked to credfeto/credfeto-workflow-mcp",
            actual: exception.Message
        );
        Assert.Equal(
            expected: "GitHub returned an invalid node id",
            actual: Assert.IsType<GitHubInvalidResponseException>(exception.InnerException).Message
        );
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"not a node id\"")]
    public async Task AnInvalidWorkItemNodeIdIsFailedAsync(string id)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"item\":{\"id\":" + id + "}}}}")
        );

        WorkflowNodeIdFailedException exception = await Assert.ThrowsAsync<WorkflowNodeIdFailedException>(() =>
            this.NodeIdAsync(upstream: upstream, issue: NUMBER)
        );

        Assert.Equal(
            expected: "could not look up the node id of the issue credfeto/credfeto-workflow-mcp#7",
            actual: exception.Message
        );
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task AMissingIssueIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"item\":null}}}")
        );

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, issue: NUMBER)
        );

        Assert.Equal(
            expected: "the issue credfeto/credfeto-workflow-mcp#7 was not found, or the caller cannot see it",
            actual: exception.Message
        );
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task AMissingPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"item\":null}}}")
        );

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, pr: NUMBER)
        );

        Assert.Equal(
            expected: "the pull request credfeto/credfeto-workflow-mcp#7 was not found, or the caller cannot see it",
            actual: exception.Message
        );
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task AnUnresolvedIssueIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            ItemError("Could not resolve to an Issue with the number of 7.")
        );

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, issue: NUMBER)
        );

        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AnUnresolvedPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            ItemError("Could not resolve to a PullRequest with the number of 7.")
        );

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, pr: NUMBER)
        );

        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task ANullRepositoryIsNotFoundWhenLookingUpAWorkItemAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("{\"data\":{\"repository\":null}}"));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, pr: NUMBER)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task ANullRepositoryIsNotFoundWhenLookingUpAProjectAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("{\"data\":{\"repository\":null}}"));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, project: 1)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
    }

    [Fact]
    public async Task AnUnresolvedRepositoryIsNotFoundWhenLookingUpANodeIdAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => RepositoryError());

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.NodeIdAsync(upstream: upstream, issue: NUMBER)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AnotherGraphQlErrorIsFailedWhenLookingUpANodeIdAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => OtherError());

        WorkflowNodeIdFailedException exception = await Assert.ThrowsAsync<WorkflowNodeIdFailedException>(() =>
            this.NodeIdAsync(upstream: upstream, pr: NUMBER)
        );

        Assert.Equal(
            expected: "could not look up the node id of the pull request credfeto/credfeto-workflow-mcp#7",
            actual: exception.Message
        );
        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task HttpFailureIsFailedWhenLookingUpANodeIdAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        WorkflowNodeIdFailedException exception = await Assert.ThrowsAsync<WorkflowNodeIdFailedException>(() =>
            this.NodeIdAsync(upstream: upstream, issue: NUMBER)
        );

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("", 7, null, null, "repository", null)]
    [InlineData(REPOSITORY, null, null, null, "issue", "exactly one of issue, pr or project must be given")]
    [InlineData(REPOSITORY, 7, 8, null, "issue", "exactly one of issue, pr or project must be given")]
    [InlineData(REPOSITORY, 7, null, 1, "issue", "exactly one of issue, pr or project must be given")]
    [InlineData(REPOSITORY, null, 8, 1, "issue", "exactly one of issue, pr or project must be given")]
    [InlineData(REPOSITORY, 7, 8, 1, "issue", "exactly one of issue, pr or project must be given")]
    [InlineData(REPOSITORY, 0, null, null, "issue", "must be above 0")]
    [InlineData(REPOSITORY, -1, null, null, "issue", "must be above 0")]
    [InlineData(REPOSITORY, null, 0, null, "pr", "must be above 0")]
    [InlineData(REPOSITORY, null, -1, null, "pr", "must be above 0")]
    [InlineData(REPOSITORY, null, null, 0, "project", "must be above 0")]
    [InlineData(REPOSITORY, null, null, -1, "project", "must be above 0")]
    public async Task InvalidNodeIdInputIsRejectedWithoutRequestAsync(
        string repository,
        int? issue,
        int? pr,
        int? project,
        string parameter,
        string? rule
    )
    {
        using RecordingHttpMessageHandler upstream = new(static _ => throw new InvalidOperationException(NO_REQUEST));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.NodeIdAsync(upstream: upstream, repository: repository, issue: issue, pr: pr, project: project)
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);

        if (rule is not null)
        {
            Assert.Equal(expected: rule, actual: exception.Rule);
        }

        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhetherProjectsIsEnabledIsReadAsync(bool enabled)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"hasProjectsEnabled\":" + (enabled ? "true" : "false") + "}}}")
        );

        RepoProjectsStatusResult result = await this.ProjectsStatusAsync(upstream);

        Assert.Equal(expected: new RepoProjectsStatusResult(Repository: REPOSITORY, Enabled: enabled), actual: result);

        RecordedRequest request = Assert.Single(upstream.Requests);
        using JsonDocument body = JsonDocument.Parse(request.Body ?? string.Empty);
        Assert.Equal(
            expected: "query($o:String!,$r:String!){repository(owner:$o,name:$r){hasProjectsEnabled}}",
            actual: body.RootElement.GetProperty("query").GetString()
        );
        JsonElement variables = body.RootElement.GetProperty("variables");
        Assert.Equal(expected: OWNER, actual: variables.GetProperty("o").GetString());
        Assert.Equal(expected: REPO, actual: variables.GetProperty("r").GetString());
    }

    [Fact]
    public async Task AMissingProjectsSettingIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"hasProjectsEnabled\":null}}}")
        );

        RepoProjectsStatusFailedException exception = await Assert.ThrowsAsync<RepoProjectsStatusFailedException>(() =>
            this.ProjectsStatusAsync(upstream)
        );

        Assert.Equal(
            expected: "could not read whether Projects is enabled on credfeto/credfeto-workflow-mcp",
            actual: exception.Message
        );
        Assert.Equal(
            expected: "GitHub returned a repository without its Projects setting",
            actual: Assert.IsType<GitHubInvalidResponseException>(exception.InnerException).Message
        );
    }

    [Fact]
    public async Task ANullRepositoryIsNotFoundWhenReadingTheProjectsSettingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("{\"data\":{\"repository\":null}}"));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.ProjectsStatusAsync(upstream)
        );

        Assert.Equal(expected: REPOSITORY_NOT_FOUND, actual: exception.Message);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task AnUnresolvedRepositoryIsNotFoundWhenReadingTheProjectsSettingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => RepositoryError());

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.ProjectsStatusAsync(upstream)
        );

        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task AnotherGraphQlErrorIsFailedWhenReadingTheProjectsSettingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => OtherError());

        RepoProjectsStatusFailedException exception = await Assert.ThrowsAsync<RepoProjectsStatusFailedException>(() =>
            this.ProjectsStatusAsync(upstream)
        );

        _ = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
    }

    [Fact]
    public async Task HttpFailureIsFailedWhenReadingTheProjectsSettingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        RepoProjectsStatusFailedException exception = await Assert.ThrowsAsync<RepoProjectsStatusFailedException>(() =>
            this.ProjectsStatusAsync(upstream)
        );

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    public async Task AnInvalidRepositoryIsRejectedWithoutReadingTheProjectsSettingAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => throw new InvalidOperationException(NO_REQUEST));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ProjectsStatusAsync(upstream: upstream, repository: repository)
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private async Task<WorkflowProjectCard> ReadSingleCardAsync(string card)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project()]) : CardsPage(nodes: [card])
        );

        WorkflowProjectList result = await this.ListAsync(upstream);

        return Assert.Single(Assert.Single(result.Projects).Cards);
    }

    private async Task<GitHubInvalidResponseException> ReadInvalidCardAsync(string card)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsPage(nodes: [Project()]) : CardsPage(nodes: [card])
        );

        WorkflowProjectListFailedException exception = await Assert.ThrowsAsync<WorkflowProjectListFailedException>(
            () =>
                this.ListAsync(upstream)
        );

        return Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    private async Task<WorkflowProjectList> ListAsync(HttpMessageHandler upstream, string repository = REPOSITORY)
    {
        return await this.CreateOperations(upstream)
            .ListProjectsAsync(repository: repository, cancellationToken: this.CancellationToken());
    }

    private async Task<WorkflowNodeIdResult> NodeIdAsync(
        HttpMessageHandler upstream,
        string repository = REPOSITORY,
        int? issue = null,
        int? pr = null,
        int? project = null
    )
    {
        return await this.CreateOperations(upstream)
            .NodeIdAsync(
                repository: repository,
                issue: issue,
                pr: pr,
                project: project,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<RepoProjectsStatusResult> ProjectsStatusAsync(
        HttpMessageHandler upstream,
        string repository = REPOSITORY
    )
    {
        return await this.CreateOperations(upstream)
            .ProjectsStatusAsync(repository: repository, cancellationToken: this.CancellationToken());
    }

    private WorkflowBoardOperations CreateOperations(HttpMessageHandler upstream)
    {
        return new(
            new GitHubGraphQlClient(
                httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
                options: GitHubOptionsWith(),
                logger: this.GetTypedLogger<GitHubGraphQlClient>()
            )
        );
    }

    private static void AssertIncomplete(Exception exception)
    {
        Assert.Equal(
            expected: "GitHub returned an incomplete list of projects or cards",
            actual: Assert.IsType<GitHubInvalidResponseException>(exception.InnerException).Message
        );
    }

    private static void AssertProjectsRequest(RecordingHttpMessageHandler upstream, int index, string? after)
    {
        using JsonDocument body = JsonDocument.Parse(upstream.Requests[index].Body ?? string.Empty);
        Assert.Equal(
            expected: "query($owner:String!,$name:String!,$after:String){ repository(owner:$owner,name:$name){ projectsV2(first: 100, after:$after){ nodes{ id number title closed resourcePath } pageInfo{ hasNextPage endCursor } } } }",
            actual: body.RootElement.GetProperty("query").GetString()
        );

        JsonElement variables = body.RootElement.GetProperty("variables");
        Assert.Equal(expected: OWNER, actual: variables.GetProperty("owner").GetString());
        Assert.Equal(expected: REPO, actual: variables.GetProperty("name").GetString());
        Assert.Equal(expected: after, actual: OptionalString(variables: variables, name: "after"));
    }

    private static void AssertCardsRequest(
        RecordingHttpMessageHandler upstream,
        int index,
        string project,
        string? cursor
    )
    {
        using JsonDocument body = JsonDocument.Parse(upstream.Requests[index].Body ?? string.Empty);
        string? query = body.RootElement.GetProperty("query").GetString();
        Assert.Contains(
            expectedSubstring: "items(first:100,after:$c)",
            actualString: query,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "nodes{id type content",
            actualString: query,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "status:fieldValueByName(name:\"Status\")",
            actualString: query,
            comparisonType: StringComparison.Ordinal
        );

        JsonElement variables = body.RootElement.GetProperty("variables");
        Assert.Equal(expected: project, actual: variables.GetProperty("project").GetString());
        Assert.Equal(expected: cursor, actual: OptionalString(variables: variables, name: "c"));
    }

    private static void AssertWorkItemRequest(RecordingHttpMessageHandler upstream, string query)
    {
        RecordedRequest request = Assert.Single(upstream.Requests);
        using JsonDocument body = JsonDocument.Parse(request.Body ?? string.Empty);
        Assert.Equal(expected: query, actual: body.RootElement.GetProperty("query").GetString());

        JsonElement variables = body.RootElement.GetProperty("variables");
        Assert.Equal(expected: OWNER, actual: variables.GetProperty("o").GetString());
        Assert.Equal(expected: REPO, actual: variables.GetProperty("r").GetString());
        Assert.Equal(expected: NUMBER, actual: variables.GetProperty("n").GetInt32());
    }

    private static string? OptionalString(JsonElement variables, string name)
    {
        return variables.TryGetProperty(propertyName: name, value: out JsonElement value) ? value.GetString() : null;
    }

    private static HttpResponseMessage ProjectsPage(string[] nodes, bool hasNextPage = false, string? endCursor = null)
    {
        return Responses.Json(
            "{\"data\":{\"repository\":{\"projectsV2\":{\"nodes\":["
                + string.Join(separator: ',', value: nodes)
                + "],\"pageInfo\":"
                + PageInfo(hasNextPage: hasNextPage, endCursor: endCursor)
                + "}}}}"
        );
    }

    private static HttpResponseMessage CardsPage(string[] nodes, bool hasNextPage = false, string? endCursor = null)
    {
        return Responses.Json(
            "{\"data\":{\"node\":{\"items\":{\"nodes\":["
                + string.Join(separator: ',', value: nodes)
                + "],\"pageInfo\":"
                + PageInfo(hasNextPage: hasNextPage, endCursor: endCursor)
                + "}}}}"
        );
    }

    private static HttpResponseMessage WorkItem(string id)
    {
        return Responses.Json("{\"data\":{\"repository\":{\"item\":{\"id\":\"" + id + "\"}}}}");
    }

    private static HttpResponseMessage RepositoryError()
    {
        return Responses.Json(
            "{\"errors\":[{\"message\":\"Could not resolve to a Repository with the name 'credfeto/credfeto-workflow-mcp'.\"}],\"data\":{\"repository\":null}}"
        );
    }

    private static HttpResponseMessage ItemError(string error)
    {
        return Responses.Json(
            "{\"errors\":[{\"message\":\"" + error + "\"}],\"data\":{\"repository\":{\"item\":null}}}"
        );
    }

    private static HttpResponseMessage OtherError()
    {
        return Responses.Json("""{"errors":[{"message":"Something went wrong"}],"data":null}""");
    }

    private static string PageInfo(bool hasNextPage, string? endCursor)
    {
        return "{\"hasNextPage\":"
            + (hasNextPage ? "true" : "false")
            + ",\"endCursor\":"
            + (endCursor is null ? "null" : "\"" + endCursor + "\"")
            + "}";
    }

    private static string Cursor(int index)
    {
        return "cursor-" + index.ToString(CultureInfo.InvariantCulture);
    }

    // Values are written raw so tests can pass JSON escapes such as \n through to the reader
    private static string Project(
        string id = PROJECT_ID,
        int number = 1,
        string title = "Workflow",
        bool rawTitle = false,
        string closed = "false",
        string resourcePath = "/users/credfeto/projects/1"
    )
    {
        return "{\"id\":\""
            + id
            + "\",\"number\":"
            + number.ToString(CultureInfo.InvariantCulture)
            + ",\"title\":"
            + (rawTitle ? title : "\"" + title + "\"")
            + ",\"closed\":"
            + closed
            + ",\"resourcePath\":\""
            + resourcePath
            + "\"}";
    }

    private static string Card(
        string id = ITEM_ID,
        bool rawId = false,
        string type = "\"ISSUE\"",
        string content = "{\"number\":5,\"repository\":{\"nameWithOwner\":\"" + REPOSITORY + "\"}}",
        string status = "{\"name\":\"Development\"}"
    )
    {
        return "{\"id\":"
            + (rawId ? id : "\"" + id + "\"")
            + ",\"type\":"
            + type
            + ",\"content\":"
            + content
            + ",\"status\":"
            + status
            + "}";
    }
}
