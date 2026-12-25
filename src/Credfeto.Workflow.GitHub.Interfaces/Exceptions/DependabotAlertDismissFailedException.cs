using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The Dependabot alerts could not be dismissed")]
public sealed partial class DependabotAlertDismissFailedException : Exception;
