using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The node id of an issue, pull request or project could not be looked up")]
public sealed partial class WorkflowNodeIdFailedException : Exception;
