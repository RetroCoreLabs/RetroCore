//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json;
using RetroCore.Commands.Mcp;
using NUnit.Framework;

namespace RetroCore.Commands.Mcp.Tests
{
    /// <summary>
    /// The bus-trace MCP tools: each builds the bus.* command line the CLI user would type, so
    /// the MCP drives the same switch and filter as the CLI and the bus activity window.
    /// </summary>
    [TestFixture]
    public sealed class CliMcpBridgeBusTraceTests
    {
        /// <summary>
        /// Every bus tool is offered in the tool list.
        /// </summary>
        [Test]
        public void ToolList_OffersEveryBusTool()
        {
            McpServer server = ServerRecording(new List<string>());
            string list = server.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}")!;

            string[] tools = { "bus_list", "bus_trace_on", "bus_trace_off", "bus_trace_filter", "bus_trace_dump", "bus_trace_clear", "bus_trace_mark" };
            for (int i = 0; i < tools.Length; i++)
            {
                Assert.That(list, Does.Contain("\"" + tools[i] + "\""), tools[i]);
            }
        }

        /// <summary>
        /// bus_trace_on with a filter sets the filter first, then switches on with the size and
        /// the full mode, and hands back both commands' output.
        /// </summary>
        [Test]
        public void TraceOn_WithFilter_SetsTheFilterFirst_ThenSwitchesOn()
        {
            List<string> ran = new List<string>();
            McpServer server = ServerRecording(ran);

            string text = CallTool(server, "bus_trace_on", "{\"bus\":\"isa\",\"filter\":\"card:2 kind:io,irq\",\"ring\":512,\"mode\":\"newest\"}");

            Assert.That(ran, Is.EqualTo(new[] { "bus.filter isa card:2 kind:io,irq", "bus.trace on isa --ring=512 --mode=newest" }));
            Assert.That(text, Is.EqualTo("ran bus.filter isa card:2 kind:io,irq\nran bus.trace on isa --ring=512 --mode=newest"));
        }

        /// <summary>
        /// bus_trace_on with only the bus is a bare switch-on.
        /// </summary>
        [Test]
        public void TraceOn_BusOnly_IsABareSwitchOn()
        {
            List<string> ran = new List<string>();
            CallTool(ServerRecording(ran), "bus_trace_on", "{\"bus\":\"isa\"}");

            Assert.That(ran, Is.EqualTo(new[] { "bus.trace on isa" }));
        }

        /// <summary>
        /// The other tools build their own command lines.
        /// </summary>
        [Test]
        public void OffFilterDumpClearAndList_BuildTheirCommands()
        {
            List<string> ran = new List<string>();
            McpServer server = ServerRecording(ran);

            CallTool(server, "bus_trace_off", "{\"bus\":\"isa\"}");
            CallTool(server, "bus_trace_filter", "{\"bus\":\"isa\",\"filter\":\"port:3F8-3FF\"}");
            CallTool(server, "bus_trace_filter", "{\"bus\":\"isa\"}");
            CallTool(server, "bus_trace_dump", "{\"bus\":\"isa\",\"count\":20,\"last\":true}");
            CallTool(server, "bus_trace_dump", "{\"bus\":\"isa\"}");
            CallTool(server, "bus_trace_clear", "{}");
            CallTool(server, "bus_trace_clear", "{\"bus\":\"isa\"}");
            CallTool(server, "bus_trace_dump", "{\"bus\":\"all\",\"count\":0,\"since\":120,\"raw\":true}");
            CallTool(server, "bus_trace_mark", "{\"text\":\"login prompt seen\"}");
            CallTool(server, "bus_list", "{}");

            Assert.That(ran, Is.EqualTo(new[]
            {
                "bus.trace off isa",
                "bus.filter isa port:3F8-3FF",
                "bus.filter isa",
                "bus.dump isa 20 --last",
                "bus.dump isa",
                "bus.clear",
                "bus.clear isa",
                "bus.dump all 0 --since=120 --raw",
                "bus.mark login prompt seen",
                "bus.list",
            }));
        }

        /// <summary>
        /// A missing bus, or a bus argument of more than one word, is refused before any command
        /// runs.
        /// </summary>
        [Test]
        public void MissingOrSplitBus_IsRefused_AndRunsNothing()
        {
            List<string> ran = new List<string>();
            McpServer server = ServerRecording(ran);

            Assert.That(CallToolIsError(server, "bus_trace_on", "{}"), Is.True);
            Assert.That(CallToolIsError(server, "bus_trace_dump", "{\"bus\":\"isa all\"}"), Is.True);
            Assert.That(CallToolIsError(server, "bus_trace_mark", "{}"), Is.True, "a marker needs its text");
            Assert.That(ran, Is.Empty);
        }

        /// <summary>
        /// When the filter is refused, the trace is not switched on.
        /// </summary>
        [Test]
        public void TraceOn_FilterRefused_DoesNotSwitchOn()
        {
            List<string> ran = new List<string>();
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                ran.Add(line);
                return new FakeResult { Success = !line.StartsWith("bus.filter"), ErrorMessage = "bad term" };
            });
            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            Assert.That(CallToolIsError(server, "bus_trace_on", "{\"bus\":\"isa\",\"filter\":\"addr:1\"}"), Is.True);
            Assert.That(ran, Is.EqualTo(new[] { "bus.filter isa addr:1" }));
        }

        // A server whose dispatcher records each command line and answers "ran <line>".
        private static McpServer ServerRecording(List<string> ran)
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                ran.Add(line);
                c.Output.WriteLine("ran " + line);
                return new FakeResult { Success = true };
            });
            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);
            return server;
        }

        private static string CallTool(McpServer server, string toolName, string argsJson)
        {
            string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\""
                + toolName + "\",\"arguments\":" + argsJson + "}}";
            string? resp = server.HandleMessage(request);
            using JsonDocument doc = JsonDocument.Parse(resp!);
            return doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        }

        private static bool CallToolIsError(McpServer server, string toolName, string argsJson)
        {
            string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\""
                + toolName + "\",\"arguments\":" + argsJson + "}}";
            string? resp = server.HandleMessage(request);
            using JsonDocument doc = JsonDocument.Parse(resp!);
            return doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean();
        }
    }
}
