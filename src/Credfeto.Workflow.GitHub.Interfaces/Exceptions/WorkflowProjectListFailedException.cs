using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The projects linked to a repository, or their cards, could not be listed")]
public sealed partial class WorkflowProjectListFailedException : Exception;
