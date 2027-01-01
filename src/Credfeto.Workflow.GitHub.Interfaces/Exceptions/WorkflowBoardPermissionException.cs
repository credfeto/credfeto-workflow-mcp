using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("GitHub refused the caller's token the change")]
public sealed partial class WorkflowBoardPermissionException : Exception;
