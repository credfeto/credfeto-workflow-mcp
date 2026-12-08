using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class IssueEditResultJsonTests : TestBase
{
    [Fact]
    public static void AnEditedIssueHoldsItsUrl()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Edited,
                Message: "credfeto/credfeto-workflow-mcp#47 was edited",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/47"),
                Rule: null,
                LineNumber: null,
                OldPriority: null,
                NewPriority: null,
                Note: null
            ),
            json: "{\"outcome\":\"Edited\",\"message\":\"credfeto/credfeto-workflow-mcp#47 was edited\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/47\"}"
        );
    }

    [Fact]
    public static void AChangedPriorityHoldsTheOldAndNewPriority()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Edited,
                Message: "credfeto/credfeto-workflow-mcp#47 was edited",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/47"),
                Rule: null,
                LineNumber: null,
                OldPriority: "Medium",
                NewPriority: "Low",
                Note: null
            ),
            json: "{\"outcome\":\"Edited\",\"message\":\"credfeto/credfeto-workflow-mcp#47 was edited\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/47\",\"oldPriority\":\"Medium\",\"newPriority\":\"Low\"}"
        );
    }

    [Fact]
    public static void APriorityGivenToAnItemWithNoneHoldsOnlyTheNewPriority()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Edited,
                Message: "credfeto/credfeto-workflow-mcp#47 was edited",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/47"),
                Rule: null,
                LineNumber: null,
                OldPriority: null,
                NewPriority: "High",
                Note: null
            ),
            json: "{\"outcome\":\"Edited\",\"message\":\"credfeto/credfeto-workflow-mcp#47 was edited\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/47\",\"newPriority\":\"High\"}"
        );
    }

    [Fact]
    public static void AnEditWhoseLabelsWereNotAppliedHoldsTheNote()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Edited,
                Message: "credfeto/credfeto-workflow-mcp#47 was edited",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/47"),
                Rule: null,
                LineNumber: null,
                OldPriority: "Medium",
                NewPriority: "Low",
                Note: "the label 'Low' was not applied to https://github.com/credfeto/credfeto-workflow-mcp/issues/47"
            ),
            json: "{\"outcome\":\"Edited\",\"message\":\"credfeto/credfeto-workflow-mcp#47 was edited\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/47\",\"oldPriority\":\"Medium\",\"newPriority\":\"Low\",\"note\":\"the label \\u0027Low\\u0027 was not applied to https://github.com/credfeto/credfeto-workflow-mcp/issues/47\"}"
        );
    }

    [Fact]
    public static void ARefusalHoldsTheRuleAndLine()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Refused,
                Message: "body refused: token (line 3)",
                Url: null,
                Rule: "token",
                LineNumber: 3,
                OldPriority: null,
                NewPriority: null,
                Note: null
            ),
            json: "{\"outcome\":\"Refused\",\"message\":\"body refused: token (line 3)\",\"rule\":\"token\",\"lineNumber\":3}"
        );
    }

    [Fact]
    public static void AFailedEditHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(
                Outcome: IssueEditOutcome.Failed,
                Message: "was not edited",
                Url: null,
                Rule: null,
                LineNumber: null,
                OldPriority: null,
                NewPriority: null,
                Note: null
            ),
            json: "{\"outcome\":\"Failed\",\"message\":\"was not edited\"}"
        );
    }

    [Theory]
    [InlineData(IssueEditOutcome.Claimed, "Claimed")]
    [InlineData(IssueEditOutcome.Unclaimed, "Unclaimed")]
    public static void AClaimOutcomeHoldsItsUrl(IssueEditOutcome outcome, string name)
    {
        AssertRoundTrips(
            result: new(
                Outcome: outcome,
                Message: "claimed",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/47"),
                Rule: null,
                LineNumber: null,
                OldPriority: null,
                NewPriority: null,
                Note: null
            ),
            json: "{\"outcome\":\""
                + name
                + "\",\"message\":\"claimed\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/47\"}"
        );
    }

    private static void AssertRoundTrips(IssueEditResult result, string json)
    {
        string actual = JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.IssueEditResult);

        Assert.Equal(expected: json, actual: actual);

        IssueEditResult? read = JsonSerializer.Deserialize(
            json: actual,
            jsonTypeInfo: AppJsonContext.Default.IssueEditResult
        );

        Assert.Equal(expected: result, actual: read);
    }
}
