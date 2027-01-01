using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("No GitHub user has the login, or the caller cannot see it")]
public sealed partial class GitHubUserNotFoundException : Exception;
