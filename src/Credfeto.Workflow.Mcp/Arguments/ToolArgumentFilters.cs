using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Credfeto.Workflow.Mcp.Arguments;

public static class ToolArgumentFilters
{
    // Checked before the tool binds its arguments, because a binding failure only reaches the caller as a generic error
    // that names no parameter
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> CallTool(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next
    )
    {
        return (context, cancellationToken) =>
        {
            IReadOnlyList<string> problems = Resolve(context.Services)
                .ProblemsWith(
                    name: context.Params?.Name ?? string.Empty,
                    argumentNames: context.Params?.Arguments?.Keys ?? []
                );

            return problems.Count == 0 ? next(context, cancellationToken) : ValueTask.FromResult(Refused(problems));
        };
    }

    private static CallToolResult Refused(IReadOnlyList<string> problems)
    {
        return new()
        {
            IsError = true,
            Content = [.. problems.Select(static problem => new TextContentBlock { Text = problem })],
        };
    }

    private static ToolArgumentCatalog Resolve(IServiceProvider? services)
    {
        IServiceProvider provider = services
            ?? throw new InvalidOperationException(
                "The MCP request has no services, so its tool arguments cannot be checked."
            );

        return provider.GetRequiredService<ToolArgumentCatalog>();
    }
}
