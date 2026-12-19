using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class CommentEditResultJsonTests : TestBase
{
    [Fact]
    public static void AnEditedCommentHoldsTheOutcomeMessageAndUrl()
    {
        AssertRoundTrips(
            result: new(
                Outcome: CommentEditOutcome.Edited,
                Message: "the comment 99 was edited on credfeto/credfeto-workflow-mcp#31",
                Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99"),
                Rule: null,
                LineNumber: null
            ),
            json: "{\"outcome\":\"Edited\",\"message\":\"the comment 99 was edited on credfeto/credfeto-workflow-mcp#31\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99\"}"
        );
    }

    [Fact]
    public static void ARefusalHoldsTheRuleAndLine()
    {
        AssertRoundTrips(
            result: new(
                Outcome: CommentEditOutcome.Refused,
                Message: "body refused: approval keyword (line 3)",
                Url: null,
                Rule: "approval keyword",
                LineNumber: 3
            ),
            json: "{\"outcome\":\"Refused\",\"message\":\"body refused: approval keyword (line 3)\",\"rule\":\"approval keyword\",\"lineNumber\":3}"
        );
    }

    [Fact]
    public static void ANotEditedResultHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(
                Outcome: CommentEditOutcome.NotEdited,
                Message: "could not read the signed-in account, so the comment 99 was not edited",
                Url: null,
                Rule: null,
                LineNumber: null
            ),
            json: "{\"outcome\":\"NotEdited\",\"message\":\"could not read the signed-in account, so the comment 99 was not edited\"}"
        );
    }

    [Fact]
    public static void AFailedEditHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(
                Outcome: CommentEditOutcome.MayHaveBeenEdited,
                Message: "unexpected result for the comment 99, which may have been edited on credfeto/credfeto-workflow-mcp#31",
                Url: null,
                Rule: null,
                LineNumber: null
            ),
            json: "{\"outcome\":\"MayHaveBeenEdited\",\"message\":\"unexpected result for the comment 99, which may have been edited on credfeto/credfeto-workflow-mcp#31\"}"
        );
    }

    private static void AssertRoundTrips(CommentEditResult result, string json)
    {
        string actual = JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.CommentEditResult);

        Assert.Equal(expected: json, actual: actual);
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(json: actual, jsonTypeInfo: AppJsonContext.Default.CommentEditResult)
        );
    }
}
