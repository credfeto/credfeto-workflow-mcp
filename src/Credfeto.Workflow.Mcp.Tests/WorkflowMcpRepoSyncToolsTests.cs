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

public sealed class WorkflowMcpRepoSyncToolsTests : TestBase
{
    private const string FORK = "agent/credfeto-workflow-mcp";
    private const string UPSTREAM = "credfeto/credfeto-workflow-mcp";
    private const string BRANCH = "main";

    private readonly IRepoSyncService _service;

    public WorkflowMcpRepoSyncToolsTests()
    {
        this._service = GetSubstitute<IRepoSyncService>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(BRANCH)]
    public async Task RepoSyncReturnsWhatTheServiceDidAsync(string? branch)
    {
        RepoSyncResult expected = new(
            Fork: FORK,
            Upstream: UPSTREAM,
            Branch: BRANCH,
            Updated: true,
            Message: "Fast-forwarded main of " + FORK + " from " + UPSTREAM
        );
        this._service.SyncAsync(repository: FORK, branch: branch, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        RepoSyncResult actual = await this.RepoSyncAsync(branch);

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoSyncFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in RepoSyncFailures())
        {
            this.RepoSyncFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(() => this.RepoSyncAsync(null));

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RepoSyncOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.RepoSyncFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(() =>
            this.RepoSyncAsync(null)
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> RepoSyncFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new RepoSyncRefusedException("the branch of " + FORK + " cannot be fast-forwarded; nothing was changed"),
            new RepoSyncFailedException("could not compare " + FORK + " with " + UPSTREAM),
            new RepositoryNotFoundException("the repository " + FORK + " was not found, or the caller cannot see it"),
        ];
    }

    private void RepoSyncFailsWith(Exception failure)
    {
        this._service.SyncAsync(repository: FORK, branch: null, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
    }

    private Task<RepoSyncResult> RepoSyncAsync(string? branch)
    {
        return WorkflowMcpTools.RepoSyncAsync(
            repo: FORK,
            service: this._service,
            branch: branch,
            cancellationToken: this.CancellationToken()
        );
    }
}
