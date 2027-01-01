using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The field or the value cannot be set by this tool")]
public sealed partial class WorkflowFieldRefusedException : Exception;
