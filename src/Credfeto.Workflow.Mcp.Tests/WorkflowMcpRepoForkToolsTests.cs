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

public sealed class WorkflowMcpRepoForkToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string FORK = "agent/credfeto-workflow-mcp";
    private const string CLONE_URL = "https://github.com/agent/credfeto-workflow-mcp.git";

    private readonly IRepoForkService _service;

    public WorkflowMcpRepoForkToolsTests()
    {
        this._service = GetSubstitute<IRepoForkService>();
    }

    [Theory]
    [InlineData(RepoForkOutcome.Created, "Forked " + REPOSITORY + " into " + FORK, FORK, CLONE_URL, null)]
    [InlineData(RepoForkOutcome.Existing, FORK + " is already a fork of " + REPOSITORY, FORK, CLONE_URL, null)]
    [InlineData(
        RepoForkOutcome.Refused,
        "fork refused: the caller owns the repository",
        null,
        null,
        "the caller owns the repository"
    )]
    [InlineData(RepoForkOutcome.NotFound, "the repository " + REPOSITORY + " was not found", null, null, null)]
    public async Task RepoForkReturnsWhatTheServiceDidAsync(
        RepoForkOutcome outcome,
        string message,
        string? fork,
        string? cloneUrl,
        string? rule
    )
    {
        RepoForkResult expected = new(
            Outcome: outcome,
            Message: message,
            Fork: fork,
            CloneUrl: cloneUrl is null ? null : new Uri(cloneUrl),
            Rule: rule
        );
        this._service.ForkAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        RepoForkResult actual = await this.RepoForkAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoForkFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in RepoForkFailures())
        {
            this.RepoForkFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RepoForkAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RepoForkOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.RepoForkFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RepoForkAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> RepoForkFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new RepoForkFailedException("could not fork the repository " + REPOSITORY),
        ];
    }

    private void RepoForkFailsWith(Exception failure)
    {
        this._service.ForkAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
    }

    private Task<RepoForkResult> RepoForkAsync()
    {
        return WorkflowMcpTools.RepoForkAsync(
            repo: REPOSITORY,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }
}
