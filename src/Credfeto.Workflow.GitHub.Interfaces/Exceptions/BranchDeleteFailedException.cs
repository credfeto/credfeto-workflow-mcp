using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The branch could not be deleted")]
public sealed partial class BranchDeleteFailedException : Exception;
