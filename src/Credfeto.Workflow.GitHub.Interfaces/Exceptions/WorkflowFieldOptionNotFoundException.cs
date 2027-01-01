using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The single-select field has no option with the name")]
public sealed partial class WorkflowFieldOptionNotFoundException : Exception;
