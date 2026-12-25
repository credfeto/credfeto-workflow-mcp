using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("Dismissing Dependabot alerts was refused by a leak check")]
public sealed partial class DependabotAlertDismissRefusedException : Exception
{
    public string Subject { get; init; } = string.Empty;

    public string Rule { get; init; } = string.Empty;
}
