using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class ForkPrCreateServiceValidationTests : ForkPrCreateServiceTestBase
{
    [Theory]
    [InlineData("credfeto")]
    [InlineData("credfeto/repo/extra")]
    [InlineData("credfeto/..")]
    public async Task AnInvalidRepositoryIsRejectedAsync(string repository)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(repository: repository);

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("agent")]
    [InlineData("agent/repo/extra")]
    public async Task AnInvalidHeadRepositoryIsRejectedAsync(string headRepository)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(headRepository: headRepository);

        Assert.Equal(expected: "headRepository", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData(REPOSITORY)]
    [InlineData("Credfeto/Credfeto-Workflow-MCP")]
    public async Task AHeadRepositoryThatIsTheRepositoryIsRejectedAsync(string headRepository)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(headRepository: headRepository);

        Assert.Equal(expected: "headRepository", actual: exception.ParameterName);
        Assert.Equal(
            expected: "headRepo must be a fork of repo, not repo itself: use pr_create for a branch of repo",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("a..b")]
    public async Task AnInvalidHeadIsRejectedAsync(string head)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(head: head);

        Assert.Equal(expected: "head", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a..b")]
    public async Task AnInvalidBaseIsRejectedAsync(string baseBranch)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(baseBranch: baseBranch);

        Assert.Equal(expected: "baseBranch", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no prefix here")]
    [InlineData("Feat: upper-case prefix")]
    public async Task AnInvalidTitleIsRejectedAsync(string title)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(title: title);

        Assert.Equal(expected: "title", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyBodyIsRejectedAsync(string body)
    {
        ParameterValidationException exception = await this.AssertRejectedAsync(body: body);

        Assert.Equal(expected: "body", actual: exception.ParameterName);
    }

    [Fact]
    public async Task ARefusedBodyCreatesNothingAsync()
    {
        this.LeakChecker.CheckBody(BODY)
            .Returns(new LeakRefusal(Subject: LeakSubject.BODY, Rule: LeakRule.TOKEN, LineNumber: 2));
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateRefusedException exception = await Assert.ThrowsAsync<PrCreateRefusedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(expected: "body refused: token (line 2)", actual: exception.Message);
        Assert.DoesNotContain(collection: upstream.Requests, filter: static r =>
            r.Method == System.Net.Http.HttpMethod.Post
        );
        await this.DidNotWriteTheBoardAsync();
    }

    [Fact]
    public async Task ARefusedTitleCreatesNothingAsync()
    {
        this.LeakChecker.CheckValue(subject: LeakSubject.TITLE, value: TITLE)
            .Returns(new LeakRefusal(Subject: LeakSubject.TITLE, Rule: LeakRule.HOST_PATH, LineNumber: null));
        using RecordingHttpMessageHandler upstream = new(ForkCreateFlow);

        PrCreateRefusedException exception = await Assert.ThrowsAsync<PrCreateRefusedException>(() =>
            this.ForkCreateAsync(upstream)
        );

        Assert.Equal(expected: "title refused: host path", actual: exception.Message);
        Assert.DoesNotContain(collection: upstream.Requests, filter: static r =>
            r.Method == System.Net.Http.HttpMethod.Post
        );
    }

    private async Task<ParameterValidationException> AssertRejectedAsync(
        string repository = REPOSITORY,
        string headRepository = FORK,
        string head = HEAD,
        string? baseBranch = BASE,
        string title = TITLE,
        string body = BODY
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ForkCreateAsync(
                upstream: upstream,
                repository: repository,
                headRepository: headRepository,
                head: head,
                baseBranch: baseBranch,
                title: title,
                body: body
            )
        );

        Assert.Empty(upstream.Requests);
        this.LeakChecker.DidNotReceive().CheckBody(Arg.Any<string>());
        await this
            .BoardResolver.DidNotReceive()
            .ResolveAsync(repository: Arg.Any<string>(), cancellationToken: Arg.Any<CancellationToken>());

        return exception;
    }
}
