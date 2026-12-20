using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.Branches;

public sealed class BranchDeleteService : IBranchDeleteService
{
    private const string RULE_DEFAULT_BRANCH = "default branch";
    private const string RULE_PROTECTED = "protected branch";
    private const string RULE_RULESET = "ruleset";
    private const string RULE_OPEN_PULL_REQUEST = "open pull request";
    private const string RULE_UNREVIEWED_COMMITS = "unreviewed commits";

    private const string STATE_OPEN = "open";
    private const string STATE_CLOSED = "closed";

    // Enough to find the commits in the branch's history without making the refusal unreadable
    private const int MAX_COMMITS_NAMED = 10;

    private readonly IGitHubRestClient _restClient;

    public BranchDeleteService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    // Every argument is validated before anything is read, so invalid input is reported as such rather than as a
    // failed delete
    public ValueTask<BranchDeleteResult> DeleteAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validBranch = GitHubNames.Branch(value: branch, parameterName: nameof(branch));

        return this.DeleteValidAsync(
            repository: validRepository,
            branch: validBranch,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<BranchDeleteResult> DeleteValidAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await this.CheckMayDeleteAsync(
                repository: repository,
                branch: branch,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // A rule that cannot be checked refuses rather than deletes. The upstream detail stays in the inner
            // exception for diagnostics; callers only see the fixed message
            throw new BranchDeleteFailedException(
                message: $"could not check whether the branch {branch} of {repository} may be deleted; nothing was changed",
                innerException: exception
            );
        }

        string branchPath = GitHubPath.BranchPath(branch);

        try
        {
            await this._restClient.DeleteAsync(
                relativeUri: $"repos/{repository}/git/refs/heads/{branchPath}",
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw new BranchDeleteFailedException(
                message: $"the delete request for the branch {branch} of {repository} failed, and may still have reached GitHub",
                innerException: exception
            );
        }

        return new(Repo: repository, Branch: branch, Ref: $"refs/heads/{branch}");
    }

    // The rules run in a fixed order so the refusal names the first one the branch breaks
    private async ValueTask CheckMayDeleteAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        string defaultBranch = await this.ReadDefaultBranchAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        bool isProtected = await this.ReadBranchProtectedAsync(
            repository: repository,
            branch: branch,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: branch, y: defaultBranch))
        {
            throw Refused(
                repository: repository,
                branch: branch,
                rule: RULE_DEFAULT_BRANCH,
                reason: "it is the repository's default branch"
            );
        }

        if (isProtected)
        {
            throw Refused(
                repository: repository,
                branch: branch,
                rule: RULE_PROTECTED,
                reason: "it is protected by branch protection"
            );
        }

        if (await this.HasRulesAsync(repository: repository, branch: branch, cancellationToken: cancellationToken))
        {
            throw Refused(
                repository: repository,
                branch: branch,
                rule: RULE_RULESET,
                reason: "a ruleset applies to it"
            );
        }

        IReadOnlyList<BranchDeletePullRequestResponse> pullRequests = await this.ReadPullRequestsAsync(
            repository: repository,
            branch: branch,
            cancellationToken: cancellationToken
        );

        CheckNoOpenPullRequest(repository: repository, branch: branch, pullRequests: pullRequests);

        await this.CheckNoUnreviewedCommitsAsync(
            repository: repository,
            branch: branch,
            defaultBranch: defaultBranch,
            pullRequests: pullRequests,
            cancellationToken: cancellationToken
        );
    }

    // The repository is read before the branch, so a missing repository is never reported as a missing branch
    private async ValueTask<string> ReadDefaultBranchAsync(string repository, CancellationToken cancellationToken)
    {
        RepositoryResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{repository}",
                responseTypeInfo: GitHubJsonContext.Default.RepositoryResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new RepositoryNotFoundException(
                message: $"the repository {repository} was not found, or the caller cannot see it",
                innerException: exception
            );
        }

        return GitHubResponseValues.Branch(
            branch: response.DefaultBranch,
            missingMessage: "GitHub returned a repository without a default branch",
            invalidMessage: "GitHub returned a repository with an invalid default branch"
        );
    }

    private async ValueTask<bool> ReadBranchProtectedAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        BranchProtectedResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{repository}/branches/{GitHubPath.BranchPath(branch)}",
                responseTypeInfo: GitHubJsonContext.Default.BranchProtectedResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new BranchNotFoundException(
                message: $"the branch {branch} was not found in {repository}",
                innerException: exception
            );
        }

        // A missing flag is not taken as unprotected, since that would let a protected branch be deleted
        return response.Protected
            ?? throw new GitHubInvalidResponseException("GitHub returned a branch without its protected flag");
    }

    // Any active ruleset rule counts, as a ruleset on the branch is a deliberate statement that it is managed
    private async ValueTask<bool> HasRulesAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        IReadOnlyList<BranchRuleResponse?> rules;

        try
        {
            rules = await this._restClient.GetAllPagesAsync(
                relativeUri: $"repos/{repository}/rules/branches/{GitHubPath.BranchPath(branch)}?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.BranchRuleResponseArray,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (GitHubHttpFailure.IsRulesetsUnavailable(exception))
        {
            return false;
        }

        return rules.OfType<BranchRuleResponse>().Any();
    }

    // The head filter is also applied here, so a fork's pull request from a branch of the same name is never taken
    // for one of this repository's
    private async ValueTask<IReadOnlyList<BranchDeletePullRequestResponse>> ReadPullRequestsAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        string owner = repository[..repository.IndexOf('/', StringComparison.Ordinal)];
        string head = Uri.EscapeDataString($"{owner}:{branch}");

        IReadOnlyList<BranchDeletePullRequestResponse?> pullRequests = await this._restClient.GetAllPagesAsync(
            relativeUri: $"repos/{repository}/pulls?state=all&head={head}&per_page=100",
            pageTypeInfo: GitHubJsonContext.Default.BranchDeletePullRequestResponseArray,
            cancellationToken: cancellationToken
        );

        return
        [
            .. pullRequests
                .Select(pullRequest =>
                    pullRequest ?? throw new GitHubInvalidResponseException("GitHub returned an empty pull request")
                )
                .Where(pullRequest => IsHeadOf(pullRequest: pullRequest, repository: repository, branch: branch)),
        ];
    }

    private static bool IsHeadOf(BranchDeletePullRequestResponse pullRequest, string repository, string branch)
    {
        return StringComparer.Ordinal.Equals(x: pullRequest.Head?.Ref, y: branch)
            && StringComparer.OrdinalIgnoreCase.Equals(x: pullRequest.Head?.Repository?.FullName, y: repository);
    }

    private static void CheckNoOpenPullRequest(
        string repository,
        string branch,
        IReadOnlyList<BranchDeletePullRequestResponse> pullRequests
    )
    {
        BranchDeletePullRequestResponse? open = pullRequests.FirstOrDefault(IsOpen);

        if (open is null)
        {
            return;
        }

        throw Refused(
            repository: repository,
            branch: branch,
            rule: RULE_OPEN_PULL_REQUEST,
            reason: $"it is the head of the open pull request #{Number(open)}; close it with pr_close first"
        );
    }

    // GitHub reports a merged pull request as closed, so open and closed are the only states it can have
    private static bool IsOpen(BranchDeletePullRequestResponse pullRequest)
    {
        return pullRequest.State switch
        {
            STATE_OPEN => true,
            STATE_CLOSED => false,
            _ => throw new GitHubInvalidResponseException("GitHub returned a pull request with an unknown state"),
        };
    }

    private static string Number(BranchDeletePullRequestResponse pullRequest)
    {
        return pullRequest.Number is { } number and > 0
            ? number.ToString(CultureInfo.InvariantCulture)
            : throw new GitHubInvalidResponseException("GitHub returned a pull request without a valid number");
    }

    // A commit only on this branch that no closed or merged pull request ever carried is work nobody reviewed, and
    // deleting the branch would leave nothing that references it
    private async ValueTask CheckNoUnreviewedCommitsAsync(
        string repository,
        string branch,
        string defaultBranch,
        IReadOnlyList<BranchDeletePullRequestResponse> pullRequests,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> ahead = await this.ReadCommitsAheadAsync(
            repository: repository,
            branch: branch,
            defaultBranch: defaultBranch,
            cancellationToken: cancellationToken
        );

        HashSet<string> unreviewed = new(collection: ahead, comparer: StringComparer.Ordinal);

        // Every pull request left after the open check is closed, and reading stops once every commit is accounted for
        foreach (BranchDeletePullRequestResponse pullRequest in pullRequests)
        {
            if (unreviewed.Count == 0)
            {
                break;
            }

            IReadOnlyList<PullRequestCommitResponse?> commits = await this._restClient.GetAllPagesAsync(
                relativeUri: $"repos/{repository}/pulls/{Number(pullRequest)}/commits?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.PullRequestCommitResponseArray,
                cancellationToken: cancellationToken
            );

            unreviewed.ExceptWith(commits.Select(commit => commit?.Sha).OfType<string>());
        }

        if (unreviewed.Count == 0)
        {
            return;
        }

        // Named in branch order, so the list reads the same way as the branch's history
        IReadOnlyList<string> named = [.. ahead.Where(unreviewed.Contains).Take(MAX_COMMITS_NAMED)];
        string more =
            unreviewed.Count > named.Count
                ? $" and {(unreviewed.Count - named.Count).ToString(CultureInfo.InvariantCulture)} more"
                : string.Empty;

        throw Refused(
            repository: repository,
            branch: branch,
            rule: RULE_UNREVIEWED_COMMITS,
            reason: $"the commits {string.Join(separator: ", ", values: named)}{more} are not on {defaultBranch} and are in no closed or merged pull request"
        );
    }

    // The commits on the branch that the default branch does not have, read in full or not at all: a list GitHub cut
    // short would hide commits from the unreviewed check
    private async ValueTask<IReadOnlyList<string>> ReadCommitsAheadAsync(
        string repository,
        string branch,
        string defaultBranch,
        CancellationToken cancellationToken
    )
    {
        HashSet<int> totals = [];

        IReadOnlyList<PullRequestCommitResponse?> commits = await this._restClient.GetAllPagesAsync(
            relativeUri: $"repos/{repository}/compare/{GitHubPath.BranchPath(defaultBranch)}...{GitHubPath.BranchPath(branch)}?per_page=100",
            pageTypeInfo: GitHubJsonContext.Default.BranchDeleteCompareResponse,
            items: page =>
            {
                totals.Add(
                    page.TotalCommits
                        ?? throw new GitHubInvalidResponseException("GitHub returned a comparison without its total")
                );

                return page.Commits;
            },
            cancellationToken: cancellationToken
        );

        if (totals.Count != 1 || totals.Single() != commits.Count)
        {
            throw new GitHubInvalidResponseException("GitHub returned an incomplete list of the branch's commits");
        }

        return
        [
            .. commits.Select(commit =>
                GitHubResponseValues.CommitSha(
                    sha: commit?.Sha,
                    invalidMessage: "GitHub returned a compared commit without a valid sha"
                )
            ),
        ];
    }

    private static BranchDeleteRefusedException Refused(string repository, string branch, string rule, string reason)
    {
        return new(
            $"deleting the branch {branch} of {repository} was refused by the {rule} rule: {reason}; nothing was changed"
        )
        {
            Rule = rule,
        };
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }
}
