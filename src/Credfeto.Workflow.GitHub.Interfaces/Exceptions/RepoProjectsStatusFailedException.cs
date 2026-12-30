using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("Whether Projects is enabled on a repository could not be read")]
public sealed partial class RepoProjectsStatusFailedException : Exception;
