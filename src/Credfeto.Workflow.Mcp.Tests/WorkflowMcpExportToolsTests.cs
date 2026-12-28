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

public sealed class WorkflowMcpExportToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int NUMBER = 262;
    private const string REFERENCE = REPOSITORY + "#262";

    private readonly IIssueExportService _issueService;
    private readonly IPrExportService _prService;

    public WorkflowMcpExportToolsTests()
    {
        this._prService = GetSubstitute<IPrExportService>();
        this._issueService = GetSubstitute<IIssueExportService>();
    }

    [Fact]
    public async Task PrExportReturnsWhatTheServiceReadAsync()
    {
        PullRequestExport expected = new(
            View: new(
                Pr: REFERENCE,
                State: "OPEN",
                Draft: "yes",
                Title: "Add the export tools",
                Url: null,
                Base: "main",
                Head: "feat/262-full-export-tool",
                HeadSha: null,
                AutoMerge: "on",
                ReviewDecision: null,
                MergeState: null,
                Mergeable: null,
                CreatedAt: null,
                MergedAt: null,
                MergeCommit: null,
                Labels: null,
                Assignees: null,
                Author: null,
                CommitAuthors: null,
                ChangedFiles: null,
                Files: null,
                Body: null
            ),
            Comments: new(
                Pr: REFERENCE,
                ReviewDecision: string.Empty,
                Comments: [],
                Reviews: [],
                Threads: [],
                Summary: new(Comments: 0, Reviews: 0, ReviewsEmpty: 0, Threads: 0, Unresolved: 0, Inline: 0)
            ),
            AutoMergeRequest: new(EnabledAt: "2026-12-01T00:00:00Z", MergeMethod: "SQUASH", EnabledBy: "credfeto")
        );
        this._prService.ExportAsync(
                repository: REPOSITORY,
                pullRequest: NUMBER,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestExport actual = await this.PrExportAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrExportFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrExportFailures())
        {
            this._prService.ExportAsync(
                    repository: REPOSITORY,
                    pullRequest: NUMBER,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrExportAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrExportOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._prService.ExportAsync(
                repository: REPOSITORY,
                pullRequest: NUMBER,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrExportAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssueExportReturnsWhatTheServiceReadAsync()
    {
        IssueExport expected = new(
            Issue: new(
                Issue: REFERENCE,
                Title: "Full export tool",
                State: "OPEN",
                Labels: [],
                Assignees: [],
                Body: string.Empty
            ),
            Comments:
            [
                new(
                    Id: "1",
                    Author: string.Empty,
                    Association: "NONE",
                    CreatedAt: "2026-12-01T00:00:00Z",
                    UpdatedAt: "2026-12-01T00:00:00Z",
                    Body: "from a deleted account"
                ),
            ]
        );
        this._issueService.ExportAsync(
                repository: REPOSITORY,
                issue: NUMBER,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueExport actual = await this.IssueExportAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueExportFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueExportFailures())
        {
            this._issueService.ExportAsync(
                    repository: REPOSITORY,
                    issue: NUMBER,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueExportAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueExportOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._issueService.ExportAsync(
                repository: REPOSITORY,
                issue: NUMBER,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueExportAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrExportFailures()
    {
        // Order matches the catch filter in the tool
        return
        [
            new PullRequestNotFoundException("pull request " + REFERENCE + " was not found"),
            new PullRequestViewFailedException("could not read pull request " + REFERENCE),
            new PullRequestCommentsIncompleteException("could not read all the comments of " + REFERENCE),
            ParameterValidationException.For(parameterName: "pullRequest", rule: "must be above 0"),
        ];
    }

    private static IReadOnlyList<Exception> IssueExportFailures()
    {
        // Order matches the catch filter in the tool
        return
        [
            new IssueNotFoundException("issue " + REFERENCE + " was not found"),
            new IssueViewFailedException("could not read issue " + REFERENCE),
            new IssueCommentsIncompleteException("could not read all the comments of " + REFERENCE),
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0"),
        ];
    }

    private Task<PullRequestExport> PrExportAsync()
    {
        return WorkflowMcpTools.PrExportAsync(
            repo: REPOSITORY,
            pr: NUMBER,
            service: this._prService,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<IssueExport> IssueExportAsync()
    {
        return WorkflowMcpTools.IssueExportAsync(
            repo: REPOSITORY,
            issue: NUMBER,
            service: this._issueService,
            cancellationToken: this.CancellationToken()
        );
    }
}
