using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.Mcp.Modes;
using FunFair.Test.Common;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpCommentViewToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";

    private const string COMMENT_ID = "99";

    private const int ISSUE = 16;

    private const int PULL_REQUEST = 41;

    private static readonly CommentViewResult Viewed = new(
        Item: REPOSITORY + "#41",
        Id: COMMENT_ID,
        Author: "credfeto",
        Association: "OWNER",
        CreatedAt: "2026-01-02T03:04:05Z",
        UpdatedAt: "2026-01-03T04:05:06Z",
        Url: new("https://github.com/" + REPOSITORY + "/pull/41#issuecomment-99"),
        Body: "The comment text."
    );

    private readonly ICommentViewService _service;

    private readonly IRequestToolMode _toolMode;

    public WorkflowMcpCommentViewToolsTests()
    {
        this._service = GetSubstitute<ICommentViewService>();
        this._toolMode = GetSubstitute<IRequestToolMode>();
        this._toolMode.Current.Returns(ToolModes.All);
    }

    [Fact]
    public async Task ReturnsTheCommentAsync()
    {
        this.ViewReturnsAsync().Returns(Viewed);

        CommentViewResult actual = await this.CommentViewAsync(pr: PULL_REQUEST, issue: null);

        Assert.Same(expected: Viewed, actual: actual);
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .ViewOnIssueAsync(
                repository: default!,
                commentId: default!,
                issue: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task FailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in Failures())
        {
            this.ViewReturnsAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(() =>
                this.CommentViewAsync(pr: PULL_REQUEST, issue: null)
            );

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task OtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.ViewReturnsAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(() =>
            this.CommentViewAsync(pr: PULL_REQUEST, issue: null)
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssuesModeReadsOnlyThroughTheIssueCheckAsync()
    {
        this._toolMode.Current.Returns(ToolModes.Issues);
        this._service.ViewOnIssueAsync(
                repository: REPOSITORY,
                commentId: COMMENT_ID,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(Viewed);

        CommentViewResult actual = await this.CommentViewAsync(pr: null, issue: ISSUE);

        Assert.Same(expected: Viewed, actual: actual);
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .ViewAsync(
                repository: default!,
                commentId: default!,
                pullRequest: default,
                issue: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task IssuesModeRefusesAPullRequestTargetAsync()
    {
        this._toolMode.Current.Returns(ToolModes.Issues);

        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            this.CommentViewAsync(pr: PULL_REQUEST, issue: null)
        );

        Assert.Equal(
            expected: "comment_view cannot read a comment on a pull request in X-Mode Issues; give an issue number",
            actual: exception.Message
        );
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .ViewOnIssueAsync(
                repository: default!,
                commentId: default!,
                issue: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task IssuesModeReportsAnIssueThatIsAPullRequestAsync()
    {
        this._toolMode.Current.Returns(ToolModes.Issues);
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "issue",
            rule: "must be an issue, not a pull request"
        );
        this._service.ViewOnIssueAsync(
                repository: REPOSITORY,
                commentId: COMMENT_ID,
                issue: PULL_REQUEST,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            this.CommentViewAsync(pr: null, issue: PULL_REQUEST)
        );

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private static IReadOnlyList<Exception> Failures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "commentId", rule: "it must be greater than zero"),
            new CommentNotFoundException("the comment 99 was not found in " + REPOSITORY),
            new CommentViewFailedException("could not read the comment 99 in " + REPOSITORY),
        ];
    }

    private ValueTask<CommentViewResult> ViewReturnsAsync()
    {
        return this._service.ViewAsync(
            repository: REPOSITORY,
            commentId: COMMENT_ID,
            pullRequest: PULL_REQUEST,
            issue: null,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<CommentViewResult> CommentViewAsync(int? pr, int? issue)
    {
        return WorkflowMcpTools.CommentViewAsync(
            repo: REPOSITORY,
            commentId: COMMENT_ID,
            service: this._service,
            toolMode: this._toolMode,
            pr: pr,
            issue: issue,
            cancellationToken: this.CancellationToken()
        );
    }
}
