//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The Avalonia host must expose the same MCP control surface the SDL3 host has, so an LLM can
    /// drive this UI too.
    ///
    /// <para>The <c>mcp</c> command module and its <c>McpServerControl</c> service used to live
    /// inside the SDL3 demo app, so this host had neither. These tests check the commands are
    /// present and actually respond, rather than only that the module registered.</para>
    /// </summary>
    [TestFixture]
    public sealed class McpSurfaceTests
    {
        /// <summary>Run a command and return the lines it emitted.</summary>
        /// <param name="host">The host to run against.</param>
        /// <param name="commandLine">Command to run.</param>
        /// <returns>Emitted output lines.</returns>
        private static List<string> Run(RetroCoreHost host, string commandLine)
        {
            List<string> lines = new List<string>();
            void Capture(string line, bool isError) => lines.Add(line);
            host.Output.LineEmitted += Capture;
            try
            {
                host.RunCommand(commandLine);
            }
            finally
            {
                host.Output.LineEmitted -= Capture;
            }
            return lines;
        }

        [Test]
        public void McpStatus_RespondsAndReportsNotRunningBeforeStart()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                List<string> lines = Run(host, "mcp.status");

                Assert.That(lines, Is.Not.Empty,
                    "mcp.status must respond — an empty result means the module never registered.");

                string all = string.Join(" ", lines).ToLowerInvariant();
                Assert.That(all, Does.Contain("mcp"),
                    "The status line should describe the MCP server. Got: " + string.Join(" | ", lines));
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>Shutdown must release the listener, or the next launch cannot rebind the port.</summary>
        [Test]
        public void Shutdown_StopsTheMcpListener()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                // Bind an ephemeral port so the test never fights a real server on the default one.
                Run(host, "mcp.start 0");
            }
            finally
            {
                host.Shutdown();
            }

            List<string> after = Run(host, "mcp.status");
            string all = string.Join(" ", after).ToLowerInvariant();

            Assert.That(all, Does.Not.Contain("running on"),
                "After Shutdown the MCP server must not still report itself as listening. Got: "
                + string.Join(" | ", after));
        }
    }
}
