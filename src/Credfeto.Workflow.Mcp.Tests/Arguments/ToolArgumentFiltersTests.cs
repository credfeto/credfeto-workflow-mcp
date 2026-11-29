using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Credfeto.Workflow.Mcp.Arguments;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests.Arguments;

public sealed class ToolArgumentFiltersTests : TestBase
{
    private const string TOOL = "comment_like";

    [Fact]
    public void TheTestToolHasRequiredAndOptionalParameters()
    {
        JsonElement schema = CreateTool().ProtocolTool.InputSchema;
        string[] required =
        [
            .. schema
                .GetProperty("required")
                .EnumerateArray()
                .Select(static name => name.GetString() ?? string.Empty)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(expected: ["body", "repo"], actual: required);
        Assert.True(
            schema.GetProperty("properties").TryGetProperty(propertyName: "issue", value: out _),
            userMessage: "issue should be an optional parameter"
        );
    }

    [Fact]
    public async Task ACallWithNoArgumentsNamesEveryMissingParameterAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(new() { Name = TOOL });

        Assert.False(condition: called, userMessage: "a call with missing parameters must not run");
        Assert.True(result.IsError, userMessage: "a call with missing parameters is a tool error");
        Assert.Equal(
            expected: ["Missing required parameter body", "Missing required parameter repo"],
            actual: TextOf(result)
        );
    }

    [Fact]
    public async Task AnUndeclaredParameterIsNamedWithTheAcceptedParametersAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(
            new() { Name = TOOL, Arguments = Arguments("repo", "body", "query") }
        );

        Assert.False(condition: called, userMessage: "a call with an unknown parameter must not run");
        Assert.True(result.IsError, userMessage: "a call with an unknown parameter is a tool error");
        Assert.Equal(expected: ["Unknown parameter query; this tool takes: body, issue, repo"], actual: TextOf(result));
    }

    [Fact]
    public async Task AMissingAndAnUndeclaredParameterAreBothNamedAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(
            new() { Name = TOOL, Arguments = Arguments("repo", "text") }
        );

        Assert.False(condition: called, userMessage: "a call with wrong parameters must not run");
        Assert.Equal(
            expected: ["Missing required parameter body", "Unknown parameter text; this tool takes: body, issue, repo"],
            actual: TextOf(result)
        );
    }

    [Fact]
    public async Task AParameterNameIsMatchedExactlyAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(
            new() { Name = TOOL, Arguments = Arguments("repo", "Body") }
        );

        Assert.False(condition: called, userMessage: "a differently cased parameter must not run");
        Assert.Equal(
            expected: ["Missing required parameter body", "Unknown parameter Body; this tool takes: body, issue, repo"],
            actual: TextOf(result)
        );
    }

    [Fact]
    public async Task AValidCallReachesTheToolAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(
            new() { Name = TOOL, Arguments = Arguments("repo", "body", "issue") }
        );

        Assert.True(condition: called, userMessage: "a valid call should run");
        Assert.NotEqual(expected: true, actual: result.IsError);
    }

    [Fact]
    public async Task AnOmittedOptionalParameterIsNotAnErrorAsync()
    {
        (bool called, _) = await this.CallAsync(new() { Name = TOOL, Arguments = Arguments("repo", "body") });

        Assert.True(condition: called, userMessage: "an omitted optional parameter should still run");
    }

    [Fact]
    public async Task AnUnknownToolIsLeftToTheServerAsync()
    {
        (bool called, _) = await this.CallAsync(new() { Name = "no_such_tool", Arguments = Arguments("query") });

        Assert.True(condition: called, userMessage: "an unknown tool should be answered by the server as before");
    }

    [Fact]
    public async Task AToolWithoutParametersSaysSoAsync()
    {
        (bool called, CallToolResult result) = await this.CallAsync(
            new() { Name = "ping", Arguments = Arguments("repo") }
        );

        Assert.False(condition: called, userMessage: "a call with an unknown parameter must not run");
        Assert.Equal(expected: ["Unknown parameter repo; this tool takes no parameters"], actual: TextOf(result));
    }

    [Fact]
    public async Task CallingWithoutServicesFailsClosedAsync()
    {
        await using TestMcpServer server = new();
        RequestContext<CallToolRequestParams> context = new(
            server.Server,
            new JsonRpcRequest { Method = RequestMethods.ToolsCall, Id = new RequestId(1) },
            new CallToolRequestParams { Name = TOOL }
        );

        McpRequestHandler<CallToolRequestParams, CallToolResult> handler = ToolArgumentFilters.CallTool(
            static (_, _) => ValueTask.FromResult(new CallToolResult())
        );

        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            _ = await handler(context, this.CancellationToken())
        );
    }

    [Fact]
    public void ASchemaWithoutPropertiesOrRequiredTakesNoParameters()
    {
        using JsonDocument schema = JsonDocument.Parse("{\"type\":\"object\"}");

        Assert.Equal(
            expected: ["Unknown parameter repo; this tool takes no parameters"],
            actual: ToolParameters.FromSchema(schema.RootElement).ProblemsWith(["repo"])
        );
    }

    private async Task<(bool Called, CallToolResult Result)> CallAsync(CallToolRequestParams parameters)
    {
        bool called = false;
        await using TestMcpServer server = new();
        RequestContext<CallToolRequestParams> context = new(
            server.Server,
            new JsonRpcRequest { Method = RequestMethods.ToolsCall, Id = new RequestId(1) },
            parameters
        )
        {
            Services = Services(),
        };

        McpRequestHandler<CallToolRequestParams, CallToolResult> handler = ToolArgumentFilters.CallTool(
            (_, _) =>
            {
                called = true;

                return ValueTask.FromResult(new CallToolResult());
            }
        );

        CallToolResult result = await handler(context, this.CancellationToken());

        return (called, result);
    }

    private static Dictionary<string, JsonElement> Arguments(params string[] names)
    {
        return names.ToDictionary(
            keySelector: static name => name,
            elementSelector: static _ => AnyValue(),
            comparer: StringComparer.Ordinal
        );
    }

    private static JsonElement AnyValue()
    {
        using JsonDocument document = JsonDocument.Parse("\"x\"");

        return document.RootElement.Clone();
    }

    private static IReadOnlyList<string> TextOf(CallToolResult result)
    {
        return [.. result.Content.OfType<TextContentBlock>().Select(static block => block.Text)];
    }

    private static ServiceProvider Services()
    {
        return new ServiceCollection()
            .AddSingleton(
                new ToolArgumentCatalog([
                    CreateTool(),
                    McpServerTool.Create(
                        (Func<string>)(static () => "pong"),
                        new McpServerToolCreateOptions { Name = "ping" }
                    ),
                ])
            )
            .BuildServiceProvider();
    }

    private static McpServerTool CreateTool()
    {
        return McpServerTool.Create(
            (Func<string, string, int?, string>)CommentLike,
            new McpServerToolCreateOptions { Name = TOOL }
        );
    }

    private static string CommentLike(string repo, string body, int? issue = null)
    {
        return repo + body + issue?.ToString(CultureInfo.InvariantCulture);
    }
}
