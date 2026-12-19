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

public sealed class WorkflowMcpCommentEditToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";

    private const string COMMENT_ID = "99";

    private const int ISSUE = 16;

    private const int PULL_REQUEST = 41;

    private const string BODY = "The replacement text.";

    private static readonly CommentEditResult Edited = new(
        Outcome: CommentEditOutcome.Edited,
        Message: "the comment 99 was edited on " + REPOSITORY + "#41",
        Url: new("https://github.com/" + REPOSITORY + "/pull/41#issuecomment-99"),
        Rule: null,
        LineNumber: null
    );

    private readonly ICommentEditService _service;

    private readonly IRequestToolMode _toolMode;

    public WorkflowMcpCommentEditToolsTests()
    {
        this._service = GetSubstitute<ICommentEditService>();
        this._toolMode = GetSubstitute<IRequestToolMode>();
        this._toolMode.Current.Returns(ToolModes.All);
    }

    [Fact]
    public async Task ReturnsTheEditedCommentAsync()
    {
        this.EditReturnsAsync().Returns(Edited);

        CommentEditResult actual = await this.CommentEditAsync(pr: PULL_REQUEST, issue: null);

        Assert.Same(expected: Edited, actual: actual);
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .EditOnIssueAsync(
                repository: default!,
                commentId: default!,
                issue: default,
                body: default!,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task ReturnsARefusalAsAResultAsync()
    {
        CommentEditResult expected = new(
            Outcome: CommentEditOutcome.Refused,
            Message: "comment refused: plan comment",
            Url: null,
            Rule: "plan comment",
            LineNumber: null
        );
        this.EditReturnsAsync().Returns(expected);

        CommentEditResult actual = await this.CommentEditAsync(pr: PULL_REQUEST, issue: null);

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task FailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in Failures())
        {
            this.EditReturnsAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(() =>
                this.CommentEditAsync(pr: PULL_REQUEST, issue: null)
            );

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task OtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.EditReturnsAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(() =>
            this.CommentEditAsync(pr: PULL_REQUEST, issue: null)
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssuesModeEditsOnlyThroughTheIssueCheckAsync()
    {
        this._toolMode.Current.Returns(ToolModes.Issues);
        this._service.EditOnIssueAsync(
                repository: REPOSITORY,
                commentId: COMMENT_ID,
                issue: ISSUE,
                body: BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(Edited);

        CommentEditResult actual = await this.CommentEditAsync(pr: null, issue: ISSUE);

        Assert.Same(expected: Edited, actual: actual);
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .EditAsync(
                repository: default!,
                commentId: default!,
                pullRequest: default,
                issue: default,
                body: default!,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task IssuesModeRefusesAPullRequestTargetAsync()
    {
        this._toolMode.Current.Returns(ToolModes.Issues);

        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            this.CommentEditAsync(pr: PULL_REQUEST, issue: null)
        );

        Assert.Equal(
            expected: "comment_edit cannot edit a comment on a pull request in X-Mode Issues; give an issue number",
            actual: exception.Message
        );
        _ = await this
            ._service.DidNotReceiveWithAnyArgs()
            .EditOnIssueAsync(
                repository: default!,
                commentId: default!,
                issue: default,
                body: default!,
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
        this._service.EditOnIssueAsync(
                repository: REPOSITORY,
                commentId: COMMENT_ID,
                issue: PULL_REQUEST,
                body: BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            this.CommentEditAsync(pr: null, issue: PULL_REQUEST)
        );

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private static IReadOnlyList<Exception> Failures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "commentId", rule: "it must be greater than zero"),
            new ParameterValidationException("the body is empty"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
        ];
    }

    private ValueTask<CommentEditResult> EditReturnsAsync()
    {
        return this._service.EditAsync(
            repository: REPOSITORY,
            commentId: COMMENT_ID,
            pullRequest: PULL_REQUEST,
            issue: null,
            body: BODY,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<CommentEditResult> CommentEditAsync(int? pr, int? issue)
    {
        return WorkflowMcpTools.CommentEditAsync(
            repo: REPOSITORY,
            commentId: COMMENT_ID,
            body: BODY,
            service: this._service,
            toolMode: this._toolMode,
            pr: pr,
            issue: issue,
            cancellationToken: this.CancellationToken()
        );
    }
}
