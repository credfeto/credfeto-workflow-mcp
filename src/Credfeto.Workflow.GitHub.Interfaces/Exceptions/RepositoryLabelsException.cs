using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The labels of a repository could not be read, or a label it needed could not be created")]
public sealed partial class RepositoryLabelsException : Exception;
