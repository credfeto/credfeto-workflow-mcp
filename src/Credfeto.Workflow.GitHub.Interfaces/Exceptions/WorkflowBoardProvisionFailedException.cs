using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The Workflow board could not be created or configured for the repository with the board token")]
public sealed partial class WorkflowBoardProvisionFailedException : Exception;
