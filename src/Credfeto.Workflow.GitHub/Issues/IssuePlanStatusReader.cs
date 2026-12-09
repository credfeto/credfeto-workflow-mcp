using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.BodyRules;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;

namespace Credfeto.Workflow.GitHub.Issues;

public sealed class IssuePlanStatusReader : IIssuePlanStatusReader
{
    private readonly IGitHubRestClient _restClient;

    public IssuePlanStatusReader(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    public async ValueTask<IssuePlanStatus> ReadAsync(string repository, int issue, CancellationToken cancellationToken)
    {
        IssueThreadContent thread = await IssueThreadReader.ReadAsync(
            restClient: this._restClient,
            repository: repository,
            issue: issue,
            cancellationToken: cancellationToken
        );

        return Project(blocked: thread.Blocked, comments: thread.Comments);
    }

    private static IssuePlanStatus Project(bool blocked, IReadOnlyList<IssueThreadComment> comments)
    {
        int planIndex = LastPlanIndex(comments);

        if (planIndex < 0)
        {
            return new(HasPlan: false, Blocked: blocked, PlanAt: null, PlanBy: null, Comments: []);
        }

        PlanFollowUpComment plan = FollowUp(comments[planIndex]);

        return new(
            HasPlan: true,
            Blocked: blocked,
            PlanAt: plan.CreatedAt,
            PlanBy: new(Login: plan.Login, Association: plan.Association, Url: plan.Url),
            Comments: [.. comments.Skip(planIndex + 1).Select(FollowUp)]
        );
    }

    private static int LastPlanIndex(IReadOnlyList<IssueThreadComment> comments)
    {
        for (int index = comments.Count - 1; index >= 0; --index)
        {
            if (PlanHeading.IsPresent(comments[index].Body))
            {
                return index;
            }
        }

        return -1;
    }

    private static PlanFollowUpComment FollowUp(IssueThreadComment comment)
    {
        return new(
            CreatedAt: comment.CreatedAt,
            Login: UpstreamText.ReplaceLineBreaking(comment.Login),
            Association: UpstreamText.ReplaceLineBreaking(comment.Association),
            HasApprovalKeyword: ApprovalKeywordMatcher.HasKeyword(comment.Body),
            Url: comment.Url
        );
    }
}
