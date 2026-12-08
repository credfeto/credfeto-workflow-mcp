using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("An assignee could not be added with the board token")]
public sealed partial class AssigneeWriteException : Exception;
