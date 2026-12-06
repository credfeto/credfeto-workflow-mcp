using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The repository invitations could not be read or accepted")]
public sealed partial class RepoInvitationFailedException : Exception;
