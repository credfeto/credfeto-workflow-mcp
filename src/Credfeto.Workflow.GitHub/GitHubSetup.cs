using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Advisories;
using Credfeto.Workflow.GitHub.Assignees;
using Credfeto.Workflow.GitHub.Auth;
using Credfeto.Workflow.GitHub.Authorization;
using Credfeto.Workflow.GitHub.Blocks;
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Board.Administration;
using Credfeto.Workflow.GitHub.Branches;
using Credfeto.Workflow.GitHub.Cache;
using Credfeto.Workflow.GitHub.Checks;
using Credfeto.Workflow.GitHub.ClosingIssues;
using Credfeto.Workflow.GitHub.Comments;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Dependabot;
using Credfeto.Workflow.GitHub.Export;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Leaks;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.ReleaseView;
using Credfeto.Workflow.GitHub.RepoFiles;
using Credfeto.Workflow.GitHub.Repositories;
using Credfeto.Workflow.GitHub.Runs;
using Credfeto.Workflow.GitHub.Search;
using Credfeto.Workflow.GitHub.Status;
using Credfeto.Workflow.GitHub.Tags;
using Credfeto.Workflow.GitHub.Workflows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace Credfeto.Workflow.GitHub;

public static class GitHubSetup
{
    public const string HttpClientName = "GitHub";

    // Reads a run's logs from the signed URL GitHub redirects to, without the caller's token
    public const string LogStorageHttpClientName = "GitHubLogStorage";

    // Carries the server's board token rather than the caller's, and is only used to add a new item as Not Started,
    // to create the Workflow board when the repository has none, to set the labels GitHub dropped from an issue and to
    // assign an allowlisted caller whose own assignment GitHub refused
    public const string BoardHttpClientName = "GitHubBoard";

    // Reads a container image's manifest, and a public pull token, from an HTTPS registry without any credentials
    public const string RegistryHttpClientName = "ContainerRegistry";

    // A manifest or index is a few kilobytes and a pull token a few more, so anything near this is not a registry
    // answer and is refused rather than read
    public const int MAX_REGISTRY_RESPONSE_SIZE = 1024 * 1024;

    private const string USER_AGENT = "credfeto-workflow-mcp";
    private const string MEDIA_TYPE = "application/vnd.github+json";
    private const string API_VERSION_HEADER_NAME = "X-GitHub-Api-Version";

    private const string RESILIENCE_PIPELINE_NAME = "resilience";

    // The decompressed body is buffered whole before it is read, so this bounds what a compression bomb from
    // upstream can grow into. A page holds at most 100 items, and even 100 issues or pull requests each carrying a
    // maximum-length (65,536 character) body of 3-byte UTF-8 text come to about 20 MB, so 32 MB leaves headroom
    // for the surrounding fields of the largest REST objects or a GraphQL page; a larger body fails the request
    // with an HttpRequestException
    private const long MAX_RESPONSE_CONTENT_BUFFER_SIZE = 32 * 1024 * 1024;

    private const string RATE_LIMIT_REMAINING_HEADER_NAME = "x-ratelimit-remaining";
    private const string RATE_LIMIT_EXHAUSTED = "0";

    // Also the HttpClient timeout, which unlike the resilience pipeline covers buffering the response body
    private static readonly TimeSpan TotalRequestTimeout = TimeSpan.FromSeconds(30);

    // A run's log archive can be several megabytes, so it is given longer than an API page
    private static readonly TimeSpan LogStorageRequestTimeout = TimeSpan.FromSeconds(60);

    // A manifest and its token are small, so a registry that takes longer than this is reported as failing
    private static readonly TimeSpan RegistryRequestTimeout = TimeSpan.FromSeconds(15);

    // Only binds a method that is retried, so a timed-out attempt is followed by another
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    // The methods DisableForUnsafeHttpMethods never retries
    private static readonly HttpMethod[] UnretriedMethods =
    [
        HttpMethod.Post,
        HttpMethod.Patch,
        HttpMethod.Put,
        HttpMethod.Delete,
        HttpMethod.Connect,
    ];

    // Well inside the total request timeout, so every retry wait leaves room for the attempt that follows it
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromSeconds(5);

    public static IServiceCollection AddGitHub(this IServiceCollection services)
    {
        AddOptions(services);

        services.TryAddSingleton(TimeProvider.System);

        // Named after the client so the retry options can be reconfigured for this client alone
        _ = services.AddOptions<HttpRetryStrategyOptions>(HttpClientName).Configure<TimeProvider>(ConfigureRetry);
        _ = services.AddOptions<HttpTimeoutStrategyOptions>(HttpClientName).Configure(ConfigureAttemptTimeout);

        return services
            .AddLogStorageHttpClient()
            .AddRegistryHttpClient()
            .AddBoardHttpClient()
            .AddHttpContextAccessor()
            .AddSingleton<IValidateOptions<GitHubOptions>, GitHubOptionsValidator>()
            .AddSingleton<IValidateOptions<WorkflowOptions>, WorkflowOptionsValidator>()
            .AddSingleton<IRepositoryProjectCache, RepositoryProjectCache>()
            .AddSingleton<IGitHubRestClient, GitHubRestClient>()
            .AddSingleton<IGitHubGraphQlClient, GitHubGraphQlClient>()
            .AddBoardReadServices()
            .AddSingleton<IBoardWriter, BoardWriter>()
            .AddSingleton<IWorkflowStatusResolver, WorkflowStatusResolver>()
            .AddSingleton<IPullRequestCommentsReader, PullRequestCommentsReader>()
            .AddSingleton<IClosingIssueLabelsService, ClosingIssueLabelsService>()
            .AddSingleton<IPullRequestService, PullRequestService>()
            .AddSingleton<IPullRequestListService, PullRequestListService>()
            .AddCommentAndLabelWriteServices()
            .AddLabelReadServices()
            .AddIssueReadServices()
            .AddSingleton<IIssueCreateService, IssueCreateService>()
            .AddSingleton<IIssuePostPlanService, IssuePostPlanService>()
            .AddSingleton<IIssueEditService, IssueEditService>()
            .AddSingleton<IIssueSearchService, IssueSearchService>()
            .AddSingleton<IPrSearchService, PrSearchService>()
            .AddSingleton<ICodeSearchService, CodeSearchService>()
            .AddRepositoryContentServices()
            .AddSingleton<IIssueListService, IssueListService>()
            .AddSingleton<IRepositoryListService, RepositoryListService>()
            .AddSingleton<IWorkflowListService, WorkflowListService>()
            .AddSingleton<IWorkflowRunService, WorkflowRunService>()
            .AddDependabotServices()
            .AddRunServices()
            .AddPullRequestServices()
            .AddSingleton<IBodyCheckService, BodyCheckService>()
            .AddSingleton<IRequiredChecksReader, RequiredChecksReader>()
            .AddSingleton<IWorkflowStatusCheckService, WorkflowStatusCheckService>()
            .AddPullRequestStatusServices()
            .AddSingleton<IWorkflowStatusSetService, WorkflowStatusSetService>()
            .AddSingleton<IReopenedBoardStatus, ReopenedBoardStatus>()
            .AddSingleton<IRepositoryVisibilityLookup, RepositoryVisibilityLookup>()
            .AddSingleton<ILeakChecker, LeakChecker>()
            .AddSingleton<IAuthStatusService, AuthStatusService>()
            .AddTransient<CallerTokenForwardingHandler>()
            .AddHttpClient(name: HttpClientName, configureClient: ConfigureHttpClient)
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .RedactLoggedHeaders(static _ => true)
            .AddHttpMessageHandler<CallerTokenForwardingHandler>()
            .AddResilienceHandler(pipelineName: RESILIENCE_PIPELINE_NAME, configure: ConfigureResilience)
            .Services;
    }

    private static void AddOptions(IServiceCollection services)
    {
        _ = services
            .AddOptions<GitHubOptions>()
            .BindConfiguration(GitHubOptions.SectionName)
            .Configure<IConfiguration>(ConfigurePrCreatorLogin)
            .ValidateOnStart();
        _ = services.AddOptions<WorkflowOptions>().BindConfiguration(WorkflowOptions.SectionName).ValidateOnStart();
    }

    // Read from a top-level key, as the PR_CREATOR_LOGIN environment variable provides it, rather than the GitHub section
    private static void ConfigurePrCreatorLogin(GitHubOptions options, IConfiguration configuration)
    {
        options.Approval.PrCreatorLogin = configuration[GitHubApprovalOptions.PrCreatorLoginKey];
    }

    private static IServiceCollection AddCommentAndLabelWriteServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<ICommentAddService, CommentAddService>()
            .AddSingleton<ICommentEditService, CommentEditService>()
            .AddSingleton<ICommentViewService, CommentViewService>()
            .AddSingleton<ILabelService, LabelService>()
            .AddSingleton<IBlockService, BlockService>();
    }

    private static IServiceCollection AddIssueReadServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IIssueService, IssueService>()
            .AddSingleton<IIssueExportService, IssueService>()
            .AddSingleton<IIssuePlanStatusReader, IssuePlanStatusReader>()
            .AddSingleton<IIssuePlanApprovalReader, IssuePlanApprovalReader>();
    }

    private static IServiceCollection AddRepositoryContentServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IRepoViewService, RepoViewService>()
            .AddSingleton<IRepoForkService, RepoForkService>()
            .AddSingleton<IRepoSyncService, RepoSyncService>()
            .AddSingleton<IRepoInvitationService, RepoInvitationService>()
            .AddSingleton<IBranchCompareService, BranchCompareService>()
            .AddSingleton<IBranchDeleteService, BranchDeleteService>()
            .AddSingleton<IRepoCollaboratorsService, RepoCollaboratorsService>()
            .AddSingleton<ISecurityAdvisoriesService, SecurityAdvisoriesService>()
            .AddSingleton<IAdvisoryViewService, AdvisoryViewService>()
            .AddSingleton<IImageDigestService, ImageDigestService>()
            .AddSingleton<IRepoFileService, RepoFileService>()
            .AddSingleton<ITagViewService, TagViewService>()
            .AddSingleton<IReleaseService, ReleaseService>();
    }

    private static IServiceCollection AddLabelReadServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<ILabelListService, LabelListService>()
            .AddSingleton<ILabelHistoryReader, LabelHistoryReader>()
            .AddSingleton<IRepositoryLabelEnsurer, RepositoryLabelEnsurer>();
    }

    private static IServiceCollection AddBoardReadServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IWorkflowBoardResolver, WorkflowBoardResolver>()
            .AddSingleton<IWorkflowBoardReader, WorkflowBoardReader>()
            .AddSingleton<IWorkflowStatusHistoryReader, WorkflowStatusHistoryReader>()
            .AddSingleton<IWorkflowBoardOperations, WorkflowBoardOperations>()
            .AddSingleton<IWorkflowBoardItemWriter, WorkflowBoardItemWriter>()
            .AddSingleton<IWorkflowProjectAdministration, WorkflowProjectAdministration>();
    }

    private static IServiceCollection AddDependabotServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IDependabotAlertsService, DependabotAlertsService>()
            .AddSingleton<IDependabotAlertDismissService, DependabotAlertDismissService>();
    }

    private static IServiceCollection AddRunServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IRunListService, RunListService>()
            .AddSingleton<IRunViewService, RunViewService>()
            .AddSingleton<IRunRerunService, RunRerunService>()
            .AddSingleton<IRunLogService, RunLogService>();
    }

    private static IServiceCollection AddPullRequestServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IPrCreateService, PrCreateService>()
            .AddSingleton<IForkPrCreateService, ForkPrCreateService>()
            .AddSingleton<IPrReplyService, PrReplyService>()
            .AddSingleton<IPrReviewCommentService, PrReviewCommentService>()
            .AddSingleton<IPrDiffService, PrDiffService>()
            .AddPullRequestMergeServices()
            .AddSingleton<IPrEditService, PrEditService>()
            .AddSingleton<IPrSyncLabelsService, PrSyncLabelsService>();
    }

    private static IServiceCollection AddPullRequestMergeServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IPrFinaliseDependencyService, PrFinaliseDependencyService>()
            .AddSingleton<IPrAutoMergeService, PrAutoMergeService>()
            .AddSingleton<IPrHandOffService, PrHandOffService>()
            .AddSingleton<IPrTakeBackService, PrTakeBackService>();
    }

    private static IServiceCollection AddPullRequestStatusServices(this IServiceCollection services)
    {
        return services
            .AddSingleton<IPrChecksService, PrChecksService>()
            .AddSingleton<IPrChecksWaitService, PrChecksWaitService>()
            .AddSingleton<IPrReadyAtService, PrReadyAtService>()
            .AddSingleton<IPrAutoMergeAtService, PrAutoMergeAtService>()
            .AddSingleton<IPrStatusService, PrStatusService>()
            .AddSingleton<IPrExportService, PrExportService>()
            .AddSingleton<IItemFieldExportService, ItemFieldExportService>()
            .AddSingleton<IPrPostMergeRunsService, PrPostMergeRunsService>();
    }

    // The signed URL is its own credential, so no token handler is added and every header is redacted from logs
    private static IServiceCollection AddLogStorageHttpClient(this IServiceCollection services)
    {
        return services
            .AddHttpClient(name: LogStorageHttpClientName, configureClient: ConfigureLogStorageHttpClient)
            .ConfigurePrimaryHttpMessageHandler(CreateLogStoragePrimaryHandler)
            .RedactLoggedHeaders(static _ => true)
            .Services;
    }

    // A registry is read anonymously, so no token handler is added; every header is redacted from logs because a
    // pull token is sent on the retried manifest request
    private static IServiceCollection AddRegistryHttpClient(this IServiceCollection services)
    {
        return services
            .AddHttpClient(name: RegistryHttpClientName, configureClient: ConfigureRegistryHttpClient)
            .ConfigurePrimaryHttpMessageHandler(CreateRegistryPrimaryHandler)
            .RedactLoggedHeaders(static _ => true)
            .Services;
    }

    // The board client shares the caller client's settings and resilience, differing only in the token it sends.
    // Its GraphQL and REST clients are built here rather than registered, so no other service can be handed the board
    // token.
    private static IServiceCollection AddBoardHttpClient(this IServiceCollection services)
    {
        return services
            .AddSingleton<IBoardFallbackWriter>(static serviceProvider => new BoardFallbackWriter(
                graphQlClient: new GitHubGraphQlClient(
                    httpClientFactory: serviceProvider.GetRequiredService<IHttpClientFactory>(),
                    options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>(),
                    httpClientName: BoardHttpClientName,
                    logger: serviceProvider.GetRequiredService<ILogger<GitHubGraphQlClient>>()
                ),
                callerResolver: serviceProvider.GetRequiredService<IWorkflowBoardResolver>(),
                options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>(),
                logger: serviceProvider.GetRequiredService<ILogger<BoardFallbackWriter>>()
            ))
            .AddSingleton<ILabelFallbackWriter>(static serviceProvider => new LabelFallbackWriter(
                restClient: BoardRestClient(serviceProvider),
                options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>()
            ))
            .AddSingleton<IBoardLabelCreator>(static serviceProvider => new BoardLabelCreator(
                restClient: BoardRestClient(serviceProvider),
                options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>()
            ))
            .AddSingleton<IAssigneeFallbackWriter>(static serviceProvider => new AssigneeFallbackWriter(
                restClient: BoardRestClient(serviceProvider),
                options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>()
            ))
            .AddTransient<BoardTokenHandler>()
            .AddHttpClient(name: BoardHttpClientName, configureClient: ConfigureHttpClient)
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            .RedactLoggedHeaders(static _ => true)
            .AddHttpMessageHandler<BoardTokenHandler>()
            .AddResilienceHandler(pipelineName: RESILIENCE_PIPELINE_NAME, configure: ConfigureResilience)
            .Services;
    }

    private static GitHubRestClient BoardRestClient(IServiceProvider serviceProvider)
    {
        return new(
            httpClientFactory: serviceProvider.GetRequiredService<IHttpClientFactory>(),
            options: serviceProvider.GetRequiredService<IOptions<GitHubOptions>>(),
            httpClientName: BoardHttpClientName,
            logger: serviceProvider.GetRequiredService<ILogger<GitHubRestClient>>()
        );
    }

    // Every request carries its own caller's token, so there is deliberately no circuit breaker or concurrency
    // limiter: either would be one bucket shared by every caller, letting one caller's failures or parallel paging
    // block the rest, while GitHub already enforces its rate limit per token
    private static void ConfigureResilience(
        ResiliencePipelineBuilder<HttpResponseMessage> builder,
        ResilienceHandlerContext context
    )
    {
        _ = builder
            .AddTimeout(TotalRequestTimeout)
            .AddRetry(context.GetOptions<HttpRetryStrategyOptions>(HttpClientName))
            .AddTimeout(context.GetOptions<HttpTimeoutStrategyOptions>(HttpClientName));
    }

    // A request that is never retried (every GraphQL call is a POST) gets the whole total request timeout for its
    // one attempt. The request is always in the context inside the HTTP pipeline. Timeout is read on each request
    // so a later Configure of these named options can change it.
    private static void ConfigureAttemptTimeout(HttpTimeoutStrategyOptions options)
    {
        options.Timeout = AttemptTimeout;
        options.TimeoutGenerator = args =>
            ValueTask.FromResult(
                args.Context.GetRequestMessage() is { } request && UnretriedMethods.Contains(request.Method)
                    ? TotalRequestTimeout
                    : options.Timeout
            );
    }

    // A Retry-After longer than the retry delay cap is not waited out: the wait would run into the total request
    // timeout and replace GitHub's 429 or 503 with a status-less timeout, so that response is returned as-is.
    // An exhausted primary rate limit (403 or 429 with x-ratelimit-remaining: 0 and no Retry-After) is returned
    // as-is too: it resets at most an hour later, and GitHub warns that requesting on while rate limited can get
    // an integration banned. GraphQL is always POST and a mutation must reach GitHub at most once, so unsafe methods
    // are never retried; that check is applied last because it wraps whichever predicate is in place when it is called.
    private static void ConfigureRetry(HttpRetryStrategyOptions options, TimeProvider timeProvider)
    {
        Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>> isTransient = options.ShouldHandle;

        options.MaxDelay = MaximumRetryDelay;
        options.ShouldHandle = args =>
            args.Outcome.Result is { } response
            && (
                IsRateLimitExhausted(response)
                || !RetryAfterFitsDelayCap(response: response, timeProvider: timeProvider)
            )
                ? PredicateResult.False()
                : isTransient(args);
        options.DisableForUnsafeHttpMethods();
    }

    private static bool IsRateLimitExhausted(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues(name: RATE_LIMIT_REMAINING_HEADER_NAME, out IEnumerable<string>? values)
            && values.Contains(value: RATE_LIMIT_EXHAUSTED, comparer: StringComparer.Ordinal);
    }

    private static bool RetryAfterFitsDelayCap(HttpResponseMessage response, TimeProvider timeProvider)
    {
        RetryConditionHeaderValue? retryAfter = response.Headers.RetryAfter;

        if (retryAfter is null)
        {
            return true;
        }

        // A Retry-After header always carries either a delta or a date
        TimeSpan delay = retryAfter.Delta ?? retryAfter.Date.GetValueOrDefault() - timeProvider.GetUtcNow();

        return delay <= MaximumRetryDelay;
    }

    // A redirect followed by the primary handler would run below CallerTokenForwardingHandler and could reach any
    // host the Location names without the configured host and base path check, so a 3xx is surfaced here and
    // GitHubHttpRedirects follows it above the pipeline once its target has passed that check. The factory pools this handler across every caller, so it must hold no per-caller state such as cookies.
    // Compression keeps the many large pages a paged listing can fetch small on the wire.
    private static HttpMessageHandler CreatePrimaryHandler()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
    }

    // A log archive is stored compressed and read as is, so no decompression is asked for; a 3xx is surfaced so
    // the read never leaves the host that was checked
    private static HttpMessageHandler CreateLogStoragePrimaryHandler()
    {
        return new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
    }

    // The settings every client shares: its timeout, the response buffer cap and the User-Agent
    private static void ConfigureCommonHttpClient(HttpClient client, TimeSpan timeout)
    {
        client.Timeout = timeout;
        client.MaxResponseContentBufferSize = MAX_RESPONSE_CONTENT_BUFFER_SIZE;
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue(productName: USER_AGENT, productVersion: null)
        );
    }

    private static void ConfigureLogStorageHttpClient(HttpClient client)
    {
        ConfigureCommonHttpClient(client: client, timeout: LogStorageRequestTimeout);
    }

    // A registry redirect would lead off the checked host, so a 3xx is surfaced and refused. The digest is taken over
    // the bytes as sent, so no decompression is asked for
    private static HttpMessageHandler CreateRegistryPrimaryHandler()
    {
        return new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
    }

    private static void ConfigureRegistryHttpClient(HttpClient client)
    {
        ConfigureCommonHttpClient(client: client, timeout: RegistryRequestTimeout);
        client.MaxResponseContentBufferSize = MAX_REGISTRY_RESPONSE_SIZE;
    }

    private static void ConfigureHttpClient(IServiceProvider serviceProvider, HttpClient client)
    {
        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        client.BaseAddress = options.ApiBaseUrl;
        ConfigureCommonHttpClient(client: client, timeout: TotalRequestTimeout);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(MEDIA_TYPE));

        if (!string.IsNullOrWhiteSpace(options.ApiVersion))
        {
            client.DefaultRequestHeaders.Add(name: API_VERSION_HEADER_NAME, value: options.ApiVersion);
        }
    }
}
