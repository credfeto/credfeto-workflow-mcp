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

public sealed class WorkflowMcpBranchDeleteToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string BRANCH = "feat/217-branch-delete-tool";

    private readonly IBranchDeleteService _service;

    public WorkflowMcpBranchDeleteToolsTests()
    {
        this._service = GetSubstitute<IBranchDeleteService>();
    }

    [Fact]
    public async Task BranchDeleteReturnsWhatTheServiceDeletedAsync()
    {
        BranchDeleteResult expected = new(Repo: REPOSITORY, Branch: BRANCH, Ref: "refs/heads/" + BRANCH);
        this.DeleteReturnsAsync().Returns(expected);

        BranchDeleteResult actual = await this.BranchDeleteAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task BranchDeleteFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in BranchDeleteFailures())
        {
            this.DeleteReturnsAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.BranchDeleteAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task BranchDeleteOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.DeleteReturnsAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.BranchDeleteAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> BranchDeleteFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "branch", rule: "it must be a valid git ref name"),
            new BranchNotFoundException("the branch " + BRANCH + " was not found in " + REPOSITORY),
            new RepositoryNotFoundException("the repository " + REPOSITORY + " was not found"),
            new BranchDeleteRefusedException("deleting the branch was refused by the default branch rule")
            {
                Rule = "default branch",
            },
            new BranchDeleteFailedException("the delete request for the branch " + BRANCH + " failed"),
        ];
    }

    private ValueTask<BranchDeleteResult> DeleteReturnsAsync()
    {
        return this._service.DeleteAsync(
            repository: REPOSITORY,
            branch: BRANCH,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<BranchDeleteResult> BranchDeleteAsync()
    {
        return WorkflowMcpTools.BranchDeleteAsync(
            repo: REPOSITORY,
            branch: BRANCH,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }
}
