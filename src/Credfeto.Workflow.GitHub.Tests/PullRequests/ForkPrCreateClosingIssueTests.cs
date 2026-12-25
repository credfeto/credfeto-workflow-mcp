using System;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class ForkPrCreateClosingIssueTests : ForkPrCreateServiceTestBase
{
    private const string CLOSING_BODY = BODY + "\n\nFixes #218";
    private const string OTHER_URL = "https://github.com/credfeto/credfeto-workflow-mcp/pull/95";
    private const int OTHER = 95;

    private static readonly ClosingIssueReference Issue = new(Repository: REPOSITORY, Number: 218);

    private static PullRequestListEntry ForkEntry(string url = PR_URL, int number = PR)
    {
        return Entry(url: url, number: number, flags: ["fork"]) with { HeadRepository = FORK };
    }

    [Fact]
    public async Task AnotherOpenPullRequestClosingTheSameIssueIsRefusedAfterOnlyTheForkReadAsync()
    {
        this.ClosingPullRequests(Closing(Entry(head: "feat/218-other", url: OTHER_URL, number: OTHER), Issue));
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(
            expected: "another open pull request already closes #218 in " + REPOSITORY + ": " + OTHER_URL,
            actual: exception.Message
        );
        Assert.Single(upstream.Requests);
        Assert.Equal(expected: ForkUri, actual: upstream.Requests[0].RequestUri);
        await this.DidNotWriteTheBoardAsync();
    }

    [Fact]
    public async Task ABranchInTheRepositoryWithTheSameNameIsADifferentHeadAsync()
    {
        this.ClosingPullRequests(Closing(Entry(url: OTHER_URL, number: OTHER), Issue));
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.ForkCreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(
            expected: "another open pull request already closes #218 in " + REPOSITORY + ": " + OTHER_URL,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnExistingPullRequestFromTheForkBranchIsReturnedAsync()
    {
        this.OpenPullRequests(ForkEntry());
        this.ClosingPullRequests(Closing(ForkEntry(), Issue));
        this.BoardStatus(state: BoardItemState.STATE, name: WorkflowStates.AI_REVIEW);
        using RecordingHttpMessageHandler upstream = new(ForkAdoptFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.False(condition: response.Created, userMessage: "The existing pull request should be returned");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        await this.DidNotListClosingIssuesAsync();
    }

    [Fact]
    public async Task ThePullRequestFromTheForkBranchIsNotAConflictAsync()
    {
        this.ClosingPullRequests(Closing(ForkEntry(), Issue));
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task NoOtherOpenPullRequestClosingTheIssueIsCreatedAsync()
    {
        // A closed or merged pull request is never listed as open, so the list holds no closing pull request
        this.ClosingPullRequests();
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }
}
