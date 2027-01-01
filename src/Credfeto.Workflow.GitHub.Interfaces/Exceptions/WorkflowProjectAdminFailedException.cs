using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("A project administration request to GitHub failed")]
public sealed partial class WorkflowProjectAdminFailedException : Exception;
