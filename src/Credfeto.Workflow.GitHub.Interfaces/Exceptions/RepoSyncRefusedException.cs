using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("Syncing the fork was refused, and nothing was changed")]
public sealed partial class RepoSyncRefusedException : Exception;
