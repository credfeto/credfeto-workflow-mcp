using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Repositories;

public sealed class RepoSyncService : IRepoSyncService
{
    private const string STATUS_AHEAD = "ahead";
    private const string STATUS_IDENTICAL = "identical";
    private const string MERGE_FAST_FORWARD = "fast-forward";
    private const string MERGE_NONE = "none";
    private const string MERGE_MERGE = "merge";
    private const string RULE_NOT_A_FORK = "not a fork";
    private const string RULE_NOT_FAST_FORWARD = "not a fast-forward";
    private const string RULE_CONFLICT = "conflict";

    private readonly IGitHubRestClient _restClient;

    public RepoSyncService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    // Every argument is validated before anything is read, so invalid input is reported as such rather than as a
    // failed sync
    public ValueTask<RepoSyncResult> SyncAsync(string repository, string? branch, CancellationToken cancellationToken)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string? validBranch = branch is null ? null : GitHubNames.Branch(value: branch, parameterName: nameof(branch));

        return this.SyncValidAsync(
            repository: validRepository,
            branch: validBranch,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<RepoSyncResult> SyncValidAsync(
        string repository,
        string? branch,
        CancellationToken cancellationToken
    )
    {
        ForkSource? source = await this.ReadForkAsync(repository: repository, cancellationToken: cancellationToken);

        if (source is not { } fork)
        {
            return new(
                Outcome: RepoSyncOutcome.NotFound,
                Message: $"the repository {repository} was not found, or the caller cannot see it",
                Branch: null,
                Rule: null
            );
        }

        if (fork.Upstream is null || fork.DefaultBranch is null)
        {
            return Refused(
                target: null,
                rule: RULE_NOT_A_FORK,
                message: $"{repository} is not a fork, so there is no upstream to sync from; nothing was changed"
            );
        }

        Target target = new(Fork: repository, Upstream: fork.Upstream, Branch: branch ?? fork.DefaultBranch);

        string? status = await this.CompareAsync(target: target, cancellationToken: cancellationToken);

        if (status is null)
        {
            return new(
                Outcome: RepoSyncOutcome.NotFound,
                Message: $"the branch {target.Branch} was not found in both {target.Fork} and {target.Upstream}",
                Branch: target.Branch,
                Rule: null
            );
        }

        if (StringComparer.Ordinal.Equals(x: status, y: STATUS_IDENTICAL))
        {
            return UpToDate(target);
        }

        // The comparison runs from the fork's branch to the upstream's, so only "ahead" means the upstream has
        // commits the fork lacks and none the other way round
        if (!StringComparer.Ordinal.Equals(x: status, y: STATUS_AHEAD))
        {
            return Refused(
                target: target,
                rule: RULE_NOT_FAST_FORWARD,
                message: $"the branch {target.Branch} of {target.Fork} has commits {target.Upstream} does not have, so it cannot be fast-forwarded; nothing was changed"
            );
        }

        return await this.MergeUpstreamAsync(target: target, cancellationToken: cancellationToken);
    }

    // Null when the repository is missing or the caller cannot see it; a repository that is not a fork has no upstream
    private async ValueTask<ForkSource?> ReadForkAsync(string repository, CancellationToken cancellationToken)
    {
        RepoSyncRepositoryResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{repository}",
                responseTypeInfo: GitHubJsonContext.Default.RepoSyncRepositoryResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new RepoSyncFailedException(
                message: $"could not read the repository {repository}",
                innerException: exception
            );
        }

        if (response.Fork is not true)
        {
            return new ForkSource(Upstream: null, DefaultBranch: null);
        }

        try
        {
            return new ForkSource(
                Upstream: GitHubNames.Repository(
                    value: response.Parent?.FullName ?? string.Empty,
                    parameterName: nameof(response.Parent)
                ),
                DefaultBranch: GitHubNames.Branch(
                    value: response.DefaultBranch ?? string.Empty,
                    parameterName: nameof(response.DefaultBranch)
                )
            );
        }
        catch (ParameterValidationException exception)
        {
            throw new RepoSyncFailedException(
                message: $"unexpected result for the repository {repository}",
                innerException: exception
            );
        }
    }

    // Null when either side lacks the branch, which GitHub does not distinguish
    private async ValueTask<string?> CompareAsync(Target target, CancellationToken cancellationToken)
    {
        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        string upstreamOwner = target.Upstream[..target.Upstream.IndexOf('/', StringComparison.Ordinal)];
        string branchPath = GitHubPath.BranchPath(target.Branch);

        try
        {
            RepoSyncCompareResponse response = await this._restClient.GetAsync(
                relativeUri: $"repos/{target.Fork}/compare/{branchPath}...{upstreamOwner}:{branchPath}?per_page=1",
                responseTypeInfo: GitHubJsonContext.Default.RepoSyncCompareResponse,
                cancellationToken: cancellationToken
            );

            return response.Status ?? throw new GitHubInvalidResponseException("GitHub returned no comparison status");
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw new RepoSyncFailedException(
                message: $"could not compare {target.Fork} with {target.Upstream}",
                innerException: exception
            );
        }
    }

    private async ValueTask<RepoSyncResult> MergeUpstreamAsync(Target target, CancellationToken cancellationToken)
    {
        RepoSyncResponse response;

        try
        {
            response = await this._restClient.PostAsync(
                relativeUri: $"repos/{target.Fork}/merge-upstream",
                body: new RepoSyncRequest(target.Branch),
                requestTypeInfo: GitHubJsonContext.Default.RepoSyncRequest,
                responseTypeInfo: GitHubJsonContext.Default.RepoSyncResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (IsRefusal(exception.StatusCode))
        {
            // GitHub answers 409 or 422 without changing the branch when it cannot sync it
            return Refused(
                target: target,
                rule: RULE_CONFLICT,
                message: $"GitHub refused to sync the branch {target.Branch} of {target.Fork} from {target.Upstream}; nothing was changed"
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw new RepoSyncFailedException(
                message: $"the sync request for {target.Fork} failed, and may still have reached GitHub",
                innerException: exception
            );
        }

        // The merge type is upstream text, so it is only named when it is one GitHub documents
        return response.MergeType switch
        {
            MERGE_FAST_FORWARD => Synced(
                target: target,
                message: $"Fast-forwarded {target.Branch} of {target.Fork} from {target.Upstream}"
            ),
            MERGE_NONE => UpToDate(target),
            MERGE_MERGE => Synced(
                target: target,
                message: $"Synced {target.Branch} of {target.Fork} from {target.Upstream}, but GitHub reported merge_type merge rather than fast-forward"
            ),
            _ => Synced(
                target: target,
                message: $"Synced {target.Branch} of {target.Fork} from {target.Upstream}, but GitHub did not report merge_type fast-forward"
            ),
        };
    }

    private static RepoSyncResult Synced(Target target, string message)
    {
        return new(Outcome: RepoSyncOutcome.Synced, Message: message, Branch: target.Branch, Rule: null);
    }

    private static RepoSyncResult UpToDate(Target target)
    {
        return new(
            Outcome: RepoSyncOutcome.UpToDate,
            Message: $"{target.Branch} of {target.Fork} is already up to date with {target.Upstream}",
            Branch: target.Branch,
            Rule: null
        );
    }

    private static RepoSyncResult Refused(Target? target, string rule, string message)
    {
        return new(Outcome: RepoSyncOutcome.Refused, Message: message, Branch: target?.Branch, Rule: rule);
    }

    private static bool IsRefusal(HttpStatusCode? statusCode)
    {
        return statusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity;
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Upstream}: {DefaultBranch}")]
    private readonly record struct ForkSource(string? Upstream, string? DefaultBranch);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Fork} {Branch} <- {Upstream}")]
    private readonly record struct Target(string Fork, string Upstream, string Branch);
}
