using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Branches;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The reads and checks a pull request must pass before it is made ready and auto-merge is turned on, shared by the
// tools that do so; each check returns the rule it broke, or null when it passed
internal static class PullRequestReadiness
{
    private const string OPEN_STATE = "open";

    private const string PULL_REQUEST_RULE = "pull_request";

    private const string REQUIRED_STATUS_CHECKS_RULE = "required_status_checks";

    private const string NOT_OPEN_RULE = "not open";

    private const string HEAD_CHANGED_RULE = "head changed";

    private const string STEP_AUTO_MERGE = "auto-merge turned on";

    private static readonly IReadOnlyList<string> HoldLabels = [StandardLabels.BLOCKED, StandardLabels.ON_HOLD];

    public static async ValueTask<PullRequestStateRead> TryReadStateAsync(
        IGitHubRestClient restClient,
        string repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        try
        {
            PullRequestReadyState? state = await ReadStateAsync(
                restClient: restClient,
                repository: repository,
                number: number,
                cancellationToken: cancellationToken
            );

            return new(State: state, NotFound: false);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // An issue shares the pull request number space, and GitHub answers 404 for one asked for as a pull request
            return new(State: null, NotFound: true);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return new(State: null, NotFound: false);
        }
    }

    private static async ValueTask<PullRequestReadyState?> ReadStateAsync(
        IGitHubRestClient restClient,
        string repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        PullRequestHandOffResponse response = await restClient.GetAsync(
            relativeUri: $"repos/{repository}/pulls/{number.ToString(CultureInfo.InvariantCulture)}",
            responseTypeInfo: GitHubJsonContext.Default.PullRequestHandOffResponse,
            cancellationToken: cancellationToken
        );

        if (
            response
            is not {
                NodeId: { Length: > 0 } nodeId,
                State: { } openState,
                Draft: { } draft,
                Head.Sha: { Length: > 0 } headSha,
                Base.Ref: { Length: > 0 } baseBranch,
            }
        )
        {
            return null;
        }

        return new(
            NodeId: nodeId,
            Open: StringComparer.Ordinal.Equals(x: openState, y: OPEN_STATE),
            Draft: draft,
            HeadSha: headSha,
            BaseBranch: baseBranch,
            Labels: [.. (response.Labels ?? []).Select(label => label?.Name).OfType<string>()],
            HeadBranch: NonEmpty(response.Head.Ref),
            HeadRepository: NonEmpty(response.Head.Repo?.FullName),
            BaseRepository: NonEmpty(response.Base.Repo?.FullName),
            AuthorLogin: NonEmpty(response.User?.Login),
            AuthorType: NonEmpty(response.User?.Type)
        );
    }

    private static string? NonEmpty(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static string? Unready(in PullRequestReadyState state)
    {
        if (!state.Open)
        {
            return NOT_OPEN_RULE;
        }

        // The standard spelling is reported rather than the label as it is spelt on the pull request
        IReadOnlyList<string> labels = state.Labels;
        string? held = HoldLabels.FirstOrDefault(hold =>
            labels.Contains(value: hold, comparer: StringComparer.OrdinalIgnoreCase)
        );

        return held is null ? null : $"{held} label";
    }

    public static async ValueTask<string?> CheckRequiredChecksAsync(
        IPrChecksService prChecks,
        string repository,
        int number,
        string headSha,
        CancellationToken cancellationToken
    )
    {
        PrChecksResponse checks = await prChecks.ReadAsync(
            repository: repository,
            pullRequest: number,
            sha: null,
            branch: null,
            all: false,
            cancellationToken: cancellationToken
        );

        // The checks are read for the head GitHub reports now, which a push may have moved since the first read
        if (!StringComparer.OrdinalIgnoreCase.Equals(x: checks.Sha, y: headSha))
        {
            return HEAD_CHANGED_RULE;
        }

        return checks.Verdict switch
        {
            PrChecksVerdict.Passed => null,
            PrChecksVerdict.Failed => "required checks failed",
            PrChecksVerdict.Pending => "required checks pending",
            _ => "no checks",
        };
    }

    public static async ValueTask<PullRequestAutoMergePlan> PlanAutoMergeAsync(
        IGitHubRestClient restClient,
        string repository,
        string baseBranch,
        CancellationToken cancellationToken
    )
    {
        if (
            await AutoMergeDisallowedAsync(
                restClient: restClient,
                repository: repository,
                cancellationToken: cancellationToken
            )
        )
        {
            return new(Kind: PrHandOffAutoMerge.Unavailable, Reason: "the repository does not allow auto-merge");
        }

        return await BaseNeedsNothingAsync(
            restClient: restClient,
            repository: repository,
            baseBranch: baseBranch,
            cancellationToken: cancellationToken
        )
            ? new(Kind: PrHandOffAutoMerge.NotArmed, Reason: "the base branch requires no check and no review")
            : new(Kind: PrHandOffAutoMerge.On, Reason: null);
    }

    // Only a setting GitHub reports as off counts: one that is missing or could not be read is tried
    private static async ValueTask<bool> AutoMergeDisallowedAsync(
        IGitHubRestClient restClient,
        string repository,
        CancellationToken cancellationToken
    )
    {
        try
        {
            RepositoryAutoMergeResponse response = await restClient.GetAsync(
                relativeUri: $"repos/{repository}",
                responseTypeInfo: GitHubJsonContext.Default.RepositoryAutoMergeResponse,
                cancellationToken: cancellationToken
            );

            return response.AllowAutoMerge is false;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return false;
        }
    }

    // GitHub refuses auto-merge on a pull request that can merge at once, so it is only skipped when the base is known
    // to need nothing: an unprotected branch whose rules were read and include neither a review nor a check
    private static async ValueTask<bool> BaseNeedsNothingAsync(
        IGitHubRestClient restClient,
        string repository,
        string baseBranch,
        CancellationToken cancellationToken
    )
    {
        try
        {
            string branchPath = GitHubPath.BranchPath(GitHubNames.Branch(value: baseBranch, parameterName: "base"));

            BranchProtectedResponse branch = await restClient.GetAsync(
                relativeUri: $"repos/{repository}/branches/{branchPath}",
                responseTypeInfo: GitHubJsonContext.Default.BranchProtectedResponse,
                cancellationToken: cancellationToken
            );

            if (branch.Protected is not false)
            {
                return false;
            }

            IReadOnlyList<BranchRuleResponse> rules = await ReadRulesAsync(
                restClient: restClient,
                repository: repository,
                branchPath: branchPath,
                cancellationToken: cancellationToken
            );

            return !rules.Any(rule =>
                StringComparer.Ordinal.Equals(x: rule.Type, y: PULL_REQUEST_RULE)
                || StringComparer.Ordinal.Equals(x: rule.Type, y: REQUIRED_STATUS_CHECKS_RULE)
            );
        }
        catch (Exception exception) when (IsReadFailure(exception) || exception is ParameterValidationException)
        {
            return false;
        }
    }

    private static async ValueTask<IReadOnlyList<BranchRuleResponse>> ReadRulesAsync(
        IGitHubRestClient restClient,
        string repository,
        string branchPath,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await restClient.GetAllPagesAsync(
                relativeUri: $"repos/{repository}/rules/branches/{branchPath}?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.BranchRuleResponseArray,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (GitHubHttpFailure.IsRulesetsUnavailable(exception))
        {
            return [];
        }
    }

    // A push since the checks were read would be merged without its checks having been judged, so auto-merge is left
    // off for a head that has moved, or that can no longer be read
    public static async ValueTask<PullRequestAutoMergeWrite> TurnOnAutoMergeAsync(
        IGitHubRestClient restClient,
        IGitHubGraphQlClient graphQlClient,
        PullRequestAutoMergeTarget target,
        CancellationToken cancellationToken
    )
    {
        if (!await HeadUnchangedAsync(restClient: restClient, target: target, cancellationToken: cancellationToken))
        {
            return new(HeadMoved: true, Failure: null);
        }

        PullRequestWriteFailure? failure = await PullRequestWriteSteps.TryWriteAsync(
            write: () =>
                PullRequestWriter.EnableAutoMergeAsync(
                    graphQlClient: graphQlClient,
                    pullRequestNodeId: target.NodeId,
                    headSha: target.HeadSha,
                    cancellationToken: cancellationToken
                ),
            step: STEP_AUTO_MERGE,
            steps: []
        );

        return new(HeadMoved: false, Failure: failure);
    }

    private static async ValueTask<bool> HeadUnchangedAsync(
        IGitHubRestClient restClient,
        PullRequestAutoMergeTarget target,
        CancellationToken cancellationToken
    )
    {
        try
        {
            PullRequestReadyState? again = await ReadStateAsync(
                restClient: restClient,
                repository: target.Repository,
                number: target.Number,
                cancellationToken: cancellationToken
            );

            return again is { } state && StringComparer.OrdinalIgnoreCase.Equals(x: state.HeadSha, y: target.HeadSha);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return false;
        }
    }

    private static bool IsReadFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }
}
