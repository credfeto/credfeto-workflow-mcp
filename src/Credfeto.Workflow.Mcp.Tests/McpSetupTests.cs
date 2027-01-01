using System;
using System.Linq;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class McpSetupTests : TestBase
{
    [Fact]
    public async Task MapMcpEndpointRegistersMcpRouteAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        _ = AddMockedServices(builder.Services).AddMcpTools();

        await using WebApplication app = builder.Build();

        app.MapMcpEndpoint();

        string[] patterns =
        [
            .. ((IEndpointRouteBuilder)app)
                .DataSources.SelectMany(static dataSource => dataSource.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(static endpoint => endpoint.RoutePattern.RawText ?? string.Empty),
        ];

        // MapMcp maps a route group, so the streamable HTTP endpoint is the group root
        Assert.Contains(expected: "/mcp/", collection: patterns, comparer: StringComparer.Ordinal);
    }

    // Registered so each tool binds its reader as a service instead of a JSON argument
    private static IServiceCollection AddMockedServices(IServiceCollection services)
    {
        return AddMockedPullRequestServices(services)
            .AddMockedService<IPullRequestCommentsReader>()
            .AddMockedService<IBranchCompareService>()
            .AddMockedService<IBranchDeleteService>()
            .AddMockedService<IPullRequestService>()
            .AddMockedService<IPullRequestListService>()
            .AddMockedService<ILabelService>()
            .AddMockedService<ILabelListService>()
            .AddMockedService<ILabelHistoryReader>()
            .AddMockedService<IWorkflowStatusHistoryReader>()
            .AddMockedService<IWorkflowBoardOperations>()
            .AddMockedService<IWorkflowBoardItemWriter>()
            .AddMockedService<IWorkflowProjectAdministration>()
            .AddMockedService<IIssueService>()
            .AddMockedService<IIssueCreateService>()
            .AddMockedService<IIssuePostPlanService>()
            .AddMockedService<IBlockService>()
            .AddMockedService<IIssueEditService>()
            .AddMockedService<IIssueSearchService>()
            .AddMockedService<IPrSearchService>()
            .AddMockedService<ICodeSearchService>()
            .AddMockedService<IRepoFileService>()
            .AddMockedService<ITagViewService>()
            .AddMockedService<IReleaseService>()
            .AddMockedService<IIssueListService>()
            .AddMockedService<IRepositoryListService>()
            .AddMockedService<IRepoCollaboratorsService>()
            .AddMockedService<IRepoViewService>()
            .AddMockedService<IRepoForkService>()
            .AddMockedService<IRepoSyncService>()
            .AddMockedService<IRepoInvitationService>()
            .AddMockedService<IAuthStatusService>()
            .AddMockedService<IWorkflowListService>()
            .AddMockedService<IDependabotAlertsService>()
            .AddMockedService<IDependabotAlertDismissService>()
            .AddMockedService<ISecurityAdvisoriesService>()
            .AddMockedService<IAdvisoryViewService>()
            .AddMockedService<IImageDigestService>()
            .AddMockedService<IRunListService>()
            .AddMockedService<IRunViewService>()
            .AddMockedService<IRunLogService>()
            .AddMockedService<IRunRerunService>()
            .AddMockedService<IWorkflowRunService>()
            .AddMockedService<IIssuePlanStatusReader>()
            .AddMockedService<IIssuePlanApprovalReader>();
    }

    private static IServiceCollection AddMockedPullRequestServices(IServiceCollection services)
    {
        return services
            .AddMockedService<IPrCreateService>()
            .AddMockedService<IForkPrCreateService>()
            .AddMockedService<IPrEditService>()
            .AddMockedService<IPrSyncLabelsService>()
            .AddMockedService<IPrFinaliseDependencyService>()
            .AddMockedService<IPrAutoMergeService>()
            .AddMockedService<IPrHandOffService>()
            .AddMockedService<IPrTakeBackService>()
            .AddMockedService<IPrReplyService>()
            .AddMockedService<IPrReviewCommentService>()
            .AddMockedService<IPrDiffService>()
            .AddMockedService<ICommentAddService>()
            .AddMockedService<ICommentEditService>()
            .AddMockedService<ICommentViewService>()
            .AddMockedService<IBodyCheckService>()
            .AddMockedService<IPrChecksService>()
            .AddMockedService<IPrPostMergeRunsService>()
            .AddMockedService<IPrChecksWaitService>()
            .AddMockedService<IClosingIssueLabelsService>()
            .AddMockedService<IWorkflowStatusCheckService>()
            .AddMockedService<IWorkflowStatusSetService>()
            .AddMockedService<IReopenedBoardStatus>()
            .AddMockedService<IPrStatusService>()
            .AddMockedService<IPrReadyAtService>()
            .AddMockedService<IPrAutoMergeAtService>()
            .AddMockedService<IPrExportService>()
            .AddMockedService<IIssueExportService>()
            .AddMockedService<IItemFieldExportService>();
    }
}
