using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The Workflow board has no field with the name")]
public sealed partial class WorkflowFieldNotFoundException : Exception;
