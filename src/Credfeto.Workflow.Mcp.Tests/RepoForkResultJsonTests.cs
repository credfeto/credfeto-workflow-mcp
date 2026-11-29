using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class RepoForkResultJsonTests : TestBase
{
    [Theory]
    [InlineData(RepoForkOutcome.Created, "Created")]
    [InlineData(RepoForkOutcome.Existing, "Existing")]
    public static void AForkHoldsItsNameAndCloneUrl(RepoForkOutcome outcome, string name)
    {
        AssertRoundTrips(
            result: new(
                Outcome: outcome,
                Message: "the fork",
                Fork: "agent/credfeto-workflow-mcp",
                CloneUrl: new("https://github.com/agent/credfeto-workflow-mcp.git"),
                Rule: null
            ),
            json: "{\"outcome\":\""
                + name
                + "\",\"message\":\"the fork\",\"fork\":\"agent/credfeto-workflow-mcp\",\"cloneUrl\":\"https://github.com/agent/credfeto-workflow-mcp.git\"}"
        );
    }

    [Fact]
    public static void ARefusalHoldsTheRule()
    {
        AssertRoundTrips(
            result: new(
                Outcome: RepoForkOutcome.Refused,
                Message: "fork refused: the caller owns the repository",
                Fork: null,
                CloneUrl: null,
                Rule: "the caller owns the repository"
            ),
            json: "{\"outcome\":\"Refused\",\"message\":\"fork refused: the caller owns the repository\",\"rule\":\"the caller owns the repository\"}"
        );
    }

    [Fact]
    public static void NotFoundHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(
                Outcome: RepoForkOutcome.NotFound,
                Message: "not found",
                Fork: null,
                CloneUrl: null,
                Rule: null
            ),
            json: "{\"outcome\":\"NotFound\",\"message\":\"not found\"}"
        );
    }

    private static void AssertRoundTrips(RepoForkResult result, string json)
    {
        string actual = JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.RepoForkResult);

        Assert.Equal(expected: json, actual: actual);
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(json: actual, jsonTypeInfo: AppJsonContext.Default.RepoForkResult)
        );
    }
}
