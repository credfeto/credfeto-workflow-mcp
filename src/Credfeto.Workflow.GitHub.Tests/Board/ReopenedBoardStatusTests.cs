using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using FunFair.Test.Common;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Board;

public sealed class ReopenedBoardStatusTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int PULL_REQUEST = 81;
    private const int ISSUE = 13;

    private static readonly Uri ItemUrl = new("https://github.com/" + REPOSITORY + "/issues/13");

    private readonly IWorkflowStatusCheckService _checkService;
    private readonly IReopenedBoardStatus _service;
    private readonly IWorkflowStatusSetService _setService;

    public ReopenedBoardStatusTests()
    {
        this._checkService = GetSubstitute<IWorkflowStatusCheckService>();
        this._setService = GetSubstitute<IWorkflowStatusSetService>();

        this._service = new ReopenedBoardStatus(checkService: this._checkService, setService: this._setService);
    }

    [Fact]
    public async Task ACardAtCompleteMovesToNotStartedAsync()
    {
        this.CheckReturns(
            new(Outcome: WorkflowStatusCheckOutcome.Found, State: WorkflowStates.COMPLETE, Message: null)
        );
        this._setService.SetAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                status: WorkflowStates.NOT_STARTED,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new WorkflowStatusSetResponse(ItemUrl: ItemUrl, Status: WorkflowStates.NOT_STARTED));

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(Outcome: ReopenedBoardStatus.MOVED, Status: WorkflowStates.NOT_STARTED, Warning: null),
            actual: actual
        );
    }

    [Fact]
    public async Task APullRequestCardAtCompleteMovesToNotStartedAsync()
    {
        this._checkService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(
                new WorkflowStatusCheckResult(
                    Outcome: WorkflowStatusCheckOutcome.Found,
                    State: WorkflowStates.COMPLETE,
                    Message: null
                )
            );
        this._setService.SetAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                status: WorkflowStates.NOT_STARTED,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new WorkflowStatusSetResponse(ItemUrl: ItemUrl, Status: WorkflowStates.NOT_STARTED));

        ReopenBoardStatus actual = await this._service.ResetAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            issue: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ReopenedBoardStatus.MOVED, actual: actual.Outcome);
    }

    [Fact]
    public async Task ACardAtAnotherStatusIsLeftAloneAsync()
    {
        this.CheckReturns(
            new(Outcome: WorkflowStatusCheckOutcome.Found, State: WorkflowStates.DEVELOPMENT, Message: null)
        );

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(Outcome: ReopenedBoardStatus.UNCHANGED, Status: WorkflowStates.DEVELOPMENT, Warning: null),
            actual: actual
        );
        await this.SetWasNotCalledAsync();
    }

    [Fact]
    public async Task ACardWithNoStatusIsLeftAloneAsync()
    {
        this.CheckReturns(new(Outcome: WorkflowStatusCheckOutcome.Unset, State: null, Message: null));

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(Outcome: ReopenedBoardStatus.UNCHANGED, Status: null, Warning: null),
            actual: actual
        );
        await this.SetWasNotCalledAsync();
    }

    [Fact]
    public async Task AnItemNotOnTheBoardIsLeftAloneAsync()
    {
        this.CheckReturns(
            new(Outcome: WorkflowStatusCheckOutcome.NotOnBoard, State: null, Message: "not on the Workflow board")
        );

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(Outcome: ReopenedBoardStatus.NOT_ON_BOARD, Status: null, Warning: null),
            actual: actual
        );
        await this.SetWasNotCalledAsync();
    }

    [Fact]
    public async Task AFailedBoardReadIsReportedNotThrownAsync()
    {
        this._checkService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new WorkflowBoardNotFoundException("no Workflow board is linked"));

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(
                Outcome: ReopenedBoardStatus.FAILED,
                Status: null,
                Warning: ReopenedBoardStatus.FAILED_WARNING
            ),
            actual: actual
        );
        await this.SetWasNotCalledAsync();
    }

    [Fact]
    public async Task AFailedBoardWriteIsReportedNotThrownAsync()
    {
        this.CheckReturns(
            new(Outcome: WorkflowStatusCheckOutcome.Found, State: WorkflowStates.COMPLETE, Message: null)
        );
        this._setService.SetAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                status: WorkflowStates.NOT_STARTED,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new BoardWriteException("could not set the status"));

        ReopenBoardStatus actual = await this.ResetIssueAsync();

        Assert.Equal(
            expected: new(
                Outcome: ReopenedBoardStatus.FAILED,
                Status: WorkflowStates.COMPLETE,
                Warning: ReopenedBoardStatus.FAILED_WARNING
            ),
            actual: actual
        );
    }

    [Fact]
    public Task CancellationIsNotSwallowedAsync()
    {
        this._checkService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new OperationCanceledException());

        return Assert.ThrowsAsync<OperationCanceledException>(this.ResetIssueAsync);
    }

    private void CheckReturns(WorkflowStatusCheckResult result)
    {
        this._checkService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(result);
    }

    private Task<ReopenBoardStatus> ResetIssueAsync()
    {
        return this
            ._service.ResetAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private Task SetWasNotCalledAsync()
    {
        return this
            ._setService.DidNotReceiveWithAnyArgs()
            .SetAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: null,
                status: string.Empty,
                cancellationToken: default
            )
            .AsTask();
    }
}
