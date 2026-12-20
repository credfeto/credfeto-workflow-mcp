using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The digest of a container image could not be read from its registry")]
public sealed partial class ImageDigestFailedException : Exception;
