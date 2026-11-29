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
        ForkSource source = await this.ReadForkAsync(repository: repository, cancellationToken: cancellationToken);
        Target target = new(Fork: repository, Upstream: source.Upstream, Branch: branch ?? source.DefaultBranch);

        string status = await this.CompareAsync(target: target, cancellationToken: cancellationToken);

        if (StringComparer.Ordinal.Equals(x: status, y: STATUS_IDENTICAL))
        {
            return Result(target: target, updated: false);
        }

        // The comparison runs from the fork's branch to the upstream's, so only "ahead" means the upstream has
        // commits the fork lacks and none the other way round
        if (!StringComparer.Ordinal.Equals(x: status, y: STATUS_AHEAD))
        {
            throw new RepoSyncRefusedException(
                $"the branch of {target.Fork} has commits {target.Upstream} does not have, so it cannot be fast-forwarded; nothing was changed"
            );
        }

        return await this.MergeUpstreamAsync(target: target, cancellationToken: cancellationToken);
    }

    private async ValueTask<ForkSource> ReadForkAsync(string repository, CancellationToken cancellationToken)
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
            throw new RepositoryNotFoundException(
                message: $"the repository {repository} was not found, or the caller cannot see it",
                innerException: exception
            );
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
            throw new RepoSyncRefusedException($"{repository} is not a fork, so there is no upstream to sync from");
        }

        try
        {
            return new(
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

    private async ValueTask<string> CompareAsync(Target target, CancellationToken cancellationToken)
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
            // Either side may lack the branch, and GitHub does not say which
            throw new RepoSyncFailedException(
                message: $"the branch was not found in both {target.Fork} and {target.Upstream}",
                innerException: exception
            );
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
            throw new RepoSyncRefusedException(
                message: $"GitHub refused to sync the branch of {target.Fork} from {target.Upstream}; nothing was changed",
                innerException: exception
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw new RepoSyncFailedException(
                message: $"the sync request for {target.Fork} failed, and may still have reached GitHub",
                innerException: exception
            );
        }

        return response.MergeType switch
        {
            MERGE_FAST_FORWARD => Result(target: target, updated: true),
            MERGE_NONE => Result(target: target, updated: false),
            _ => throw new RepoSyncFailedException(
                $"unexpected result for the sync of {target.Fork}, whose branch may not have been fast-forwarded"
            ),
        };
    }

    private static RepoSyncResult Result(Target target, bool updated)
    {
        return new(
            Fork: target.Fork,
            Upstream: target.Upstream,
            Branch: target.Branch,
            Updated: updated,
            Message: updated
                ? $"Fast-forwarded {target.Branch} of {target.Fork} from {target.Upstream}"
                : $"{target.Branch} of {target.Fork} is already up to date with {target.Upstream}"
        );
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
    private readonly record struct ForkSource(string Upstream, string DefaultBranch);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Fork} {Branch} <- {Upstream}")]
    private readonly record struct Target(string Fork, string Upstream, string Branch);
}
