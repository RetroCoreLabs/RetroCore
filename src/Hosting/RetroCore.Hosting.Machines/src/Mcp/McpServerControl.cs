//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Mcp;

namespace RetroCore.Hosting.Machines.Mcp
{
    /// <summary>
    /// Host-owned handle on the demo's <see cref="McpServer"/>, registered as a
    /// service so <see cref="McpCommandModule"/> can start / stop / query the
    /// MCP listener from the CLI. Carries the default port (from the
    /// <c>--mcp</c> flag or the built-in 46000) so <c>mcp.start</c> with no
    /// argument rebinds the same port.
    /// </summary>
    /// <remarks>
    /// The server instance exists for the whole process lifetime — its tools
    /// are registered once at startup. Starting and stopping only toggles the
    /// TCP listener, so <c>mcp.start</c> works even when the process was
    /// launched without <c>--mcp</c>.
    /// </remarks>
    public sealed class McpServerControl
    {
        private readonly McpServer _server;

        /// <summary>Construct a control handle.</summary>
        /// <param name="server">The shared MCP server (tools already registered).</param>
        /// <param name="defaultPort">Port used by <c>mcp.start</c> when none is given.</param>
        public McpServerControl(McpServer server, int defaultPort)
        {
            _server = server;
            DefaultPort = defaultPort;
        }

        /// <summary>Port <c>mcp.start</c> binds when called with no port argument.</summary>
        public int DefaultPort { get; }

        /// <summary><see langword="true"/> while the TCP listener is accepting clients.</summary>
        public bool IsRunning => _server.IsRunning;

        /// <summary>The bound port, or 0 when stopped.</summary>
        public int Port => _server.TcpPort;

        /// <summary>Bind the listener on the given port.</summary>
        /// <param name="port">TCP port to bind.</param>
        /// <returns>The actual bound port.</returns>
        public int Start(int port) => _server.StartTcp(port);

        /// <summary>
        /// Bind the listener on the given port, on 127.0.0.1 or on every address.
        /// </summary>
        /// <param name="port">
        /// TCP port to bind.
        /// </param>
        /// <param name="allAddresses">
        /// True to listen on every address (a container); anyone who reaches the port controls the emulator.
        /// </param>
        /// <returns>
        /// The actual bound port.
        /// </returns>
        public int Start(int port, bool allAddresses) => _server.StartTcp(port, allAddresses);

        /// <summary>
        /// Gets the address the listener is on, as text for messages: localhost, or every address.
        /// </summary>
        public string Where => _server.ListensOnAllAddresses ? "every address, port " : "localhost:";

        /// <summary>Stop the listener and close any open connections.</summary>
        public void Stop() => _server.Stop();
    }
}
