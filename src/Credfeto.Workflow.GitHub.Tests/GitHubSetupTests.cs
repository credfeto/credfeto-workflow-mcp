using Credfeto.Workflow.GitHub.Advisories;
using Credfeto.Workflow.GitHub.Auth;
using Credfeto.Workflow.GitHub.Authorization;
using Credfeto.Workflow.GitHub.Blocks;
using Credfeto.Workflow.GitHub.Board;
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
using FunFair.Test.Common;
using FunFair.Test.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests;

public sealed class GitHubSetupTests : DependencyInjectionTestsBase
{
    public GitHubSetupTests(ITestOutputHelper output)
        : base(output: output, dependencyInjectionRegistration: Configure) { }

    private static IServiceCollection Configure(IServiceCollection services)
    {
        return services
            .AddGitHub()
            .AddMockedService<IOptions<GitHubOptions>>(static o => o.Value.Returns(new GitHubOptions()))
            .AddMockedService<IOptions<WorkflowOptions>>(static o => o.Value.Returns(new WorkflowOptions()));
    }

    [Fact]
    public void RepositoryProjectCacheShouldBeRegistered()
    {
        this.RequireService<IRepositoryProjectCache>();
    }

    [Fact]
    public void RepositoryProjectCacheShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepositoryProjectCache, RepositoryProjectCache>();
    }

    [Fact]
    public void GitHubRestClientShouldBeRegistered()
    {
        this.RequireService<IGitHubRestClient>();
    }

    [Fact]
    public void GitHubRestClientShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IGitHubRestClient, GitHubRestClient>();
    }

    [Fact]
    public void GitHubGraphQlClientShouldBeRegistered()
    {
        this.RequireService<IGitHubGraphQlClient>();
    }

    [Fact]
    public void GitHubGraphQlClientShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IGitHubGraphQlClient, GitHubGraphQlClient>();
    }

    [Fact]
    public void WorkflowBoardResolverShouldBeRegistered()
    {
        this.RequireService<IWorkflowBoardResolver>();
    }

    [Fact]
    public void WorkflowBoardResolverShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowBoardResolver, WorkflowBoardResolver>();
    }

    [Fact]
    public void WorkflowBoardReaderShouldBeRegistered()
    {
        this.RequireService<IWorkflowBoardReader>();
    }

    [Fact]
    public void WorkflowBoardReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowBoardReader, WorkflowBoardReader>();
    }

    [Fact]
    public void BoardWriterShouldBeRegistered()
    {
        this.RequireService<IBoardWriter>();
    }

    [Fact]
    public void BoardWriterShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IBoardWriter, BoardWriter>();
    }

    [Fact]
    public void BoardFallbackWriterShouldBeRegistered()
    {
        this.RequireService<IBoardFallbackWriter>();
    }

    [Fact]
    public void LabelFallbackWriterShouldBeRegistered()
    {
        this.RequireService<ILabelFallbackWriter>();
    }

    [Fact]
    public void AssigneeFallbackWriterShouldBeRegistered()
    {
        this.RequireService<IAssigneeFallbackWriter>();
    }

    [Fact]
    public void WorkflowStatusResolverShouldBeRegistered()
    {
        this.RequireService<IWorkflowStatusResolver>();
    }

    [Fact]
    public void WorkflowStatusResolverShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowStatusResolver, WorkflowStatusResolver>();
    }

    [Fact]
    public void PullRequestCommentsReaderShouldBeRegistered()
    {
        this.RequireService<IPullRequestCommentsReader>();
    }

    [Fact]
    public void PullRequestCommentsReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPullRequestCommentsReader, PullRequestCommentsReader>();
    }

    [Fact]
    public void ClosingIssueLabelsServiceShouldBeRegistered()
    {
        this.RequireService<IClosingIssueLabelsService>();
    }

    [Fact]
    public void ClosingIssueLabelsServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IClosingIssueLabelsService, ClosingIssueLabelsService>();
    }

    [Fact]
    public void PullRequestServiceShouldBeRegistered()
    {
        this.RequireService<IPullRequestService>();
    }

    [Fact]
    public void PullRequestServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPullRequestService, PullRequestService>();
    }

    [Fact]
    public void PullRequestListServiceShouldBeRegistered()
    {
        this.RequireService<IPullRequestListService>();
    }

    [Fact]
    public void PullRequestListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPullRequestListService, PullRequestListService>();
    }

    [Fact]
    public void PrCreateServiceShouldBeRegistered()
    {
        this.RequireService<IPrCreateService>();
    }

    [Fact]
    public void PrCreateServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrCreateService, PrCreateService>();
    }

    [Fact]
    public void ForkPrCreateServiceShouldBeRegistered()
    {
        this.RequireService<IForkPrCreateService>();
    }

    [Fact]
    public void ForkPrCreateServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IForkPrCreateService, ForkPrCreateService>();
    }

    [Fact]
    public void PrReplyServiceShouldBeRegistered()
    {
        this.RequireService<IPrReplyService>();
    }

    [Fact]
    public void PrReplyServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrReplyService, PrReplyService>();
    }

    [Fact]
    public void PrReviewCommentServiceShouldBeRegistered()
    {
        this.RequireService<IPrReviewCommentService>();
    }

    [Fact]
    public void PrReviewCommentServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrReviewCommentService, PrReviewCommentService>();
    }

    [Fact]
    public void PrDiffServiceShouldBeRegistered()
    {
        this.RequireService<IPrDiffService>();
    }

    [Fact]
    public void PrDiffServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrDiffService, PrDiffService>();
    }

    [Fact]
    public void PrHandOffServiceShouldBeRegistered()
    {
        this.RequireService<IPrHandOffService>();
    }

    [Fact]
    public void PrHandOffServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrHandOffService, PrHandOffService>();
    }

    [Fact]
    public void PrAutoMergeServiceShouldBeRegistered()
    {
        this.RequireService<IPrAutoMergeService>();
    }

    [Fact]
    public void PrAutoMergeServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrAutoMergeService, PrAutoMergeService>();
    }

    [Fact]
    public void PrTakeBackServiceShouldBeRegistered()
    {
        this.RequireService<IPrTakeBackService>();
    }

    [Fact]
    public void PrTakeBackServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrTakeBackService, PrTakeBackService>();
    }

    [Fact]
    public void PrEditServiceShouldBeRegistered()
    {
        this.RequireService<IPrEditService>();
    }

    [Fact]
    public void PrEditServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrEditService, PrEditService>();
    }

    [Fact]
    public void PrSyncLabelsServiceShouldBeRegistered()
    {
        this.RequireService<IPrSyncLabelsService>();
    }

    [Fact]
    public void PrSyncLabelsServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrSyncLabelsService, PrSyncLabelsService>();
    }

    [Fact]
    public void IssueEditServiceShouldBeRegistered()
    {
        this.RequireService<IIssueEditService>();
    }

    [Fact]
    public void IssueEditServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueEditService, IssueEditService>();
    }

    [Fact]
    public void CommentAddServiceShouldBeRegistered()
    {
        this.RequireService<ICommentAddService>();
    }

    [Fact]
    public void CommentAddServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ICommentAddService, CommentAddService>();
    }

    [Fact]
    public void CommentEditServiceShouldBeRegistered()
    {
        this.RequireService<ICommentEditService>();
    }

    [Fact]
    public void CommentEditServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ICommentEditService, CommentEditService>();
    }

    [Fact]
    public void CommentViewServiceShouldBeRegistered()
    {
        this.RequireService<ICommentViewService>();
    }

    [Fact]
    public void CommentViewServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ICommentViewService, CommentViewService>();
    }

    [Fact]
    public void LabelServiceShouldBeRegistered()
    {
        this.RequireService<ILabelService>();
    }

    [Fact]
    public void LabelServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ILabelService, LabelService>();
    }

    [Fact]
    public void LabelHistoryReaderShouldBeRegistered()
    {
        this.RequireService<ILabelHistoryReader>();
    }

    [Fact]
    public void LabelHistoryReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ILabelHistoryReader, LabelHistoryReader>();
    }

    [Fact]
    public void WorkflowStatusHistoryReaderShouldBeRegistered()
    {
        this.RequireService<IWorkflowStatusHistoryReader>();
    }

    [Fact]
    public void WorkflowStatusHistoryReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowStatusHistoryReader, WorkflowStatusHistoryReader>();
    }

    [Fact]
    public void WorkflowBoardOperationsShouldBeRegistered()
    {
        this.RequireService<IWorkflowBoardOperations>();
    }

    [Fact]
    public void WorkflowBoardOperationsShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowBoardOperations, WorkflowBoardOperations>();
    }

    [Fact]
    public void LabelListServiceShouldBeRegistered()
    {
        this.RequireService<ILabelListService>();
    }

    [Fact]
    public void LabelListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ILabelListService, LabelListService>();
    }

    [Fact]
    public void IssueServiceShouldBeRegistered()
    {
        this.RequireService<IIssueService>();
    }

    [Fact]
    public void IssueServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueService, IssueService>();
    }

    [Fact]
    public void IssueExportServiceShouldBeRegistered()
    {
        this.RequireService<IIssueExportService>();
    }

    [Fact]
    public void IssueExportServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueExportService, IssueService>();
    }

    [Fact]
    public void IssuePlanStatusReaderShouldBeRegistered()
    {
        this.RequireService<IIssuePlanStatusReader>();
    }

    [Fact]
    public void IssuePlanStatusReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssuePlanStatusReader, IssuePlanStatusReader>();
    }

    [Fact]
    public void IssuePlanApprovalReaderShouldBeRegistered()
    {
        this.RequireService<IIssuePlanApprovalReader>();
    }

    [Fact]
    public void IssuePlanApprovalReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssuePlanApprovalReader, IssuePlanApprovalReader>();
    }

    [Fact]
    public void IssueCreateServiceShouldBeRegistered()
    {
        this.RequireService<IIssueCreateService>();
    }

    [Fact]
    public void IssueCreateServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueCreateService, IssueCreateService>();
    }

    [Fact]
    public void IssuePostPlanServiceShouldBeRegistered()
    {
        this.RequireService<IIssuePostPlanService>();
    }

    [Fact]
    public void IssuePostPlanServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssuePostPlanService, IssuePostPlanService>();
    }

    [Fact]
    public void BlockServiceShouldBeRegistered()
    {
        this.RequireService<IBlockService>();
    }

    [Fact]
    public void BlockServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IBlockService, BlockService>();
    }

    [Fact]
    public void IssueSearchServiceShouldBeRegistered()
    {
        this.RequireService<IIssueSearchService>();
    }

    [Fact]
    public void IssueSearchServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueSearchService, IssueSearchService>();
    }

    [Fact]
    public void PrSearchServiceShouldBeRegistered()
    {
        this.RequireService<IPrSearchService>();
    }

    [Fact]
    public void PrSearchServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrSearchService, PrSearchService>();
    }

    [Fact]
    public void CodeSearchServiceShouldBeRegistered()
    {
        this.RequireService<ICodeSearchService>();
    }

    [Fact]
    public void CodeSearchServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ICodeSearchService, CodeSearchService>();
    }

    [Fact]
    public void RepoFileServiceShouldBeRegistered()
    {
        this.RequireService<IRepoFileService>();
    }

    [Fact]
    public void RepoFileServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoFileService, RepoFileService>();
    }

    [Fact]
    public void TagViewServiceShouldBeRegistered()
    {
        this.RequireService<ITagViewService>();
    }

    [Fact]
    public void TagViewServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ITagViewService, TagViewService>();
    }

    [Fact]
    public void ReleaseServiceShouldBeRegistered()
    {
        this.RequireService<IReleaseService>();
    }

    [Fact]
    public void ReleaseServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IReleaseService, ReleaseService>();
    }

    [Fact]
    public void IssueListServiceShouldBeRegistered()
    {
        this.RequireService<IIssueListService>();
    }

    [Fact]
    public void IssueListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IIssueListService, IssueListService>();
    }

    [Fact]
    public void RepositoryListServiceShouldBeRegistered()
    {
        this.RequireService<IRepositoryListService>();
    }

    [Fact]
    public void RepositoryListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepositoryListService, RepositoryListService>();
    }

    [Fact]
    public void RepoCollaboratorsServiceShouldBeRegistered()
    {
        this.RequireService<IRepoCollaboratorsService>();
    }

    [Fact]
    public void RepoCollaboratorsServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoCollaboratorsService, RepoCollaboratorsService>();
    }

    [Fact]
    public void AuthStatusServiceShouldBeRegistered()
    {
        this.RequireService<IAuthStatusService>();
    }

    [Fact]
    public void AuthStatusServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IAuthStatusService, AuthStatusService>();
    }

    [Fact]
    public void RepoViewServiceShouldBeRegistered()
    {
        this.RequireService<IRepoViewService>();
    }

    [Fact]
    public void RepoViewServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoViewService, RepoViewService>();
    }

    [Fact]
    public void RepoForkServiceShouldBeRegistered()
    {
        this.RequireService<IRepoForkService>();
    }

    [Fact]
    public void RepoForkServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoForkService, RepoForkService>();
    }

    [Fact]
    public void RepoSyncServiceShouldBeRegistered()
    {
        this.RequireService<IRepoSyncService>();
    }

    [Fact]
    public void RepoSyncServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoSyncService, RepoSyncService>();
    }

    [Fact]
    public void RepoInvitationServiceShouldBeRegistered()
    {
        this.RequireService<IRepoInvitationService>();
    }

    [Fact]
    public void RepoInvitationServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepoInvitationService, RepoInvitationService>();
    }

    [Fact]
    public void WorkflowListServiceShouldBeRegistered()
    {
        this.RequireService<IWorkflowListService>();
    }

    [Fact]
    public void WorkflowListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowListService, WorkflowListService>();
    }

    [Fact]
    public void DependabotAlertsServiceShouldBeRegistered()
    {
        this.RequireService<IDependabotAlertsService>();
    }

    [Fact]
    public void DependabotAlertsServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IDependabotAlertsService, DependabotAlertsService>();
    }

    [Fact]
    public void DependabotAlertDismissServiceShouldBeRegistered()
    {
        this.RequireService<IDependabotAlertDismissService>();
    }

    [Fact]
    public void DependabotAlertDismissServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IDependabotAlertDismissService, DependabotAlertDismissService>();
    }

    [Fact]
    public void SecurityAdvisoriesServiceShouldBeRegistered()
    {
        this.RequireService<ISecurityAdvisoriesService>();
    }

    [Fact]
    public void SecurityAdvisoriesServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ISecurityAdvisoriesService, SecurityAdvisoriesService>();
    }

    [Fact]
    public void AdvisoryViewServiceShouldBeRegistered()
    {
        this.RequireService<IAdvisoryViewService>();
    }

    [Fact]
    public void AdvisoryViewServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IAdvisoryViewService, AdvisoryViewService>();
    }

    [Fact]
    public void ImageDigestServiceShouldBeRegistered()
    {
        this.RequireService<IImageDigestService>();
    }

    [Fact]
    public void ImageDigestServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IImageDigestService, ImageDigestService>();
    }

    [Fact]
    public void RunListServiceShouldBeRegistered()
    {
        this.RequireService<IRunListService>();
    }

    [Fact]
    public void RunListServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRunListService, RunListService>();
    }

    [Fact]
    public void RunViewServiceShouldBeRegistered()
    {
        this.RequireService<IRunViewService>();
    }

    [Fact]
    public void RunViewServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRunViewService, RunViewService>();
    }

    [Fact]
    public void WorkflowRunServiceShouldBeRegistered()
    {
        this.RequireService<IWorkflowRunService>();
    }

    [Fact]
    public void WorkflowRunServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowRunService, WorkflowRunService>();
    }

    [Fact]
    public void RunRerunServiceShouldBeRegistered()
    {
        this.RequireService<IRunRerunService>();
    }

    [Fact]
    public void RunRerunServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRunRerunService, RunRerunService>();
    }

    [Fact]
    public void RunLogServiceShouldBeRegistered()
    {
        this.RequireService<IRunLogService>();
    }

    [Fact]
    public void RunLogServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRunLogService, RunLogService>();
    }

    [Fact]
    public void BodyCheckServiceShouldBeRegistered()
    {
        this.RequireService<IBodyCheckService>();
    }

    [Fact]
    public void BodyCheckServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IBodyCheckService, BodyCheckService>();
    }

    [Fact]
    public void BranchCompareServiceShouldBeRegistered()
    {
        this.RequireService<IBranchCompareService>();
    }

    [Fact]
    public void BranchCompareServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IBranchCompareService, BranchCompareService>();
    }

    [Fact]
    public void BranchDeleteServiceShouldBeRegistered()
    {
        this.RequireService<IBranchDeleteService>();
    }

    [Fact]
    public void BranchDeleteServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IBranchDeleteService, BranchDeleteService>();
    }

    [Fact]
    public void RequiredChecksReaderShouldBeRegistered()
    {
        this.RequireService<IRequiredChecksReader>();
    }

    [Fact]
    public void RequiredChecksReaderShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRequiredChecksReader, RequiredChecksReader>();
    }

    [Fact]
    public void PrChecksServiceShouldBeRegistered()
    {
        this.RequireService<IPrChecksService>();
    }

    [Fact]
    public void PrChecksServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrChecksService, PrChecksService>();
    }

    [Fact]
    public void PrPostMergeRunsServiceShouldBeRegistered()
    {
        this.RequireService<IPrPostMergeRunsService>();
    }

    [Fact]
    public void PrPostMergeRunsServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrPostMergeRunsService, PrPostMergeRunsService>();
    }

    [Fact]
    public void PrChecksWaitServiceShouldBeRegistered()
    {
        this.RequireService<IPrChecksWaitService>();
    }

    [Fact]
    public void PrChecksWaitServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrChecksWaitService, PrChecksWaitService>();
    }

    [Fact]
    public void WorkflowStatusCheckServiceShouldBeRegistered()
    {
        this.RequireService<IWorkflowStatusCheckService>();
    }

    [Fact]
    public void WorkflowStatusCheckServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowStatusCheckService, WorkflowStatusCheckService>();
    }

    [Fact]
    public void PrReadyAtServiceShouldBeRegistered()
    {
        this.RequireService<IPrReadyAtService>();
    }

    [Fact]
    public void PrReadyAtServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrReadyAtService, PrReadyAtService>();
    }

    [Fact]
    public void PrAutoMergeAtServiceShouldBeRegistered()
    {
        this.RequireService<IPrAutoMergeAtService>();
    }

    [Fact]
    public void PrAutoMergeAtServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrAutoMergeAtService, PrAutoMergeAtService>();
    }

    [Fact]
    public void PrStatusServiceShouldBeRegistered()
    {
        this.RequireService<IPrStatusService>();
    }

    [Fact]
    public void PrStatusServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrStatusService, PrStatusService>();
    }

    [Fact]
    public void ItemFieldExportServiceShouldBeRegistered()
    {
        this.RequireService<IItemFieldExportService>();
    }

    [Fact]
    public void ItemFieldExportServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IItemFieldExportService, ItemFieldExportService>();
    }

    [Fact]
    public void PrExportServiceShouldBeRegistered()
    {
        this.RequireService<IPrExportService>();
    }

    [Fact]
    public void PrExportServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IPrExportService, PrExportService>();
    }

    [Fact]
    public void WorkflowStatusSetServiceShouldBeRegistered()
    {
        this.RequireService<IWorkflowStatusSetService>();
    }

    [Fact]
    public void WorkflowStatusSetServiceShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IWorkflowStatusSetService, WorkflowStatusSetService>();
    }

    [Fact]
    public void RepositoryVisibilityLookupShouldBeRegistered()
    {
        this.RequireService<IRepositoryVisibilityLookup>();
    }

    [Fact]
    public void RepositoryVisibilityLookupShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IRepositoryVisibilityLookup, RepositoryVisibilityLookup>();
    }

    [Fact]
    public void WorkflowOptionsValidatorShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IValidateOptions<WorkflowOptions>, WorkflowOptionsValidator>();
    }

    [Fact]
    public void LeakCheckerShouldBeRegistered()
    {
        this.RequireService<ILeakChecker>();
    }

    [Fact]
    public void LeakCheckerShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<ILeakChecker, LeakChecker>();
    }

    [Fact]
    public void OptionsValidatorShouldBeOfCorrectType()
    {
        this.RequireServiceInCollectionFor<IValidateOptions<GitHubOptions>, GitHubOptionsValidator>();
    }

    [Fact]
    public void HttpContextAccessorShouldBeRegistered()
    {
        this.RequireService<IHttpContextAccessor>();
    }

    [Fact]
    public void CallerTokenForwardingHandlerShouldBeRegistered()
    {
        this.RequireService<CallerTokenForwardingHandler>();
    }
}
