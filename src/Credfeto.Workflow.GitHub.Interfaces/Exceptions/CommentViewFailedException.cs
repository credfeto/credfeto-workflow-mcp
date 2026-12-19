using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The comment could not be read")]
public sealed partial class CommentViewFailedException : Exception;
