using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Images;

// The token service may answer with token, access_token or both; token is preferred, as the distribution spec says
[DebuggerDisplay("Registry token")]
internal sealed record RegistryTokenResponse(
    [property: JsonPropertyName("token")] string? Token,
    [property: JsonPropertyName("access_token")] string? AccessToken
);
