using System;

namespace Credfeto.Workflow.Mcp.Modes;

// A request asks for exactly one mode; a tool lists every mode it is available in. Admin is the restricted mode the
// orchestrator's own client uses: it has every All tool as well as the project administration tools, which no other
// mode lists
[Flags]
public enum ToolModes
{
    None = 0,
    All = 1,
    Issues = 2,
    Admin = 4,
}
