using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrCreateServiceBoardTokenTests : PrCreateServiceTestBase
{
    private const string NODE_ID = "PR_kwDOABCDEF";

    private const string NOTE =
        "the caller's token could not put the pull request on the Workflow board, so the server's board token added it as Not Started";

    [Fact]
    public async Task ACallerWhoCanSeeTheBoardNeverUsesTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream);

        Assert.Null(response.Note);
        await this.ReceivedBoardWriteAsync();
        await this.DidNotUseTheBoardTokenAsync();
    }

    [Fact]
    public async Task ABoardTheCallerCannotSeeIsCheckedAndWrittenWithTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream);

        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: NOTE, actual: response.Note);
        await this
            .BoardFallbackWriter.Received(1)
            .CheckNotStartedAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>());
        await this.ReceivedBoardTokenAddAsync();
        await this.DidNotWriteTheBoardAsync();
    }

    [Theory]
    [InlineData("FORBIDDEN")]
    [InlineData("INSUFFICIENT_SCOPES")]
    public async Task AStatusWriteTheCallerIsRefusedFallsBackToTheBoardTokenAsync(string type)
    {
        this.BoardTokenIsConfigured();
        this.BoardWriteThrows(new GitHubGraphQlException("refused") { ErrorTypes = [type] });
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream);

        Assert.Equal(expected: NOTE, actual: response.Note);
        await this.DidNotCheckWithTheBoardTokenAsync();
        await this.ReceivedBoardTokenAddAsync();
    }

    [Fact]
    public async Task AStatusWriteRefusalWithNoBoardTokenNamesTheCreatedPullRequestAsync()
    {
        this.BoardWriteThrows(new GitHubGraphQlException("refused") { ErrorTypes = ["FORBIDDEN"] });
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateBoardWriteException exception = await Assert.ThrowsAsync<PrCreateBoardWriteException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Equal(expected: new Uri(PR_URL), actual: exception.Url);
        await this.DidNotUseTheBoardTokenAsync();
    }

    [Fact]
    public async Task AFailedBoardTokenAddNamesTheCreatedPullRequestAsync()
    {
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        this.BoardFallbackWriter.AddAsNotStartedAsync(
                repository: Arg.Any<string>(),
                contentNodeId: Arg.Any<string>(),
                url: Arg.Any<Uri>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new BoardWriteException("the board token write was refused"));
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateBoardWriteException exception = await Assert.ThrowsAsync<PrCreateBoardWriteException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Equal(
            expected: "the board token write was refused; the pull request was already created: " + PR_URL,
            actual: exception.Message
        );
        Assert.Equal(expected: new Uri(PR_URL), actual: exception.Url);
    }

    [Fact]
    public async Task AFailedCreateOfTheBoardStillNamesTheCreatedPullRequestAsync()
    {
        const string message =
            "could not create the Workflow board for " + REPOSITORY + ": creating the project failed";
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        this.BoardFallbackWriter.AddAsNotStartedAsync(
                repository: Arg.Any<string>(),
                contentNodeId: Arg.Any<string>(),
                url: Arg.Any<Uri>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(
                new BoardWriteException(
                    message: message,
                    innerException: new WorkflowBoardProvisionFailedException(message)
                )
            );
        using RecordingHttpMessageHandler upstream = new(CreatedWithNodeIdFlow);

        PrCreateBoardWriteException exception = await Assert.ThrowsAsync<PrCreateBoardWriteException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Equal(
            expected: message + "; the pull request was already created: " + PR_URL,
            actual: exception.Message
        );
        Assert.Equal(expected: new Uri(PR_URL), actual: exception.Url);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AFailedBoardTokenCheckLeavesNoPullRequestBehindAsync()
    {
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        StatusOptionMissingException failure = new("the Workflow board has no Not Started status");
        this.BoardFallbackWriter.CheckNotStartedAsync(
                repository: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        StatusOptionMissingException exception = await Assert.ThrowsAsync<StatusOptionMissingException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Same(expected: failure, actual: exception);
        Assert.Empty(upstream.Requests);
        await this.DidNotAddWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task AnExistingPullRequestIsLeftWhereItIsWhenOnlyTheBoardTokenCanSeeTheBoardAsync()
    {
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        this.OpenPullRequests(Entry());
        using RecordingHttpMessageHandler upstream = new(AdoptDraftFlow);

        PrCreateResponse response = await this.CreateAsync(upstream: upstream);

        Assert.False(condition: response.Created, userMessage: "The existing pull request should be returned");
        Assert.Equal(
            expected: "an open pull request already exists for the --head (base main), so it was adopted: its title and body were updated",
            actual: response.Note
        );
        Assert.Equal(expected: HttpMethod.Patch, actual: Assert.Single(upstream.Requests).Method);
        await this.DidNotReadTheBoardAsync();
        await this.DidNotWriteTheBoardAsync();
        await this.DidNotAddWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task WithNoBoardTokenAMissingBoardSaysHowToLetTheServerCreateItAsync()
    {
        WorkflowBoardNotFoundException failure = new("no project titled Workflow");
        this.CallerResolveFailsWith(failure);
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        WorkflowBoardNotFoundException exception = await Assert.ThrowsAsync<WorkflowBoardNotFoundException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Equal(
            expected: "no project titled Workflow; configure GitHub:Board:Token so the server can create the Workflow board",
            actual: exception.Message
        );
        Assert.Same(expected: failure, actual: exception.InnerException);
        Assert.Empty(upstream.Requests);
        await this.DidNotUseTheBoardTokenAsync();
    }

    [Fact]
    public async Task AResolveFailureThatIsNotARefusalNeverUsesTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        WorkflowBoardAmbiguousException failure = new("more than one project titled Workflow");
        this.CallerResolveFailsWith(failure);
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        WorkflowBoardAmbiguousException exception = await Assert.ThrowsAsync<WorkflowBoardAmbiguousException>(() =>
            this.CreateAsync(upstream: upstream)
        );

        Assert.Same(expected: failure, actual: exception);
        Assert.Empty(upstream.Requests);
        await this.DidNotUseTheBoardTokenAsync();
    }

    private static HttpResponseMessage CreatedWithNodeIdFlow(int index)
    {
        return index switch
        {
            0 => BranchFound(),
            1 => Responses.Json("{\"html_url\":\"" + PR_URL + "\",\"node_id\":\"" + NODE_ID + "\"}"),
            _ => Unexpected(index),
        };
    }

    private void BoardTokenIsConfigured()
    {
        this.BoardFallbackWriter.IsConfigured.Returns(true);
    }

    private void CallerResolveFailsWith(Exception exception)
    {
        this.BoardResolver.ResolveAsync(repository: Arg.Any<string>(), cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(exception);
    }

    private void BoardWriteThrows(Exception exception)
    {
        this.BoardWriter.SetItemStatusAsync(
                owner: Arg.Any<string>(),
                repo: Arg.Any<string>(),
                kind: Arg.Any<WorkItemKind>(),
                number: Arg.Any<int>(),
                project: Arg.Any<WorkflowProject>(),
                fieldId: Arg.Any<string>(),
                fieldName: Arg.Any<string>(),
                optionId: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(exception);
    }

    private Task ReceivedBoardTokenAddAsync()
    {
        return this
            .BoardFallbackWriter.Received(1)
            .AddAsNotStartedAsync(
                repository: REPOSITORY,
                contentNodeId: NODE_ID,
                url: new Uri(PR_URL),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .AsTask();
    }

    private async Task DidNotUseTheBoardTokenAsync()
    {
        await this.DidNotCheckWithTheBoardTokenAsync();
        await this.DidNotAddWithTheBoardTokenAsync();
    }

    private Task DidNotCheckWithTheBoardTokenAsync()
    {
        return this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .CheckNotStartedAsync(repository: default!, cancellationToken: default)
            .AsTask();
    }

    private Task DidNotAddWithTheBoardTokenAsync()
    {
        return this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .AddAsNotStartedAsync(
                repository: default!,
                contentNodeId: default!,
                url: default!,
                cancellationToken: default
            )
            .AsTask();
    }

    private Task DidNotReadTheBoardAsync()
    {
        return this
            .BoardReader.DidNotReceiveWithAnyArgs()
            .ReadStatusAsync(
                owner: default!,
                repo: default!,
                kind: default,
                number: default,
                project: default!,
                field: default!,
                cancellationToken: default
            )
            .AsTask();
    }
}
