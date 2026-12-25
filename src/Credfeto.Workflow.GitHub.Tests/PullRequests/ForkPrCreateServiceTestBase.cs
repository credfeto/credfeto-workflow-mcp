using System;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

// Reuses the pr_create fixture unchanged, so both services are driven by the same board, leak and list substitutes
public abstract class ForkPrCreateServiceTestBase : PrCreateServiceTestBase
{
    protected const string FORK_OWNER = "agent";
    protected const string FORK = FORK_OWNER + "/" + NAME;
    protected const string FORK_JSON =
        "{\"full_name\":\"" + FORK + "\",\"fork\":true,\"parent\":{\"full_name\":\"" + REPOSITORY + "\"}}";

    protected static readonly Uri ForkUri = new(GitHubServices.ApiBaseUrl + "repos/" + FORK);

    protected static readonly Uri ForkBranchUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + FORK + "/branches/" + HEAD
    );

    protected static HttpResponseMessage ForkFound()
    {
        return Responses.Json(FORK_JSON);
    }

    // The base is given, so the flow is the fork check, the head check on the fork, then the create
    protected static HttpResponseMessage ForkCreateFlow(int index)
    {
        return index switch
        {
            0 => ForkFound(),
            1 => BranchFound(),
            2 => CreatedPullRequest(PR_URL),
            _ => Unexpected(index),
        };
    }

    // An open draft pull request from the fork is found, so the flow is the fork check then its update
    protected static HttpResponseMessage ForkAdoptFlow(int index)
    {
        return index switch
        {
            0 => ForkFound(),
            1 => UpdatedPullRequest(draft: true),
            _ => Unexpected(index),
        };
    }

    private protected Task<PrCreateResponse> ForkCreateAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string headRepository = FORK,
        string head = HEAD,
        string? baseBranch = BASE,
        string title = TITLE,
        string body = BODY
    )
    {
        ForkPrCreateService service = new(
            restClient: this.RestClient(upstream),
            graphQlClient: this.GraphQlClient(upstream),
            leakChecker: this.LeakChecker,
            boardResolver: this.BoardResolver,
            statusResolver: this.StatusResolver,
            boardReader: this.BoardReader,
            boardWriter: this.BoardWriter,
            boardFallbackWriter: this.BoardFallbackWriter,
            pullRequestList: this.PullRequestList,
            timeProvider: this.Clock
        );

        return service
            .CreateAsync(
                repository: repository,
                headRepository: headRepository,
                head: head,
                baseBranch: baseBranch,
                title: title,
                body: body,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }
}
