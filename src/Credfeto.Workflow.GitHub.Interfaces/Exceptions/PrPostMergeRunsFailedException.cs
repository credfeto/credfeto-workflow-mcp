using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The workflow runs on a pull request's merge commit could not be read")]
public sealed partial class PrPostMergeRunsFailedException : Exception;
