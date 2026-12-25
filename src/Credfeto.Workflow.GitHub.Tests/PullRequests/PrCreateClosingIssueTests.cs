using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrCreateClosingIssueTests : PrCreateServiceTestBase
{
    private const string CLOSING_BODY = BODY + "\n\nCloses #218";
    private const string OTHER_URL = "https://github.com/credfeto/credfeto-workflow-mcp/pull/95";
    private const int OTHER = 95;
    private const string OTHER_HEAD = "feat/218-other";

    private const string REFUSAL = "another open pull request already closes #218 in " + REPOSITORY + ": " + OTHER_URL;

    private static PullRequestListEntry OtherClosing(params ClosingIssueReference[] issues)
    {
        return Closing(Entry(head: OTHER_HEAD, url: OTHER_URL, number: OTHER), issues);
    }

    [Fact]
    public async Task AnotherOpenPullRequestClosingTheSameIssueIsRefusedAsync()
    {
        this.ClosingPullRequests(OtherClosing(new ClosingIssueReference(Repository: REPOSITORY, Number: 218)));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(expected: REFUSAL, actual: exception.Message);
        Assert.Empty(upstream.Requests);
        await this.DidNotWriteTheBoardAsync();
        await this
            .PullRequestList.Received(1)
            .ListAsync(
                repository: REPOSITORY,
                issue: null,
                head: null,
                labels: null,
                closingIssues: true,
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task TheRepositoryOfTheClosedIssueIsMatchedIgnoringCaseAsync()
    {
        this.ClosingPullRequests(
            OtherClosing(new ClosingIssueReference(Repository: "Credfeto/Credfeto-Workflow-MCP", Number: 218))
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(expected: REFUSAL, actual: exception.Message);
    }

    [Fact]
    public async Task AnyIssueTheBodyClosesIsCheckedAsync()
    {
        this.ClosingPullRequests(OtherClosing(new ClosingIssueReference(Repository: REPOSITORY, Number: 300)));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: BODY + "\n\nfixes: #218\nResolved #300")
        );

        Assert.Equal(
            expected: "another open pull request already closes #300 in " + REPOSITORY + ": " + OTHER_URL,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task TheLowestIssueAndThenTheLowestPullRequestIsNamedAsync()
    {
        this.ClosingPullRequests(
            Closing(
                Entry(head: "feat/b", url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/97", number: 97),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 300),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 218)
            ),
            Closing(
                Entry(head: "feat/c", url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/96", number: 96),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 218)
            ),
            Closing(
                Entry(head: "feat/a", url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/94", number: 94),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 300)
            )
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: BODY + "\n\nCloses #300\nCloses #218")
        );

        Assert.Equal(
            expected: "another open pull request already closes #218 in "
                + REPOSITORY
                + ": https://github.com/credfeto/credfeto-workflow-mcp/pull/96",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task APullRequestFromAForkWithTheSameBranchNameIsRefusedAsync()
    {
        this.ClosingPullRequests(
            Closing(
                Entry(url: OTHER_URL, number: OTHER, flags: ["fork"]),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 218)
            )
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(expected: REFUSAL, actual: exception.Message);
    }

    [Fact]
    public async Task AnUnexpectedUrlForTheClosingPullRequestIsReportedAsync()
    {
        this.ClosingPullRequests(
            Closing(
                Entry(
                    head: OTHER_HEAD,
                    url: "https://github.com/credfeto/credfeto-workflow-mcp/issues/95",
                    number: OTHER
                ),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 218)
            )
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(
            expected: "unexpected result for the open pull request closing #218 in " + REPOSITORY,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AMismatchedNumberForTheClosingPullRequestIsReportedAsync()
    {
        this.ClosingPullRequests(
            Closing(
                Entry(head: OTHER_HEAD, url: OTHER_URL, number: 96),
                new ClosingIssueReference(Repository: REPOSITORY, Number: 218)
            )
        );
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        PrCreateFailedException exception = await Assert.ThrowsAsync<PrCreateFailedException>(() =>
            this.CreateAsync(upstream: upstream, body: CLOSING_BODY)
        );

        Assert.Equal(
            expected: "unexpected result for the open pull request closing #218 in " + REPOSITORY,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnExistingPullRequestForTheSameHeadIsReturnedAsync()
    {
        this.OpenPullRequests(Entry());
        this.ClosingPullRequests(Closing(Entry(), new ClosingIssueReference(Repository: REPOSITORY, Number: 218)));
        this.BoardStatus(state: BoardItemState.STATE, name: WorkflowStates.AI_REVIEW);
        using RecordingHttpMessageHandler upstream = new(AdoptDraftFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.False(condition: response.Created, userMessage: "The existing pull request should be returned");
        Assert.Equal(expected: PullRequestUri, actual: Assert.Single(upstream.Requests).RequestUri);
        await this.DidNotListClosingIssuesAsync();
    }

    [Fact]
    public async Task ThePullRequestForTheSameHeadIsNotAConflictAsync()
    {
        this.ClosingPullRequests(Closing(Entry(), new ClosingIssueReference(Repository: REPOSITORY, Number: 218)));
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task NoOtherOpenPullRequestClosingTheIssueIsCreatedAsync()
    {
        // A closed or merged pull request is never listed as open, so the list holds no closing pull request
        this.ClosingPullRequests();
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        await this.ReceivedBoardWriteAsync();
        await this
            .PullRequestList.Received(1)
            .ListAsync(
                repository: REPOSITORY,
                issue: null,
                head: null,
                labels: null,
                closingIssues: true,
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task AnotherPullRequestClosingADifferentIssueIsNotAConflictAsync()
    {
        this.ClosingPullRequests(
            OtherClosing(new ClosingIssueReference(Repository: REPOSITORY, Number: 219)),
            Entry(head: "feat/none", url: "https://github.com/credfeto/credfeto-workflow-mcp/pull/96", number: 96)
        );
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
    }

    [Fact]
    public async Task TheSameIssueNumberInAnotherRepositoryIsNotAConflictAsync()
    {
        this.ClosingPullRequests(OtherClosing(new ClosingIssueReference(Repository: "credfeto/another", Number: 218)));
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: CLOSING_BODY);

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
    }

    [Fact]
    public async Task ABodyClosingNoIssueDoesNotListClosingIssuesAsync()
    {
        this.ClosingPullRequests(OtherClosing(new ClosingIssueReference(Repository: REPOSITORY, Number: 218)));
        using RecordingHttpMessageHandler upstream = new(CreateFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream, body: BODY + "\n\nRelated to #218");

        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        await this.DidNotListClosingIssuesAsync();
    }
}
