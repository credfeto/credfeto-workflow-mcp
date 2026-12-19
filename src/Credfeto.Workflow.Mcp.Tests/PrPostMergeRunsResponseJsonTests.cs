using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class PrPostMergeRunsResponseJsonTests : TestBase
{
    private const string MERGE_SHA = "0123456789abcdef0123456789abcdef01234567";

    private const string JSON =
        "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"pr\":42,\"mergeSha\":\""
        + MERGE_SHA
        + "\",\"branch\":\"main\",\"verdict\":\"NoRuns\",\"passed\":1,\"failed\":0,\"pending\":0,\"runs\":["
        + "{\"id\":2,\"workflow\":\"Build\",\"status\":\"completed\",\"conclusion\":\"success\",\"event\":\"push\"},"
        + "{\"id\":1,\"workflow\":\"Build\",\"status\":\"superseded\",\"conclusion\":\"failure\",\"event\":\"push\"}]}";

    [Fact]
    public static void AResponseSerialisesEveryRunWithTheVerdictByName()
    {
        PrPostMergeRunsResponse response = new(
            Repo: "credfeto/credfeto-workflow-mcp",
            Pr: 42,
            MergeSha: MERGE_SHA,
            Branch: "main",
            Verdict: PrPostMergeRunsVerdict.NoRuns,
            Passed: 1,
            Failed: 0,
            Pending: 0,
            Runs:
            [
                new(Id: 2, Workflow: "Build", Status: "completed", Conclusion: "success", Event: "push"),
                new(Id: 1, Workflow: "Build", Status: "superseded", Conclusion: "failure", Event: "push"),
            ]
        );

        Assert.Equal(
            expected: JSON,
            actual: JsonSerializer.Serialize(
                value: response,
                jsonTypeInfo: AppJsonContext.Default.PrPostMergeRunsResponse
            )
        );
    }
}
