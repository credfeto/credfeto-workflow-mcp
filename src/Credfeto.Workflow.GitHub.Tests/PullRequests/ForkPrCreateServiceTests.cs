using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class ForkPrCreateServiceTests : ForkPrCreateServiceTestBase
{
    private const string FORK_PR_URL = "https://github.com/credfeto/credfeto-workflow-mcp/pull/94";

    [Fact]
    public async Task AForkHeadOpensADraftPullRequestAsOwnerColonBranchAndPutsItOnTheBoardAsync()
    {
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream);

        Assert.Equal(expected: new PrCreateResponse(Url: new(PR_URL), Created: true, Note: null), actual: response);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        Assert.Equal(expected: ForkUri, actual: upstream.Requests[0].RequestUri);
        Assert.Equal(expected: ForkBranchUri, actual: upstream.Requests[1].RequestUri);
        Assert.Equal(expected: HttpMethod.Post, actual: upstream.Requests[2].Method);
        Assert.Equal(expected: PullsUri, actual: upstream.Requests[2].RequestUri);
        Assert.Equal(
            expected: "{\"title\":\"feat(mcp): add pr create\",\"head\":\"agent:feat/28-pr-create\",\"base\":\"main\",\"body\":\"## Summary\\n\\nCreate a pull request.\",\"draft\":true}",
            actual: upstream.Requests[2].Body
        );
        await this.ReceivedBoardWriteAsync();
    }

    [Fact]
    public async Task AForkHeadMayHaveTheNameOfTheDefaultBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ForkFound(),
                1 => Responses.Json("{\"default_branch\":\"" + HEAD + "\"}"),
                2 => BranchFound(),
                3 => CreatedPullRequest(PR_URL),
                _ => Unexpected(index),
            }
        );

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream, baseBranch: null);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: RepositoryUri, actual: upstream.Requests[1].RequestUri);
        Assert.Contains(
            expectedSubstring: "\"head\":\"agent:" + HEAD + "\",\"base\":\"" + HEAD + "\"",
            actualString: upstream.Requests[3].Body,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AForkHeadMayHaveTheNameOfTheBaseAsync()
    {
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream, baseBranch: HEAD);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
    }

    [Theory]
    [InlineData("{\"full_name\":\"agent/credfeto-workflow-mcp\",\"fork\":false,\"parent\":null}")]
    [InlineData(
        "{\"full_name\":\"agent/credfeto-workflow-mcp\",\"parent\":{\"full_name\":\"credfeto/credfeto-workflow-mcp\"}}"
    )]
    [InlineData(
        "{\"full_name\":\"agent/credfeto-workflow-mcp\",\"fork\":true,\"parent\":{\"full_name\":\"other/credfeto-workflow-mcp\"}}"
    )]
    [InlineData("{\"full_name\":\"agent/credfeto-workflow-mcp\",\"fork\":true,\"parent\":null}")]
    public async Task AHeadRepositoryThatIsNotAForkOfTheRepositoryIsRefusedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(json) : Unexpected(index)
        );

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(
            expected: FORK + " is not a fork of " + REPOSITORY + ", so no pull request was opened",
            actual: exception.Message
        );
        Assert.Single(upstream.Requests);
        await this.DidNotWriteTheBoardAsync();
    }

    [Fact]
    public async Task AForkWhoseParentDiffersOnlyInCaseIsAcceptedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(
                    "{\"full_name\":\""
                        + FORK
                        + "\",\"fork\":true,\"parent\":{\"full_name\":\"Credfeto/Credfeto-Workflow-MCP\"}}"
                ),
                _ => ForkCreateFlow(index),
            }
        );

        PrCreateResponse response = await this.ForkCreateAsync(upstream);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
    }

    [Fact]
    public async Task AMissingHeadRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Status(HttpStatusCode.NotFound) : Unexpected(index)
        );

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(
            expected: "the repository " + FORK + " was not found, or the caller cannot see it",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AFailedHeadRepositoryReadIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Status(HttpStatusCode.InternalServerError) : Unexpected(index)
        );

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(expected: "could not read the repository " + FORK, actual: exception.Message);
    }

    [Fact]
    public async Task AnInvalidForkNameIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0
                ? Responses.Json(
                    "{\"full_name\":\"agent\",\"fork\":true,\"parent\":{\"full_name\":\"" + REPOSITORY + "\"}}"
                )
                : Unexpected(index)
        );

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(expected: "unexpected result for the repository " + FORK, actual: exception.Message);
    }

    [Fact]
    public async Task AHeadMissingFromTheForkIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ForkFound(),
                1 => Responses.Status(HttpStatusCode.NotFound),
                _ => Unexpected(index),
            }
        );

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(
            expected: "the --head was not found in " + FORK + ": push the branch first",
            actual: exception.Message
        );
        Assert.Equal(expected: ForkBranchUri, actual: upstream.Requests[1].RequestUri);
        await this.DidNotWriteTheBoardAsync();
    }

    [Theory]
    [InlineData(FORK)]
    [InlineData("Agent/Credfeto-Workflow-MCP")]
    public async Task AnOpenPullRequestFromTheForkIsReusedAsync(string headRepository)
    {
        this.OpenPullRequests(Entry() with { Flags = ["fork"], HeadRepository = headRepository });
        this.BoardStatus(state: BoardItemState.NOT_ON_BOARD, name: null);
        using RecordingHttpMessageHandler upstream = new(ForkAdoptFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream);

        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.False(condition: response.Created, userMessage: "The existing pull request should be returned");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: HttpMethod.Patch, actual: upstream.Requests[1].Method);
        Assert.Equal(expected: PullRequestUri, actual: upstream.Requests[1].RequestUri);
        await this.ReceivedBoardWriteAsync();
        await this
            .PullRequestList.Received(1)
            .ListAsync(
                repository: REPOSITORY,
                issue: null,
                head: HEAD,
                labels: null,
                closingIssues: false,
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task ASameNamedBranchOfAnotherRepositoryIsNotReusedAsync()
    {
        this.OpenPullRequests(
            Entry(url: FORK_PR_URL, number: 94) with
            {
                Flags = ["fork"],
                HeadRepository = "other/" + NAME,
            },
            Entry(url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/95", number: 95) with
            {
                HeadRepository = REPOSITORY,
            },
            Entry(url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/96", number: 96) with
            {
                Flags = ["fork"],
                HeadRepository = null,
            }
        );
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream);

        Assert.True(condition: response.Created, userMessage: "Only the fork's own pull request may be reused");
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task TwoOpenPullRequestsFromTheForkAreAFailureAsync()
    {
        this.OpenPullRequests(
            Entry() with
            {
                HeadRepository = FORK,
            },
            Entry(url: FORK_PR_URL, number: 94) with
            {
                HeadRepository = FORK,
            }
        );
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? ForkFound() : Unexpected(index));

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(
            expected: "more than one open pull request exists for the --head in " + REPOSITORY,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AFailedCreateReturnsThePullRequestFromTheForkOpenedMeanwhileAsync()
    {
        this.PullRequestList.ListAsync(
                repository: REPOSITORY,
                issue: null,
                head: HEAD,
                labels: null,
                closingIssues: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(
                new PullRequestListResponse(Repository: REPOSITORY, PullRequests: []),
                new PullRequestListResponse(
                    Repository: REPOSITORY,
                    PullRequests: [Entry() with { Flags = ["fork"], HeadRepository = FORK }]
                )
            );
        this.BoardStatus(state: BoardItemState.STATE, name: "Development");
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                2 => Responses.Status(HttpStatusCode.UnprocessableEntity),
                3 => UpdatedPullRequest(draft: true),
                _ => ForkCreateFlow(index),
            }
        );

        PrCreateResponse response = await this.ForkCreateAsync(upstream);

        Assert.False(condition: response.Created, userMessage: "The pull request opened meanwhile should be returned");
        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
    }
}
