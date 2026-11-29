using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The fork could not be synced")]
public sealed partial class RepoSyncFailedException : Exception;
