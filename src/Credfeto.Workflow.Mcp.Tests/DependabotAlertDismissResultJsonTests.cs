using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class DependabotAlertDismissResultJsonTests : TestBase
{
    private const string JSON =
        "{\"repository\":\"credfeto/credfeto-workflow-mcp\",\"alerts\":[{\"number\":7,\"outcome\":\"Dismissed\"},{\"number\":9,\"outcome\":\"PackageMismatch\",\"message\":\"the alert is for the package lodash, so it was not dismissed\"}]}";

    [Fact]
    public void AResultSerialises()
    {
        DependabotAlertDismissResult result = new(
            Repository: "credfeto/credfeto-workflow-mcp",
            Alerts:
            [
                new DependabotAlertDismissEntry(
                    Number: 7,
                    Outcome: DependabotAlertDismissOutcome.Dismissed,
                    Message: null
                ),
                new DependabotAlertDismissEntry(
                    Number: 9,
                    Outcome: DependabotAlertDismissOutcome.PackageMismatch,
                    Message: "the alert is for the package lodash, so it was not dismissed"
                ),
            ]
        );

        string json = JsonSerializer.Serialize(
            value: result,
            jsonTypeInfo: AppJsonContext.Default.DependabotAlertDismissResult
        );

        Assert.Equal(expected: JSON, actual: json);
    }

    [Fact]
    public void AResultRoundTrips()
    {
        DependabotAlertDismissResult? result = JsonSerializer.Deserialize(
            json: JSON,
            jsonTypeInfo: AppJsonContext.Default.DependabotAlertDismissResult
        );

        Assert.NotNull(result);
        Assert.Equal(
            expected: JSON,
            actual: JsonSerializer.Serialize(
                value: result,
                jsonTypeInfo: AppJsonContext.Default.DependabotAlertDismissResult
            )
        );
    }
}
