using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class ForkPrCreateServiceBoardTokenTests : ForkPrCreateServiceTestBase
{
    private const string NODE_ID = "PR_kwDOABCDEF";

    private const string NOTE =
        "the caller's token could not put the pull request on the Workflow board, so the server's board token added it as Not Started";

    [Fact]
    public async Task ABoardTheCallerCannotSeeIsCheckedAndWrittenWithTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        this.CallerResolveFailsWith(new WorkflowBoardNotFoundException("no project titled Workflow"));
        using RecordingHttpMessageHandler upstream = new(ForkCreatedWithNodeIdFlow);

        PrCreateResponse response = await this.ForkCreateAsync(upstream: upstream);

        Assert.Equal(expected: new Uri(PR_URL), actual: response.Url);
        Assert.True(condition: response.Created, userMessage: "The pull request should be created");
        Assert.Equal(expected: NOTE, actual: response.Note);
        await this
            .BoardFallbackWriter.Received(1)
            .CheckNotStartedAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>());
        await this
            .BoardFallbackWriter.Received(1)
            .AddAsNotStartedAsync(
                repository: REPOSITORY,
                contentNodeId: NODE_ID,
                url: new Uri(PR_URL),
                cancellationToken: Arg.Any<CancellationToken>()
            );
        await this.DidNotWriteTheBoardAsync();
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
        using RecordingHttpMessageHandler upstream = new(ForkCreatedWithNodeIdFlow);

        PrCreateBoardWriteException exception = await Assert.ThrowsAsync<PrCreateBoardWriteException>(() =>
            this.ForkCreateAsync(upstream: upstream)
        );

        Assert.Equal(
            expected: message + "; the pull request was already created: " + PR_URL,
            actual: exception.Message
        );
        Assert.Equal(expected: new Uri(PR_URL), actual: exception.Url);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task WithNoBoardTokenAMissingBoardSaysHowToLetTheServerCreateItAsync()
    {
        WorkflowBoardNotFoundException failure = new("no project titled Workflow");
        this.CallerResolveFailsWith(failure);
        using RecordingHttpMessageHandler upstream = new(ForkCreatedWithNodeIdFlow);

        WorkflowBoardNotFoundException exception = await Assert.ThrowsAsync<WorkflowBoardNotFoundException>(() =>
            this.ForkCreateAsync(upstream: upstream)
        );

        Assert.Equal(
            expected: "no project titled Workflow; configure GitHub:Board:Token so the server can create the Workflow board",
            actual: exception.Message
        );
        Assert.Same(expected: failure, actual: exception.InnerException);
        await this.DidNotUseTheBoardTokenAsync();
    }

    private static HttpResponseMessage ForkCreatedWithNodeIdFlow(int index)
    {
        return index switch
        {
            0 => ForkFound(),
            1 => BranchFound(),
            2 => Responses.Json("{\"html_url\":\"" + PR_URL + "\",\"node_id\":\"" + NODE_ID + "\"}"),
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

    private async Task DidNotUseTheBoardTokenAsync()
    {
        await this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .CheckNotStartedAsync(repository: default!, cancellationToken: default);
        await this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .AddAsNotStartedAsync(
                repository: default!,
                contentNodeId: default!,
                url: default!,
                cancellationToken: default
            );
    }
}
