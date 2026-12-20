using System.Text.Json.Serialization;

namespace Credfeto.Workflow.Data.Models.Models;

// pr_checks answers with a judged result, or with only the branch's required check names in its required-only mode.
// Neither derived type has a discriminator, so each is written exactly as it would be on its own
[JsonDerivedType(typeof(BranchRequiredChecksResponse))]
[JsonDerivedType(typeof(PrChecksResponse))]
public interface IPrChecksOutput;
