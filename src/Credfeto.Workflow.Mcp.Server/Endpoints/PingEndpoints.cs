using Credfeto.Workflow.Data.Models.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Credfeto.Workflow.Mcp.Server.Endpoints;

public static class PingEndpoints
{
    public static void MapPingEndpoints(this IEndpointRouteBuilder app)
    {
        _ = app.MapGet(pattern: "/ping", handler: static () => new PingResponse("pong"))
            .WithName("Ping")
            .Produces<PingResponse>()
            .AllowAnonymous();
    }
}
