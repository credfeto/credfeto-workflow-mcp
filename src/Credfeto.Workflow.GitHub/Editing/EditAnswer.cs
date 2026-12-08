using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization.Metadata;

namespace Credfeto.Workflow.GitHub.Editing;

// How to read GitHub's answer to an edit, which differs between issues and pull requests only in its type
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{TypeInfo.Type}")]
internal readonly record struct EditAnswer<TResponse>(
    JsonTypeInfo<TResponse> TypeInfo,
    Func<TResponse, int?> Number,
    Func<TResponse, IEnumerable<string?>?> Assignees,
    Func<TResponse, IEnumerable<string?>?> Labels
);
