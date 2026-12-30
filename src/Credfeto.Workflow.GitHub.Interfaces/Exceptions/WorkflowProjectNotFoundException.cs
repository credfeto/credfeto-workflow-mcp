using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("No project with the number is linked to the repository, or the caller cannot see it")]
public sealed partial class WorkflowProjectNotFoundException : Exception;
