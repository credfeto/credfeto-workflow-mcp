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

public sealed class WorkflowMcpPrPostMergeRunsToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int PULL_REQUEST = 42;
    private const string MERGE_SHA = "0123456789abcdef0123456789abcdef01234567";

    private readonly IPrPostMergeRunsService _service;

    public WorkflowMcpPrPostMergeRunsToolsTests()
    {
        this._service = GetSubstitute<IPrPostMergeRunsService>();
    }

    [Fact]
    public async Task PrPostMergeRunsReturnsWhatTheServiceReadAsync()
    {
        PrPostMergeRunsResponse expected = new(
            Repo: REPOSITORY,
            Pr: PULL_REQUEST,
            MergeSha: MERGE_SHA,
            Branch: "main",
            Verdict: PrPostMergeRunsVerdict.Pending,
            Passed: 0,
            Failed: 0,
            Pending: 1,
            Runs: [new(Id: 1, Workflow: "Build", Status: "in_progress", Conclusion: "-", Event: "push")]
        );
        this.ReadReturnsAsync().Returns(expected);

        PrPostMergeRunsResponse actual = await this.PrPostMergeRunsAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrPostMergeRunsFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrPostMergeRunsFailures())
        {
            this.ReadReturnsAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrPostMergeRunsAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrPostMergeRunsOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.ReadReturnsAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrPostMergeRunsAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrPostMergeRunsFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "pr", rule: "must be above 0"),
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#42 was not found"),
            new PullRequestNotMergedException("pull request " + REPOSITORY + "#42 is not merged"),
            new PrPostMergeRunsFailedException("could not read the post-merge runs of " + REPOSITORY + "#42"),
        ];
    }

    private ValueTask<PrPostMergeRunsResponse> ReadReturnsAsync()
    {
        return this._service.ReadAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrPostMergeRunsResponse> PrPostMergeRunsAsync()
    {
        return WorkflowMcpTools.PrPostMergeRunsAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }
}
