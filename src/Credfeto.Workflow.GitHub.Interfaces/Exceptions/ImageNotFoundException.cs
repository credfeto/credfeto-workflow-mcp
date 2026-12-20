using System;
using System.ComponentModel;

namespace Credfeto.Workflow.GitHub.Interfaces.Exceptions;

[Description("The container image, its tag or the platform that was asked for was not found in the registry")]
public sealed partial class ImageNotFoundException : Exception;
