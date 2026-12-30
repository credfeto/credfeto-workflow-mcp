using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Runs;
using Credfeto.Workflow.Mcp.Modes;
using FunFair.Test.Common;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int PULL_REQUEST = 41;
    private const string AUTO_MERGE_HEAD_SHA = "0123456789abcdef0123456789abcdef01234567";

    private const int ISSUE = 16;

    private const int SUB_ISSUE = 17;

    private const string BRANCH = "main";

    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    private const string STATUS = "Development";

    private const string ISSUE_TITLE = "feat(mcp): add issue create";

    private const string ISSUE_BODY = "Create an issue.";

    private const string EDIT_PRIORITY = "low";

    private const string PR_HEAD = "feat/28-pr-create";

    private const string PR_TITLE = "feat(mcp): add pr create";

    private const string PR_BODY = "Create a pull request.";

    private const string SEARCH_TEXT = "issue search";

    private const string BODY_TO_CHECK = "## Summary\n\nCheck this body.";

    private const string COMMENT_BODY = "## Summary\n\nThe comment text.";

    private readonly IBodyCheckService _bodyCheckService;
    private readonly ICommentAddService _commentAddService;
    private readonly IClosingIssueLabelsService _closingIssueLabelsService;
    private readonly IIssueCreateService _issueCreateService;
    private readonly IIssueEditService _issueEditService;
    private readonly IIssueListService _issueListService;
    private readonly IIssuePlanStatusReader _issuePlanStatusReader;
    private readonly IIssueSearchService _issueSearchService;
    private readonly IIssueService _issueService;
    private readonly ILabelService _labelService;
    private readonly IPullRequestListService _listService;
    private readonly IPrChecksService _prChecksService;
    private readonly IPrCreateService _prCreateService;
    private readonly IPrDiffService _prDiffService;
    private readonly IPrEditService _prEditService;
    private readonly IPrAutoMergeService _prAutoMergeService;
    private readonly IPrFinaliseDependencyService _prFinaliseDependencyService;
    private readonly IPrHandOffService _prHandOffService;
    private readonly IPrReplyService _prReplyService;
    private readonly IPrTakeBackService _prTakeBackService;
    private readonly IPrReviewCommentService _prReviewCommentService;
    private readonly IPullRequestCommentsReader _reader;
    private readonly IRunListService _runListService;
    private readonly IRunLogService _runLogService;
    private readonly IRunViewService _runViewService;
    private readonly IPullRequestService _viewService;
    private readonly IWorkflowStatusCheckService _workflowStatusCheckService;
    private readonly IWorkflowStatusSetService _workflowStatusSetService;
    private readonly IReopenedBoardStatus _reopenedBoardStatus;

    public WorkflowMcpToolsTests()
    {
        this._workflowStatusCheckService = GetSubstitute<IWorkflowStatusCheckService>();
        this._workflowStatusSetService = GetSubstitute<IWorkflowStatusSetService>();
        this._reopenedBoardStatus = GetSubstitute<IReopenedBoardStatus>();
        this._reader = GetSubstitute<IPullRequestCommentsReader>();
        this._viewService = GetSubstitute<IPullRequestService>();
        this._listService = GetSubstitute<IPullRequestListService>();
        this._issueService = GetSubstitute<IIssueService>();
        this._issueCreateService = GetSubstitute<IIssueCreateService>();
        this._issueEditService = GetSubstitute<IIssueEditService>();
        this._issueSearchService = GetSubstitute<IIssueSearchService>();
        this._issueListService = GetSubstitute<IIssueListService>();
        this._issuePlanStatusReader = GetSubstitute<IIssuePlanStatusReader>();
        this._labelService = GetSubstitute<ILabelService>();
        this._prChecksService = GetSubstitute<IPrChecksService>();
        this._prCreateService = GetSubstitute<IPrCreateService>();
        this._prDiffService = GetSubstitute<IPrDiffService>();
        this._prEditService = GetSubstitute<IPrEditService>();
        this._prFinaliseDependencyService = GetSubstitute<IPrFinaliseDependencyService>();
        this._prAutoMergeService = GetSubstitute<IPrAutoMergeService>();
        this._prHandOffService = GetSubstitute<IPrHandOffService>();
        this._prReplyService = GetSubstitute<IPrReplyService>();
        this._prTakeBackService = GetSubstitute<IPrTakeBackService>();
        this._prReviewCommentService = GetSubstitute<IPrReviewCommentService>();
        this._bodyCheckService = GetSubstitute<IBodyCheckService>();
        this._commentAddService = GetSubstitute<ICommentAddService>();
        this._closingIssueLabelsService = GetSubstitute<IClosingIssueLabelsService>();
        this._runListService = GetSubstitute<IRunListService>();
        this._runViewService = GetSubstitute<IRunViewService>();
        this._runLogService = GetSubstitute<IRunLogService>();
    }

    [Fact]
    public async Task PrCommentsReturnsWhatTheReaderReadAsync()
    {
        PullRequestComments expected = new(
            Pr: REPOSITORY + "#41",
            ReviewDecision: "APPROVED",
            Comments: [],
            Reviews: [],
            Threads: [],
            Summary: new(Comments: 0, Reviews: 0, ReviewsEmpty: 0, Threads: 0, Unresolved: 0, Inline: 0)
        );
        this._reader.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                exactBodies: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestComments actual = await this.ReadAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrCommentsPassesExactBodiesToTheReaderAsync()
    {
        PullRequestComments expected = new(
            Pr: REPOSITORY + "#41",
            ReviewDecision: "",
            Comments: [],
            Reviews: [],
            Threads: [],
            Summary: new(Comments: 0, Reviews: 0, ReviewsEmpty: 0, Threads: 0, Unresolved: 0, Inline: 0)
        );
        this._reader.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                exactBodies: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestComments actual = await WorkflowMcpTools.PrCommentsAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            reader: this._reader,
            exactBodies: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task PullRequestNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertReportedAsync(
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#41 was not found")
        );
    }

    [Fact]
    public Task IncompleteCommentsAreReportedToTheCallerAsync()
    {
        return this.AssertReportedAsync(
            new PullRequestCommentsIncompleteException("could not read all the comments of " + REPOSITORY + "#41")
        );
    }

    [Fact]
    public Task InvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertReportedAsync(
            ParameterValidationException.For(parameterName: "repo", rule: "must be owner/name")
        );
    }

    [Fact]
    public async Task OtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubGraphQlException failure = new("upstream detail");
        this.ReaderFailsWith(failure);

        GitHubGraphQlException exception = await Assert.ThrowsAsync<GitHubGraphQlException>(this.ReadAsync);

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task PrViewReturnsWhatTheServiceReadAsync()
    {
        IReadOnlyList<string> fields = [PullRequestViewFields.Title, PullRequestViewFields.State];
        PullRequestView expected = CreateView(title: "Add the pr_view tool", state: "OPEN");
        this._viewService.ViewAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                fields: fields,
                exactCheckNames: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestView actual = await this.ViewAsync(fields);

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrViewPassesNoFieldsWhenNoneAreGivenAsync()
    {
        PullRequestView expected = CreateView(title: "Add the pr_view tool", state: "OPEN");
        this._viewService.ViewAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                fields: null,
                exactCheckNames: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestView actual = await WorkflowMcpTools.PrViewAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrViewPassesExactCheckNamesToTheServiceAsync()
    {
        IReadOnlyList<string> fields = [PullRequestViewFields.Checks];
        PullRequestView expected = CreateView(title: "Add the pr_view tool", state: "OPEN");
        this._viewService.ViewAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                fields: fields,
                exactCheckNames: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestView actual = await WorkflowMcpTools.PrViewAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            fields: fields,
            exactCheckNames: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task PrViewPullRequestNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertViewFailureReportedAsync(
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#41 was not found")
        );
    }

    [Fact]
    public Task PrViewIncompleteReadIsReportedToTheCallerAsync()
    {
        return this.AssertViewFailureReportedAsync(
            new PullRequestViewFailedException("could not read all of " + REPOSITORY + "#41")
        );
    }

    [Fact]
    public Task PrViewInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertViewFailureReportedAsync(
            ParameterValidationException.For(parameterName: "fields", rule: "must only contain known field names")
        );
    }

    [Fact]
    public async Task PrViewOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubGraphQlException failure = new("upstream detail");
        this.ViewServiceFailsWith(failure);

        GitHubGraphQlException exception = await Assert.ThrowsAsync<GitHubGraphQlException>(() => this.ViewAsync(null));

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task PrListReturnsWhatTheServiceListedAsync()
    {
        IReadOnlyList<string> labels = ["bug", "Type: Feature"];
        PullRequestListResponse expected = new(Repository: REPOSITORY, PullRequests: []);
        this._listService.ListAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                head: BRANCH,
                labels: labels,
                closingIssues: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestListResponse actual = await WorkflowMcpTools.PrListAsync(
            repo: REPOSITORY,
            service: this._listService,
            issue: ISSUE,
            head: BRANCH,
            labels: labels,
            closingIssues: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrListPassesNoFiltersWhenNoneAreGivenAsync()
    {
        PullRequestListResponse expected = new(Repository: REPOSITORY, PullRequests: []);
        this._listService.ListAsync(
                repository: REPOSITORY,
                issue: null,
                head: null,
                labels: null,
                closingIssues: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestListResponse actual = await this.ListAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task PrListRepositoryNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertListFailureReportedAsync(
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            )
        );
    }

    [Fact]
    public Task PrListFailureIsReportedToTheCallerAsync()
    {
        return this.AssertListFailureReportedAsync(
            new PullRequestListFailedException("could not list the pull requests of " + REPOSITORY)
        );
    }

    [Fact]
    public Task PrListInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertListFailureReportedAsync(
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0")
        );
    }

    [Fact]
    public async Task PrListOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.ListServiceFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.ListAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssueViewReturnsWhatTheServiceReadAsync()
    {
        IssueViewResponse expected = new(
            Issue: REPOSITORY + "#16",
            Title: "Add the issue_view tool",
            State: "OPEN",
            Labels: ["feature"],
            Assignees: ["credfeto"],
            Body: "Body text"
        );
        this._issueService.ViewAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                includeComments: false,
                since: null,
                author: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueViewResponse actual = await this.IssueViewAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueViewAsksForCommentsWhenRequestedAsync()
    {
        IssueViewResponse expected = new(
            Issue: REPOSITORY + "#16",
            Title: "Add the issue_view tool",
            State: "OPEN",
            Labels: [],
            Assignees: [],
            Body: "Body text",
            Milestone: "Phase 2",
            Comments:
            [
                new(
                    Id: "1",
                    Author: "alice",
                    Association: "OWNER",
                    CreatedAt: "2026-01-02T03:04:05Z",
                    UpdatedAt: "2026-01-03T04:05:06Z",
                    Body: "Hello"
                ),
            ]
        );
        this._issueService.ViewAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                includeComments: true,
                since: null,
                author: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueViewResponse actual = await WorkflowMcpTools.IssueViewAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueService,
            comments: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueViewPassesTheCommentFiltersToTheServiceAsync()
    {
        IssueViewResponse expected = new(
            Issue: REPOSITORY + "#16",
            Title: "Add the issue_view tool",
            State: "OPEN",
            Labels: [],
            Assignees: [],
            Body: "Body text",
            Comments: [],
            CommentsSummary: new(Printed: 0, Matched: 0, Total: 0, Omitted: 0)
        );
        this._issueService.ViewAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                includeComments: false,
                since: "2026-01-02T03:04:05Z",
                author: "credfeto",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueViewResponse actual = await WorkflowMcpTools.IssueViewAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueService,
            since: "2026-01-02T03:04:05Z",
            author: "credfeto",
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task IssueViewIncompleteCommentsAreReportedToTheCallerAsync()
    {
        return this.AssertIssueViewFailureReportedAsync(
            new IssueCommentsIncompleteException("could not read all the comments of " + REPOSITORY + "#16")
        );
    }

    [Fact]
    public Task IssueViewIssueNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertIssueViewFailureReportedAsync(
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found")
        );
    }

    [Fact]
    public Task IssueViewFailedReadIsReportedToTheCallerAsync()
    {
        return this.AssertIssueViewFailureReportedAsync(
            new IssueViewFailedException("could not read issue " + REPOSITORY + "#16")
        );
    }

    [Fact]
    public Task IssueViewInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertIssueViewFailureReportedAsync(
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0")
        );
    }

    [Fact]
    public async Task IssueViewOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueServiceFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueViewAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssuePlanStatusReturnsWhatTheReaderReadAsync()
    {
        IssuePlanStatus expected = new(
            HasPlan: true,
            Blocked: false,
            PlanAt: "2026-01-02T03:04:05Z",
            PlanBy: new(
                Login: "credfeto",
                Association: "OWNER",
                Url: new("https://github.com/" + REPOSITORY + "/issues/16#issuecomment-1")
            ),
            Comments: []
        );
        this._issuePlanStatusReader.ReadAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssuePlanStatus actual = await this.IssuePlanStatusAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task IssuePlanStatusIssueNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertIssuePlanStatusFailureReportedAsync(
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found")
        );
    }

    [Fact]
    public Task IssuePlanStatusFailedReadIsReportedToTheCallerAsync()
    {
        return this.AssertIssuePlanStatusFailureReportedAsync(
            new IssueViewFailedException("could not read issue " + REPOSITORY + "#16")
        );
    }

    [Fact]
    public Task IssuePlanStatusInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertIssuePlanStatusFailureReportedAsync(
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0")
        );
    }

    [Fact]
    public async Task IssuePlanStatusOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssuePlanStatusFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssuePlanStatusAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssueAddSubIssueReturnsWhatTheServiceLinkedAsync()
    {
        IssueAddSubIssueResponse expected = new(
            Parent: REPOSITORY + "#16",
            SubIssue: REPOSITORY + "#17",
            Outcome: "linked",
            ParentUrl: new("https://github.com/" + REPOSITORY + "/issues/16"),
            SubIssueUrl: new("https://github.com/" + REPOSITORY + "/issues/17")
        );
        this._issueService.AddSubIssueAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                subIssue: SUB_ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueAddSubIssueResponse actual = await this.IssueAddSubIssueAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueAddSubIssueFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueAddSubIssueFailures())
        {
            await this.AssertIssueAddSubIssueFailureReportedAsync(failure);
        }
    }

    [Fact]
    public async Task IssueAddSubIssueOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueAddSubIssueFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueAddSubIssueAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueAddSubIssueFailures()
    {
        return
        [
            new IssueNotFoundException("issue " + REPOSITORY + "#17 was not found"),
            new IssueAddSubIssueRefusedException(
                "adding issue " + REPOSITORY + "#16 as a sub-issue of " + REPOSITORY + "#16 was refused"
            ),
            new IssueAddSubIssueFailedException(
                "could not add issue " + REPOSITORY + "#17 as a sub-issue of " + REPOSITORY + "#16"
            ),
            ParameterValidationException.For(parameterName: "subIssue", rule: "must be above 0"),
        ];
    }

    private async Task AssertIssueAddSubIssueFailureReportedAsync(Exception failure)
    {
        this.IssueAddSubIssueFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueAddSubIssueAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void IssueAddSubIssueFailsWith(Exception failure)
    {
        this._issueService.AddSubIssueAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                subIssue: SUB_ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueAddSubIssueResponse> IssueAddSubIssueAsync()
    {
        return WorkflowMcpTools.IssueAddSubIssueAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            subIssue: SUB_ISSUE,
            service: this._issueService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueCloseReturnsWhatTheServiceClosedAsync()
    {
        IssueCloseResponse expected = CreateCloseResponse();
        this._issueService.CloseAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                reason: "not-planned",
                comment: "Superseded by #17",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueCloseResponse actual = await WorkflowMcpTools.IssueCloseAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            reason: "not-planned",
            service: this._issueService,
            comment: "Superseded by #17",
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueClosePassesNoCommentWhenNoneIsGivenAsync()
    {
        IssueCloseResponse expected = CreateCloseResponse();
        this._issueService.CloseAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                reason: "completed",
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueCloseResponse actual = await this.IssueCloseAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueCloseFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueCloseFailures())
        {
            await this.AssertIssueCloseFailureReportedAsync(failure);
        }
    }

    [Fact]
    public async Task IssueCloseOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueCloseFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueCloseAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueCloseFailures()
    {
        return
        [
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found"),
            new IssueCloseRefusedException("closing issue " + REPOSITORY + "#16 was refused"),
            new IssueCloseFailedException("could not close issue " + REPOSITORY + "#16"),
            ParameterValidationException.For(parameterName: "reason", rule: "must be completed or not-planned"),
        ];
    }

    private static IssueCloseResponse CreateCloseResponse()
    {
        return new(
            Issue: REPOSITORY + "#16",
            Outcome: "closed",
            Reason: "completed",
            Url: new("https://github.com/" + REPOSITORY + "/issues/16")
        );
    }

    private async Task AssertIssueCloseFailureReportedAsync(Exception failure)
    {
        this.IssueCloseFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueCloseAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void IssueCloseFailsWith(Exception failure)
    {
        this._issueService.CloseAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                reason: "completed",
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueCloseResponse> IssueCloseAsync()
    {
        return WorkflowMcpTools.IssueCloseAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            reason: "completed",
            service: this._issueService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueReopenReturnsWhatTheServiceReopenedAsync()
    {
        IssueReopenResponse expected = CreateReopenResponse();
        ReopenBoardStatus board = MovedToNotStarted();
        this.BoardResetReturns(pullRequest: null, issue: ISSUE, board: board);
        this._issueService.ReopenAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                comment: "Reopened as the fix did not land",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueReopenResponse actual = await WorkflowMcpTools.IssueReopenAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueService,
            boardStatus: this._reopenedBoardStatus,
            comment: "Reopened as the fix did not land",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected with { Board = board }, actual: actual);
    }

    [Fact]
    public async Task IssueReopenPassesNoCommentWhenNoneIsGivenAsync()
    {
        IssueReopenResponse expected = CreateReopenResponse();
        ReopenBoardStatus board = MovedToNotStarted();
        this.BoardResetReturns(pullRequest: null, issue: ISSUE, board: board);
        this._issueService.ReopenAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueReopenResponse actual = await this.IssueReopenAsync();

        Assert.Equal(expected: expected with { Board = board }, actual: actual);
    }

    [Fact]
    public async Task IssueReopenLeavesTheBoardAloneWhenTheIssueWasAlreadyOpenAsync()
    {
        IssueReopenResponse expected = CreateReopenResponse() with { Outcome = "already-open" };
        this._issueService.ReopenAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueReopenResponse actual = await this.IssueReopenAsync();

        Assert.Same(expected: expected, actual: actual);
        await this.BoardResetWasNotCalledAsync();
    }

    [Fact]
    public async Task IssueReopenFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueReopenFailures())
        {
            this.IssueReopenFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueReopenAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueReopenOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueReopenFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueReopenAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueReopenFailures()
    {
        return
        [
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found"),
            new IssueReopenRefusedException("comment refused: token (line 2)"),
            new IssueReopenFailedException("could not reopen issue " + REPOSITORY + "#16"),
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0"),
        ];
    }

    private static IssueReopenResponse CreateReopenResponse()
    {
        return new(
            Issue: REPOSITORY + "#16",
            Outcome: "open",
            Url: new("https://github.com/" + REPOSITORY + "/issues/16")
        );
    }

    private void IssueReopenFailsWith(Exception failure)
    {
        this._issueService.ReopenAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueReopenResponse> IssueReopenAsync()
    {
        return WorkflowMcpTools.IssueReopenAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueService,
            boardStatus: this._reopenedBoardStatus,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrCloseReturnsWhatTheServiceClosedAsync()
    {
        PullRequestStateChangeResponse expected = CreateStateChangeResponse("closed");
        this._viewService.CloseAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: "Superseded",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestStateChangeResponse actual = await WorkflowMcpTools.PrCloseAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            comment: "Superseded",
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrClosePassesNoCommentWhenNoneIsGivenAsync()
    {
        PullRequestStateChangeResponse expected = CreateStateChangeResponse("already-closed");
        this._viewService.CloseAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestStateChangeResponse actual = await this.PrCloseAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrCloseFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrStateChangeFailures("close"))
        {
            this._viewService.CloseAsync(
                    repository: REPOSITORY,
                    pullRequest: PULL_REQUEST,
                    comment: null,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrCloseAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrCloseOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._viewService.CloseAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrCloseAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task PrReopenReturnsWhatTheServiceReopenedAsync()
    {
        PullRequestStateChangeResponse expected = CreateStateChangeResponse("open");
        ReopenBoardStatus board = MovedToNotStarted();
        this.BoardResetReturns(pullRequest: PULL_REQUEST, issue: null, board: board);
        this._viewService.ReopenAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: "Reopened",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestStateChangeResponse actual = await WorkflowMcpTools.PrReopenAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            boardStatus: this._reopenedBoardStatus,
            comment: "Reopened",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected with { Board = board }, actual: actual);
    }

    [Fact]
    public async Task PrReopenPassesNoCommentWhenNoneIsGivenAsync()
    {
        PullRequestStateChangeResponse expected = CreateStateChangeResponse("already-open");
        this._viewService.ReopenAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PullRequestStateChangeResponse actual = await this.PrReopenAsync();

        Assert.Same(expected: expected, actual: actual);
        await this.BoardResetWasNotCalledAsync();
    }

    [Fact]
    public async Task PrReopenFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrStateChangeFailures("reopen"))
        {
            this._viewService.ReopenAsync(
                    repository: REPOSITORY,
                    pullRequest: PULL_REQUEST,
                    comment: null,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrReopenAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrReopenOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._viewService.ReopenAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                comment: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrReopenAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrStateChangeFailures(string verb)
    {
        return
        [
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#41 was not found"),
            new PullRequestStateChangeRefusedException(
                verb
                    + " of pull request "
                    + REPOSITORY
                    + "#41 was refused: a merged pull request cannot be closed or reopened"
            ),
            new PullRequestStateChangeFailedException("could not " + verb + " pull request " + REPOSITORY + "#41"),
            ParameterValidationException.For(parameterName: "pr", rule: "must be above 0"),
        ];
    }

    private static PullRequestStateChangeResponse CreateStateChangeResponse(string outcome)
    {
        return new(
            PullRequest: REPOSITORY + "#41",
            Outcome: outcome,
            Url: new("https://github.com/" + REPOSITORY + "/pull/41")
        );
    }

    private Task<PullRequestStateChangeResponse> PrCloseAsync()
    {
        return WorkflowMcpTools.PrCloseAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<PullRequestStateChangeResponse> PrReopenAsync()
    {
        return WorkflowMcpTools.PrReopenAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            boardStatus: this._reopenedBoardStatus,
            cancellationToken: this.CancellationToken()
        );
    }

    private static ReopenBoardStatus MovedToNotStarted()
    {
        return new(Outcome: "moved", Status: WorkflowStates.NOT_STARTED, Warning: null);
    }

    private void BoardResetReturns(int? pullRequest, int? issue, ReopenBoardStatus board)
    {
        this._reopenedBoardStatus.ResetAsync(
                repository: REPOSITORY,
                pullRequest: pullRequest,
                issue: issue,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(board);
    }

    private Task BoardResetWasNotCalledAsync()
    {
        return this
            ._reopenedBoardStatus.DidNotReceiveWithAnyArgs()
            .ResetAsync(repository: REPOSITORY, pullRequest: null, issue: null, cancellationToken: default)
            .AsTask();
    }

    [Fact]
    public async Task IssueCreateReturnsWhatTheServiceCreatedAsync()
    {
        IssueCreateResponse expected = new(Url: new Uri("https://github.com/" + REPOSITORY + "/issues/90"), Note: null);
        IReadOnlyList<string> labels = ["Bug"];
        IReadOnlyList<string> assignees = ["octocat"];
        this._issueCreateService.CreateAsync(
                repository: REPOSITORY,
                priority: "High",
                title: ISSUE_TITLE,
                body: ISSUE_BODY,
                labels: labels,
                assignees: assignees,
                assignSelf: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueCreateResponse actual = await WorkflowMcpTools.IssueCreateAsync(
            repo: REPOSITORY,
            priority: "High",
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            service: this._issueCreateService,
            labels: labels,
            assignees: assignees,
            assignSelf: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueCreatePassesNoLabelsWhenNoneAreGivenAsync()
    {
        IssueCreateResponse expected = new(Url: new Uri("https://github.com/" + REPOSITORY + "/issues/91"), Note: null);
        this._issueCreateService.CreateAsync(
                repository: REPOSITORY,
                priority: "Medium",
                title: ISSUE_TITLE,
                body: ISSUE_BODY,
                labels: null,
                assignees: null,
                assignSelf: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueCreateResponse actual = await this.IssueCreateAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueCreateFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueCreateFailures())
        {
            this.IssueCreateFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueCreateAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueCreateOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueCreateFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueCreateAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueCreateFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "labels", rule: "it must contain a visible character"),
            new IssueCreateRefusedException("body refused: token (line 2)"),
            new IssueCreateFailedException("could not create the issue in " + REPOSITORY),
            new IssueCreateBoardWriteException(
                "could not put the issue on the board; the issue was already created: https://github.com/"
                    + REPOSITORY
                    + "/issues/90"
            ),
            new IssueCreateNotAssignedException(
                "octocat was not assigned; the issue was created: https://github.com/" + REPOSITORY + "/issues/90"
            ),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new WorkflowBoardNotFoundException("no Workflow board"),
            new WorkflowBoardAmbiguousException("more than one Workflow board"),
            new WorkflowBoardInvalidException("unexpected project id/number"),
            new WorkflowBoardProvisionFailedException(
                "could not create the Workflow board for " + REPOSITORY + ": createProjectV2 failed"
            ),
            new WorkflowStatusFieldNotFoundException("no Status field"),
            new StatusFieldReadFailedException("could not read the status fields of project 7"),
            new StatusOptionMissingException("no Not Started option"),
            new AmbiguousStatusOptionException("more than one Not Started option"),
        ];
    }

    private void IssueCreateFailsWith(Exception failure)
    {
        this._issueCreateService.CreateAsync(
                repository: REPOSITORY,
                priority: "Medium",
                title: ISSUE_TITLE,
                body: ISSUE_BODY,
                labels: null,
                assignees: null,
                assignSelf: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueCreateResponse> IssueCreateAsync()
    {
        return WorkflowMcpTools.IssueCreateAsync(
            repo: REPOSITORY,
            priority: "Medium",
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            service: this._issueCreateService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueCreateTrackerReturnsWhatTheServiceCreatedAsync()
    {
        IssueCreateResponse expected = new(
            Url: new Uri("https://github.com/" + REPOSITORY + "/issues/92"),
            Note: "the label 'custom' was not applied to https://github.com/" + REPOSITORY + "/issues/92"
        );
        string[] labels = ["Bug", "custom"];
        string[] assignees = ["octocat"];
        this._issueCreateService.CreateTrackerAsync(
                repository: REPOSITORY,
                title: ISSUE_TITLE,
                body: ISSUE_BODY,
                labels: labels,
                assignees: assignees,
                assignSelf: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueCreateResponse actual = await WorkflowMcpTools.IssueCreateTrackerAsync(
            repo: REPOSITORY,
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            service: this._issueCreateService,
            labels: labels,
            assignees: assignees,
            assignSelf: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
        await this
            ._issueCreateService.DidNotReceiveWithAnyArgs()
            .CreateAsync(
                repository: default!,
                priority: default!,
                title: default!,
                body: default!,
                labels: default,
                assignees: default,
                assignSelf: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task IssueCreateTrackerPassesNoLabelsOrAssigneesWhenNoneAreGivenAsync()
    {
        IssueCreateResponse expected = new(Url: new Uri("https://github.com/" + REPOSITORY + "/issues/93"), Note: null);
        this.IssueCreateTrackerServiceCallAsync().Returns(expected);

        IssueCreateResponse actual = await this.IssueCreateTrackerAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueCreateTrackerFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueCreateFailures())
        {
            this.IssueCreateTrackerServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueCreateTrackerAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueCreateTrackerOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueCreateTrackerServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueCreateTrackerAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<IssueCreateResponse> IssueCreateTrackerServiceCallAsync()
    {
        return this._issueCreateService.CreateTrackerAsync(
            repository: REPOSITORY,
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            labels: null,
            assignees: null,
            assignSelf: false,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<IssueCreateResponse> IssueCreateTrackerAsync()
    {
        return WorkflowMcpTools.IssueCreateTrackerAsync(
            repo: REPOSITORY,
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            service: this._issueCreateService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueEditReturnsWhatTheServiceAnsweredAsync()
    {
        IssueEditResult expected = new(
            Outcome: IssueEditOutcome.Edited,
            Message: REPOSITORY + "#16 was edited",
            Url: new("https://github.com/" + REPOSITORY + "/issues/16"),
            Rule: null,
            LineNumber: null,
            OldPriority: "Medium",
            NewPriority: "Low",
            Note: null
        );
        this.IssueEditServiceCallAsync().Returns(expected);

        IssueEditResult actual = await this.IssueEditAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueEditFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueEditFailures())
        {
            this.IssueEditServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueEditAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueEditOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueEditServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueEditAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueEditFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "issue", rule: "must be above 0"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
        ];
    }

    private ValueTask<IssueEditResult> IssueEditServiceCallAsync()
    {
        return this._issueEditService.EditAsync(
            repository: REPOSITORY,
            issue: ISSUE,
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            priority: EDIT_PRIORITY,
            assignSelf: true,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<IssueEditResult> IssueEditAsync()
    {
        return WorkflowMcpTools.IssueEditAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueEditService,
            title: ISSUE_TITLE,
            body: ISSUE_BODY,
            assignSelf: true,
            priority: EDIT_PRIORITY,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueSearchSearchesOpenIssuesWithTheDefaultLimitWhenNeitherIsGivenAsync()
    {
        IssueSearchResult expected = SearchResult();
        this._issueSearchService.SearchAsync(
                repository: REPOSITORY,
                text: SEARCH_TEXT,
                state: IssueSearchState.OPEN,
                limit: 30,
                titleOnly: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueSearchResult actual = await this.IssueSearchAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueSearchPassesTitleOnlyAsync()
    {
        IssueSearchResult expected = SearchResult();
        this._issueSearchService.SearchAsync(
                repository: REPOSITORY,
                text: SEARCH_TEXT,
                state: IssueSearchState.OPEN,
                limit: 30,
                titleOnly: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueSearchResult actual = await WorkflowMcpTools.IssueSearchAsync(
            repo: REPOSITORY,
            text: SEARCH_TEXT,
            service: this._issueSearchService,
            titleOnly: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Theory]
    [InlineData("open", IssueSearchState.OPEN)]
    [InlineData("closed", IssueSearchState.CLOSED)]
    [InlineData("all", IssueSearchState.ALL)]
    public async Task IssueSearchPassesTheGivenStateAndLimitAsync(string state, IssueSearchState expectedState)
    {
        IssueSearchResult expected = SearchResult();
        this._issueSearchService.SearchAsync(
                repository: REPOSITORY,
                text: SEARCH_TEXT,
                state: expectedState,
                limit: 5,
                titleOnly: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueSearchResult actual = await WorkflowMcpTools.IssueSearchAsync(
            repo: REPOSITORY,
            text: SEARCH_TEXT,
            service: this._issueSearchService,
            state: state,
            limit: 5,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueSearchRejectsAnUnknownStateWithoutSearchingAsync()
    {
        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            WorkflowMcpTools.IssueSearchAsync(
                repo: REPOSITORY,
                text: SEARCH_TEXT,
                service: this._issueSearchService,
                state: "merged",
                cancellationToken: this.CancellationToken()
            )
        );

        ParameterValidationException inner = Assert.IsType<ParameterValidationException>(exception.InnerException);
        Assert.Equal(expected: inner.Message, actual: exception.Message);
        Assert.Empty(this._issueSearchService.ReceivedCalls());
    }

    [Fact]
    public async Task IssueSearchFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueSearchFailures())
        {
            this.IssueSearchFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueSearchAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueSearchOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueSearchFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueSearchAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IssueSearchResult SearchResult()
    {
        return new(
            Repository: REPOSITORY,
            Issues: [new IssueSearchEntry(Number: 19, State: "OPEN", Title: "issue search", Labels: ["feature"])],
            Truncated: true
        );
    }

    private static IReadOnlyList<Exception> IssueSearchFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "limit", rule: "it must be from 1 to 100"),
            new IssueSearchRefusedException("text refused: token"),
            new IssueSearchFailedException("could not search the issues of " + REPOSITORY),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
        ];
    }

    private void IssueSearchFailsWith(Exception failure)
    {
        this._issueSearchService.SearchAsync(
                repository: REPOSITORY,
                text: SEARCH_TEXT,
                state: IssueSearchState.OPEN,
                limit: 30,
                titleOnly: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueSearchResult> IssueSearchAsync()
    {
        return WorkflowMcpTools.IssueSearchAsync(
            repo: REPOSITORY,
            text: SEARCH_TEXT,
            service: this._issueSearchService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task IssueListReturnsWhatTheServiceListedAsync()
    {
        IssueListResponse expected = new(
            Repository: REPOSITORY,
            Issues:
            [
                new IssueSummary(
                    Number: 18,
                    Priority: "High",
                    Blocked: false,
                    OnHold: true,
                    Assignees: ["credfeto"],
                    Title: "issue list",
                    Labels: ["High", "On Hold"]
                ),
            ]
        );
        this._issueListService.ListOpenIssuesAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IssueListResponse actual = await this.IssueListAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueListFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in IssueListFailures())
        {
            this.IssueListFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueListAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueListOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.IssueListFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueListAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> IssueListFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repo", rule: "it must be owner/name"),
            new IssueListFailedException("could not list the open issues of " + REPOSITORY),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
        ];
    }

    private void IssueListFailsWith(Exception failure)
    {
        this._issueListService.ListOpenIssuesAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueListResponse> IssueListAsync()
    {
        return WorkflowMcpTools.IssueListAsync(
            repo: REPOSITORY,
            service: this._issueListService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task RunListReturnsWhatTheServiceListedAsync()
    {
        RunListResponse expected = new(
            Repository: REPOSITORY,
            Runs:
            [
                new RunListEntry(
                    Id: 5,
                    Workflow: "Build",
                    Status: "completed",
                    Conclusion: "failure",
                    HeadSha: SHA,
                    Event: "push",
                    CreatedAt: "2026-01-02T03:04:05Z"
                ),
            ]
        );
        this.RunListServiceCallAsync().Returns(expected);

        RunListResponse actual = await this.RunListAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RunListFailuresAreReportedToTheCallerAsync()
    {
        foreach (
            Exception failure in new Exception[]
            {
                ParameterValidationException.For(
                    parameterName: "limit",
                    rule: "it must be a whole number from 1 to 50"
                ),
                new RunListFailedException("could not list the workflow runs of " + REPOSITORY),
                new WorkflowNotFoundException("the workflow build.yml was not found in " + REPOSITORY),
            }
        )
        {
            this.RunListServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RunListAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RunListOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.RunListServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RunListAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<RunListResponse> RunListServiceCallAsync()
    {
        return this._runListService.ListAsync(
            repository: REPOSITORY,
            branch: BRANCH,
            sha: null,
            workflow: "build.yml",
            limit: 7,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<RunListResponse> RunListAsync()
    {
        return WorkflowMcpTools.RunListAsync(
            repo: REPOSITORY,
            service: this._runListService,
            branch: BRANCH,
            sha: null,
            workflow: "build.yml",
            limit: 7,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task RunViewReturnsWhatTheServiceReadAsync()
    {
        RunViewResponse expected = new(
            Repository: REPOSITORY,
            Id: 5,
            Status: "completed",
            Conclusion: "failure",
            HeadSha: SHA,
            HeadBranch: BRANCH,
            Workflow: "Build",
            Event: "push",
            Attempt: 2,
            CreatedAt: "2026-01-02T03:04:05Z",
            Jobs: [new RunJobEntry(Id: 20, Name: "build", Status: "completed", Conclusion: "failure")],
            ResolvedFrom: RunIdKind.Run
        );
        this.RunViewServiceCallAsync().Returns(expected);

        RunViewResponse actual = await this.RunViewAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RunViewFailuresAreReportedToTheCallerAsync()
    {
        foreach (
            Exception failure in new Exception[]
            {
                ParameterValidationException.For(parameterName: "run", rule: "it must be digits only"),
                new RunViewFailedException("could not read the run 5 of " + REPOSITORY),
                new RunNotFoundException("the run 5 was not found in " + REPOSITORY),
            }
        )
        {
            this.RunViewServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RunViewAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RunViewOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.RunViewServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RunViewAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<RunViewResponse> RunViewServiceCallAsync()
    {
        return this._runViewService.ViewAsync(
            repository: REPOSITORY,
            run: "5",
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<RunViewResponse> RunViewAsync()
    {
        return WorkflowMcpTools.RunViewAsync(
            repo: REPOSITORY,
            run: "5",
            service: this._runViewService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task RunLogReturnsWhatTheServiceReadAsync()
    {
        RunLogResponse expected = new(
            Outcome: RunLogOutcome.Log,
            Message: "read the failed steps' logs of the run 5 of " + REPOSITORY,
            Log: "== job build step Compile\n| error\n",
            Jobs: 1,
            Steps: 1,
            Lines: 1,
            Redacted: 0,
            Masked: 0,
            Matches: null,
            Truncated: false,
            Run: 5,
            ResolvedFrom: RunIdKind.Run
        );
        this.RunLogServiceCallAsync().Returns(expected);

        RunLogResponse actual = await this.RunLogAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RunLogPassesTheSearchToTheServiceAsync()
    {
        RunLogResponse expected = new(
            Outcome: RunLogOutcome.Log,
            Message: "read the failed steps' logs of the run 5 of " + REPOSITORY,
            Log: "== job build step Test\n| 12: not ok 1 test\n",
            Jobs: 1,
            Steps: 1,
            Lines: 1,
            Redacted: 0,
            Masked: 0,
            Matches: 3,
            Truncated: true,
            Run: 5,
            ResolvedFrom: RunIdKind.Run
        );
        this._runLogService.ReadFailedAsync(
                repository: REPOSITORY,
                run: "5",
                job: null,
                lines: RunQuery.DEFAULT_LINES,
                grep: "not ok",
                context: 3,
                maxMatches: 1,
                fromLine: 10,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        RunLogResponse actual = await WorkflowMcpTools.RunLogAsync(
            repo: REPOSITORY,
            run: "5",
            service: this._runLogService,
            grep: "not ok",
            context: 3,
            maxMatches: 1,
            fromLine: 10,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RunLogFailuresAreReportedToTheCallerAsync()
    {
        foreach (
            Exception failure in new Exception[]
            {
                ParameterValidationException.For(
                    parameterName: "lines",
                    rule: "it must be a whole number from 1 to 2000"
                ),
                new RunLogFailedException("could not read the logs of the run 5 of " + REPOSITORY),
            }
        )
        {
            this.RunLogServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RunLogAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RunLogOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.RunLogServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RunLogAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<RunLogResponse> RunLogServiceCallAsync()
    {
        return this._runLogService.ReadFailedAsync(
            repository: REPOSITORY,
            run: "5",
            job: "20",
            lines: 30,
            grep: null,
            context: RunQuery.DEFAULT_CONTEXT,
            maxMatches: RunQuery.DEFAULT_MAX_MATCHES,
            fromLine: RunQuery.DEFAULT_FROM_LINE,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<RunLogResponse> RunLogAsync()
    {
        return WorkflowMcpTools.RunLogAsync(
            repo: REPOSITORY,
            run: "5",
            service: this._runLogService,
            job: "20",
            lines: 30,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrCreateReturnsWhatTheServiceCreatedAsync()
    {
        PrCreateResponse expected = new(
            Url: new Uri("https://github.com/" + REPOSITORY + "/pull/93"),
            Created: true,
            Note: null
        );
        this._prCreateService.CreateAsync(
                repository: REPOSITORY,
                head: PR_HEAD,
                baseBranch: BRANCH,
                title: PR_TITLE,
                body: PR_BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PrCreateResponse actual = await WorkflowMcpTools.PrCreateAsync(
            repo: REPOSITORY,
            head: PR_HEAD,
            title: PR_TITLE,
            body: PR_BODY,
            service: this._prCreateService,
            @base: BRANCH,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrCreatePassesNoBaseWhenNoneIsGivenAsync()
    {
        PrCreateResponse expected = new(
            Url: new Uri("https://github.com/" + REPOSITORY + "/pull/94"),
            Created: false,
            Note: "an open pull request already exists for the branch"
        );
        this._prCreateService.CreateAsync(
                repository: REPOSITORY,
                head: PR_HEAD,
                baseBranch: null,
                title: PR_TITLE,
                body: PR_BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PrCreateResponse actual = await this.PrCreateAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrCreateFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrCreateFailures())
        {
            this.PrCreateFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrCreateAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrCreateOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrCreateFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrCreateAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrCreateFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "head", rule: "it must be a valid branch name"),
            new PrCreateRefusedException("body refused: token (line 2)"),
            new PrCreateFailedException("could not create the pull request in " + REPOSITORY),
            new PrCreateBoardWriteException(
                "could not put the pull request on the board; the pull request was already created: https://github.com/"
                    + REPOSITORY
                    + "/pull/93"
            ),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new PullRequestListFailedException("could not list the pull requests of " + REPOSITORY),
            new WorkflowBoardNotFoundException("no Workflow board"),
            new WorkflowBoardAmbiguousException("more than one Workflow board"),
            new WorkflowBoardInvalidException("unexpected project id/number"),
            new WorkflowBoardProvisionFailedException(
                "could not create the Workflow board for " + REPOSITORY + ": createProjectV2 failed"
            ),
            new WorkflowStatusFieldNotFoundException("no Status field"),
            new StatusFieldReadFailedException("could not read the status fields of project 7"),
            new StatusOptionMissingException("no Development option"),
            new AmbiguousStatusOptionException("more than one Development option"),
        ];
    }

    private void PrCreateFailsWith(Exception failure)
    {
        this._prCreateService.CreateAsync(
                repository: REPOSITORY,
                head: PR_HEAD,
                baseBranch: null,
                title: PR_TITLE,
                body: PR_BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<PrCreateResponse> PrCreateAsync()
    {
        return WorkflowMcpTools.PrCreateAsync(
            repo: REPOSITORY,
            head: PR_HEAD,
            title: PR_TITLE,
            body: PR_BODY,
            service: this._prCreateService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrReplyReturnsWhatTheServiceAnsweredAsync()
    {
        PrReplyResult expected = new(
            Outcome: PrReplyOutcome.Posted,
            Message: "the reply was posted to the thread of comment 123",
            CommentId: 456,
            InReplyToId: 123,
            Url: new("https://github.com/" + REPOSITORY + "/pull/41#discussion_r456"),
            Rule: null,
            LineNumber: null
        );
        this.PrReplyServiceCallAsync().Returns(expected);

        PrReplyResult actual = await this.PrReplyAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrReplyValidationFailuresAreReportedToTheCallerAsync()
    {
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "body",
            rule: "it must not be empty or whitespace"
        );
        this.PrReplyServiceCallAsync().ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrReplyAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task PrReplyOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrReplyServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrReplyAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<PrReplyResult> PrReplyServiceCallAsync()
    {
        return this._prReplyService.ReplyAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            commentId: "123",
            body: "Thanks",
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrReplyResult> PrReplyAsync()
    {
        return WorkflowMcpTools.PrReplyAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            commentId: "123",
            body: "Thanks",
            service: this._prReplyService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrReviewCommentReturnsWhatTheServiceAnsweredAsync()
    {
        PrReviewCommentResult expected = new(
            Outcome: PrReviewCommentOutcome.Posted,
            Message: "the review comment was posted on src/Program.cs lines 10-12 (LEFT)",
            CommentId: 456,
            Url: new("https://github.com/" + REPOSITORY + "/pull/41#discussion_r456"),
            Rule: null,
            LineNumber: null
        );
        this.PrReviewCommentServiceCallAsync().Returns(expected);

        PrReviewCommentResult actual = await this.PrReviewCommentAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrReviewCommentNotFoundIsReturnedAsAnOutcomeAsync()
    {
        PrReviewCommentResult expected = new(
            Outcome: PrReviewCommentOutcome.NotFound,
            Message: "the pull request " + REPOSITORY + "#41 was not found",
            CommentId: null,
            Url: null,
            Rule: null,
            LineNumber: null
        );
        this.PrReviewCommentServiceCallAsync().Returns(expected);

        PrReviewCommentResult actual = await this.PrReviewCommentAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrReviewCommentValidationFailuresAreReportedToTheCallerAsync()
    {
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "path",
            rule: "it must not contain an empty, . or .. segment"
        );
        this.PrReviewCommentServiceCallAsync().ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrReviewCommentAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task PrReviewCommentOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrReviewCommentServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrReviewCommentAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<PrReviewCommentResult> PrReviewCommentServiceCallAsync()
    {
        return this._prReviewCommentService.PostAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            path: "src/Program.cs",
            line: 12,
            startLine: 10,
            side: "LEFT",
            body: "Consider a guard here",
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrReviewCommentResult> PrReviewCommentAsync()
    {
        return WorkflowMcpTools.PrReviewCommentAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            path: "src/Program.cs",
            line: 12,
            body: "Consider a guard here",
            service: this._prReviewCommentService,
            startLine: 10,
            side: "LEFT",
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrDiffReturnsWhatTheServiceAnsweredAsync()
    {
        PrDiffResult expected = new(
            Outcome: PrDiffOutcome.Success,
            Message: "read the changed files of " + REPOSITORY + "#41",
            Mode: PrDiffMode.Stat,
            Diff: null,
            Files: [new(Status: null, Path: "README.md", Additions: 2, Deletions: 1)]
        );
        this._prDiffService.DiffAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                mode: "stat",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PrDiffResult actual = await WorkflowMcpTools.PrDiffAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._prDiffService,
            mode: "stat",
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrDiffPassesNoModeWhenNoneIsGivenAsync()
    {
        PrDiffResult expected = new(
            Outcome: PrDiffOutcome.Success,
            Message: "read the diff of " + REPOSITORY + "#41",
            Mode: PrDiffMode.Diff,
            Diff: "diff --git a/README.md b/README.md\n",
            Files: null
        );
        this._prDiffService.DiffAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                mode: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        PrDiffResult actual = await WorkflowMcpTools.PrDiffAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._prDiffService,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrHandOffReturnsWhatTheServiceAnsweredAsync()
    {
        PrHandOffResult expected = new(
            Outcome: PrHandOffOutcome.HandedOff,
            Message: REPOSITORY + "#41 was handed off for human review; auto-merge on",
            HeadSha: "0123456789abcdef0123456789abcdef01234567",
            ReviewRecordUrl: new("https://github.com/" + REPOSITORY + "/pull/41#issuecomment-456"),
            AutoMerge: PrHandOffAutoMerge.On,
            AutoMergeReason: null,
            StepsDone: null,
            Rule: null,
            LineNumber: null
        );
        this.PrHandOffServiceCallAsync().Returns(expected);

        PrHandOffResult actual = await this.PrHandOffAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrHandOffValidationFailuresAreReportedToTheCallerAsync()
    {
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "description",
            rule: "it must not be empty or whitespace"
        );
        this.PrHandOffServiceCallAsync().ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrHandOffAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task PrHandOffOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrHandOffServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrHandOffAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<PrHandOffResult> PrHandOffServiceCallAsync()
    {
        return this._prHandOffService.HandOffAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            title: "feat(tools): hand off",
            description: "Closes #55",
            record: "clean",
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrHandOffResult> PrHandOffAsync()
    {
        return WorkflowMcpTools.PrHandOffAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            title: "feat(tools): hand off",
            description: "Closes #55",
            service: this._prHandOffService,
            record: "clean",
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrFinaliseDependencyReturnsWhatTheServiceAnsweredAsync()
    {
        PrFinaliseDependencyResult expected = new(
            Outcome: PrFinaliseDependencyOutcome.Finalised,
            Message: REPOSITORY + "#41 was finalised; auto-merge on",
            HeadSha: "0123456789abcdef0123456789abcdef01234567",
            AutoMerge: PrHandOffAutoMerge.On,
            AutoMergeReason: null,
            StepsDone: null,
            Rule: null
        );
        this.PrFinaliseDependencyServiceCallAsync().Returns(expected);

        PrFinaliseDependencyResult actual = await this.PrFinaliseDependencyAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrFinaliseDependencyValidationFailuresAreReportedToTheCallerAsync()
    {
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "pr",
            rule: "must be above 0"
        );
        this.PrFinaliseDependencyServiceCallAsync().ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrFinaliseDependencyAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task PrFinaliseDependencyOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrFinaliseDependencyServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrFinaliseDependencyAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<PrFinaliseDependencyResult> PrFinaliseDependencyServiceCallAsync()
    {
        return this._prFinaliseDependencyService.FinaliseAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrFinaliseDependencyResult> PrFinaliseDependencyAsync()
    {
        return WorkflowMcpTools.PrFinaliseDependencyAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._prFinaliseDependencyService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrAutoMergeReturnsWhatTheServiceAnsweredAsync()
    {
        PrAutoMergeResult expected = new(
            Outcome: PrAutoMergeOutcome.Queued,
            Message: REPOSITORY + "#41 is in the merge queue at " + AUTO_MERGE_HEAD_SHA,
            HeadSha: AUTO_MERGE_HEAD_SHA,
            MergeQueue: true,
            Rule: null
        );
        this.PrAutoMergeServiceCallAsync().Returns(expected);

        PrAutoMergeResult actual = await this.PrAutoMergeAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrAutoMergeValidationFailuresAreReportedToTheCallerAsync()
    {
        ParameterValidationException failure = ParameterValidationException.For(
            parameterName: "headSha",
            rule: "must be a commit SHA"
        );
        this.PrAutoMergeServiceCallAsync().ThrowsAsync(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrAutoMergeAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task PrAutoMergeOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrAutoMergeServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrAutoMergeAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private ValueTask<PrAutoMergeResult> PrAutoMergeServiceCallAsync()
    {
        return this._prAutoMergeService.EnableAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            expectedHeadSha: AUTO_MERGE_HEAD_SHA,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrAutoMergeResult> PrAutoMergeAsync()
    {
        return WorkflowMcpTools.PrAutoMergeAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            headSha: AUTO_MERGE_HEAD_SHA,
            service: this._prAutoMergeService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrTakeBackReturnsWhatTheServiceAnsweredAsync()
    {
        PrTakeBackResult expected = new(
            Outcome: PrTakeBackOutcome.TakenBack,
            Message: REPOSITORY + "#41 was taken back: auto-merge off, draft, Development",
            CommentUrl: new("https://github.com/" + REPOSITORY + "/pull/41#issuecomment-456"),
            AutoMergeWasOn: true,
            AlreadyDraft: false,
            StepsDone: ["auto-merge off", "draft", "Workflow board set to Development", "comment posted"],
            Rule: null,
            LineNumber: null
        );
        this.PrTakeBackServiceCallAsync().Returns(expected);

        PrTakeBackResult actual = await this.PrTakeBackAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrTakeBackFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrTakeBackFailures())
        {
            this.PrTakeBackServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrTakeBackAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrTakeBackOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrTakeBackServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrTakeBackAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrTakeBackFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "body", rule: "the body is empty"),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new WorkflowBoardNotFoundException("no Workflow board"),
            new WorkflowBoardAmbiguousException("more than one Workflow board"),
            new WorkflowBoardInvalidException("unexpected project id/number"),
            new WorkflowStatusFieldNotFoundException("no Status field"),
            new StatusFieldReadFailedException("could not read the status fields of project 7"),
            new StatusOptionMissingException("no Development option"),
            new AmbiguousStatusOptionException("more than one Development option"),
        ];
    }

    private ValueTask<PrTakeBackResult> PrTakeBackServiceCallAsync()
    {
        return this._prTakeBackService.TakeBackAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            body: "Taking this back to fix the review findings.",
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrTakeBackResult> PrTakeBackAsync()
    {
        return WorkflowMcpTools.PrTakeBackAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            body: "Taking this back to fix the review findings.",
            service: this._prTakeBackService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrEditReturnsWhatTheServiceAnsweredAsync()
    {
        PrEditResult expected = new(
            Outcome: PrEditOutcome.Edited,
            Message: REPOSITORY + "#41 was edited",
            Url: new("https://github.com/" + REPOSITORY + "/pull/41"),
            Rule: null,
            LineNumber: null,
            OldPriority: null,
            NewPriority: "Low"
        );
        this.PrEditServiceCallAsync().Returns(expected);

        PrEditResult actual = await this.PrEditAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrEditFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in PrEditFailures())
        {
            this.PrEditServiceCallAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrEditAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrEditOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrEditServiceCallAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrEditAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> PrEditFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "pr", rule: "must be above 0"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
        ];
    }

    private ValueTask<PrEditResult> PrEditServiceCallAsync()
    {
        return this._prEditService.EditAsync(
            repository: REPOSITORY,
            pullRequest: PULL_REQUEST,
            title: "feat(tools): edit",
            body: "Closes #44",
            priority: EDIT_PRIORITY,
            assignSelf: true,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<PrEditResult> PrEditAsync()
    {
        return WorkflowMcpTools.PrEditAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._prEditService,
            title: "feat(tools): edit",
            body: "Closes #44",
            assignSelf: true,
            priority: EDIT_PRIORITY,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task CommentAddReturnsThePostedCommentAsync()
    {
        CommentAddResult expected = new(
            Outcome: CommentAddOutcome.Posted,
            Message: "the comment was posted on " + REPOSITORY + "#41",
            Url: new("https://github.com/" + REPOSITORY + "/pull/41#issuecomment-99"),
            Rule: null,
            LineNumber: null
        );
        this.CommentAddReturns(expected);

        CommentAddResult actual = await this.CommentAddAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task CommentAddReturnsARefusalAsAResultAsync()
    {
        CommentAddResult expected = new(
            Outcome: CommentAddOutcome.Refused,
            Message: "body refused: approval keyword (line 3)",
            Url: null,
            Rule: "approval keyword",
            LineNumber: 3
        );
        this.CommentAddReturns(expected);

        CommentAddResult actual = await this.CommentAddAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task CommentAddFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in CommentAddFailures())
        {
            this.CommentAddFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.CommentAddAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task CommentAddOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.CommentAddFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.CommentAddAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> CommentAddFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "pr", rule: "exactly one of pr or issue must be given"),
            new ParameterValidationException("the body is empty"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
        ];
    }

    private void CommentAddReturns(CommentAddResult result)
    {
        this._commentAddService.AddAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                body: COMMENT_BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(result);
    }

    private void CommentAddFailsWith(Exception failure)
    {
        this._commentAddService.AddAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                body: COMMENT_BODY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<CommentAddResult> CommentAddAsync()
    {
        IRequestToolMode toolMode = GetSubstitute<IRequestToolMode>();
        toolMode.Current.Returns(ToolModes.All);

        return WorkflowMcpTools.CommentAddAsync(
            repo: REPOSITORY,
            body: COMMENT_BODY,
            service: this._commentAddService,
            toolMode: toolMode,
            pr: PULL_REQUEST,
            issue: null,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task BodyCheckReturnsAPassAsync()
    {
        BodyCheckResult expected = new(Outcome: BodyCheckOutcome.Passed, Rule: null, Line: null, Message: null);
        this.BodyCheckReturns(expected);

        BodyCheckResult actual = await this.BodyCheckAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task BodyCheckReturnsARefusalAsAResultAsync()
    {
        BodyCheckResult expected = new(
            Outcome: BodyCheckOutcome.Refused,
            Rule: "host path",
            Line: 3,
            Message: "body refused: host path (line 3)"
        );
        this.BodyCheckReturns(expected);

        BodyCheckResult actual = await this.BodyCheckAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task BodyCheckFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in BodyCheckFailures())
        {
            this.BodyCheckFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.BodyCheckAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task BodyCheckOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.BodyCheckFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.BodyCheckAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> BodyCheckFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new ParameterValidationException("the body is empty"),
            new RepositoryNotFoundException("the repository being written to was not found"),
            new RepositoryVisibilityLookupFailedException(
                "the visibility of a referenced repository could not be read"
            ),
            new LeakCheckFailedException("the text could not be checked for leaks in time"),
        ];
    }

    private void BodyCheckReturns(BodyCheckResult result)
    {
        this._bodyCheckService.CheckAsync(
                repository: REPOSITORY,
                body: BODY_TO_CHECK,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(result);
    }

    private void BodyCheckFailsWith(Exception failure)
    {
        this._bodyCheckService.CheckAsync(
                repository: REPOSITORY,
                body: BODY_TO_CHECK,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<BodyCheckResult> BodyCheckAsync()
    {
        return WorkflowMcpTools.BodyCheckAsync(
            repo: REPOSITORY,
            body: BODY_TO_CHECK,
            service: this._bodyCheckService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task ClosingIssueLabelsReturnsWhatTheServiceReadAsync()
    {
        ClosingIssueLabelsResponse expected = new(Labels: ["enhancement"], Complete: true, FailedReferences: []);
        this.ClosingIssueLabelsReturns(expected);

        ClosingIssueLabelsResponse actual = await this.ClosingIssueLabelsAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task ClosingIssueLabelsFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ClosingIssueLabelsFailures())
        {
            this.ClosingIssueLabelsFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.ClosingIssueLabelsAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task ClosingIssueLabelsOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.ClosingIssueLabelsFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.ClosingIssueLabelsAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> ClosingIssueLabelsFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            ParameterValidationException.For(parameterName: "pullRequest", rule: "must be above 0"),
            new ClosingIssueLabelsFailedException(
                "could not read the closing issues of credfeto/credfeto-workflow-mcp#41"
            ),
        ];
    }

    private void ClosingIssueLabelsReturns(ClosingIssueLabelsResponse result)
    {
        this._closingIssueLabelsService.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(result);
    }

    private void ClosingIssueLabelsFailsWith(Exception failure)
    {
        this._closingIssueLabelsService.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<ClosingIssueLabelsResponse> ClosingIssueLabelsAsync()
    {
        return WorkflowMcpTools.ClosingIssueLabelsAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._closingIssueLabelsService,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task PrChecksReturnsWhatTheServiceReadAsync()
    {
        PrChecksResponse expected = new(
            Repo: REPOSITORY,
            Sha: SHA,
            Verdict: PrChecksVerdict.Passed,
            Passed: 1,
            Failed: 0,
            Pending: 0,
            NotReported: 0,
            RunningCheckRuns: 0,
            Checks: []
        );
        this._prChecksService.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                sha: null,
                branch: null,
                all: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IPrChecksOutput actual = await this.PrChecksAsync();

        Assert.Same(expected: expected, actual: actual);
        await this
            ._prChecksService.DidNotReceiveWithAnyArgs()
            .ReadRequiredOnlyAsync(
                repository: default!,
                pullRequest: default,
                sha: default,
                branch: default,
                all: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task PrChecksPassesShaBranchAndAllThroughAsync()
    {
        PrChecksResponse expected = new(
            Repo: REPOSITORY,
            Sha: SHA,
            Verdict: PrChecksVerdict.Pending,
            Passed: 0,
            Failed: 0,
            Pending: 1,
            NotReported: 0,
            RunningCheckRuns: 0,
            Checks: []
        );
        this._prChecksService.ReadAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: SHA,
                branch: BRANCH,
                all: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IPrChecksOutput actual = await WorkflowMcpTools.PrChecksAsync(
            repo: REPOSITORY,
            service: this._prChecksService,
            sha: SHA,
            branch: BRANCH,
            all: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrChecksRequiredOnlyReturnsWhatTheServiceReadAsync()
    {
        BranchRequiredChecksResponse expected = new(Repo: REPOSITORY, Branch: BRANCH, Checks: ["build", "lint"]);
        this._prChecksService.ReadRequiredOnlyAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: null,
                branch: BRANCH,
                all: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IPrChecksOutput actual = await this.PrChecksRequiredOnlyAsync();

        Assert.Same(expected: expected, actual: actual);
        await this
            ._prChecksService.DidNotReceiveWithAnyArgs()
            .ReadAsync(
                repository: default!,
                pullRequest: default,
                sha: default,
                branch: default,
                all: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task PrChecksRequiredOnlyPassesEveryTargetThroughAsync()
    {
        BranchRequiredChecksResponse expected = new(Repo: REPOSITORY, Branch: BRANCH, Checks: []);
        this._prChecksService.ReadRequiredOnlyAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                sha: SHA,
                branch: BRANCH,
                all: true,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        IPrChecksOutput actual = await WorkflowMcpTools.PrChecksAsync(
            repo: REPOSITORY,
            service: this._prChecksService,
            pr: PULL_REQUEST,
            sha: SHA,
            branch: BRANCH,
            all: true,
            requiredOnly: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task PrChecksRequiredOnlyBranchNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksRequiredOnlyFailureReportedAsync(
            new BranchNotFoundException("the branch " + BRANCH + " was not found in " + REPOSITORY)
        );
    }

    [Fact]
    public Task PrChecksRequiredOnlyRepositoryNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksRequiredOnlyFailureReportedAsync(
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            )
        );
    }

    [Fact]
    public Task PrChecksRequiredOnlyUnreadableRequiredChecksAreReportedToTheCallerAsync()
    {
        return this.AssertPrChecksRequiredOnlyFailureReportedAsync(
            new RequiredChecksUnreadableException(
                "could not read the required checks of " + REPOSITORY + " branch " + BRANCH
            )
        );
    }

    [Fact]
    public Task PrChecksRequiredOnlyInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksRequiredOnlyFailureReportedAsync(
            ParameterValidationException.For(parameterName: "branch", rule: "must be given with requiredOnly")
        );
    }

    [Fact]
    public async Task PrChecksRequiredOnlyOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrChecksRequiredOnlyFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrChecksRequiredOnlyAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public Task PrChecksPullRequestNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#41 was not found")
        );
    }

    [Fact]
    public Task PrChecksCommitNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new CommitNotFoundException("the commit " + SHA + " was not found in " + REPOSITORY)
        );
    }

    [Fact]
    public Task PrChecksBranchNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new BranchNotFoundException("the branch " + BRANCH + " was not found in " + REPOSITORY)
        );
    }

    [Fact]
    public Task PrChecksRepositoryNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            )
        );
    }

    [Fact]
    public Task PrChecksUnreadableRequiredChecksAreReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new RequiredChecksUnreadableException(
                "could not read the required checks of " + REPOSITORY + " branch " + BRANCH
            )
        );
    }

    [Fact]
    public Task PrChecksUnreadableChecksAreReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            new PrChecksUnreadableException("could not read the checks of " + REPOSITORY + " commit " + SHA)
        );
    }

    [Fact]
    public Task PrChecksInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertPrChecksFailureReportedAsync(
            ParameterValidationException.For(parameterName: "pr", rule: "give exactly one of pr, sha or branch")
        );
    }

    [Fact]
    public async Task PrChecksOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.PrChecksServiceFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrChecksAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task WorkflowStatusCheckReturnsWhatTheServiceReadForAPullRequestAsync()
    {
        WorkflowStatusCheckResult expected = new(
            Outcome: WorkflowStatusCheckOutcome.Found,
            State: "Development",
            Message: null
        );
        this._workflowStatusCheckService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowStatusCheckResult actual = await this.WorkflowStatusCheckAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowStatusCheckPassesTheIssueThroughAsync()
    {
        WorkflowStatusCheckResult expected = new(Outcome: WorkflowStatusCheckOutcome.Unset, State: null, Message: null);
        this._workflowStatusCheckService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowStatusCheckResult actual = await WorkflowMcpTools.WorkflowStatusCheckAsync(
            repo: REPOSITORY,
            service: this._workflowStatusCheckService,
            issue: ISSUE,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task WorkflowStatusCheckBoardNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusCheckFailureReportedAsync(
            new WorkflowBoardNotFoundException("no Workflow board is linked to " + REPOSITORY)
        );
    }

    [Fact]
    public Task WorkflowStatusCheckAmbiguousBoardIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusCheckFailureReportedAsync(
            new WorkflowBoardAmbiguousException("more than one Workflow board is linked to " + REPOSITORY)
        );
    }

    [Fact]
    public Task WorkflowStatusCheckInvalidBoardIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusCheckFailureReportedAsync(
            new WorkflowBoardInvalidException("the Workflow board linked to " + REPOSITORY + " is invalid")
        );
    }

    [Fact]
    public Task WorkflowStatusCheckBoardReadFailureIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusCheckFailureReportedAsync(
            new BoardReadFailedException("could not read the Workflow board status of " + REPOSITORY + "#41")
        );
    }

    [Fact]
    public Task WorkflowStatusCheckInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusCheckFailureReportedAsync(
            ParameterValidationException.For(parameterName: "pr", rule: "exactly one of pr or issue must be given")
        );
    }

    [Fact]
    public async Task WorkflowStatusCheckOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.WorkflowStatusCheckServiceFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.WorkflowStatusCheckAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private async Task AssertWorkflowStatusCheckFailureReportedAsync(Exception failure)
    {
        this.WorkflowStatusCheckServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.WorkflowStatusCheckAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void WorkflowStatusCheckServiceFailsWith(Exception failure)
    {
        this._workflowStatusCheckService.CheckAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<WorkflowStatusCheckResult> WorkflowStatusCheckAsync()
    {
        return WorkflowMcpTools.WorkflowStatusCheckAsync(
            repo: REPOSITORY,
            service: this._workflowStatusCheckService,
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task WorkflowStatusSetReturnsWhatTheServiceSetForAPullRequestAsync()
    {
        WorkflowStatusSetResponse expected = new(
            ItemUrl: new(
                uriString: "https://github.com/credfeto/credfeto-workflow-mcp/pull/41",
                uriKind: UriKind.Absolute
            ),
            Status: STATUS
        );
        this._workflowStatusSetService.SetAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                status: STATUS,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowStatusSetResponse actual = await this.WorkflowStatusSetAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowStatusSetPassesTheIssueThroughAsync()
    {
        WorkflowStatusSetResponse expected = new(
            ItemUrl: new(
                uriString: "https://github.com/credfeto/credfeto-workflow-mcp/issues/16",
                uriKind: UriKind.Absolute
            ),
            Status: STATUS
        );
        this._workflowStatusSetService.SetAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                status: STATUS,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowStatusSetResponse actual = await WorkflowMcpTools.WorkflowStatusSetAsync(
            repo: REPOSITORY,
            status: STATUS,
            service: this._workflowStatusSetService,
            issue: ISSUE,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("approved")]
    [InlineData("APPROVED")]
    [InlineData("aPpRoVeD")]
    public async Task WorkflowStatusSetRefusesTheHumanGateWithoutCallingTheServiceAsync(string status)
    {
        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            WorkflowMcpTools.WorkflowStatusSetAsync(
                repo: REPOSITORY,
                status: status,
                service: this._workflowStatusSetService,
                pr: PULL_REQUEST,
                cancellationToken: this.CancellationToken()
            )
        );

        Assert.Equal(expected: "only a human can move an item to Approved, on the board", actual: exception.Message);
        _ = await this
            ._workflowStatusSetService.DidNotReceiveWithAnyArgs()
            .SetAsync(
                repository: default!,
                pullRequest: default,
                issue: default,
                status: default!,
                cancellationToken: this.CancellationToken()
            );
    }

    [Theory]
    [InlineData("Not Started")]
    [InlineData("Planning")]
    [InlineData("Development")]
    [InlineData("AI Simplify")]
    [InlineData("AI Review")]
    [InlineData("AI Security Review")]
    [InlineData("AI Coverage")]
    [InlineData("Human Review")]
    [InlineData("Complete")]
    [InlineData("not started")]
    public async Task WorkflowStatusSetPassesEveryOtherStateToTheServiceAsync(string status)
    {
        WorkflowStatusSetResponse expected = new(
            ItemUrl: new(
                uriString: "https://github.com/credfeto/credfeto-workflow-mcp/pull/41",
                uriKind: UriKind.Absolute
            ),
            Status: status
        );
        this._workflowStatusSetService.SetAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                status: status,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowStatusSetResponse actual = await WorkflowMcpTools.WorkflowStatusSetAsync(
            repo: REPOSITORY,
            status: status,
            service: this._workflowStatusSetService,
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public Task WorkflowStatusSetInvalidParameterIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            ParameterValidationException.For(parameterName: "pr", rule: "exactly one of pr or issue must be given")
        );
    }

    [Fact]
    public Task WorkflowStatusSetUnknownStateIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new UnknownWorkflowStateException("unknown --status (valid: Development)")
        );
    }

    [Fact]
    public Task WorkflowStatusSetBoardNotFoundIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new WorkflowBoardNotFoundException("no Workflow board is linked to " + REPOSITORY)
        );
    }

    [Fact]
    public Task WorkflowStatusSetAmbiguousBoardIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new WorkflowBoardAmbiguousException("more than one Workflow board is linked to " + REPOSITORY)
        );
    }

    [Fact]
    public Task WorkflowStatusSetInvalidBoardIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new WorkflowBoardInvalidException("the Workflow board linked to " + REPOSITORY + " is invalid")
        );
    }

    [Fact]
    public Task WorkflowStatusSetMissingStatusFieldIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new WorkflowStatusFieldNotFoundException("the Workflow board has no Status field")
        );
    }

    [Fact]
    public Task WorkflowStatusSetStatusFieldReadFailureIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new StatusFieldReadFailedException("could not read the Workflow board Status field")
        );
    }

    [Fact]
    public Task WorkflowStatusSetMissingStatusOptionIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new StatusOptionMissingException("the Workflow board has no Development option")
        );
    }

    [Fact]
    public Task WorkflowStatusSetAmbiguousStatusOptionIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new AmbiguousStatusOptionException("the Workflow board has more than one Development option")
        );
    }

    [Fact]
    public Task WorkflowStatusSetBoardWriteFailureIsReportedToTheCallerAsync()
    {
        return this.AssertWorkflowStatusSetFailureReportedAsync(
            new BoardWriteException("could not set the Workflow board status of " + REPOSITORY + "#41")
        );
    }

    [Fact]
    public async Task WorkflowStatusSetOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.WorkflowStatusSetServiceFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.WorkflowStatusSetAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private async Task AssertWorkflowStatusSetFailureReportedAsync(Exception failure)
    {
        this.WorkflowStatusSetServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.WorkflowStatusSetAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void WorkflowStatusSetServiceFailsWith(Exception failure)
    {
        this._workflowStatusSetService.SetAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                status: STATUS,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<WorkflowStatusSetResponse> WorkflowStatusSetAsync()
    {
        return WorkflowMcpTools.WorkflowStatusSetAsync(
            repo: REPOSITORY,
            status: STATUS,
            service: this._workflowStatusSetService,
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertPrChecksFailureReportedAsync(Exception failure)
    {
        this.PrChecksServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrChecksAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void PrChecksServiceFailsWith(Exception failure)
    {
        this._prChecksService.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                sha: null,
                branch: null,
                all: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IPrChecksOutput> PrChecksAsync()
    {
        return WorkflowMcpTools.PrChecksAsync(
            repo: REPOSITORY,
            service: this._prChecksService,
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertPrChecksRequiredOnlyFailureReportedAsync(Exception failure)
    {
        this.PrChecksRequiredOnlyFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.PrChecksRequiredOnlyAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void PrChecksRequiredOnlyFailsWith(Exception failure)
    {
        this._prChecksService.ReadRequiredOnlyAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: null,
                branch: BRANCH,
                all: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IPrChecksOutput> PrChecksRequiredOnlyAsync()
    {
        return WorkflowMcpTools.PrChecksAsync(
            repo: REPOSITORY,
            service: this._prChecksService,
            branch: BRANCH,
            requiredOnly: true,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertIssueViewFailureReportedAsync(Exception failure)
    {
        this.IssueServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueViewAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void IssueServiceFailsWith(Exception failure)
    {
        this._issueService.ViewAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                includeComments: false,
                since: null,
                author: null,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssueViewResponse> IssueViewAsync()
    {
        return WorkflowMcpTools.IssueViewAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            service: this._issueService,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertIssuePlanStatusFailureReportedAsync(Exception failure)
    {
        this.IssuePlanStatusFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.IssuePlanStatusAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void IssuePlanStatusFailsWith(Exception failure)
    {
        this._issuePlanStatusReader.ReadAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<IssuePlanStatus> IssuePlanStatusAsync()
    {
        return WorkflowMcpTools.IssuePlanStatusAsync(
            repo: REPOSITORY,
            issue: ISSUE,
            reader: this._issuePlanStatusReader,
            cancellationToken: this.CancellationToken()
        );
    }

    private static PullRequestView CreateView(string title, string state)
    {
        return new(
            Pr: REPOSITORY + "#41",
            State: state,
            Draft: null,
            Title: title,
            Url: null,
            Base: null,
            Head: null,
            HeadSha: null,
            AutoMerge: null,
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
        );
    }

    [Fact]
    public async Task LabelAddReturnsWhatTheServiceChangedAsync()
    {
        IReadOnlyList<string> labels = ["Bug"];
        LabelChangeResponse expected = new(Repository: REPOSITORY, Number: PULL_REQUEST, Labels: ["Bug"]);
        this._labelService.AddAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                issue: null,
                labels: labels,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        LabelChangeResponse actual = await WorkflowMcpTools.LabelAddAsync(
            repo: REPOSITORY,
            labels: labels,
            service: this._labelService,
            toolMode: AllModes(),
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task LabelRemoveReturnsWhatTheServiceChangedAsync()
    {
        IReadOnlyList<string> labels = ["Bug"];
        LabelChangeResponse expected = new(Repository: REPOSITORY, Number: ISSUE, Labels: []);
        this._labelService.RemoveAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: ISSUE,
                labels: labels,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        LabelChangeResponse actual = await WorkflowMcpTools.LabelRemoveAsync(
            repo: REPOSITORY,
            labels: labels,
            service: this._labelService,
            toolMode: AllModes(),
            issue: ISSUE,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task LabelFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in LabelFailures())
        {
            await this.AssertLabelAddFailureReportedAsync(failure);
            await this.AssertLabelRemoveFailureReportedAsync(failure);
        }
    }

    [Fact]
    public async Task LabelAddOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.LabelAddFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.LabelAddAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task LabelRemoveOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.LabelRemoveFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.LabelRemoveAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> LabelFailures()
    {
        return
        [
            new LabelRefusedException(
                "the label Urgent was refused: a priority label may only be changed by a human; set it with pr_edit and priority, or copy a closing issue's labels with pr_sync_labels"
            ),
            new LabelChangeFailedException("could not change the labels of " + REPOSITORY + "#41"),
            new PullRequestNotFoundException("pull request " + REPOSITORY + "#41 was not found"),
            new IssueNotFoundException("issue " + REPOSITORY + "#16 was not found"),
            ParameterValidationException.For(parameterName: "labels", rule: "at least one label must be given"),
        ];
    }

    private async Task AssertLabelAddFailureReportedAsync(Exception failure)
    {
        this.LabelAddFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.LabelAddAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private async Task AssertLabelRemoveFailureReportedAsync(Exception failure)
    {
        this.LabelRemoveFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.LabelRemoveAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void LabelAddFailsWith(Exception failure)
    {
        this._labelService.AddAsync(
                repository: REPOSITORY,
                pullRequest: Arg.Any<int?>(),
                issue: Arg.Any<int?>(),
                labels: Arg.Any<IReadOnlyList<string>>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private void LabelRemoveFailsWith(Exception failure)
    {
        this._labelService.RemoveAsync(
                repository: REPOSITORY,
                pullRequest: Arg.Any<int?>(),
                issue: Arg.Any<int?>(),
                labels: Arg.Any<IReadOnlyList<string>>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private static IRequestToolMode AllModes()
    {
        IRequestToolMode toolMode = GetSubstitute<IRequestToolMode>();
        toolMode.Current.Returns(ToolModes.All);

        return toolMode;
    }

    private Task<LabelChangeResponse> LabelAddAsync()
    {
        return WorkflowMcpTools.LabelAddAsync(
            repo: REPOSITORY,
            labels: ["Bug"],
            service: this._labelService,
            toolMode: AllModes(),
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<LabelChangeResponse> LabelRemoveAsync()
    {
        return WorkflowMcpTools.LabelRemoveAsync(
            repo: REPOSITORY,
            labels: ["Bug"],
            service: this._labelService,
            toolMode: AllModes(),
            pr: PULL_REQUEST,
            cancellationToken: this.CancellationToken()
        );
    }

    [Fact]
    public async Task LabelCreateReturnsWhatTheServiceDidAsync()
    {
        LabelCreateResponse expected = new(
            Outcome: LabelCreateOutcome.Updated,
            Repository: REPOSITORY,
            Name: "Bug",
            Colour: "d73a4a",
            Description: "Generic bug fix"
        );
        this._labelService.CreateAsync(
                repository: REPOSITORY,
                name: "bug",
                description: "Generic bug fix",
                colour: "D73A4A",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        LabelCreateResponse actual = await WorkflowMcpTools.LabelCreateAsync(
            repo: REPOSITORY,
            name: "bug",
            description: "Generic bug fix",
            color: "D73A4A",
            service: this._labelService,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task LabelCreateFailuresAreReportedToTheCallerAsync()
    {
        IReadOnlyList<Exception> failures =
        [
            new LabelChangeFailedException("could not create the label 'Bug' in " + REPOSITORY),
            new RepositoryNotFoundException("the repository " + REPOSITORY + " was not found"),
            ParameterValidationException.For(parameterName: "color", rule: "it must be 6 hexadecimal digits"),
        ];

        foreach (Exception failure in failures)
        {
            this.LabelCreateFailsWith(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.LabelCreateAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task LabelCreateOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.LabelCreateFailsWith(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.LabelCreateAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private void LabelCreateFailsWith(Exception failure)
    {
        this._labelService.CreateAsync(
                repository: REPOSITORY,
                name: Arg.Any<string>(),
                description: Arg.Any<string>(),
                colour: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<LabelCreateResponse> LabelCreateAsync()
    {
        return WorkflowMcpTools.LabelCreateAsync(
            repo: REPOSITORY,
            name: "Bug",
            description: "Generic bug fix",
            color: "d73a4a",
            service: this._labelService,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertListFailureReportedAsync(Exception failure)
    {
        this.ListServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.ListAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void ListServiceFailsWith(Exception failure)
    {
        this._listService.ListAsync(
                repository: REPOSITORY,
                issue: Arg.Any<int?>(),
                head: Arg.Any<string?>(),
                labels: Arg.Any<IReadOnlyList<string>?>(),
                closingIssues: Arg.Any<bool>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<PullRequestListResponse> ListAsync()
    {
        return WorkflowMcpTools.PrListAsync(
            repo: REPOSITORY,
            service: this._listService,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task AssertViewFailureReportedAsync(Exception failure)
    {
        this.ViewServiceFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(() => this.ViewAsync(null));

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void ViewServiceFailsWith(Exception failure)
    {
        this._viewService.ViewAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                fields: Arg.Any<IReadOnlyList<string>?>(),
                exactCheckNames: Arg.Any<bool>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<PullRequestView> ViewAsync(IReadOnlyList<string>? fields)
    {
        return WorkflowMcpTools.PrViewAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            service: this._viewService,
            cancellationToken: this.CancellationToken(),
            fields: fields
        );
    }

    private async Task AssertReportedAsync(Exception failure)
    {
        this.ReaderFailsWith(failure);

        McpException exception = await Assert.ThrowsAsync<McpException>(this.ReadAsync);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private void ReaderFailsWith(Exception failure)
    {
        this._reader.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PULL_REQUEST,
                exactBodies: Arg.Any<bool>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<PullRequestComments> ReadAsync()
    {
        return WorkflowMcpTools.PrCommentsAsync(
            repo: REPOSITORY,
            pr: PULL_REQUEST,
            reader: this._reader,
            cancellationToken: this.CancellationToken()
        );
    }
}
