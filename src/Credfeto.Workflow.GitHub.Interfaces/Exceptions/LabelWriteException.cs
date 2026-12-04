using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The labels of an issue could not be set with the board token")]
public sealed partial class LabelWriteException : Exception;
