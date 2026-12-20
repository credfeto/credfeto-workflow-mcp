using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("Deleting the branch was refused by a branch delete rule")]
public sealed partial class BranchDeleteRefusedException : Exception
{
    public string Rule { get; init; } = string.Empty;
}
