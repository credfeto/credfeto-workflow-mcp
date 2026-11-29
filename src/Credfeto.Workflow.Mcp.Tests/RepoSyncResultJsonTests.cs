using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class RepoSyncResultJsonTests : TestBase
{
    [Theory]
    [InlineData(RepoSyncOutcome.Synced, "Synced")]
    [InlineData(RepoSyncOutcome.UpToDate, "UpToDate")]
    public static void ASyncHoldsTheBranch(RepoSyncOutcome outcome, string name)
    {
        AssertRoundTrips(
            result: new(Outcome: outcome, Message: "the sync", Branch: "main", Rule: null),
            json: "{\"outcome\":\"" + name + "\",\"message\":\"the sync\",\"branch\":\"main\"}"
        );
    }

    [Fact]
    public static void ARefusalHoldsTheRule()
    {
        AssertRoundTrips(
            result: new(Outcome: RepoSyncOutcome.Refused, Message: "refused", Branch: "main", Rule: "conflict"),
            json: "{\"outcome\":\"Refused\",\"message\":\"refused\",\"branch\":\"main\",\"rule\":\"conflict\"}"
        );
    }

    [Fact]
    public static void NotFoundHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(Outcome: RepoSyncOutcome.NotFound, Message: "not found", Branch: null, Rule: null),
            json: "{\"outcome\":\"NotFound\",\"message\":\"not found\"}"
        );
    }

    private static void AssertRoundTrips(RepoSyncResult result, string json)
    {
        string actual = JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.RepoSyncResult);

        Assert.Equal(expected: json, actual: actual);
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(json: actual, jsonTypeInfo: AppJsonContext.Default.RepoSyncResult)
        );
    }
}
