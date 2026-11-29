using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpForkPrCreateToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string FORK = "agent/credfeto-workflow-mcp";
    private const string HEAD = "feat/193-fork";
    private const string BASE = "main";
    private const string TITLE = "feat(tools): add fork_pr_create";
    private const string BODY = "## Summary\n\nOpen a pull request from a fork.";

    private readonly IForkPrCreateService _service;

    public WorkflowMcpForkPrCreateToolsTests()
    {
        this._service = GetSubstitute<IForkPrCreateService>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(BASE)]
    public async Task ForkPrCreateReturnsWhatTheServiceCreatedAsync(string? baseBranch)
    {
        PrCreateResponse expected = new(
            Url: new Uri("https://github.com/" + REPOSITORY + "/pull/195"),
            Created: true,
            Note: null
        );
        this._service.CreateAsync(
                repository: REPOSITORY,
                headRepository: FORK,
                head: HEAD,
                baseBranch: baseBranch,
                title: TITLE,
                body: BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PrCreateResponse actual = await this.ForkPrCreateAsync(baseBranch);

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task ForkPrCreateFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ForkPrCreateFailures())
        {
            this.ForkPrCreateFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(() => this.ForkPrCreateAsync(null));

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task ForkPrCreateOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.ForkPrCreateFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(() =>
            this.ForkPrCreateAsync(null)
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> ForkPrCreateFailures()
    {
        return
        [
            ParameterValidationException.For(
                parameterName: "headRepository",
                rule: "it must be in the form owner/repo"
            ),
            new PrCreateRefusedException("body refused: token (line 2)"),
            new PrCreateFailedException(FORK + " is not a fork of " + REPOSITORY + ", so no pull request was opened"),
            new PrCreateBoardWriteException(
                "could not put the pull request on the board; the pull request was already created: https://github.com/"
                    + REPOSITORY
                    + "/pull/195"
            ),
            new RepositoryNotFoundException("the repository " + FORK + " was not found, or the caller cannot see it"),
            new PullRequestListFailedException("could not list the pull requests of " + REPOSITORY),
            new WorkflowBoardNotFoundException("no Workflow board"),
            new StatusOptionMissingException("no Development option"),
        ];
    }

    private void ForkPrCreateFailsWith(Exception failure)
    {
        this._service.CreateAsync(
                repository: REPOSITORY,
                headRepository: FORK,
                head: HEAD,
                baseBranch: null,
                title: TITLE,
                body: BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<PrCreateResponse> ForkPrCreateAsync(string? baseBranch)
    {
        return WorkflowMcpTools.ForkPrCreateAsync(
            repo: REPOSITORY,
            headRepo: FORK,
            head: HEAD,
            title: TITLE,
            body: BODY,
            service: this._service,
            @base: baseBranch,
            cancellationToken: this.CancellationToken()
        );
    }
}
