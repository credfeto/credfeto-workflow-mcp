using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The pull request has not been merged")]
public sealed partial class PullRequestNotMergedException : Exception;
