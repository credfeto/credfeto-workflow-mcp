using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Checks;
using Credfeto.Workflow.GitHub.Dependabot;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Runs;
using Credfeto.Workflow.GitHub.Search;
using Credfeto.Workflow.Mcp.Modes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Credfeto.Workflow.Mcp;

[McpServerToolType]
public sealed partial class WorkflowMcpTools
{
    private const string HUMAN_ONLY_STATUS_REFUSAL =
        "only a human can move an item to " + WorkflowStates.APPROVED + ", on the board";

    private const string LABEL_ADD_TOOL = "label_add";

    // The outcome issue_reopen and pr_reopen report when the item was closed and is now open
    private const string REOPENED = "open";

    private const string LABEL_REMOVE_TOOL = "label_remove";

    private const string PRIORITY_EDIT_DESCRIPTION =
        "The priority to give: Security, Urgent, High, Medium or Low, in any case; every other priority label is removed in the same write and a missing label is created with its standard colour. Refused when the item carries Security and another priority is asked for";

    [McpServerTool(Name = "auth_status", Title = "Auth status", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the GitHub login the caller's token authenticates as, the MCP host the caller reached and the GitHub API version the server uses (each empty when there is none) and, when asked for, the core and GraphQL rate limits with each one's remaining count, limit and UTC reset time; never returns a token or header"
    )]
    public static async Task<AuthStatusResponse> AuthStatusAsync(
        IAuthStatusService service,
        [Description("Whether to include the core and GraphQL rate limits; false when not given")]
            bool rateLimit = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ReadAsync(rateLimit: rateLimit, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is NotAuthenticatedException or AuthStatusFailedException)
        {
            // Every one of these messages is fixed text, never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_comments", Title = "Pull request comments", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads every top-level comment, review and inline review thread on a pull request, each with the time it was last updated, or fails rather than return a partial list"
    )]
    public static async Task<PullRequestComments> PrCommentsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPullRequestCommentsReader reader,
        [Description(
            "Whether to return every body byte for byte, trailing line breaks included; false (trailing line breaks dropped) when not given"
        )]
            bool exactBodies = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await reader.ReadAsync(
                repository: repo,
                pullRequest: pr,
                exactBodies: exactBodies,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or PullRequestCommentsIncompleteException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text that never echoes upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_view", Title = "Pull request view", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the requested fields of a pull request, in canonical order; with no fields every field except changed-files, review-requests, milestone, cross-repository, closing-issues, checks, commits, files and body; any fields, including files and body, can be combined in one call"
    )]
    public static async Task<PullRequestView> PrViewAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPullRequestService service,
        [Description(
            "The fields to return: state, draft, title, url, base, head, head-sha, auto-merge, review-decision, merge-state, mergeable, created-at, merged-at, merge-commit, labels, assignees, author, commit-authors, review-requests, milestone, cross-repository, closing-issues, checks (the head commit's check runs and statuses, each with whether GitHub requires it for this pull request), commits (each commit's authors with login, email and name), changed-files, files and body; any of them may be combined"
        )]
            IReadOnlyList<string>? fields = null,
        [Description(
            "Whether to return the checks field's names and contexts exactly as GitHub reports them, control and line-breaking characters included; false (each such character replaced by a space) when not given"
        )]
            bool exactCheckNames = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ViewAsync(
                repository: repo,
                pullRequest: pr,
                fields: fields,
                exactCheckNames: exactCheckNames,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or PullRequestViewFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Never merges and never deletes the head branch, so a closed pull request can always be reopened
    [McpServerTool(
        Name = "pr_close",
        Title = "Pull request close",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Closes an open pull request without merging it or deleting its branch, posting the optional comment first; a pull request that is already closed is left unchanged and a merged one is refused"
    )]
    public static async Task<PullRequestStateChangeResponse> PrCloseAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPullRequestService service,
        [Description("A comment to post on the pull request before closing it")] string? comment = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CloseAsync(
                repository: repo,
                pullRequest: pr,
                comment: comment,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPullRequestStateChangeError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "pr_reopen",
        Title = "Pull request reopen",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Reopens a closed pull request, posting the optional comment first, then moves its Workflow board card from Complete back to Not Started (any other status is left alone, and a board failure is reported in the result's board field, not as an error); a pull request that is already open is left unchanged and a merged one is refused"
    )]
    public static async Task<PullRequestStateChangeResponse> PrReopenAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPullRequestService service,
        IReopenedBoardStatus boardStatus,
        [Description("A comment to post on the pull request before reopening it")] string? comment = null,
        CancellationToken cancellationToken = default
    )
    {
        PullRequestStateChangeResponse response;

        try
        {
            response = await service.ReopenAsync(
                repository: repo,
                pullRequest: pr,
                comment: comment,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPullRequestStateChangeError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }

        return StringComparer.Ordinal.Equals(x: response.Outcome, y: REOPENED)
            ? response with
            {
                Board = await boardStatus.ResetAsync(
                    repository: repo,
                    pullRequest: pr,
                    issue: null,
                    cancellationToken: cancellationToken
                ),
            }
            : response;
    }

    [McpServerTool(Name = "pr_list", Title = "Pull request list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists the open pull requests of a repository in number order with their labels, and on request the issues each closes, keeping only those on the given head branch and carrying every given label, or fails rather than return a partial list"
    )]
    public static async Task<PullRequestListResponse> PrListAsync(
        [Description("The repository, as owner/name")] string repo,
        IPullRequestListService service,
        [Description("The issue number; a pull request whose head branch names it is flagged issue")] int? issue = null,
        [Description("Only pull requests whose head branch is exactly this name")] string? head = null,
        [Description("Only pull requests carrying every one of these labels; compared case-insensitively")]
            IReadOnlyList<string>? labels = null,
        [Description("Whether to also return the issues each pull request closes; false when not given")]
            bool closingIssues = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(
                repository: repo,
                issue: issue,
                head: head,
                labels: labels,
                closingIssues: closingIssues,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or PullRequestListFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "branch_compare", Title = "Branch compare", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Compares two branches of a repository from their merge base: how many commits the head branch is ahead of and behind the base branch, and whether it is identical, ahead, behind or diverged. A missing branch is not found, distinct from a repository that does not exist or cannot be seen"
    )]
    public static async Task<BranchCompareResponse> BranchCompareAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The base branch name, such as main")] string @base,
        [Description("The head branch name, compared against the base")] string head,
        IBranchCompareService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.CompareAsync(
                repository: repo,
                baseBranch: @base,
                headBranch: head,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is BranchNotFoundException
                        or RepositoryNotFoundException
                        or BranchCompareFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: deleting a branch that is already gone is reported as not found
    [McpServerTool(
        Name = "branch_delete",
        Title = "Branch delete",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Deletes a branch of a repository and returns the deleted ref, such as refs/heads/feature. Every rule is checked before anything is written, and the refusal names the rule: the repository's default branch is refused; a branch protected by branch protection or any ruleset is refused; a branch that is the head of an open pull request in the same repository is refused (close it with pr_close first); a branch with commits that are not on the default branch and are in no closed or merged pull request is refused, naming those commits. A rule that cannot be checked fails without deleting. A missing branch is not found, distinct from a repository that does not exist or cannot be seen"
    )]
    public static async Task<BranchDeleteResult> BranchDeleteAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The branch name to delete, such as feature/123-thing")] string branch,
        IBranchDeleteService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.DeleteAsync(repository: repo, branch: branch, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is BranchNotFoundException
                        or RepositoryNotFoundException
                        or BranchDeleteRefusedException
                        or BranchDeleteFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_checks", Title = "Pull request checks", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Judges the checks of a pull request, commit or branch head against the required checks of the branch whose rules apply, giving a passed, failed, pending or no-checks verdict with each check's outcome. A finished check's runId is its check run or status id, not a workflow run id; a finished GitHub Actions check run of the repository also gives workflowRunId, the id run_view, run_log and run_rerun take, and jobId, both left out for commit statuses and other checks. A reported check run also gives its appId and GitHub status (queued, in_progress, completed and so on), both left out for commit statuses, and runningCheckRuns counts every check run on the commit still going: no conclusion and a status of queued, in_progress, waiting, pending or requested. With requiredOnly, give only repo and branch: nothing is judged, and the answer is the repo, the branch and checks, the distinct status check names the branch requires before a merge from branch protection and rulesets combined, empty when it requires none, or a failure rather than a partial list"
    )]
    public static async Task<IPrChecksOutput> PrChecksAsync(
        [Description("The repository, as owner/name")] string repo,
        IPrChecksService service,
        [Description("The pull request number; give exactly one of pr, sha or branch, and not with requiredOnly")]
            int? pr = null,
        [Description(
            "The full 40 character commit id; give exactly one of pr, sha or branch, and not with requiredOnly"
        )]
            string? sha = null,
        [Description(
            "The branch name, whose head is judged; give exactly one of pr, sha or branch. With requiredOnly, the branch whose required checks are listed"
        )]
            string? branch = null,
        [Description("Judge every check that reported, not only the required ones; not with requiredOnly")]
            bool all = false,
        [Description("List only the check names the branch requires, judging nothing; give only repo and branch")]
            bool requiredOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return requiredOnly
                ? await service.ReadRequiredOnlyAsync(
                    repository: repo,
                    pullRequest: pr,
                    sha: sha,
                    branch: branch,
                    all: all,
                    cancellationToken: cancellationToken
                )
                : await service.ReadAsync(
                    repository: repo,
                    pullRequest: pr,
                    sha: sha,
                    branch: branch,
                    all: all,
                    cancellationToken: cancellationToken
                );
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or CommitNotFoundException
                        or BranchNotFoundException
                        or RepositoryNotFoundException
                        or RequiredChecksUnreadableException
                        or PrChecksUnreadableException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_post_merge_runs", Title = "Pull request post-merge runs", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Judges the Actions runs a merged pull request's merge commit started on the branch it merged into, which the pull request's own checks never see. Each workflow is judged by its newest run with the same rules as pr_checks, so an older run a re-run replaced is listed as superseded and not counted. The verdict is Failed if any workflow failed, else Pending if any is still going, else Passed, or NoRuns when the merge started none. Refuses a pull request that is not merged, and more than 200 runs on the merge commit"
    )]
    public static async Task<PrPostMergeRunsResponse> PrPostMergeRunsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrPostMergeRunsService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ReadAsync(repository: repo, pullRequest: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or PullRequestNotMergedException
                        or PrPostMergeRunsFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_checks_wait", Title = "Wait for pull request checks", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Waits up to timeoutMinutes for the checks of a pull request, commit or branch head, judged as pr_checks does: a failure is reported at once, a pass only once the next read of the same head passes too, and checks still pending or not yet reported at the limit are returned as pending or no-checks so the caller can call again. Each check in lastRead has the runId, workflowRunId and jobId pr_checks gives; workflowRunId is the id run_view, run_log and run_rerun take, though they also accept a GitHub Actions check run's runId and read the run that owns it"
    )]
    public static async Task<PrChecksWaitResponse> PrChecksWaitAsync(
        [Description("The repository, as owner/name")] string repo,
        IPrChecksWaitService service,
        IProgress<ProgressNotificationValue> progress,
        [Description("The pull request number; give exactly one of pr, sha or branch")] int? pr = null,
        [Description("The full 40 character commit id; give exactly one of pr, sha or branch")] string? sha = null,
        [Description("The branch name, whose head is judged; give exactly one of pr, sha or branch")]
            string? branch = null,
        [Description("Judge every check that reported, not only the required ones")] bool all = false,
        [Description("How long to wait, in whole minutes from 1 to 5")]
            int timeoutMinutes = PrChecksWaitService.DEFAULT_TIMEOUT_MINUTES,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.WaitAsync(
                repository: repo,
                pullRequest: pr,
                sha: sha,
                branch: branch,
                all: all,
                timeoutMinutes: timeoutMinutes,
                progress: new PrChecksWaitProgress(progress),
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is PrChecksWaitFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_status", Title = "Pull request status", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Summarises a pull request in one call: its metadata, required-check verdict with the failing and pending check names, Workflow board state, when it was last marked ready for review (or created, when it never was), when auto-merge was last enabled (- when it never was), changed-file count and comment activity, or fails rather than return a partial status"
    )]
    public static async Task<PrStatusResponse> PrStatusAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrStatusService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ReadAsync(repository: repo, pullRequest: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsPrStatusError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_export", Title = "Pull request export", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Exports everything about a pull request in one call: every pr_view field (including the checks, commits, files, review requests, closing issues and body), every comment, review and review thread as pr_comments returns them with exactBodies, and the auto-merge request with its merge method, who enabled it and when (null when auto-merge is off), or fails rather than return a partial export"
    )]
    public static async Task<PullRequestExport> PrExportAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrExportService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ExportAsync(repository: repo, pullRequest: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or PullRequestViewFailedException
                        or PullRequestCommentsIncompleteException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_export_fields", Title = "Pull request export fields", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Exports the named fields of a pull request in GitHub's export shapes, as gh pr view --json prints them (labels with ids, colours and descriptions, authors with ids and names, files with additions, deletions and change type, checks with workflow names, URLs and times, and so on), every list read to the end, or fails rather than return a partial list"
    )]
    public static async Task<JsonObject> PrExportFieldsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description(
            "The fields to return, at least one: assignees, author, autoMergeRequest, baseRefName, body, closingIssuesReferences, comments, commits, files, headRefName, headRefOid, isCrossRepository, isDraft, labels, mergeStateStatus, mergeable, milestone, number, reviewDecision, reviewRequests, reviews, state, statusCheckRollup, title and url"
        )]
            IReadOnlyList<string> fields,
        IItemFieldExportService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ExportPullRequestAsync(
                repository: repo,
                pullRequest: pr,
                fields: fields,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is PullRequestNotFoundException
                        or PullRequestViewFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "closing_issue_labels", Title = "Closing issue labels", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Collects the labels of every issue a pull request closes, leaving out Blocked, On Hold and On-Hold in any case, and reports any closing issue whose labels could not be read"
    )]
    public static async Task<ClosingIssueLabelsResponse> ClosingIssueLabelsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IClosingIssueLabelsService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ReadAsync(repository: repo, pullRequest: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is ClosingIssueLabelsFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_view", Title = "Issue view", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Reads the title, state, labels, assignees, milestone and body of an issue or pull request, and on request its comments, oldest first, keeping the most recent 100 that match the filters, each with its author association, last edit time and whole body, plus counts of the comments read, matched and omitted"
    )]
    public static async Task<IssueViewResponse> IssueViewAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue or pull request number")] int issue,
        IIssueService service,
        [Description(
            "Whether to also return the most recent 100 comments that match the filters, oldest first, with their author, author association, creation and last edit times and whole, unmodified body; false when not given, though giving since or author returns comments too"
        )]
            bool comments = false,
        [Description("Only comments created at or after this UTC time, as yyyy-MM-ddTHH:mm:ssZ")] string? since = null,
        [Description("Only comments by this author, as a login or app/<slug>; compared case-insensitively")]
            string? author = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ViewAsync(
                repository: repo,
                issue: issue,
                includeComments: comments,
                since: since,
                author: author,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueViewFailedException
                        or IssueCommentsIncompleteException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_export", Title = "Issue export", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Exports an issue or pull request conversation in one call: what issue_view returns plus every comment, oldest first, each with its author, author association, creation and last edit times and whole, unmodified body, or fails rather than return a partial list"
    )]
    public static async Task<IssueExport> IssueExportAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue or pull request number")] int issue,
        IIssueExportService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ExportAsync(repository: repo, issue: issue, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueViewFailedException
                        or IssueCommentsIncompleteException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_export_fields", Title = "Issue export fields", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Exports the named fields of an issue or pull request in GitHub's export shapes, as gh issue view --json prints them (labels with ids, colours and descriptions, the author and assignees with ids and names, the milestone's fields and every comment), every list read to the end, or fails rather than return a partial list"
    )]
    public static async Task<JsonObject> IssueExportFieldsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue or pull request number")] int issue,
        [Description(
            "The fields to return, at least one: assignees, author, body, comments, labels, milestone, number, state, title and url"
        )]
            IReadOnlyList<string> fields,
        IItemFieldExportService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ExportIssueAsync(
                repository: repo,
                issue: issue,
                fields: fields,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is IssueNotFoundException or IssueViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_plan_approval", Title = "Issue plan approval", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Reads whether the latest implementation plan on an issue has been approved: approved needs a later comment from a repository collaborator or the owner, other than the plan author, this server's account, the PR creator or a configured ignored login, whose prose (not quoted, not code) says approved or LGTM with no question or negation on the line; returns the outcome, when the plan was posted, and who approved it and when"
    )]
    public static async Task<IssuePlanApproval> IssuePlanApprovalAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        IIssuePlanApprovalReader reader,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await reader.ReadAsync(repository: repo, issue: issue, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueViewFailedException
                        or ParameterValidationException
                        or RepositoryNotFoundException
                        or RepoCollaboratorsFailedException
                        or NotAuthenticatedException
                        or AuthStatusFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_plan_status", Title = "Issue plan status", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Reads whether an issue has an implementation plan comment and whether it is blocked, who posted the latest plan and when, and the author, time and approval keyword flag of every comment after it, without any comment body"
    )]
    public static async Task<IssuePlanStatus> IssuePlanStatusAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        IIssuePlanStatusReader reader,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await reader.ReadAsync(repository: repo, issue: issue, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is IssueNotFoundException or IssueViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_search", Title = "Issue search", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Searches the titles and bodies of a repository's issues for text, or only the titles with titleOnly, returning the number, state, title and labels of each match; truncated is true when more matches exist than the limit"
    )]
    public static async Task<IssueSearchResult> IssueSearchAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The words to search for in issue titles and bodies")] string text,
        IIssueSearchService service,
        [Description("Which issues to search: open, closed or all; open when not given")] string? state = null,
        [Description("The most matches to return, from 1 to 100")] int limit = IssueSearchQuery.DEFAULT_LIMIT,
        [Description("Search only the issue titles, not the bodies; false when not given")] bool titleOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.SearchAsync(
                repository: repo,
                text: text,
                state: IssueSearchQuery.State(value: state, parameterName: nameof(state)),
                limit: limit,
                titleOnly: titleOnly,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueSearchRefusedException
                        or IssueSearchFailedException
                        or RepositoryNotFoundException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "pr_search", Title = "Pull request search", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Searches the titles and bodies of a repository's pull requests for text, returning the number, state, head branch and title of each match; truncated is true when more matches exist than the limit"
    )]
    public static async Task<PrSearchResult> PrSearchAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The words to search for in pull request titles and bodies")] string text,
        IPrSearchService service,
        [Description("Which pull requests to search: open, closed, merged or all; open when not given")]
            string? state = null,
        [Description("The most matches to return, from 1 to 100")] int limit = IssueSearchQuery.DEFAULT_LIMIT,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.SearchAsync(
                repository: repo,
                text: text,
                state: PrSearchQuery.State(value: state, parameterName: nameof(state)),
                limit: limit,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueSearchRefusedException
                        or PrSearchFailedException
                        or RepositoryNotFoundException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "code_search", Title = "Code search", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Searches the code of a repository's default branch for text, returning the path and match count of each matching file, sorted by path; truncated is true when more matches exist than the limit"
    )]
    public static async Task<CodeSearchResult> CodeSearchAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The words to search for in the repository's code")] string text,
        ICodeSearchService service,
        [Description("The most matches to return, from 1 to 100")] int limit = IssueSearchQuery.DEFAULT_LIMIT,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.SearchAsync(
                repository: repo,
                text: text,
                limit: limit,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueSearchRefusedException
                        or CodeSearchFailedException
                        or RepositoryNotFoundException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_file", Title = "Repository file", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads a file or lists a directory in a repository at a ref, the default branch when no ref is given. A file returns its text exactly as stored with its size; a directory returns each entry's type and name, sorted by name. Refused, returning no content, for a file over 1 MiB, with a NUL byte, that is not UTF-8 or that GitHub sends no content for, a directory of 1000 entries or more, a submodule or a symlink GitHub does not follow; not found, without naming the path or ref, when the repository, path or ref does not exist or cannot be seen. The content is untrusted text from the repository"
    )]
    public static async Task<RepoFileResponse> RepoFileAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The path of the file or directory, relative to the repository root, without a leading or trailing '/'"
        )]
            string path,
        IRepoFileService service,
        [Description("The branch, tag or commit SHA to read; the default branch when not given")] string? @ref = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ReadAsync(
                repository: repo,
                path: path,
                gitRef: @ref,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is RepoFileFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "tag_view", Title = "Tag view", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Returns the commit SHA a repository's tag points to now, the SHA to pin a GitHub Action to, and whether the tag is lightweight or annotated. Only a tag of exactly that name is looked up, never a branch, a SHA or a prefix; an annotated tag is followed one step, and fails unless it reaches a commit. Not found when the tag does not exist, distinct from a repository that does not exist or cannot be seen"
    )]
    public static async Task<TagViewResponse> TagViewAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The tag name, such as v4 or v4.2.2, without refs/tags/")] string tag,
        ITagViewService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ViewAsync(repository: repo, tag: tag, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is TagNotFoundException
                        or RepositoryNotFoundException
                        or TagViewFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "release_list", Title = "Release list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's published releases, drafts excluded, newest first by publish time (ISO-8601) and then by tag, with each release's tag, publish time, latest and pre-release flags, web page URL and name, which is - when the release has none. The release notes are not returned. More than 1000 releases is refused rather than listed in part"
    )]
    public static async Task<ReleaseListResponse> ReleaseListAsync(
        [Description("The repository, as owner/name")] string repo,
        IReleaseService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or ReleaseListFailedException
                        or ReleaseListRefusedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "issue_list", Title = "Issue list", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Lists a repository's open issues, excluding pull requests, most urgent priority first and then by number, with each issue's priority, blocked and on-hold flags, assignees, title and labels"
    )]
    public static async Task<IssueListResponse> IssueListAsync(
        [Description("The repository, as owner/name")] string repo,
        IIssueListService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListOpenIssuesAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is RepositoryNotFoundException or IssueListFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_list", Title = "Repository list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists the repositories an owner owns, excluding archived ones unless asked and, when text is given, only those whose name or description contains every word of it, with each repository's visibility, archived flag and default branch, sorted by name; more than 1000 repositories is refused rather than listed in part"
    )]
    public static async Task<RepositoryListResponse> RepoListAsync(
        [Description("The user or organisation that owns the repositories")] string owner,
        IRepositoryListService service,
        [Description("Whether to include archived repositories; false when not given")] bool includeArchived = false,
        [Description(
            "The words a repository's name or description must all contain, in any case; every repository when not given"
        )]
            string? text = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(
                owner: owner,
                includeArchived: includeArchived,
                text: text,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueSearchRefusedException
                        or OwnerNotFoundException
                        or RepositoryListFailedException
                        or RepositoryListRefusedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_view", Title = "Repository view", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads a repository's default branch (empty for an empty repository), visibility (PUBLIC, PRIVATE or INTERNAL), whether merge commits, squash merges and rebase merges are allowed (null when GitHub did not say, never false), whether auto-merge is allowed as allowAutoMerge (true or false as GitHub reports it, null when GitHub did not say) and description (empty when none)"
    )]
    public static async Task<RepoViewResult> RepoViewAsync(
        [Description("The repository, as owner/name")] string repo,
        IRepoViewService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ViewAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is RepositoryNotFoundException or RepoViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Idempotent: a fork that already exists is reported rather than created again
    [McpServerTool(
        Name = "repo_fork",
        Title = "Repository fork",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Forks a repository into the caller's own account, for when the caller has no push access to it; safe to call when the fork already exists, which is reported as existing rather than created again. Returns the fork's owner/name and clone URL; a new fork is created by GitHub in the background, so it can take a few minutes before it can be cloned. Refused, naming the rule, when the caller owns the repository; not found when the repository does not exist or the caller cannot see it"
    )]
    public static async Task<RepoForkResult> RepoForkAsync(
        [Description("The repository to fork, as owner/name")] string repo,
        IRepoForkService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ForkAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RepoForkFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Idempotent: a branch already up to date is reported and left alone
    [McpServerTool(
        Name = "repo_sync",
        Title = "Repository sync",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Fast-forwards a branch of a fork from the same branch of the repository it was forked from; use it before branching from or pushing to a fork that may be behind. The fork's default branch when no branch is given. Returns Synced or UpToDate (nothing written) with the branch; Refused, naming the rule and changing nothing, when the repository is not a fork, its branch has commits the upstream does not have so it cannot be fast-forwarded, or GitHub reports a conflict; NotFound when the fork or the branch does not exist or the caller cannot see it"
    )]
    public static async Task<RepoSyncResult> RepoSyncAsync(
        [Description("The fork, as owner/name")] string repo,
        IRepoSyncService service,
        [Description("The branch to fast-forward; the fork's default branch when not given")] string? branch = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.SyncAsync(repository: repo, branch: branch, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RepoSyncFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_invitation_list", Title = "Repository invitation list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists the signed-in caller's repository invitations for repositories of one owner, expired ones included, each with its id, repository, inviter, permission, when it was sent and whether it has expired, sorted by repository; more than 1000 invitations is refused rather than listed in part"
    )]
    public static async Task<RepoInvitationListResponse> RepoInvitationListAsync(
        [Description("The owner whose repositories' invitations are listed")] string owner,
        IRepoInvitationService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(owner: owner, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RepoInvitationFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Idempotent: an invitation already accepted is gone from the caller's list, so it is reported NotFound
    [McpServerTool(
        Name = "repo_invitation_accept",
        Title = "Repository invitation accept",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Accepts one of the signed-in caller's repository invitations, giving the caller the access it grants; it never declines one. Returns Accepted with the repository; Refused, naming the rule and changing nothing, when the invitation is for a repository of another owner or has expired, which only a new invitation from the owner fixes; NotFound when the caller has no invitation with that id"
    )]
    public static async Task<RepoInvitationAcceptResult> RepoInvitationAcceptAsync(
        [Description("The owner the invitation's repository must belong to")] string owner,
        [Description("The invitation's id, from repo_invitation_list")] string id,
        IRepoInvitationService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.AcceptAsync(owner: owner, id: id, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RepoInvitationFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_list", Title = "Workflow list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's GitHub Actions workflows, disabled ones included, with each workflow's name, path and state, sorted by path; more than 1000 workflows is refused rather than listed in part"
    )]
    public static async Task<WorkflowListResponse> WorkflowListAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowListService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or WorkflowListFailedException
                        or WorkflowListRefusedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_dependabot_alerts", Title = "Repository Dependabot alerts", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's Dependabot alerts, newest first, with each alert's number, severity, state, ecosystem, package, manifest path, vulnerable version range, first patched version ('-' when there is none) and GHSA id; a missing repository, alerts being disabled and the caller's token lacking permission to read them are each reported as a distinct error"
    )]
    public static async Task<DependabotAlertsResult> RepoDependabotAlertsAsync(
        [Description("The repository, as owner/name")] string repo,
        IDependabotAlertsService service,
        [Description("Which alerts to list: open, fixed, dismissed, auto_dismissed or all; open when not given")]
            string? state = null,
        [Description("Only the alerts of this severity: low, medium, high or critical; every severity when not given")]
            string? severity = null,
        [Description("The most alerts to return, from 1 to 100")] int limit = DependabotAlertsQuery.DEFAULT_LIMIT,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(
                repository: repo,
                state: state,
                severity: severity,
                limit: limit,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is DependabotAlertsNotFoundException
                        or DependabotAlertsDisabledException
                        or DependabotAlertsPermissionException
                        or DependabotAlertsFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: a repeated call reports the alerts it dismissed as already dismissed rather than dismissed
    [McpServerTool(
        Name = "repo_dependabot_alert_dismiss",
        Title = "Repository Dependabot alert dismiss",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Dismisses open Dependabot alerts of a repository, one at a time in the order given, with a reason and a comment; the comment is leak checked before any alert is read. Each alert is reported as Dismissed, AlreadyDismissed, AlreadyFixed, NotFound, NoPermission (the caller's token cannot dismiss it) or PackageMismatch (it is not for the package given, so it was left open). Any other GitHub failure stops the call with an error naming the alert, and the alerts before it may already be dismissed"
    )]
    public static async Task<DependabotAlertDismissResult> RepoDependabotAlertDismissAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The alert numbers to dismiss, from 1 to 50 of them, each named once")] IReadOnlyList<int> alerts,
        [Description("Why the alerts are dismissed: fix_started, inaccurate, no_bandwidth, not_used or tolerable_risk")]
            string reason,
        [Description(
            "Why the alerts are dismissed, as visible text of at most 280 characters; it is recorded on every alert"
        )]
            string comment,
        IDependabotAlertDismissService service,
        [Description(
            "Only dismiss the alerts for this package, compared ignoring case; any alert for another package is left open"
        )]
            string? package = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.DismissAsync(
                repository: repo,
                alerts: alerts,
                reason: reason,
                comment: comment,
                package: package,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is DependabotAlertDismissRefusedException
                        or DependabotAlertDismissFailedException
                        or ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never the comment or upstream
            // detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_advisories", Title = "Repository security advisories", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's own security advisories, newest first, with each advisory's GHSA id, severity ('-' when there is none), state and summary; a missing repository is reported as a distinct error, and more than 1000 advisories is refused rather than listed in part"
    )]
    public static async Task<SecurityAdvisoriesResult> RepoAdvisoriesAsync(
        [Description("The repository, as owner/name")] string repo,
        ISecurityAdvisoriesService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is SecurityAdvisoriesNotFoundException
                        or SecurityAdvisoriesFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "advisory_view", Title = "Advisory view", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads one GitHub security advisory by its GHSA id: its severity (critical, high, medium, low or unknown), summary, when it was published (ISO-8601), when it was withdrawn (ISO-8601, empty when it has not been) and each affected package's ecosystem, name, vulnerable version range and first patched version (empty when GitHub gives none). A malformed id is refused without asking GitHub; not found when no advisory has that id"
    )]
    public static async Task<AdvisoryViewResult> AdvisoryViewAsync(
        [Description("The GHSA id, such as GHSA-xxxx-xxxx-xxxx")] string ghsa,
        IAdvisoryViewService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ViewAsync(ghsa: ghsa, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is AdvisoryNotFoundException or AdvisoryViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "image_digest", Title = "Image digest", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the digest a container image tag currently points at from its HTTPS registry, anonymously, so only public images can be read: the normalised reference, the digest (sha256:...) of the index or manifest the tag names, its media type and, for a multi-platform index, each platform (os/architecture[/variant]) with its own manifest digest in the order the index lists them. A reference with no registry host is on Docker Hub (postgres:16 is registry-1.docker.io/library/postgres:16) and docker.io is read as registry-1.docker.io. A platform narrows an index's platforms to that one, every variant matching when none is given, and is not found when the index has no such platform; a single-platform manifest lists no platforms and ignores it. A reference that is already pinned to a digest, gives a scheme such as http://, a port or a local or IP address host is refused without asking any registry; not found when the image or tag does not exist or is not public"
    )]
    public static async Task<ImageDigestResult> ImageDigestAsync(
        [Description("The tag reference <registry>/<image>:<tag>, such as ghcr.io/owner/image:1.0 or postgres:16")]
            string reference,
        IImageDigestService service,
        [Description("Optional platform os/architecture[/variant], such as linux/amd64 or linux/arm64/v8")]
            string? platform = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.DigestAsync(
                reference: reference,
                platform: platform,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is ImageNotFoundException or ImageDigestFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "run_list", Title = "Run list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's GitHub Actions runs for one branch or one commit, newest first, started by any event, with each run's id, workflow, status, conclusion, head SHA, event and creation time"
    )]
    public static async Task<RunListResponse> RunListAsync(
        [Description("The repository, as owner/name")] string repo,
        IRunListService service,
        [Description("Only the runs whose head branch is exactly this one; give exactly one of branch or sha")]
            string? branch = null,
        [Description("Only the runs whose head commit is exactly this one, as 40 hexadecimal digits")]
            string? sha = null,
        [Description("Only the runs of this workflow: its file name, such as build.yml, or its name")]
            string? workflow = null,
        [Description("The most runs to return, from 1 to 50")] int limit = RunQuery.DEFAULT_LIMIT,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(
                repository: repo,
                branch: branch,
                sha: sha,
                workflow: workflow,
                limit: limit,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is WorkflowNotFoundException or RunListFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "run_view", Title = "Run view", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads one GitHub Actions run, or the run that owns the job whose id is given, with its status, conclusion, head commit and branch, workflow, event, attempt and creation time, and the jobs of its latest attempt sorted by id; resolvedFrom says whether the id given was the run's (Run) or one of its jobs' (Job)"
    )]
    public static async Task<RunViewResponse> RunViewAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The run's id, or the id of one of its jobs such as the runId pr_checks gives for a GitHub Actions check run, digits only"
        )]
            string run,
        IRunViewService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ViewAsync(repository: repo, run: run, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is RunNotFoundException or RunViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "run_log", Title = "Run log", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the last lines of the logs of a completed GitHub Actions run's failed steps, from its latest attempt, with each line made printable, a line holding a token redacted and long secrets masked; with grep, searches each failed step's whole log instead and returns the matching lines numbered as 'N:', their context lines as 'N-' and gaps as '--', with the total match count and whether more matched than were kept; the outcome is pending while the run or job has not completed and not found when the run or job is not in the repository; given a job's id, only that job's logs are read from the run that owns it, unless job names another; run is the run read and resolvedFrom whether the id given was the run's (Run) or one of its jobs' (Job), both absent when it was neither"
    )]
    public static async Task<RunLogResponse> RunLogAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The run's id, or the id of one of its jobs such as the runId pr_checks gives for a GitHub Actions check run, digits only"
        )]
            string run,
        IRunLogService service,
        [Description("Only this job of the run: its id, digits only")] string? job = null,
        [Description("The most of the last lines of each failed step to keep, from 1 to 2000; ignored with grep")]
            int lines = RunQuery.DEFAULT_LINES,
        [Description(
            "A .NET regular expression, 1 to 256 characters, matched against each sanitised line of each failed step's whole log; POSIX classes such as [[:digit:]] are not supported"
        )]
            string? grep = null,
        [Description("With grep, how many lines to keep before and after each match, from 0 to 20")]
            int context = RunQuery.DEFAULT_CONTEXT,
        [Description("With grep, the most matching lines to keep across the whole run, from 1 to 200")]
            int maxMatches = RunQuery.DEFAULT_MAX_MATCHES,
        [Description("With grep, the line of each failed step's log to start searching from, at least 1")]
            int fromLine = RunQuery.DEFAULT_FROM_LINE,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ReadFailedAsync(
                repository: repo,
                run: run,
                job: job,
                lines: lines,
                grep: grep,
                context: context,
                maxMatches: maxMatches,
                fromLine: fromLine,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is RunLogFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: each call that is not refused starts another attempt of the run
    [McpServerTool(Name = "run_rerun", Title = "Run rerun", ReadOnly = false, Destructive = false, Idempotent = false)]
    [InModes(ToolModes.All)]
    [Description(
        "Reruns one GitHub Actions run of an open pull request's head: its failed jobs, or, when it has none and a check the pull request's base branch requires never ran on the head commit, the whole run. Refused, naming the rule, when the run is on the default branch, is not the head of an open pull request, or has no failed jobs and no required check missing; the outcome is pending while the run has not completed and not found when the run is not in the repository; given a job's id, the run that owns it is the one judged, rerun and reported, and the message says so; resolvedFrom says whether the id given was the run's (Run) or one of its jobs' (Job), and is absent when it was neither"
    )]
    public static async Task<RunRerunResult> RunRerunAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The run's id, or the id of one of its jobs such as the runId pr_checks gives for a GitHub Actions check run, digits only"
        )]
            string run,
        IRunRerunService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.RerunAsync(repository: repo, run: run, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RunRerunFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: each call that is not refused starts another run
    [McpServerTool(
        Name = "workflow_run",
        Title = "Workflow run",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Starts a GitHub Actions workflow that declares workflow_dispatch and that the repository's .github/cfwf-dispatch-allow on its default branch lists, on the default branch or a ref that line permits, returning the newest dispatched run's id and URL once it is visible. Refused, naming the rule, when the repository has no allowlist, the workflow is not listed, the ref is not permitted, the workflow does not declare workflow_dispatch or an input value would leak; the outcome is not found when the workflow is not in the repository or not on the ref, and invalid input when an input is malformed, given twice or not declared by the workflow"
    )]
    public static async Task<WorkflowRunResult> WorkflowRunAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The workflow's file name in .github/workflows, such as build.yml")] string workflow,
        IWorkflowRunService service,
        [Description("The branch to run the workflow on; the default branch when not given")] string? @ref = null,
        [Description("The workflow's inputs, each as key=value")] IReadOnlyList<string>? inputs = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.RunAsync(
                repository: repo,
                workflow: workflow,
                gitRef: @ref,
                inputs: inputs,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is WorkflowRunFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "issue_add_sub_issue",
        Title = "Issue add sub-issue",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Links an issue as a sub-issue of a parent issue in the same repository; a sub-issue that is already linked to the parent is left unchanged"
    )]
    public static async Task<IssueAddSubIssueResponse> IssueAddSubIssueAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The parent issue number")] int issue,
        [Description("The issue number to link as a sub-issue of the parent")] int subIssue,
        IIssueService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.AddSubIssueAsync(
                repository: repo,
                issue: issue,
                subIssue: subIssue,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueAddSubIssueRefusedException
                        or IssueAddSubIssueFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "issue_close",
        Title = "Issue close",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Closes an issue as completed or not planned, posting the optional comment first; an issue that is already closed is left unchanged"
    )]
    public static async Task<IssueCloseResponse> IssueCloseAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        [Description("Why the issue is closed: completed or not-planned")] string reason,
        IIssueService service,
        [Description("A comment to post on the issue before closing it")] string? comment = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CloseAsync(
                repository: repo,
                issue: issue,
                reason: reason,
                comment: comment,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueCloseRefusedException
                        or IssueCloseFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "issue_reopen",
        Title = "Issue reopen",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Reopens a closed issue, posting the optional comment first, then moves its Workflow board card from Complete back to Not Started (any other status is left alone, and a board failure is reported in the result's board field, not as an error); an issue that is already open is left unchanged and the comment is not posted"
    )]
    public static async Task<IssueReopenResponse> IssueReopenAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        IIssueService service,
        IReopenedBoardStatus boardStatus,
        [Description("A comment to post on the issue before reopening it")] string? comment = null,
        CancellationToken cancellationToken = default
    )
    {
        IssueReopenResponse response;

        try
        {
            response = await service.ReopenAsync(
                repository: repo,
                issue: issue,
                comment: comment,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or IssueReopenRefusedException
                        or IssueReopenFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }

        return StringComparer.Ordinal.Equals(x: response.Outcome, y: REOPENED)
            ? response with
            {
                Board = await boardStatus.ResetAsync(
                    repository: repo,
                    pullRequest: null,
                    issue: issue,
                    cancellationToken: cancellationToken
                ),
            }
            : response;
    }

    // Not idempotent: every successful call creates a new issue
    [McpServerTool(
        Name = "issue_create",
        Title = "Issue create",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Creates an issue with a priority label and optional labels, creating any missing label, and puts it on the repository's Workflow board as Not Started; everything is checked before anything is created. When the caller's token cannot reach the board and the server has a board token, the server adds the issue as Not Started with that token and the result carries a note saying so. When GitHub leaves out a requested label or keeps another priority, the board token sets the labels; when it cannot, the issue is still created and the note names the missing labels and any other priority. Assignees, and with assignSelf the signed-in account, are sent with the issue, and the call fails, naming the issue URL, when GitHub leaves one of them out"
    )]
    public static async Task<IssueCreateResponse> IssueCreateAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The priority, in any case: Security, Urgent, High, Medium or Low")] string priority,
        [Description(
            "The issue title; in credfeto and funfair-tech repositories it must be \"prefix: text\" or \"prefix(name): text\" with a lower-case prefix"
        )]
            string title,
        [Description("The issue body, in Markdown")] string body,
        IIssueCreateService service,
        [Description(
            "Labels to add besides the priority; a standard label is written in its standard spelling, and a priority is refused"
        )]
            IReadOnlyList<string>? labels = null,
        [Description("Logins to assign the issue to")] IReadOnlyList<string>? assignees = null,
        [Description("Also assign the issue to the signed-in account")] bool assignSelf = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CreateAsync(
                repository: repo,
                priority: priority,
                title: title,
                body: body,
                labels: labels,
                assignees: assignees,
                assignSelf: assignSelf,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsIssueCreateError(exception))
        {
            // Every one of these messages is fixed text, validated caller input or, once the issue exists, its URL,
            // never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call creates a new issue
    [McpServerTool(
        Name = "issue_create_tracker",
        Title = "Issue create tracker",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Creates an automation tracker issue with no priority label and no Workflow board card, applying the same title, body, label and leak checks as issue_create; everything is checked before anything is created. Labels are optional, but each must already exist in the repository, as none is created. When GitHub leaves out a requested label, the board token sets the labels; when it cannot, the issue is still created and the note names the missing labels. Assignees, and with assignSelf the signed-in account, are sent with the issue, and the call fails, naming the issue URL, when GitHub leaves one of them out"
    )]
    public static async Task<IssueCreateResponse> IssueCreateTrackerAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The issue title; in credfeto and funfair-tech repositories it must be \"prefix: text\" or \"prefix(name): text\" with a lower-case prefix"
        )]
            string title,
        [Description("The issue body, in Markdown")] string body,
        IIssueCreateService service,
        [Description(
            "Labels to add, each already in the repository; a standard label is written in its standard spelling, and a priority is refused"
        )]
            IReadOnlyList<string>? labels = null,
        [Description("Logins to assign the issue to")] IReadOnlyList<string>? assignees = null,
        [Description("Also assign the issue to the signed-in account")] bool assignSelf = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CreateTrackerAsync(
                repository: repo,
                title: title,
                body: body,
                labels: labels,
                assignees: assignees,
                assignSelf: assignSelf,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsIssueCreateError(exception))
        {
            // Every one of these messages is fixed text, validated caller input or, once the issue exists, its URL,
            // never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call posts a new plan comment, as an existing plan is never edited
    [McpServerTool(
        Name = "issue_post_plan",
        Title = "Issue post plan",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Posts an issue's implementation plan for a human to approve: posts the plan as a new comment, adds Blocked, then moves the issue to Planning on the Workflow board, always in that order. Everything is checked before anything is written: the body leak check, no approval keyword outside a Markdown quote, an exact '## Implementation Plan' line, and the issue must be open, not On Hold and not a pull request. Returns the comment URL, the issue's labels and the board status set, or \"no board\" when the repository has none; a failure after the comment names the steps done"
    )]
    public static async Task<IssuePostPlanResponse> IssuePostPlanAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        [Description("The plan, in Markdown, with a line that is exactly '## Implementation Plan'")] string body,
        IIssuePostPlanService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.PostAsync(
                repository: repo,
                issue: issue,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsIssuePostPlanError(exception))
        {
            // Every one of these messages is fixed text, validated caller input, the comment step's own outcome message
            // as comment_add returns it or, once the comment exists, its URL, never the body, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call posts a new comment, even when the issue is already Blocked
    [McpServerTool(
        Name = "issue_block",
        Title = "Issue block",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Blocks an issue on a question for a human: posts the body as a new comment, then adds the Blocked label, always in that order, leaving the board status, assignees and other labels alone. The body is checked before anything is written: the leak check, no approval keyword outside a Markdown quote and no env-block marker. Returns Blocked with the comment URL and whether the issue was already Blocked, Refused with the rule and line, NotFound (a pull request number is not found), NotPosted, MayHaveBeenPosted, or LabelNotAdded with the comment URL when the comment was posted but Blocked could not be added"
    )]
    public static async Task<BlockResult> IssueBlockAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        [Description("The question for a human, in Markdown")] string body,
        IBlockService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.BlockIssueAsync(
                repository: repo,
                issue: issue,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsBlockError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never the body or upstream detail,
            // so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call posts a new comment, even when the pull request is already Blocked
    [McpServerTool(Name = "pr_block", Title = "PR block", ReadOnly = false, Destructive = false, Idempotent = false)]
    [InModes(ToolModes.All)]
    [Description(
        "Blocks a pull request on a question for a human: posts the body as a new comment, then adds the Blocked label, always in that order, leaving the board status, assignees and other labels alone. The body is checked before anything is written: the leak check, no approval keyword outside a Markdown quote, and any env-block marker must be exactly '<!-- orchestrator:env-block image-sha=<40 lower-case hex digits> -->'. Returns Blocked with the comment URL and whether the pull request was already Blocked, Refused with the rule and line, NotFound (an issue number is not found), NotPosted, MayHaveBeenPosted, or LabelNotAdded with the comment URL when the comment was posted but Blocked could not be added"
    )]
    public static async Task<BlockResult> PrBlockAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description("The question for a human, in Markdown")] string body,
        IBlockService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.BlockPullRequestAsync(
                repository: repo,
                pullRequest: pr,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsBlockError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never the body or upstream detail,
            // so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Destructive because the title, body and priority given replace the ones the issue had; idempotent because a
    // repeat call finds the issue already as asked and writes nothing
    [McpServerTool(Name = "issue_edit", Title = "Issue edit", ReadOnly = false, Destructive = true, Idempotent = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Edits an issue in one write: replaces its title and body, replaces its priority label so it has exactly one, and adds the signed-in account to its assignees, keeping the others, but refuses (writing nothing) when the item is already assigned to another user and not to the signed-in account, or when it carries the Security priority and another priority is asked for; the title and body are leak checked before anything is written. Returns Edited or Unchanged with the issue URL (Edited with the old and new priority when the priority changed), Refused with the rule and line, NotFound (a pull request number is not found) or Failed, which includes an edit GitHub made without the signed-in account because it cannot be assigned in the repository. On a public repository, when GitHub refuses or drops the assignment of a signed-in account listed in the server's GitHub:Claim:Allowed setting (an account without write access), the server adds it as an assignee with its board token and reports Edited only once GitHub answers with it assigned; GitHub only assigns such an account after it has commented on the item, and the result then says so. A private or internal repository never gets this override. When GitHub leaves out the new priority or keeps another one, the server's board token sets the labels; when it cannot, the result carries a note naming the missing priority and any other priority left on the issue"
    )]
    public static async Task<IssueEditResult> IssueEditAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The issue number")] int issue,
        IIssueEditService service,
        [Description(
            "The new issue title; in credfeto and funfair-tech repositories it must be \"prefix: text\" or \"prefix(name): text\" with a lower-case prefix"
        )]
            string? title = null,
        [Description("The new issue body, in Markdown")] string? body = null,
        [Description(
            "Whether to add the signed-in account to the issue's assignees; refused when the issue is already assigned to another user"
        )]
            bool assignSelf = false,
        [Description(PRIORITY_EDIT_DESCRIPTION)] string? priority = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.EditAsync(
                repository: repo,
                issue: issue,
                title: title,
                body: body,
                priority: priority,
                assignSelf: assignSelf,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never the title, body or upstream
            // detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "pr_reply",
        Title = "Pull request reply",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Replies in the thread of an inline review comment on a pull request, refusing a reply that contains a secret; a reply to a reply goes to the top comment of its thread"
    )]
    public static async Task<PrReplyResult> PrReplyAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description("The id of the inline review comment to reply to")] string commentId,
        [Description("The reply text")] string body,
        IPrReplyService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ReplyAsync(
                repository: repo,
                pullRequest: pr,
                commentId: commentId,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (ParameterValidationException exception)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(
        Name = "pr_review_comment",
        Title = "Pull request review comment",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Posts an inline review comment on a line, or a range of lines, of a file in a pull request's diff at its head commit, refusing a comment that contains a secret; the comment is posted once and never retried"
    )]
    public static async Task<PrReviewCommentResult> PrReviewCommentAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description("The path of the file from the repository root, using / between segments")] string path,
        [Description("The line to comment on, or the last line of the range")] int line,
        [Description("The comment text")] string body,
        IPrReviewCommentService service,
        [Description("The first line of the range, below line; omit it to comment on a single line")]
            int? startLine = null,
        [Description("RIGHT (the default) for the new version of the file, or LEFT for the old one")]
            string? side = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.PostAsync(
                repository: repo,
                pullRequest: pr,
                path: path,
                line: line,
                startLine: startLine,
                side: side,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (ParameterValidationException exception)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Invalid input is answered with a UsageError outcome rather than an error, so the caller sees every outcome alike
    [McpServerTool(Name = "pr_diff", Title = "Pull request diff", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the changes of a pull request: its unified diff with terminal escape sequences neutralised, the status letter (A, M, D, R, C or -) and path of each changed file, or the additions and deletions of each changed file"
    )]
    public static async Task<PrDiffResult> PrDiffAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrDiffService service,
        [Description("diff, name-only or stat; diff when not given")] string? mode = null,
        CancellationToken cancellationToken = default
    )
    {
        return await service.DiffAsync(
            repository: repo,
            pullRequest: pr,
            mode: mode,
            cancellationToken: cancellationToken
        );
    }

    // Not idempotent: every successful call posts a new comment
    [McpServerTool(
        Name = "comment_add",
        Title = "Comment add",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Posts a top-level comment on a pull request or an issue and returns its URL, refusing a body that fails the leak check or carries an approval keyword outside a Markdown quote; returns the outcome Posted, Refused with the rule and line, NotPosted or MayHaveBeenPosted"
    )]
    public static async Task<CommentAddResult> CommentAddAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The comment text, in Markdown")] string body,
        ICommentAddService service,
        IRequestToolMode toolMode,
        [Description(
            "The pull request number; give exactly one of pr or issue. Refused in X-Mode Issues, which only comments on issues"
        )]
            int? pr = null,
        [Description(
            "The issue number; give exactly one of pr or issue. In X-Mode Issues a pull request number is refused"
        )]
            int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return toolMode.Current == ToolModes.Issues
                ? await AddIssueOnlyCommentAsync(
                    repo: repo,
                    body: body,
                    service: service,
                    pr: pr,
                    issue: issue,
                    cancellationToken: cancellationToken
                )
                : await service.AddAsync(
                    repository: repo,
                    pullRequest: pr,
                    issue: issue,
                    body: body,
                    cancellationToken: cancellationToken
                );
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never the body or upstream detail,
            // so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Issues mode must not reach pull requests, so a pull request target is refused here and an issue number that
    // turns out to be a pull request is refused by the service before anything is posted
    private static ValueTask<CommentAddResult> AddIssueOnlyCommentAsync(
        string repo,
        string body,
        ICommentAddService service,
        int? pr,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        return pr.HasValue
            ? throw new McpException(
                "comment_add cannot comment on a pull request in "
                    + ToolModeHeader.Name
                    + " Issues; give an issue number"
            )
            : service.AddToIssueAsync(repository: repo, issue: issue, body: body, cancellationToken: cancellationToken);
    }

    [McpServerTool(Name = "comment_view", Title = "Comment view", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Returns one top-level comment on a pull request or an issue by its id: the item, id, author, author association, when it was created and last updated (ISO-8601), its URL and its whole body. Refused when the comment is on a different issue or pull request from the one given. Not found when no comment has that id, distinct from a comment that could not be read"
    )]
    public static async Task<CommentViewResult> CommentViewAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The id of the comment, as in the #issuecomment- part of its URL")] string commentId,
        ICommentViewService service,
        IRequestToolMode toolMode,
        [Description(
            "The pull request the comment is on; give exactly one of pr or issue. Refused in X-Mode Issues, which only reads comments on issues"
        )]
            int? pr = null,
        [Description(
            "The issue the comment is on; give exactly one of pr or issue. In X-Mode Issues a pull request number is refused"
        )]
            int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return toolMode.Current == ToolModes.Issues
                ? await ViewIssueOnlyCommentAsync(
                    repo: repo,
                    commentId: commentId,
                    service: service,
                    pr: pr,
                    issue: issue,
                    cancellationToken: cancellationToken
                )
                : await service.ViewAsync(
                    repository: repo,
                    commentId: commentId,
                    pullRequest: pr,
                    issue: issue,
                    cancellationToken: cancellationToken
                );
        }
        catch (Exception exception)
            when (exception is CommentNotFoundException or CommentViewFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Issues mode must not reach pull requests, so a pull request target is refused here and an issue number that
    // turns out to be a pull request is refused by the service before the comment is read
    private static ValueTask<CommentViewResult> ViewIssueOnlyCommentAsync(
        string repo,
        string commentId,
        ICommentViewService service,
        int? pr,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        return pr.HasValue
            ? throw new McpException(
                "comment_view cannot read a comment on a pull request in "
                    + ToolModeHeader.Name
                    + " Issues; give an issue number"
            )
            : service.ViewOnIssueAsync(
                repository: repo,
                commentId: commentId,
                issue: issue,
                cancellationToken: cancellationToken
            );
    }

    // Idempotent: editing a comment to the body it already has leaves it as it was
    [McpServerTool(
        Name = "comment_edit",
        Title = "Comment edit",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Replaces the body of one of the caller's own top-level comments on a pull request or an issue and returns its URL, refusing a body that fails the leak check or carries an approval keyword outside a Markdown quote, a comment on a different issue or pull request from the one given, a comment written by someone else, and a plan comment; returns the outcome Edited, Refused with the rule and line, NotEdited or MayHaveBeenEdited"
    )]
    public static async Task<CommentEditResult> CommentEditAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The id of the comment, as in the #issuecomment- part of its URL")] string commentId,
        [Description("The new comment text, in Markdown, which replaces the whole body")] string body,
        ICommentEditService service,
        IRequestToolMode toolMode,
        [Description(
            "The pull request the comment is on; give exactly one of pr or issue. Refused in X-Mode Issues, which only edits comments on issues"
        )]
            int? pr = null,
        [Description(
            "The issue the comment is on; give exactly one of pr or issue. In X-Mode Issues a pull request number is refused"
        )]
            int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return toolMode.Current == ToolModes.Issues
                ? await EditIssueOnlyCommentAsync(
                    repo: repo,
                    commentId: commentId,
                    body: body,
                    service: service,
                    pr: pr,
                    issue: issue,
                    cancellationToken: cancellationToken
                )
                : await service.EditAsync(
                    repository: repo,
                    commentId: commentId,
                    pullRequest: pr,
                    issue: issue,
                    body: body,
                    cancellationToken: cancellationToken
                );
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never the body or upstream detail,
            // so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Issues mode must not reach pull requests, so a pull request target is refused here and an issue number that
    // turns out to be a pull request is refused by the service before anything is written
    private static ValueTask<CommentEditResult> EditIssueOnlyCommentAsync(
        string repo,
        string commentId,
        string body,
        ICommentEditService service,
        int? pr,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        return pr.HasValue
            ? throw new McpException(
                "comment_edit cannot edit a comment on a pull request in "
                    + ToolModeHeader.Name
                    + " Issues; give an issue number"
            )
            : service.EditOnIssueAsync(
                repository: repo,
                commentId: commentId,
                issue: issue,
                body: body,
                cancellationToken: cancellationToken
            );
    }

    // Not idempotent: a call for a branch with no open pull request creates one
    [McpServerTool(
        Name = "pr_create",
        Title = "Pull request create",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Opens a draft pull request from a pushed branch and puts it on the repository's Workflow board as Development, or returns the open pull request for the branch, moving it forward to Development without changing its title or body; the title and body are checked before anything is created. Refused when the body closes an issue (Closes #N, Fixes #N or Resolves #N) that another open pull request from a different branch already closes"
    )]
    public static async Task<PrCreateResponse> PrCreateAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pushed branch to open the pull request from")] string head,
        [Description(
            "The pull request title; in credfeto and funfair-tech repositories it must be \"prefix: text\" or \"prefix(name): text\" with a lower-case prefix"
        )]
            string title,
        [Description("The pull request body, in Markdown")] string body,
        IPrCreateService service,
        [Description("The branch to merge into; the repository's default branch when not given")] string? @base = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CreateAsync(
                repository: repo,
                head: head,
                baseBranch: @base,
                title: title,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrCreateError(exception))
        {
            // Every one of these messages is fixed text, validated caller input or, once the pull request exists, its
            // URL, never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: a call for a fork branch with no open pull request creates one
    [McpServerTool(
        Name = "fork_pr_create",
        Title = "Fork pull request create",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Opens a draft pull request on repo from a branch pushed to a fork of it, for when the caller has no push access to repo (fork it with repo_fork first), and puts it on repo's Workflow board as Development; or returns the open pull request from that fork's branch, moving it forward to Development without changing its title or body. Refused unless headRepo is a fork of repo. The title and body are checked before anything is created, and it is refused when another open pull request already closes the same issue, as for pr_create"
    )]
    public static async Task<PrCreateResponse> ForkPrCreateAsync(
        [Description("The repository to open the pull request on, as owner/name")] string repo,
        [Description("The fork the head branch was pushed to, as owner/name")] string headRepo,
        [Description("The pushed branch of the fork to open the pull request from")] string head,
        [Description(
            "The pull request title; in credfeto and funfair-tech repositories it must be \"prefix: text\" or \"prefix(name): text\" with a lower-case prefix"
        )]
            string title,
        [Description("The pull request body, in Markdown")] string body,
        IForkPrCreateService service,
        [Description("The branch of repo to merge into; repo's default branch when not given")] string? @base = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CreateAsync(
                repository: repo,
                headRepository: headRepo,
                head: head,
                baseBranch: @base,
                title: title,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrCreateError(exception))
        {
            // The same errors as pr_create: every message is fixed text, validated caller input or, once the pull
            // request exists, its URL, never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call posts a new review record
    [McpServerTool(
        Name = "pr_hand_off",
        Title = "Pull request hand off",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Hands a pull request off for human review: sets its final title and description, moves it to Human Review on the Workflow board, marks it ready, posts the review record naming the head and turns on auto-merge as a merge commit; refuses before writing anything unless the pull request is open, has no Blocked or On Hold label and every required check has passed. Returns HandedOff with auto-merge On, Unavailable or NotArmed, Refused with the rule, NotFound, NotHandedOff or MayHaveBeenHandedOff with the steps already made"
    )]
    public static async Task<PrHandOffResult> PrHandOffAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description(
            "The final pull request title, a Conventional Commits title such as \"feat(scope): text\" or \"fix: text\""
        )]
            string title,
        [Description("The final pull request description, in Markdown; keep every Closes line")] string description,
        IPrHandOffService service,
        [Description("Extra text for the review record, in Markdown, added under its reviewed head line")]
            string? record = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.HandOffAsync(
                repository: repo,
                pullRequest: pr,
                title: title,
                description: description,
                record: record,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrHandOffError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never the title, description,
            // record or upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Idempotent: a pull request already ready is not marked again, and auto-merge is turned on for the same head
    [McpServerTool(
        Name = "pr_finalise_dependency",
        Title = "Pull request finalise dependency update",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Finalises a Dependabot pull request: marks it ready and turns on auto-merge as a merge commit, nothing else; never changes the title, description or Workflow board and posts no comment. Refuses before writing anything unless its head is a dependabot/ branch in the repository itself, it was opened by Dependabot and every commit on it is Dependabot's, it is open, has no Blocked or On Hold label and every required check has passed; any other pull request goes through pr_hand_off. Returns Finalised with auto-merge On, Unavailable or NotArmed, Refused with the rule, NotFound, NotFinalised or MayHaveBeenFinalised with the steps already made"
    )]
    public static async Task<PrFinaliseDependencyResult> PrFinaliseDependencyAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrFinaliseDependencyService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.FinaliseAsync(repository: repo, pullRequest: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsPrFinaliseDependencyError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Idempotent: a pull request already queued is left as it is, and auto-merge is turned on for the same head
    [McpServerTool(
        Name = "pr_auto_merge",
        Title = "Pull request auto-merge",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Merges a pull request pinned to the head SHA given, as the repository requires: on a merge queue branch it joins the queue when it can merge now and has auto-merge turned on otherwise; on any other branch it is merged at once as a merge commit when it can merge now and has auto-merge turned on otherwise. Never changes the title, description, labels or Workflow board and posts no comment. Refuses before writing anything when the head is not the one given, it is closed, a draft, has a Blocked or On Hold label, has merge conflicts or any required check on that head has not passed. Returns Merged, Queued or AutoMergeOn with the head and whether a merge queue is used, Refused with the rule, NotFound, NotArmed with the reason, or MayHaveBeenWritten"
    )]
    public static async Task<PrAutoMergeResult> PrAutoMergeAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description(
            "The full 40 character head commit SHA the checks were judged for; refused when the head has moved"
        )]
            string headSha,
        IPrAutoMergeService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.EnableAsync(
                repository: repo,
                pullRequest: pr,
                expectedHeadSha: headSha,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrFinaliseDependencyError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not idempotent: every successful call posts a new comment
    [McpServerTool(
        Name = "pr_take_back",
        Title = "Pull request take back",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Takes a pull request back from human review, the reverse of pr_hand_off: turns auto-merge off, converts it to a draft, moves it to Development on the Workflow board and posts the body as a comment saying why, always in that order; refuses before writing anything unless the body passes the leak and approval-keyword checks and the pull request is open. Auto-merge already off and an existing draft are not changed again but are reported as done. Returns TakenBack with the comment URL, Refused with the rule, NotFound, NotTakenBack or MayHaveBeenTakenBack with the steps already made"
    )]
    public static async Task<PrTakeBackResult> PrTakeBackAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        [Description("The comment saying why the pull request was taken back, in Markdown")] string body,
        IPrTakeBackService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.TakeBackAsync(
                repository: repo,
                pullRequest: pr,
                body: body,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrTakeBackError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never the body or upstream detail,
            // so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Destructive because the title, body and priority given replace the ones the pull request had; idempotent because
    // a repeat call finds the pull request already as asked and writes nothing
    [McpServerTool(
        Name = "pr_edit",
        Title = "Pull request edit",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Edits a pull request in one write: replaces its title and description, replaces its priority label so it has exactly one, and adds the signed-in account to its assignees, keeping the others, but refuses (writing nothing) when the item is already assigned to another user and not to the signed-in account, or when it carries the Security priority and another priority is asked for; the title and description are leak checked before anything is written. Returns Edited or Unchanged with the pull request URL (Edited with the old and new priority when the priority changed), Refused with the rule and line, NotFound, NotEdited, MayHaveBeenEdited or NotAssigned (edited, but GitHub left out the signed-in account because it cannot be assigned in the repository). On a public repository, when GitHub refuses or drops the assignment of a signed-in account listed in the server's GitHub:Claim:Allowed setting (an account without write access), the server adds it as an assignee with its board token and reports Edited only once GitHub answers with it assigned; GitHub only assigns such an account after it has commented on the item, and the result then says so. A private or internal repository never gets this override"
    )]
    public static async Task<PrEditResult> PrEditAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrEditService service,
        [Description(
            "The new pull request title, a Conventional Commits title such as \"feat(scope): text\" or \"fix: text\""
        )]
            string? title = null,
        [Description("The new pull request description, in Markdown")] string? body = null,
        [Description(
            "Whether to add the signed-in account to the pull request's assignees; refused when the pull request is already assigned to another user"
        )]
            bool assignSelf = false,
        [Description(PRIORITY_EDIT_DESCRIPTION)] string? priority = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.EditAsync(
                repository: repo,
                pullRequest: pr,
                title: title,
                body: body,
                priority: priority,
                assignSelf: assignSelf,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never the title, body or upstream
            // detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Not destructive because labels and an assignee are only ever added, never removed; idempotent because a repeat
    // call adds what the pull request already carries, which GitHub treats as no change
    [McpServerTool(
        Name = "pr_sync_labels",
        Title = "Pull request sync labels",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Adds the labels of the issues a pull request closes to the pull request, as cfwf pr sync-labels does: each closing issue is read from its own repository, Blocked, On Hold and On-Hold are never added, priority labels are, each label is matched against the pull request repository's labels without regard to case and added in its spelling one at a time, a label the repository lacks is skipped and listed, and no label is ever removed. With assignSelf the signed-in account is then added to the assignees, keeping the others, but a pull request already assigned to another user is refused before anything is written. Returns Synced, Incomplete (a closing issue could not be read: the labels that were read are still added), Refused or Failed (part way: added lists what was written), with the URL, the labels added and skipped and the failed references"
    )]
    public static async Task<PrSyncLabelsResult> PrSyncLabelsAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The pull request number")] int pr,
        IPrSyncLabelsService service,
        [Description(
            "Whether to add the signed-in account to the pull request's assignees; refused, writing nothing, when the pull request is already assigned to another user"
        )]
            bool assignSelf = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.SyncAsync(
                repository: repo,
                pullRequest: pr,
                assignSelf: assignSelf,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsPrSyncLabelsError(exception))
        {
            // Every one of these is thrown before anything is written, and its message is fixed text or validated
            // caller input, never upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_status_check", Title = "Workflow status check", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Reads the Workflow board status of a pull request or issue, giving found with the state, unset, or not on the board"
    )]
    public static async Task<WorkflowStatusCheckResult> WorkflowStatusCheckAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowStatusCheckService service,
        [Description("The pull request number; give exactly one of pr or issue")] int? pr = null,
        [Description("The issue number; give exactly one of pr or issue")] int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CheckAsync(
                repository: repo,
                pullRequest: pr,
                issue: issue,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsWorkflowBoardReadError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_board_items", Title = "Workflow board items", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists every issue and pull request on a repository's Workflow board with its status, reading every page before returning"
    )]
    public static async Task<WorkflowBoardItems> WorkflowBoardItemsAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowStatusCheckService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsWorkflowBoardReadError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Setting a state the item already holds leaves the board unchanged, and nothing is ever removed from the board
    [McpServerTool(
        Name = "workflow_status_set",
        Title = "Workflow status set",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Moves a pull request or issue to a workflow state on the repository's Workflow board, adding it to the board first if it is not on it. Refuses Approved, in any case, before any GitHub call: only a human can move an item to Approved, on the board"
    )]
    public static async Task<WorkflowStatusSetResponse> WorkflowStatusSetAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The workflow state, in any case: Not Started, Planning, Development, AI Simplify, AI Review, AI Security Review, AI Coverage, Human Review or Complete. Approved is refused"
        )]
            string status,
        IWorkflowStatusSetService service,
        [Description("The pull request number; give exactly one of pr or issue")] int? pr = null,
        [Description("The issue number; give exactly one of pr or issue")] int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        // Refused here, not in the service, so nothing is read from or written to GitHub and internal callers of the
        // service (such as issue_post_plan's move to Planning) are unaffected
        if (WorkflowStates.IsHumanOnly(status))
        {
            throw new McpException(HUMAN_ONLY_STATUS_REFUSAL);
        }

        try
        {
            return await service.SetAsync(
                repository: repo,
                pullRequest: pr,
                issue: issue,
                status: status,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or UnknownWorkflowStateException
                        or WorkflowBoardNotFoundException
                        or WorkflowBoardAmbiguousException
                        or WorkflowBoardInvalidException
                        or WorkflowStatusFieldNotFoundException
                        or StatusFieldReadFailedException
                        or StatusOptionMissingException
                        or AmbiguousStatusOptionException
                        or BoardWriteException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    // Writes nothing: the only GitHub calls are the visibility lookups the private repository rule makes
    [McpServerTool(Name = "body_check", Title = "Body check", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Runs the leak check every write of a body runs, without posting anything, so a body can be tested before it is used; returns Passed, or Refused with the rule and line, never the matched text"
    )]
    public static async Task<BodyCheckResult> BodyCheckAsync(
        [Description("The repository the body is for, as owner/name")] string repo,
        [Description("The body to check, in Markdown")] string body,
        IBodyCheckService service,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await service.CheckAsync(repository: repo, body: body, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is ParameterValidationException
                        or RepositoryNotFoundException
                        or RepositoryVisibilityLookupFailedException
                        or LeakCheckFailedException
            )
        {
            // Every one of these messages is fixed text, never the body or upstream detail, so it is safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "label_add", Title = "Label add", ReadOnly = false, Destructive = false, Idempotent = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Adds labels to one pull request or issue, one label per call so existing labels are kept, and returns the labels it now carries; a standard label is written in its standard spelling, any other label must already exist in the repository (matched without regard to case, written in the repository's spelling; create it first with label_create), and priority labels are refused: set a priority with pr_edit or issue_edit and priority, or copy a closing issue's labels to a pull request with pr_sync_labels"
    )]
    public static Task<LabelChangeResponse> LabelAddAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The labels to add: standard labels, or labels that already exist in the repository")]
            IReadOnlyList<string> labels,
        ILabelService service,
        IRequestToolMode toolMode,
        [Description(
            "The pull request number; give exactly one of pr or issue. Refused in X-Mode Issues, which only labels issues"
        )]
            int? pr = null,
        [Description(
            "The issue number; give exactly one of pr or issue. In X-Mode Issues a pull request number is refused"
        )]
            int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        return ChangeLabelsAsync(
            tool: LABEL_ADD_TOOL,
            toolMode: toolMode,
            pr: pr,
            unrestricted: () =>
                service.AddAsync(
                    repository: repo,
                    pullRequest: pr,
                    issue: issue,
                    labels: labels,
                    cancellationToken: cancellationToken
                ),
            issueOnly: () =>
                service.AddToIssueAsync(
                    repository: repo,
                    issue: issue,
                    labels: labels,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "label_remove",
        Title = "Label remove",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true
    )]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Removes labels from one pull request or issue, one label per call, matched without regard to case, refusing priority labels, On Hold, and Blocked unless this agent added it last, and returns the labels it still carries; a label the item does not carry is left alone. A priority is changed instead with pr_edit or issue_edit and priority, which replaces the item's priority label, or a closing issue's labels are copied to a pull request with pr_sync_labels"
    )]
    public static Task<LabelChangeResponse> LabelRemoveAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The labels to remove: standard labels or the repository's own labels")]
            IReadOnlyList<string> labels,
        ILabelService service,
        IRequestToolMode toolMode,
        [Description(
            "The pull request number; give exactly one of pr or issue. Refused in X-Mode Issues, which only labels issues"
        )]
            int? pr = null,
        [Description(
            "The issue number; give exactly one of pr or issue. In X-Mode Issues a pull request number is refused"
        )]
            int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        return ChangeLabelsAsync(
            tool: LABEL_REMOVE_TOOL,
            toolMode: toolMode,
            pr: pr,
            unrestricted: () =>
                service.RemoveAsync(
                    repository: repo,
                    pullRequest: pr,
                    issue: issue,
                    labels: labels,
                    cancellationToken: cancellationToken
                ),
            issueOnly: () =>
                service.RemoveFromIssueAsync(
                    repository: repo,
                    issue: issue,
                    labels: labels,
                    cancellationToken: cancellationToken
                )
        );
    }

    // Issues mode must not reach pull requests, so a pull request target is refused here and an issue number that
    // turns out to be a pull request is refused by the service before any label changes
    private static async Task<LabelChangeResponse> ChangeLabelsAsync(
        string tool,
        IRequestToolMode toolMode,
        int? pr,
        Func<ValueTask<LabelChangeResponse>> unrestricted,
        Func<ValueTask<LabelChangeResponse>> issueOnly
    )
    {
        try
        {
            if (toolMode.Current != ToolModes.Issues)
            {
                return await unrestricted();
            }

            return pr.HasValue
                ? throw new McpException(PullRequestLabelsRefusedMessage(tool) + "; give an issue number")
                : await issueOnly();
        }
        catch (PullRequestTargetRefusedException exception)
        {
            // Only an issue-only change throws this, and its message names validated caller input alone
            throw new McpException(
                message: PullRequestLabelsRefusedMessage(tool) + ": " + exception.Message,
                innerException: exception
            );
        }
        catch (Exception exception) when (IsLabelChangeError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    private static string PullRequestLabelsRefusedMessage(string tool)
    {
        return tool + " cannot change the labels of a pull request in " + ToolModeHeader.Name + " Issues";
    }

    [McpServerTool(
        Name = "label_create",
        Title = "Label create",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Creates a label in a repository with the given description and colour, or updates an existing label to them, and returns whether it was created, updated or already unchanged; a standard label is written in its standard spelling, any other name as given"
    )]
    public static async Task<LabelCreateResponse> LabelCreateAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description(
            "The label to create; a standard label in any case is written in its standard spelling, any other name as given"
        )]
            string name,
        [Description("The label description, at most 100 characters")] string description,
        [Description("The label colour, as 6 hexadecimal digits without '#'")] string color,
        ILabelService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.CreateAsync(
                repository: repo,
                name: name,
                description: description,
                colour: color,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsLabelCreateError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "label_history", Title = "Label history", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Lists the label changes of an issue or pull request, oldest first, each with its action (added or removed), UTC time, actor and label; give exactly one of issue or pr, and optionally a label to keep only that label's changes (letters A-Z match in either case); more than 1000 label changes is refused rather than listed in part"
    )]
    public static async Task<LabelHistoryResult> LabelHistoryAsync(
        [Description("The repository, as owner/name")] string repo,
        ILabelHistoryReader reader,
        [Description("The issue number, above 0; give this or pr")] int? issue = null,
        [Description("The pull request number, above 0; give this or issue")] int? pr = null,
        [Description("Only report changes to this label, matched without regard to ASCII letter case")]
            string? label = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await reader.ReadAsync(
                repository: repo,
                issue: issue,
                pr: pr,
                label: label,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception)
            when (exception
                    is IssueNotFoundException
                        or PullRequestNotFoundException
                        or LabelHistoryFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_status_history", Title = "Workflow status history", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Lists the Workflow board status changes of an issue or pull request, oldest first, each with its UTC time, actor, previous status and new status (- when none, as when the item was added to the board); give exactly one of issue or pr; only changes on the repository's Workflow board are listed, and more than 1000 status changes is refused rather than listed in part"
    )]
    public static async Task<WorkflowStatusHistoryResult> WorkflowStatusHistoryAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowStatusHistoryReader reader,
        [Description("The issue number, above 0; give this or pr")] int? issue = null,
        [Description("The pull request number, above 0; give this or issue")] int? pr = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await reader.ReadAsync(repository: repo, issue: issue, pr: pr, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsWorkflowStatusHistoryError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "label_list", Title = "Label list", ReadOnly = true)]
    [InModes(ToolModes.All | ToolModes.Issues)]
    [Description(
        "Lists the names of a repository's labels in GitHub's order; more than 1000 labels is refused rather than listed in part"
    )]
    public static async Task<LabelListResponse> LabelListAsync(
        [Description("The repository, as owner/name")] string repo,
        ILabelListService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception is RepositoryNotFoundException or LabelListFailedException or ParameterValidationException)
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_collaborators", Title = "Repo collaborators", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists a repository's collaborators and their roles, sorted by login; needs push access to the repository, and more than 1000 collaborators is refused rather than listed in part"
    )]
    public static async Task<RepoCollaboratorsResponse> RepoCollaboratorsAsync(
        [Description("The repository, as owner/name")] string repo,
        IRepoCollaboratorsService service,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await service.ListAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or RepoCollaboratorsFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_project_list", Title = "Workflow project list", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Lists every project linked to a repository, open or closed, each with its node id, number, title, owner and cards; each card gives its item id, kind (Issue, PullRequest, DraftIssue or Redacted), repository and number when it has them, and its Status; more than 10000 projects, or 10000 cards on one project, is refused rather than listed in part"
    )]
    public static async Task<WorkflowProjectList> WorkflowProjectListAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowBoardOperations operations,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await operations.ListProjectsAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or WorkflowProjectListFailedException
                        or WorkflowBoardInvalidException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "workflow_node_id", Title = "Workflow node id", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description(
        "Looks up the GraphQL node id of an issue, a pull request or a project linked to a repository; give exactly one of issue, pr or project"
    )]
    public static async Task<WorkflowNodeIdResult> WorkflowNodeIdAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowBoardOperations operations,
        [Description("The issue number, above 0; give this, pr or project")] int? issue = null,
        [Description("The pull request number, above 0; give this, issue or project")] int? pr = null,
        [Description("The number of a project linked to the repository, above 0; give this, issue or pr")]
            int? project = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await operations.NodeIdAsync(
                repository: repo,
                issue: issue,
                pr: pr,
                project: project,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsWorkflowNodeIdError(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    [McpServerTool(Name = "repo_projects_status", Title = "Repo projects status", ReadOnly = true)]
    [InModes(ToolModes.All)]
    [Description("Reads whether the Projects feature is enabled on a repository")]
    public static async Task<RepoProjectsStatusResult> RepoProjectsStatusAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowBoardOperations operations,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await operations.ProjectsStatusAsync(repository: repo, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is RepositoryNotFoundException
                        or RepoProjectsStatusFailedException
                        or ParameterValidationException
            )
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    private static bool IsWorkflowNodeIdError(Exception exception)
    {
        return exception
            is RepositoryNotFoundException
                or IssueNotFoundException
                or PullRequestNotFoundException
                or WorkflowProjectNotFoundException
                or WorkflowNodeIdFailedException
                or ParameterValidationException;
    }

    private static bool IsWorkflowBoardReadError(Exception exception)
    {
        return exception
            is WorkflowBoardNotFoundException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or BoardReadFailedException
                or ParameterValidationException;
    }

    private static bool IsWorkflowStatusHistoryError(Exception exception)
    {
        return exception
            is IssueNotFoundException
                or PullRequestNotFoundException
                or WorkflowStatusHistoryFailedException
                or WorkflowBoardNotFoundException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or ParameterValidationException;
    }

    private static bool IsIssueCreateError(Exception exception)
    {
        return IsBoardOrRepositoryError(exception)
            || exception
                is IssueCreateRefusedException
                    or IssueCreateFailedException
                    or IssueCreateBoardWriteException
                    or IssueCreateNotAssignedException;
    }

    private static bool IsIssuePostPlanError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or RepositoryNotFoundException
                or RepositoryVisibilityLookupFailedException
                or LeakCheckFailedException
                or IssueNotFoundException
                or IssueViewFailedException
                or IssuePostPlanRefusedException
                or IssuePostPlanFailedException;
    }

    private static bool IsBlockError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or RepositoryNotFoundException
                or RepositoryVisibilityLookupFailedException
                or LeakCheckFailedException;
    }

    private static bool IsPrCreateError(Exception exception)
    {
        return IsBoardOrRepositoryError(exception)
            || exception
                is PrCreateRefusedException
                    or PrCreateFailedException
                    or PrCreateBoardWriteException
                    or PullRequestListFailedException;
    }

    private static bool IsPrHandOffError(Exception exception)
    {
        return IsBoardOrRepositoryError(exception)
            || exception
                is LeakCheckFailedException
                    or PullRequestNotFoundException
                    or CommitNotFoundException
                    or BranchNotFoundException
                    or RequiredChecksUnreadableException
                    or PrChecksUnreadableException;
    }

    private static bool IsPrFinaliseDependencyError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or PullRequestNotFoundException
                or CommitNotFoundException
                or BranchNotFoundException
                or RequiredChecksUnreadableException
                or PrChecksUnreadableException;
    }

    private static bool IsPrTakeBackError(Exception exception)
    {
        return IsBoardOrRepositoryError(exception) || exception is LeakCheckFailedException;
    }

    private static bool IsPrStatusError(Exception exception)
    {
        return exception
                is ParameterValidationException
                    or PullRequestNotFoundException
                    or PullRequestViewFailedException
                    or PullRequestCommentsIncompleteException
                    or PrStatusHeadChangedException
                    or PrReadyAtFailedException
                    or PrAutoMergeAtFailedException
            || IsPrStatusChecksOrBoardError(exception);
    }

    private static bool IsPrStatusChecksOrBoardError(Exception exception)
    {
        return exception
            is CommitNotFoundException
                or BranchNotFoundException
                or RepositoryNotFoundException
                or RequiredChecksUnreadableException
                or PrChecksUnreadableException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or BoardReadFailedException;
    }

    // The failures shared by every tool that validates its input, resolves the repository and writes to its
    // Workflow board
    private static bool IsBoardOrRepositoryError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or RepositoryNotFoundException
                or RepositoryVisibilityLookupFailedException
                or WorkflowBoardNotFoundException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or WorkflowBoardProvisionFailedException
                or WorkflowStatusFieldNotFoundException
                or StatusFieldReadFailedException
                or StatusOptionMissingException
                or AmbiguousStatusOptionException;
    }

    private static bool IsPrSyncLabelsError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or PullRequestNotFoundException
                or ClosingIssueLabelsFailedException
                or RepositoryNotFoundException
                or LabelListFailedException
                or PrSyncLabelsFailedException;
    }

    private static bool IsLabelChangeError(Exception exception)
    {
        return exception
            is LabelRefusedException
                or LabelChangeFailedException
                or PullRequestNotFoundException
                or IssueNotFoundException
                or ParameterValidationException;
    }

    private static bool IsLabelCreateError(Exception exception)
    {
        return exception is LabelChangeFailedException or RepositoryNotFoundException or ParameterValidationException;
    }

    private static bool IsPullRequestStateChangeError(Exception exception)
    {
        return exception
            is PullRequestNotFoundException
                or PullRequestStateChangeRefusedException
                or PullRequestStateChangeFailedException
                or ParameterValidationException;
    }
}
