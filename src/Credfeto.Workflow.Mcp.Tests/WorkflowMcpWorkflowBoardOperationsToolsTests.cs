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

public sealed class WorkflowMcpWorkflowBoardOperationsToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";

    private readonly IWorkflowBoardOperations _operations;

    public WorkflowMcpWorkflowBoardOperationsToolsTests()
    {
        this._operations = GetSubstitute<IWorkflowBoardOperations>();
    }

    [Fact]
    public async Task WorkflowProjectListReturnsWhatTheServiceListedAsync()
    {
        WorkflowProjectList expected = new(
            Repository: REPOSITORY,
            Projects:
            [
                new WorkflowProjectSummary(
                    Id: "PVT_kwHOAAlRbs4A",
                    Number: 7,
                    Title: "Workflow",
                    Closed: false,
                    Owner: "credfeto",
                    Cards:
                    [
                        new WorkflowProjectCard(
                            ItemId: "PVTI_lAHOAAlRbs4A",
                            Kind: WorkflowProjectCardKind.Issue,
                            Repository: REPOSITORY,
                            Number: 12,
                            Status: "Development"
                        ),
                    ]
                ),
            ]
        );
        this._operations.ListProjectsAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        WorkflowProjectList actual = await this.WorkflowProjectListAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowProjectListFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in WorkflowProjectListFailures())
        {
            this._operations.ListProjectsAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.WorkflowProjectListAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task WorkflowProjectListOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._operations.ListProjectsAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.WorkflowProjectListAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task WorkflowNodeIdReturnsWhatTheServiceFoundAsync()
    {
        WorkflowNodeIdResult expected = new(
            Repository: REPOSITORY,
            Kind: WorkflowNodeKind.PullRequest,
            Number: 3,
            NodeId: "PR_kwDOAAlRbs4A"
        );
        this._operations.NodeIdAsync(
                repository: REPOSITORY,
                issue: null,
                pr: 3,
                project: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowNodeIdResult actual = await this.WorkflowNodeIdAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowNodeIdPassesEachTargetToTheServiceAsync()
    {
        WorkflowNodeIdResult issue = new(
            Repository: REPOSITORY,
            Kind: WorkflowNodeKind.Issue,
            Number: 4,
            NodeId: "I_a"
        );
        WorkflowNodeIdResult project = new(
            Repository: REPOSITORY,
            Kind: WorkflowNodeKind.Project,
            Number: 5,
            NodeId: "PVT_a"
        );
        this._operations.NodeIdAsync(
                repository: REPOSITORY,
                issue: 4,
                pr: null,
                project: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(issue);
        this._operations.NodeIdAsync(
                repository: REPOSITORY,
                issue: null,
                pr: null,
                project: 5,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(project);

        Assert.Same(
            expected: issue,
            actual: await WorkflowMcpTools.WorkflowNodeIdAsync(
                repo: REPOSITORY,
                operations: this._operations,
                issue: 4,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Same(
            expected: project,
            actual: await WorkflowMcpTools.WorkflowNodeIdAsync(
                repo: REPOSITORY,
                operations: this._operations,
                project: 5,
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task WorkflowNodeIdFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in WorkflowNodeIdFailures())
        {
            this.WorkflowNodeIdFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.WorkflowNodeIdAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task WorkflowNodeIdOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.WorkflowNodeIdFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.WorkflowNodeIdAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task RepoProjectsStatusReturnsWhatTheServiceReadAsync()
    {
        RepoProjectsStatusResult expected = new(Repository: REPOSITORY, Enabled: true);
        this._operations.ProjectsStatusAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        RepoProjectsStatusResult actual = await this.RepoProjectsStatusAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoProjectsStatusFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in RepoProjectsStatusFailures())
        {
            this._operations.ProjectsStatusAsync(
                    repository: REPOSITORY,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RepoProjectsStatusAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RepoProjectsStatusOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._operations.ProjectsStatusAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RepoProjectsStatusAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> WorkflowProjectListFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new WorkflowProjectListFailedException("could not list the projects of " + REPOSITORY),
            new WorkflowBoardInvalidException("unexpected project path for " + REPOSITORY),
        ];
    }

    private static IReadOnlyList<Exception> WorkflowNodeIdFailures()
    {
        return
        [
            ParameterValidationException.For(
                parameterName: "issue",
                rule: "exactly one of issue, pr or project must be given"
            ),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new IssueNotFoundException("the issue " + REPOSITORY + "#3 was not found, or the caller cannot see it"),
            new PullRequestNotFoundException(
                "the pull request " + REPOSITORY + "#3 was not found, or the caller cannot see it"
            ),
            new WorkflowProjectNotFoundException(
                "project 3 linked to " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new WorkflowNodeIdFailedException("could not look up the node id of the pull request " + REPOSITORY + "#3"),
        ];
    }

    private static IReadOnlyList<Exception> RepoProjectsStatusFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new RepoProjectsStatusFailedException("could not read whether Projects is enabled on " + REPOSITORY),
        ];
    }

    private void WorkflowNodeIdFailsWith(Exception failure)
    {
        this._operations.NodeIdAsync(
                repository: REPOSITORY,
                issue: null,
                pr: 3,
                project: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<WorkflowProjectList> WorkflowProjectListAsync()
    {
        return WorkflowMcpTools.WorkflowProjectListAsync(
            repo: REPOSITORY,
            operations: this._operations,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<WorkflowNodeIdResult> WorkflowNodeIdAsync()
    {
        return WorkflowMcpTools.WorkflowNodeIdAsync(
            repo: REPOSITORY,
            operations: this._operations,
            pr: 3,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<RepoProjectsStatusResult> RepoProjectsStatusAsync()
    {
        return WorkflowMcpTools.RepoProjectsStatusAsync(
            repo: REPOSITORY,
            operations: this._operations,
            cancellationToken: this.CancellationToken()
        );
    }
}
