using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{ItemUrl}: project {ProjectNumber} item {ItemId}")]
public sealed record WorkflowItemAddResult(Uri ItemUrl, int ProjectNumber, string ItemId);
