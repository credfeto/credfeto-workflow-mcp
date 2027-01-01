using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{ItemUrl}: {Field}={Value}")]
public sealed record WorkflowFieldSetResult(Uri ItemUrl, int ProjectNumber, string ItemId, string Field, string Value);
