using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Labels;

// Labels holds every label the issue must have, the priority among them
[DebuggerDisplay("{Repository}#{Number}: {Priority}")]
internal sealed record RequestedLabels(
    string Repository,
    int Number,
    Uri Url,
    string Priority,
    IReadOnlyList<string> Labels
);
