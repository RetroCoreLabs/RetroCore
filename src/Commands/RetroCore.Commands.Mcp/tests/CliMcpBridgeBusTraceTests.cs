//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json;
using RetroCore.Commands.Abstractions;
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

            string[] tools = { "bus_list", "bus_trace_on", "bus_trace_off", "bus_trace_filter", "bus_trace_dump", "bus_trace_clear", "bus_trace_mark",
                "bus_follow", "bus_filter_fields", "bus_filter_save", "bus_filter_load", "bus_filter_list", "bus_filter_delete",
                "bus_read", "bus_wait", "bus_stop", "bus_stop_list", "bus_stop_clear", "bus_lines", "bus_transfers", "bus_transfer", "bus_save", "iec_state" };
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
            CallTool(server, "bus_trace_dump", "{\"bus\":\"iec\",\"since\":3000000000}");   // past 32 bits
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
                "bus.dump iec --since=3000000000",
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

        /// <summary>The tools that follow a running bus build the line a user would type.</summary>
        /// <param name="tool">The tool.</param>
        /// <param name="arguments">Its arguments.</param>
        /// <param name="line">The command line.</param>
        [TestCase("bus_read", "{\"bus\":\"iec\",\"after\":3000000000,\"count\":5,\"json\":true}", "bus.read iec --after=3000000000 --count=5 --json")]
        [TestCase("bus_wait", "{\"bus\":\"iec\",\"event\":\"text:\\\"READ ERROR\\\" device:8\",\"timeoutMs\":500,\"command\":\"kb.queue LOAD\\\"A\\\"\"}", "bus.wait --timeout=500 --run=\"kb.queue LOAD\\\"A\\\"\" iec text:\"READ ERROR\" device:8")]
        [TestCase("bus_read", "{\"bus\":\"iec\",\"show\":\"kind:bytes -command:unlisten\"}", "bus.read iec --show=\"kind:bytes -command:unlisten\"")]
        [TestCase("bus_read", "{\"bus\":\"iec\",\"show\":\"text:\\\"READ ERROR\\\"\"}", "bus.read iec --show=\"text:\\\"READ ERROR\\\"\"")]
        [TestCase("bus_trace_dump", "{\"bus\":\"isa\",\"last\":true,\"show\":\"@irqs\"}", "bus.dump isa --last --show=\"@irqs\"")]
        [TestCase("bus_follow", "{\"bus\":\"iec\"}", "bus.follow iec")]
        [TestCase("bus_follow", "{\"bus\":\"iec\",\"after\":3000000000,\"count\":5,\"show\":\"dir:in\",\"timeoutMs\":500,\"json\":true}", "bus.follow iec --after=3000000000 --count=5 --show=\"dir:in\" --timeout=500 --json")]
        [TestCase("bus_filter_fields", "{\"bus\":\"iec\",\"json\":true}", "bus.fields iec --json")]
        [TestCase("bus_filter_save", "{\"bus\":\"iec\",\"name\":\"loads\",\"filter\":\"kind:bytes\\n-command:unlisten\"}", "bus.filter.save iec loads kind:bytes -command:unlisten")]
        [TestCase("bus_filter_save", "{\"bus\":\"iec\",\"name\":\"now\"}", "bus.filter.save iec now")]
        [TestCase("bus_filter_load", "{\"bus\":\"iec\",\"name\":\"loads\"}", "bus.filter.load iec loads")]
        [TestCase("bus_filter_list", "{}", "bus.filter.list")]
        [TestCase("bus_filter_list", "{\"bus\":\"iec\",\"json\":true}", "bus.filter.list iec --json")]
        [TestCase("bus_filter_delete", "{\"bus\":\"iec\",\"name\":\"loads\"}", "bus.filter.delete iec loads")]
        [TestCase("console_wait", "{\"text\":\"login:\"}", "console.wait login:")]
        [TestCase("console_wait", "{\"text\":\"READY >\",\"console\":\"ttya\",\"timeoutMs\":500,\"new\":true,\"command\":\"console.queue A\"}", "console.wait --console=\"ttya\" --timeout=500 --new --run=\"console.queue A\" READY >")]
        [TestCase("bus_stop", "{\"bus\":\"iec\",\"event\":\"error\"}", "bus.stop iec error")]
        [TestCase("bus_stop_list", "{}", "bus.stop.list")]
        [TestCase("bus_stop_clear", "{\"number\":2}", "bus.stop.clear 2")]
        [TestCase("iec_state", "{}", "machine.iec.state")]
        [TestCase("iec_state", "{\"device\":8,\"json\":true}", "machine.iec.state 8 --json")]
        [TestCase("bus_lines", "{\"bus\":\"iec\"}", "bus.lines iec")]
        [TestCase("bus_transfers", "{\"bus\":\"iec\",\"count\":0,\"errors\":true}", "bus.transfers iec 0 --errors")]
        [TestCase("bus_transfers", "{\"bus\":\"iec\",\"show\":\"device:8 -result:ok\",\"json\":true}", "bus.transfers iec --show=\"device:8 -result:ok\" --json")]
        [TestCase("bus_transfer", "{\"bus\":\"iec\",\"number\":4,\"bytes\":true}", "bus.transfer iec 4 --bytes")]
        [TestCase("bus_save", "{\"bus\":\"all\",\"file\":\"my trace.csv\",\"replace\":true}", "bus.save all \"my trace.csv\" --replace")]
        public void EventTools_BuildTheCommandLine(string tool, string arguments, string line)
        {
            List<string> ran = new List<string>();
            McpServer server = ServerRecording(ran);

            CallTool(server, tool, arguments);

            Assert.That(ran, Is.EqualTo(new[] { line }));
        }

        /// <summary>
        /// bus_wait does not run inside the host's marshaller: that holds the machine's lock, and the
        /// machine must run on for the event to come. A command given with it does run inside.
        /// </summary>
        [Test]
        public void Wait_RunsOutsideTheMachinesLock()
        {
            bool locked = false;
            List<string> ran = new List<string>();
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                ran.Add((locked ? "locked " : "free ") + line);
                if (c is IWaitingCommandContext caller)
                {
                    Assert.That(caller.RunCommand("kb.queue A"), Is.Empty);
                }
                return new FakeResult { Success = true };
            });
            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx, action =>
            {
                locked = true;
                action();
                locked = false;
            });

            CallTool(server, "bus_wait", "{\"bus\":\"iec\",\"event\":\"error\"}");

            Assert.That(ran, Is.EqualTo(new[] { "free bus.wait iec error", "locked kb.queue A" }));
        }

        /// <summary>
        /// bus_follow waits for the machine as bus_wait does, so it too runs outside the machine's lock and as a
        /// caller that may wait; bus_read, which answers at once, runs inside.
        /// </summary>
        [Test]
        public void Follow_RunsOutsideTheMachinesLock_AndReadInside()
        {
            bool locked = false;
            List<string> ran = new List<string>();
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                ran.Add((locked ? "locked " : "free ") + (c is IWaitingCommandContext ? "may wait " : "may not wait ") + line);
                return new FakeResult { Success = true };
            });
            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx, action =>
            {
                locked = true;
                action();
                locked = false;
            });

            CallTool(server, "bus_follow", "{\"bus\":\"iec\",\"after\":7}");
            CallTool(server, "bus_read", "{\"bus\":\"iec\",\"after\":7}");

            Assert.That(ran, Is.EqualTo(new[] { "free may wait bus.follow iec --after=7", "locked may not wait bus.read iec --after=7" }));
        }

        /// <summary>A name that is not one plain word never reaches the command line.</summary>
        /// <param name="name">The name given.</param>
        [TestCase("two words")]
        [TestCase("--json")]
        [TestCase("a;b")]
        [TestCase("")]
        public void FilterName_ThatIsNotOneWord_IsRefused(string name)
        {
            List<string> ran = new List<string>();
            McpServer server = ServerRecording(ran);

            Assert.That(CallToolIsError(server, "bus_filter_save", "{\"bus\":\"iec\",\"name\":\"" + name + "\",\"filter\":\"kind:bytes\"}"), Is.True);
            Assert.That(CallToolIsError(server, "bus_filter_load", "{\"bus\":\"iec\",\"name\":\"" + name + "\"}"), Is.True);
            Assert.That(CallToolIsError(server, "bus_filter_delete", "{\"bus\":\"iec\",\"name\":\"" + name + "\"}"), Is.True);
            Assert.That(ran, Is.Empty);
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
