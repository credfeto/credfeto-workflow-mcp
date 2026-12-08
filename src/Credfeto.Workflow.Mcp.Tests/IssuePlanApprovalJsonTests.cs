using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class IssuePlanApprovalJsonTests : TestBase
{
    private const string JSON =
        "{\"outcome\":\"Approved\",\"planAt\":\"2026-01-02T03:04:05Z\",\"approvedBy\":{\"login\":\"credfeto\",\"association\":\"OWNER\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/17#issuecomment-2\"},\"approvedAt\":\"2026-01-03T03:04:05Z\"}";

    private const string NO_PLAN_JSON = "{\"outcome\":\"NotApproved\"}";

    [Fact]
    public void AnApprovalSerialises()
    {
        IssuePlanApproval approval = new(
            Outcome: PlanApprovalOutcome.Approved,
            PlanAt: "2026-01-02T03:04:05Z",
            ApprovedBy: new(
                Login: "credfeto",
                Association: "OWNER",
                Url: new("https://github.com/credfeto/credfeto-workflow-mcp/issues/17#issuecomment-2", UriKind.Absolute)
            ),
            ApprovedAt: "2026-01-03T03:04:05Z"
        );

        string json = JsonSerializer.Serialize(value: approval, jsonTypeInfo: AppJsonContext.Default.IssuePlanApproval);

        Assert.Equal(expected: JSON, actual: json);
    }

    [Fact]
    public void NoPlanOmitsThePlanAndApprovalFields()
    {
        IssuePlanApproval approval = new(
            Outcome: PlanApprovalOutcome.NotApproved,
            PlanAt: null,
            ApprovedBy: null,
            ApprovedAt: null
        );

        string json = JsonSerializer.Serialize(value: approval, jsonTypeInfo: AppJsonContext.Default.IssuePlanApproval);

        Assert.Equal(expected: NO_PLAN_JSON, actual: json);
    }

    [Fact]
    public void AnApprovalRoundTrips()
    {
        IssuePlanApproval? approval = JsonSerializer.Deserialize(
            json: JSON,
            jsonTypeInfo: AppJsonContext.Default.IssuePlanApproval
        );

        Assert.NotNull(approval);
        Assert.Equal(
            expected: JSON,
            actual: JsonSerializer.Serialize(value: approval, jsonTypeInfo: AppJsonContext.Default.IssuePlanApproval)
        );
    }
}
