using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowBoardOperationsJsonTests : TestBase
{
    private const string PROJECT_LIST_JSON =
        "{\"repository\":\"credfeto/credfeto-workflow-mcp\",\"projects\":[{\"id\":\"PVT_a\",\"number\":7,\"title\":\"Workflow\",\"closed\":false,\"owner\":\"credfeto\",\"cards\":[{\"itemId\":\"PVTI_a\",\"kind\":\"Issue\",\"repository\":\"credfeto/credfeto-workflow-mcp\",\"number\":12,\"status\":\"Development\"},{\"itemId\":\"PVTI_b\",\"kind\":\"DraftIssue\"}]}]}";

    private const string NODE_ID_JSON =
        "{\"repository\":\"credfeto/credfeto-workflow-mcp\",\"kind\":\"PullRequest\",\"number\":3,\"nodeId\":\"PR_a\"}";

    private const string PROJECTS_STATUS_JSON = "{\"repository\":\"credfeto/credfeto-workflow-mcp\",\"enabled\":true}";

    [Fact]
    public void AProjectListSerialisesWithoutTheMissingCardMembers()
    {
        WorkflowProjectList list = new(
            Repository: "credfeto/credfeto-workflow-mcp",
            Projects:
            [
                new WorkflowProjectSummary(
                    Id: "PVT_a",
                    Number: 7,
                    Title: "Workflow",
                    Closed: false,
                    Owner: "credfeto",
                    Cards:
                    [
                        new WorkflowProjectCard(
                            ItemId: "PVTI_a",
                            Kind: WorkflowProjectCardKind.Issue,
                            Repository: "credfeto/credfeto-workflow-mcp",
                            Number: 12,
                            Status: "Development"
                        ),
                        new WorkflowProjectCard(
                            ItemId: "PVTI_b",
                            Kind: WorkflowProjectCardKind.DraftIssue,
                            Repository: null,
                            Number: null,
                            Status: null
                        ),
                    ]
                ),
            ]
        );

        string json = JsonSerializer.Serialize(value: list, jsonTypeInfo: AppJsonContext.Default.WorkflowProjectList);

        Assert.Equal(expected: PROJECT_LIST_JSON, actual: json);
    }

    [Fact]
    public void AProjectListRoundTrips()
    {
        WorkflowProjectList? list = JsonSerializer.Deserialize(
            json: PROJECT_LIST_JSON,
            jsonTypeInfo: AppJsonContext.Default.WorkflowProjectList
        );

        Assert.NotNull(list);
        Assert.Equal(
            expected: PROJECT_LIST_JSON,
            actual: JsonSerializer.Serialize(value: list, jsonTypeInfo: AppJsonContext.Default.WorkflowProjectList)
        );
    }

    [Fact]
    public void ANodeIdSerialisesItsKindByName()
    {
        WorkflowNodeIdResult result = new(
            Repository: "credfeto/credfeto-workflow-mcp",
            Kind: WorkflowNodeKind.PullRequest,
            Number: 3,
            NodeId: "PR_a"
        );

        string json = JsonSerializer.Serialize(
            value: result,
            jsonTypeInfo: AppJsonContext.Default.WorkflowNodeIdResult
        );

        Assert.Equal(expected: NODE_ID_JSON, actual: json);
    }

    [Fact]
    public void ANodeIdRoundTrips()
    {
        WorkflowNodeIdResult? result = JsonSerializer.Deserialize(
            json: NODE_ID_JSON,
            jsonTypeInfo: AppJsonContext.Default.WorkflowNodeIdResult
        );

        Assert.NotNull(result);
        Assert.Equal(expected: WorkflowNodeKind.PullRequest, actual: result.Kind);
        Assert.Equal(
            expected: NODE_ID_JSON,
            actual: JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.WorkflowNodeIdResult)
        );
    }

    [Fact]
    public void AProjectsStatusSerialises()
    {
        RepoProjectsStatusResult result = new(Repository: "credfeto/credfeto-workflow-mcp", Enabled: true);

        string json = JsonSerializer.Serialize(
            value: result,
            jsonTypeInfo: AppJsonContext.Default.RepoProjectsStatusResult
        );

        Assert.Equal(expected: PROJECTS_STATUS_JSON, actual: json);
    }
}
