using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrCreateServiceForkTests : PrCreateServiceTestBase
{
    private const string FORK_OWNER = "agent";

    private static readonly Uri ForkOpenUri = new(
        GitHubServices.ApiBaseUrl
            + "repos/"
            + REPOSITORY
            + "/pulls?state=open&head=agent:feat%2F28-pr-create&per_page=100"
    );

    private static readonly Uri ForkBranchUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + FORK_OWNER + "/" + NAME + "/branches/" + HEAD
    );

    [Fact]
    public async Task AForkHeadOpensADraftPullRequestOnTheUpstreamAndPutsItOnTheBoardAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => BranchFound(),
                2 => CreatedPullRequest(PR_URL),
                _ => Unexpected(index),
            }
        );

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        Assert.Equal(expected: ForkOpenUri, actual: upstream.Requests[0].RequestUri);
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
    public async Task AForkHeadMayHaveTheSameNameAsTheBaseAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Json("{\"default_branch\":\"" + HEAD + "\"}"),
                2 => BranchFound(),
                3 => CreatedPullRequest(PR_URL),
                _ => Unexpected(index),
            }
        );

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER, baseBranch: null);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Contains(
            expectedSubstring: "\"base\":\"" + HEAD + "\"",
            actualString: upstream.Requests[3].Body,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnOpenPullRequestFromTheForkHeadIsReusedAsync()
    {
        this.BoardStatus(state: BoardItemState.STATE, name: WorkflowStates.DEVELOPMENT);
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(OpenFromFork("agent/" + NAME)) : Unexpected(index)
        );

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER);

        Assert.False(condition: response.Created, userMessage: "The open pull request should be reused");
        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AnOpenPullRequestFromAnotherOwnersBranchIsNotReusedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(OpenFromFork("someone/" + NAME)),
                1 => BranchFound(),
                2 => CreatedPullRequest(PR_URL),
                _ => Unexpected(index),
            }
        );

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
    }

    [Fact]
    public async Task AMissingForkBranchIsReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json("[]") : Responses.Status(HttpStatusCode.NotFound)
        );

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER)
        );

        Assert.Equal(
            expected: "the --head was not found in agent/" + NAME + ": push the branch first",
            actual: exception.Message
        );
        await this.DidNotWriteTheBoardAsync();
    }

    [Fact]
    public async Task AFailedForkPullRequestListIsReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Status(HttpStatusCode.InternalServerError));

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, headOwner: FORK_OWNER)
        );

        Assert.Equal(expected: "could not list the open pull requests of " + REPOSITORY, actual: exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-agent")]
    [InlineData("agent/other")]
    [InlineData("agent:x")]
    public async Task AnInvalidHeadOwnerIsRejectedWithoutRequestAsync(string headOwner)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateAsync(upstream: upstream, headOwner: headOwner)
        );

        Assert.Equal(expected: "headOwner", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(OWNER)]
    [InlineData("CredFeto")]
    public async Task TheRepositoryOwnerAsHeadOwnerIsASameRepositoryHeadAsync(string headOwner)
    {
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, headOwner: headOwner);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: BranchUri, actual: upstream.Requests[0].RequestUri);
        Assert.Contains(
            expectedSubstring: "\"head\":\"" + HEAD + "\"",
            actualString: upstream.Requests[1].Body,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static string OpenFromFork(string headRepository)
    {
        return "[{\"number\":"
            + PR.ToString(CultureInfo.InvariantCulture)
            + ",\"html_url\":\""
            + PR_URL
            + "\",\"head\":{\"ref\":\""
            + HEAD
            + "\",\"repo\":{\"full_name\":\""
            + headRepository
            + "\"}},\"base\":{\"ref\":\"main\",\"repo\":{\"full_name\":\""
            + REPOSITORY
            + "\"}}}]";
    }
}
