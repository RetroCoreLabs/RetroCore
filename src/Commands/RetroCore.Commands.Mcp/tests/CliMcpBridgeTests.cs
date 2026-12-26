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
    /// <summary>Exercises <see cref="CliMcpBridge"/> over fake dispatcher/context doubles.</summary>
    [TestFixture]
    public sealed class CliMcpBridgeTests
    {
        private static JsonElement Args(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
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

        [Test]
        public void CliRun_CapturesCommandOutput()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                c.Output.WriteLine("you ran: " + line);
                return new FakeResult { Success = true };
            });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            string text = CallTool(server, "cli_run", "{\"command\":\"machine.list\"}");
            Assert.That(text, Is.EqualTo("you ran: machine.list"));
        }

        [Test]
        public void CliRun_DoesNotPolluteOuterContextSink()
        {
            CapturingOutputSink liveSink = new CapturingOutputSink();
            FakeContext ctx = new FakeContext(liveSink);
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                c.Output.WriteLine("captured-only");
                return new FakeResult { Success = true };
            });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);
            CallTool(server, "cli_run", "{\"command\":\"x\"}");

            // The command wrote through the capture context, NOT the live sink.
            Assert.That(liveSink.ToString(), Is.Empty);
        }

        [Test]
        public void CliRun_FailureReportedAsError()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
                new FakeResult { Success = false, ErrorMessage = "bad command", Kind = CommandResultKind.NotFound });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            Assert.That(CallToolIsError(server, "cli_run", "{\"command\":\"nope\"}"), Is.True);
            Assert.That(CallTool(server, "cli_run", "{\"command\":\"nope\"}"), Does.Contain("bad command"));
        }

        [Test]
        public void CliRun_MissingCommandArg_IsError()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => new FakeResult());

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            Assert.That(CallToolIsError(server, "cli_run", "{}"), Is.True);
        }

        [Test]
        public void CliRun_FlagsCommandSetChange_WhenActiveCommandsChange()
        {
            List<ICommandDescriptor> cmds = new List<ICommandDescriptor>
            {
                new FakeDescriptor("machine.list", "List machines"),
            };
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                // Simulate machine.start bringing cpu.* / trace.* online.
                cmds.Add(new FakeDescriptor("cpu.pc", "Show PC"));
                cmds.Add(new FakeDescriptor("trace.on", "Enable tracing"));
                c.Output.WriteLine("machine started");
                return new FakeResult { Success = true };
            }, cmds);

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            string text = CallTool(server, "cli_run", "{\"command\":\"machine.start x\"}");
            Assert.That(text, Does.Contain("machine started"));
            Assert.That(text, Does.Contain("command set changed").IgnoreCase);
            Assert.That(text, Does.Contain("cli_commands"));
        }

        [Test]
        public void CliRun_NoChangeNote_WhenCommandSetStable()
        {
            List<ICommandDescriptor> cmds = new List<ICommandDescriptor>
            {
                new FakeDescriptor("cpu.pc", "Show PC"),
            };
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                c.Output.WriteLine("0x1000");
                return new FakeResult { Success = true };
            }, cmds);

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            string text = CallTool(server, "cli_run", "{\"command\":\"cpu.pc\"}");
            Assert.That(text, Does.Contain("0x1000"));
            Assert.That(text, Does.Not.Contain("command set changed"));
        }

        [Test]
        public void CpuTraceOn_BuildsTraceOnCommand_WithRingAndPc()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            string? ran = null;
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => { ran = line; return new FakeResult { Success = true }; });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            CallTool(server, "cpu_trace_on", "{\"ring\":512,\"pc\":4096}");
            Assert.That(ran, Is.EqualTo("trace.on --ring=512 --pc=0x1000"));
        }

        [Test]
        public void CpuTraceOn_NoArgs_BuildsBareTraceOn()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            string? ran = null;
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => { ran = line; return new FakeResult { Success = true }; });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            CallTool(server, "cpu_trace_on", "{}");
            Assert.That(ran, Is.EqualTo("trace.on"));
        }

        [Test]
        public void CpuTraceOff_BuildsTraceOffCommand()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            string? ran = null;
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => { ran = line; return new FakeResult { Success = true }; });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            CallTool(server, "cpu_trace_off", "{}");
            Assert.That(ran, Is.EqualTo("trace.off"));
        }

        [Test]
        public void CpuTraceFilter_WithPc_SetsFilter_AndNoArg_Clears()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            string? ran = null;
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => { ran = line; return new FakeResult { Success = true }; });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            CallTool(server, "cpu_trace_filter", "{\"pc\":8192}");
            Assert.That(ran, Is.EqualTo("trace.filter 0x2000"));

            CallTool(server, "cpu_trace_filter", "{}");
            Assert.That(ran, Is.EqualTo("trace.filter"));
        }

        [Test]
        public void CpuTraceDump_WithCount_BuildsTraceCommand()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            string? ran = null;
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => { ran = line; return new FakeResult { Success = true }; });

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            CallTool(server, "cpu_trace_dump", "{\"count\":20}");
            Assert.That(ran, Is.EqualTo("trace --count=20"));
        }

        [Test]
        public void CliCommands_ListsAndFilters()
        {
            List<ICommandDescriptor> commands = new List<ICommandDescriptor>
            {
                new FakeDescriptor("machine.list", "List machines"),
                new FakeDescriptor("machine.start", "Start a machine"),
                new FakeDescriptor("cpu.pc", "Show the program counter"),
                new FakeDescriptor("secret", "hidden") { Hidden = true },
            };
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => new FakeResult(), commands);

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            string all = CallTool(server, "cli_commands", "{}");
            Assert.That(all, Does.Contain("machine.list"));
            Assert.That(all, Does.Contain("cpu.pc"));
            Assert.That(all, Does.Not.Contain("secret"), "hidden commands must be excluded");

            string filtered = CallTool(server, "cli_commands", "{\"filter\":\"machine\"}");
            Assert.That(filtered, Does.Contain("machine.list"));
            Assert.That(filtered, Does.Not.Contain("cpu.pc"));
        }

        [Test]
        public void CliCommands_EmitsUsageSignature_AndDetails()
        {
            List<ICommandDescriptor> commands = new List<ICommandDescriptor>
            {
                new FakeDescriptor("trace.on", "Enable tracing")
                {
                    Options = new IOptionDescriptor[]
                    {
                        new FakeOption("ring", "Ring-buffer capacity", isFlag: false),
                        new FakeOption("pc", "PC filter", isFlag: false),
                    },
                },
                new FakeDescriptor("mem.dump", "Dump memory")
                {
                    Parameters = new IParameterDescriptor[] { new FakeParam("addr", "Start address", required: true) },
                    Options = new IOptionDescriptor[] { new FakeOption("count", "Byte count", isFlag: false) },
                    Aliases = new[] { "m", "dm" },
                },
            };
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => new FakeResult(), commands);

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx);

            string usage = CallTool(server, "cli_commands", "{}");
            Assert.That(usage, Does.Contain("trace.on [--ring=VALUE] [--pc=VALUE]"));
            Assert.That(usage, Does.Contain("mem.dump <addr> [--count=VALUE]"));

            string details = CallTool(server, "cli_commands", "{\"details\":true}");
            Assert.That(details, Does.Contain("<addr>"));
            Assert.That(details, Does.Contain("(required)"));
            Assert.That(details, Does.Contain("Byte count"));
            Assert.That(details, Does.Contain("aliases: m, dm"));
        }

        [Test]
        public void CliOutput_OnlyRegisteredWhenReaderSupplied()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) => new FakeResult());

            McpServer withoutReader = new McpServer();
            CliMcpBridge.Register(withoutReader, dispatcher, ctx);
            string list = withoutReader.HandleMessage("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}")!;
            Assert.That(list, Does.Not.Contain("cli_output"));

            McpServer withReader = new McpServer();
            CliMcpBridge.Register(withReader, dispatcher, ctx, marshaller: null,
                outputReader: maxLines => "line-a\nline-b");
            string text = CallTool(withReader, "cli_output", "{\"maxLines\":10}");
            Assert.That(text, Is.EqualTo("line-a\nline-b"));
        }

        [Test]
        public void Marshaller_IsUsedToRunCommand()
        {
            FakeContext ctx = new FakeContext(new CapturingOutputSink());
            FakeDispatcher dispatcher = new FakeDispatcher((line, c) =>
            {
                c.Output.WriteText("ok");
                return new FakeResult { Success = true };
            });

            bool marshalled = false;
            McpThreadMarshaller marshaller = action =>
            {
                marshalled = true;
                action();
            };

            McpServer server = new McpServer();
            CliMcpBridge.Register(server, dispatcher, ctx, marshaller);
            CallTool(server, "cli_run", "{\"command\":\"x\"}");

            Assert.That(marshalled, Is.True, "command must run through the supplied marshaller");
        }
    }
}
