using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The repository could not be forked")]
public sealed partial class RepoForkFailedException : Exception;
