using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class BranchDeleteResultJsonTests : TestBase
{
    [Fact]
    public static void ADeletedBranchHoldsTheRepoBranchAndRef()
    {
        BranchDeleteResult result = new(
            Repo: "credfeto/credfeto-workflow-mcp",
            Branch: "feat/217-branch-delete-tool",
            Ref: "refs/heads/feat/217-branch-delete-tool"
        );

        string actual = JsonSerializer.Serialize(
            value: result,
            jsonTypeInfo: AppJsonContext.Default.BranchDeleteResult
        );

        Assert.Equal(
            expected: "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"branch\":\"feat/217-branch-delete-tool\",\"ref\":\"refs/heads/feat/217-branch-delete-tool\"}",
            actual: actual
        );
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(json: actual, jsonTypeInfo: AppJsonContext.Default.BranchDeleteResult)
        );
    }
}
