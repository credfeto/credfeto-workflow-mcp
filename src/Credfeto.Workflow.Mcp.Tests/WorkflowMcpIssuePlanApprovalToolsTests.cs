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

public sealed class WorkflowMcpIssuePlanApprovalToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 16;

    private readonly IIssuePlanApprovalReader _reader;

    public WorkflowMcpIssuePlanApprovalToolsTests()
    {
        this._reader = GetSubstitute<IIssuePlanApprovalReader>();
    }

    [Fact]
    public async Task IssuePlanApprovalReturnsWhatTheReaderReadAsync()
    {
        IssuePlanApproval expected = new(
            Outcome: PlanApprovalOutcome.Approved,
            PlanAt: "2026-01-02T03:04:05Z",
            ApprovedBy: new(
                Login: "credfeto",
                Association: "OWNER",
                Url: new("https://github.com/" + REPOSITORY + "/issues/16#issuecomment-2")
            ),
            ApprovedAt: "2026-01-03T00:00:00Z"
        );
        this._reader.ReadAsync(repository: REPOSITORY, issue: ISSUE, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        IssuePlanApproval actual = await this.IssuePlanApprovalAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssuePlanApprovalFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssuePlanApprovalFailures())
        {
            this.IssuePlanApprovalFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssuePlanApprovalAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssuePlanApprovalOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssuePlanApprovalFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssuePlanApprovalAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssuePlanApprovalFailures()
    {
        return
        [
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found"),
            new IssueViewFailedException("could not read issue " + REPOSITORY + "#16"),
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0"),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new RepoCollaboratorsFailedException("could not list the collaborators of " + REPOSITORY),
            new NotAuthenticatedException("not authenticated"),
            new AuthStatusFailedException("could not read the authenticated user"),
        ];
    }

    private void IssuePlanApprovalFailsWith(Exception failure)
    {
        this._reader.ReadAsync(repository: REPOSITORY, issue: ISSUE, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
    }

    private Task<IssuePlanApproval> IssuePlanApprovalAsync()
    {
        return WorkflowMcpTools.IssuePlanApprovalAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            reader: this._reader,
            cancellationToken: this.CancellationToken()
        );
    }
}
