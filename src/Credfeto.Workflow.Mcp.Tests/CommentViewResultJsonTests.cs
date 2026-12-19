using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class CommentViewResultJsonTests : TestBase
{
    [Fact]
    public static void AViewedCommentHoldsEveryField()
    {
        CommentViewResult result = new(
            Item: "credfeto/credfeto-workflow-mcp#31",
            Id: "99",
            Author: "credfeto",
            Association: "OWNER",
            CreatedAt: "2026-01-02T03:04:05Z",
            UpdatedAt: "2026-01-03T04:05:06Z",
            Url: new Uri("https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99"),
            Body: "line one\nline two"
        );

        string actual = JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.CommentViewResult);

        Assert.Equal(
            expected: "{\"item\":\"credfeto/credfeto-workflow-mcp#31\",\"id\":\"99\",\"author\":\"credfeto\",\"association\":\"OWNER\",\"createdAt\":\"2026-01-02T03:04:05Z\",\"updatedAt\":\"2026-01-03T04:05:06Z\",\"url\":\"https://github.com/credfeto/credfeto-workflow-mcp/issues/31#issuecomment-99\",\"body\":\"line one\\nline two\"}",
            actual: actual
        );
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(json: actual, jsonTypeInfo: AppJsonContext.Default.CommentViewResult)
        );
    }
}
