//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Mcp
{
    /// <summary>
    /// Cli commands to control the MCP server that exposes the command surface
    /// to an LLM over TCP (<c>cli_run</c> / <c>cli_commands</c> /
    /// <c>cli_output</c>). The server can be launched at startup with the
    /// <c>--mcp</c> flag, or started / stopped at runtime with these commands.
    /// </summary>
    [CommandModule(Name = "mcp", Category = CommandCategories.Program, Description = "Start / stop / inspect the MCP server that lets an LLM drive the CLI over TCP.")]
    public sealed class McpCommandModule
    {
        private readonly McpServerControl _control;

        /// <summary>Ctor injected by the Cli reflection discoverer.</summary>
        /// <param name="control">Host-owned MCP server control handle.</param>
        public McpCommandModule(McpServerControl control)
        {
            _control = control;
        }

        /// <summary>Report whether the MCP server is listening, and on which port.</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("mcp.status", Description = "Show whether the MCP server is running and on which TCP port.")]
        public void Status(ICommandContext ctx)
        {
            if (_control.IsRunning)
            {
                ctx.Output.WriteLine("MCP server: running on " + _control.Where
                    + _control.Port.ToString(CultureInfo.InvariantCulture)
                    + "  (tools: cli_run / cli_commands / cli_output + cpu_trace_*).");
            }
            else
            {
                ctx.Output.WriteLine("MCP server: stopped. Start it with `mcp.start [port]` (default "
                    + _control.DefaultPort.ToString(CultureInfo.InvariantCulture) + ").");
            }
        }

        /// <summary>Start the MCP listener (no-op message when already running).</summary>
        /// <param name="port">TCP port to bind. Omit to use the default port.</param>
        /// <param name="ctx">Cli context.</param>
        /// <param name="where">
        /// <c>all</c> to listen on every address (a container such as Docker), or <c>local</c> (the default) for 127.0.0.1 only.
        /// </param>
        [Command("mcp.start", Description = "Start the MCP server (optionally on a given port; default 46000). 'mcp.start 46000 all' listens on every address, for a container: anyone who reaches the port controls the emulator and its files, there is no password.")]
        public void Start(
            [Arg(Name = "port", Description = "TCP port to bind. Omit for the default port.", Required = false)] string port,
            [Arg(Name = "where", Description = "local (default): 127.0.0.1 only. all: every address (a container).", Required = false)] string where,
            ICommandContext ctx)
        {
            if (_control.IsRunning)
            {
                ctx.Output.WriteError("MCP server is already running on " + _control.Where
                    + _control.Port.ToString(CultureInfo.InvariantCulture) + ". Run `mcp.stop` first.");
                return;
            }

            int requested = _control.DefaultPort;
            if (!string.IsNullOrWhiteSpace(port))
            {
                if (!int.TryParse(port, NumberStyles.Integer, CultureInfo.InvariantCulture, out requested)
                    || requested < 0 || requested > 65535)
                {
                    ctx.Output.WriteError("`port` must be an integer in 0..65535; got '" + port + "'.");
                    return;
                }
            }

            bool allAddresses = false;
            if (!string.IsNullOrWhiteSpace(where))
            {
                if (string.Equals(where, "all", System.StringComparison.OrdinalIgnoreCase)) allAddresses = true;
                else if (!string.Equals(where, "local", System.StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Output.WriteError("`where` must be 'local' (127.0.0.1 only) or 'all' (every address); got '" + where + "'.");
                    return;
                }
            }

            try
            {
                int bound = _control.Start(requested, allAddresses);
                ctx.Output.WriteLine("MCP server listening on " + _control.Where
                    + bound.ToString(CultureInfo.InvariantCulture)
                    + "  (tools: cli_run / cli_commands / cli_output + cpu_trace_*).");
            }
            catch (System.Exception ex)
            {
                ctx.Output.WriteError("mcp.start failed: " + ex.Message);
            }
        }

        /// <summary>Stop the MCP listener and close any open connections.</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("mcp.stop", Description = "Stop the MCP server and close any connected clients.")]
        public void Stop(ICommandContext ctx)
        {
            if (!_control.IsRunning)
            {
                ctx.Output.WriteLine("MCP server is not running.");
                return;
            }
            int wasOn = _control.Port;
            string wasWhere = _control.Where;
            _control.Stop();
            ctx.Output.WriteLine("MCP server on " + wasWhere + wasOn.ToString(CultureInfo.InvariantCulture) + " stopped.");
        }
    }
}
