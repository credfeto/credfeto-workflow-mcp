using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using ModelContextProtocol.Server;

namespace Credfeto.Workflow.Mcp.Arguments;

// Built from the registered tools' own input schemas, so the parameters checked are exactly the ones advertised
public sealed class ToolArgumentCatalog
{
    private readonly FrozenDictionary<string, ToolParameters> _parameters;

    public ToolArgumentCatalog(IEnumerable<McpServerTool> tools)
    {
        this._parameters = tools.ToFrozenDictionary(
            keySelector: static tool => tool.ProtocolTool.Name,
            elementSelector: static tool => ToolParameters.FromSchema(tool.ProtocolTool.InputSchema),
            comparer: StringComparer.Ordinal
        );
    }

    // A name that is not a tool has no schema to check against, so it is left to the server to answer as before
    public IReadOnlyList<string> ProblemsWith(string name, IEnumerable<string> argumentNames)
    {
        return this._parameters.TryGetValue(key: name, out ToolParameters? parameters)
            ? parameters.ProblemsWith(argumentNames)
            : [];
    }
}
