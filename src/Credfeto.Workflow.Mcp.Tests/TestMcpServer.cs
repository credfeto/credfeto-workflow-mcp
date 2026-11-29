using System;
using System.IO;
using System.Threading.Tasks;
using ModelContextProtocol.Server;

namespace Credfeto.Workflow.Mcp.Tests;

// The filters only need a server to build a request context; it is never run
internal sealed class TestMcpServer : IAsyncDisposable
{
    private readonly StreamServerTransport _transport;

    public TestMcpServer()
    {
        this._transport = new(
            inputStream: Stream.Null,
            outputStream: Stream.Null,
            serverName: null,
            loggerFactory: null
        );
        this.Server = McpServer.Create(
            transport: this._transport,
            serverOptions: new McpServerOptions(),
            loggerFactory: null,
            serviceProvider: null
        );
    }

    public McpServer Server { get; }

    public async ValueTask DisposeAsync()
    {
        await this.Server.DisposeAsync();
        await this._transport.DisposeAsync();
    }
}
