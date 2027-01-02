//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Mcp.Protocol;

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// Turns an <see cref="ICommandDispatcher"/> command surface into MCP tools
    /// so an LLM can drive the same commands a human types at the prompt:
    /// <c>cli_run</c> (run any command, capture output), <c>cli_commands</c>
    /// (enumerate the active commands), and — when the host supplies an
    /// <see cref="McpOutputReader"/> — <c>cli_output</c> (read recent
    /// scrollback).
    /// </summary>
    /// <remarks>
    /// Commands run through a context wrapper whose output sink is a
    /// <see cref="CapturingOutputSink"/>, so the LLM's command output is
    /// captured for the tool reply without polluting the interactive
    /// scrollback. When the host supplies an <see cref="McpThreadMarshaller"/>,
    /// every command runs on the host's machine thread, so MCP calls (arriving
    /// on a socket thread) never race the per-frame machine tick.
    /// </remarks>
    public sealed class CliMcpBridge
    {
        // The 'show' argument of the tools that give recorded events.
        private const string ShowArgument = "\"show\":{\"type\":\"string\",\"description\":\"Give only what this filter shows, in the bus's filter words (bus_filter_fields), e.g. 'kind:bytes -command:unlisten', or '@name' of a saved filter. What is recorded stays as it is.\"}";

        private readonly ICommandDispatcher _dispatcher;
        private readonly ICommandContext _context;
        private readonly McpThreadMarshaller? _marshaller;
        private readonly McpOutputReader? _outputReader;

        /// <summary>Construct a bridge over a dispatcher + context.</summary>
        /// <param name="dispatcher">The command dispatcher to expose.</param>
        /// <param name="context">The live command context (host, services, state).</param>
        /// <param name="marshaller">
        /// Optional marshaller running each command on the host thread. When
        /// null, commands run inline on the calling (socket) thread.
        /// </param>
        /// <param name="outputReader">
        /// Optional reader for recent scrollback. When null, the
        /// <c>cli_output</c> tool is not registered.
        /// </param>
        public CliMcpBridge(
            ICommandDispatcher dispatcher,
            ICommandContext context,
            McpThreadMarshaller? marshaller = null,
            McpOutputReader? outputReader = null)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _marshaller = marshaller;
            _outputReader = outputReader;
        }

        /// <summary>Convenience: construct a bridge and register its tools on a server.</summary>
        /// <param name="server">The MCP server to register tools on.</param>
        /// <param name="dispatcher">The command dispatcher to expose.</param>
        /// <param name="context">The live command context.</param>
        /// <param name="marshaller">Optional host-thread marshaller.</param>
        /// <param name="outputReader">Optional scrollback reader.</param>
        /// <returns>The constructed bridge.</returns>
        public static CliMcpBridge Register(
            McpServer server,
            ICommandDispatcher dispatcher,
            ICommandContext context,
            McpThreadMarshaller? marshaller = null,
            McpOutputReader? outputReader = null)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));
            CliMcpBridge bridge = new CliMcpBridge(dispatcher, context, marshaller, outputReader);
            bridge.RegisterTools(server);
            return bridge;
        }

        /// <summary>Register all available bridge tools on the given server.</summary>
        /// <param name="server">The MCP server to register tools on.</param>
        public void RegisterTools(McpServer server)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            server.AddTool(new McpTool(
                "cli_run",
                "Run a single CLI command line (e.g. 'machine.start dragon32', 'cpu.pc', 'trace.on --ring 256') and return its captured text output — the same command surface a human uses at the cli> prompt. Discover available commands and their parameters first with cli_commands (use details=true for full argument/option descriptions). Some commands (e.g. machine.start) change which commands are available; cli_run appends a note when that happens so you can re-run cli_commands.",
                "{\"type\":\"object\",\"properties\":{\"command\":{\"type\":\"string\",\"description\":\"The full command line to run, including any <positional> args and --options.\"}},\"required\":[\"command\"]}",
                RunCommand));

            server.AddTool(new McpTool(
                "cli_commands",
                "Discover the available CLI commands. Each line is a usage signature — 'path <required> [optional] [--option=VALUE] [--flag]  —  description'. Pass details=true to also get each parameter/option's description, which are required, aliases, and detailed help. Optionally filter by a substring of the command path. Use this to learn how to call cli_run.",
                "{\"type\":\"object\",\"properties\":{\"filter\":{\"type\":\"string\",\"description\":\"Optional case-insensitive substring to filter command paths (e.g. 'trace', 'cpu', 'machine').\"},\"details\":{\"type\":\"boolean\",\"description\":\"Include per-parameter/option descriptions, required flags, aliases, and detailed help.\"}}}",
                ListCommands));

            // First-class CPU execution-tracing tools. These wrap the built-in
            // 'trace.*' CLI commands (DebugCommandModule) through the same
            // dispatcher + capture path as cli_run, so an LLM can drive tracing
            // directly without having to know the command syntax.
            server.AddTool(new McpTool(
                "cpu_trace_on",
                "Enable CPU execution tracing and (re-)allocate the trace ring buffer. Optionally restrict tracing to a single PC. Wraps the 'trace.on' CLI command.",
                "{\"type\":\"object\",\"properties\":{\"ring\":{\"type\":\"integer\",\"description\":\"Ring-buffer capacity (entries). 0 disables the ring; omit for the default (1024).\"},\"pc\":{\"type\":\"integer\",\"description\":\"Trace only the instruction fetched at this PC. Omit to clear the filter.\"}}}",
                TraceOn));

            server.AddTool(new McpTool(
                "cpu_trace_off",
                "Disable CPU execution tracing. Wraps the 'trace.off' CLI command.",
                "{\"type\":\"object\",\"properties\":{}}",
                TraceOff));

            server.AddTool(new McpTool(
                "cpu_trace_filter",
                "Set the single-PC trace filter (trace only that PC), or clear it when 'pc' is omitted. Leaves the enabled state and the ring untouched. Wraps the 'trace.filter' CLI command.",
                "{\"type\":\"object\",\"properties\":{\"pc\":{\"type\":\"integer\",\"description\":\"PC to trace exclusively. Omit to clear the filter.\"}}}",
                TraceFilter));

            server.AddTool(new McpTool(
                "cpu_trace_dump",
                "Dump the CPU trace ring buffer — the last N retired instructions, oldest first. Wraps the 'trace' CLI command.",
                "{\"type\":\"object\",\"properties\":{\"count\":{\"type\":\"integer\",\"description\":\"Max entries to show (default: all retained).\"}}}",
                TraceDump));

            // First-class bus-trace tools. Like the CPU trace tools they build a 'bus.*' command
            // line (BusCommandModule) and run it through the same dispatcher and capture path, so
            // the MCP drives the very switch and filter the CLI and the bus activity window use.
            server.AddTool(new McpTool(
                "bus_list",
                "List the attached machine's buses as a tree (each bus under the bus it hangs off, its name moved in two spaces a step): id, name, kind, and for each bus that can record (the ISA bus first), whether its trace is on, records kept, events lost, size, what it does when full and its filter. Wraps the 'bus.list' CLI command.",
                "{\"type\":\"object\",\"properties\":{}}",
                BusList));

            server.AddTool(new McpTool(
                "bus_trace_on",
                "Switch a bus's trace on. Optionally set its recording filter first (what is recorded, not just shown), its size and what it does when full. Wraps 'bus.filter' and 'bus.trace on'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"Bus id as bus_list shows it, e.g. 'isa'.\"},\"filter\":{\"type\":\"string\",\"description\":\"Optional filter terms, e.g. 'card:2 kind:io,irq'. ISA knows card:<slot, card id or part of its name>, port:<hex port or range>, kind:io,in,out,irq,dma. Memory knows addr:<hex address or range>, kind:read,write,fetch,in,out,io,dma, space:<space name>. IDE knows reg:<register name, control, or 0-8>, kind:read,write,data,command, drive:0,1. SCSI knows kind:control,data,command, phase:data-out,data-in,command,status,msg-out,msg-in, target:0-7. IEC knows kind:lines,bytes,fastload, line:atn,clk,data,srq,reset. Econet knows station:<0-255>, port:<hex>. A minus sign in front takes those events away ('-kind:irq'); bus_filter_fields lists every word of a bus. Omit to keep the current filter.\"},\"ring\":{\"type\":\"integer\",\"description\":\"Records to keep (default 65536). A new size forgets what was kept.\"},\"mode\":{\"type\":\"string\",\"enum\":[\"first\",\"newest\"],\"description\":\"When full: keep the first records, or drop the oldest and keep the newest. Omit to leave it; at the start it is 'first', on the IEC bus 'newest'.\"}},\"required\":[\"bus\"]}",
                BusTraceOn));

            server.AddTool(new McpTool(
                "bus_trace_off",
                "Switch a bus's trace off; what it recorded stays for bus_trace_dump. Wraps 'bus.trace off'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"Bus id, e.g. 'isa'.\"}},\"required\":[\"bus\"]}",
                BusTraceOff));

            server.AddTool(new McpTool(
                "bus_trace_filter",
                "Replace what a bus's trace records. Terms are separated by spaces and all must match; values in a term by commas, any may match. An empty or missing filter records everything. A minus sign in front of a term takes those events away ('-port:60,64 -kind:irq'). bus_filter_fields lists every word a bus knows and reads the filter back. Wraps 'bus.filter'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"Bus id, e.g. 'isa'.\"},\"filter\":{\"type\":\"string\",\"description\":\"Filter terms, e.g. 'port:3F8-3FF kind:out'. Omit or leave empty to record everything.\"}},\"required\":[\"bus\"]}",
                BusTraceFilter));

            server.AddTool(new McpTool(
                "bus_trace_dump",
                "Read what a bus's trace kept, oldest first, decoded into words: record number, time in CPU cycles, slot and card, and the event. bus 'all' merges every bus of the machine, and the CPU trace (cpu_trace_on) as bus 'cpu', into one list by record number (one counter numbers the records of all buses and the CPU trace), each line naming its bus. A marker from bus_trace_mark reads 'mark: text'. 'since' starts at a record number; 'raw' prints the stored fields instead of words; 'show' prints only what a filter shows and changes nothing in what is recorded. Wraps 'bus.dump'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"Bus id, e.g. 'isa', or 'all' for every bus merged by record number.\"},\"count\":{\"type\":\"integer\",\"description\":\"How many records (default 100, 0 = all).\"},\"last\":{\"type\":\"boolean\",\"description\":\"True for the last N records instead of the first N.\"},\"since\":{\"type\":\"integer\",\"description\":\"Only records with this record number or a later one.\"},\"raw\":{\"type\":\"boolean\",\"description\":\"True for each record's stored fields (kind, address, value, member) instead of words.\"}," + ShowArgument + "},\"required\":[\"bus\"]}",
                BusTraceDump));

            server.AddTool(new McpTool(
                "bus_trace_clear",
                "Forget what a bus's trace recorded (or every bus's when 'bus' is omitted). The trace stays on or off as it was. Wraps 'bus.clear'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"Bus id, e.g. 'isa'; omit for every bus.\"}}}",
                BusTraceClear));

            server.AddTool(new McpTool(
                "bus_trace_mark",
                "Put a marker on every bus whose trace is on, to line the trace up with a step (for example 'login prompt seen'). The marker takes one record number, so it sits in order among every bus's records; bus_trace_dump shows it as 'mark: text'. Refused when no bus trace is on. Wraps 'bus.mark'.",
                "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\",\"description\":\"What the marker says.\"}},\"required\":[\"text\"]}",
                BusTraceMark));

            RegisterBusEventTools(server);

            if (_outputReader != null)
            {
                server.AddTool(new McpTool(
                    "cli_output",
                    "Read the most recent CLI scrollback / machine output (newest last). Use after cli_run, or to observe a running machine.",
                    "{\"type\":\"object\",\"properties\":{\"maxLines\":{\"type\":\"integer\",\"description\":\"Maximum number of trailing lines to return (default 50).\"}}}",
                    ReadOutput));
            }
        }

        // ── Tool handlers ─────────────────────────────────────────────────

        private McpToolResult RunCommand(JsonElement arguments)
        {
            string command = GetString(arguments, "command");
            if (string.IsNullOrWhiteSpace(command))
                return McpToolResult.Error("The 'command' argument is required and must be a non-empty string.");
            return RunCommandLine(command);
        }

        /// <summary>
        /// Run a single CLI command line through the dispatcher with output
        /// captured for the MCP reply. Shared by <c>cli_run</c> and the
        /// first-class convenience tools (which build a command line from
        /// their structured arguments).
        /// </summary>
        /// <param name="command">The full command line to dispatch.</param>
        /// <returns>The captured output, or an error result on failure.</returns>
        private McpToolResult RunCommandLine(string command)
        {
            CapturingOutputSink capture = new CapturingOutputSink();
            CaptureContext runCtx = new CaptureContext(_context, capture);

            ICommandResult? result = null;
            int before = -1;
            int after = -1;
            RunOnHost(() =>
            {
                // Snapshot the active-command count around the invocation so we can
                // tell the LLM when a command changed which commands are available.
                before = CountActiveCommands();
                result = _dispatcher.InvokeText(command, runCtx);
                after = CountActiveCommands();
            });

            string output = capture.ToString();
            return ResultOf(result, output, capture.HadError, before, after);
        }

        // Runs a command that waits for the running machine, on this thread and without the machine's
        // lock: the command takes the lock itself for the moments it needs it.
        private McpToolResult RunWaitingCommandLine(string command)
        {
            CapturingOutputSink capture = new CapturingOutputSink();
            ICommandResult result = _dispatcher.InvokeText(command, new WaitingContext(this, _context, capture));
            return ResultOf(result, capture.ToString(), capture.HadError, -1, -1);
        }

        private static McpToolResult ResultOf(ICommandResult? result, string output, bool hadError, int before, int after)
        {
            bool failed = (result != null && !result.Success) || hadError;

            if (failed)
            {
                string error = result?.ErrorMessage ?? string.Empty;
                StringBuilder sb = new StringBuilder();
                if (output.Length > 0) sb.Append(output);
                if (error.Length > 0)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(error);
                }
                if (sb.Length == 0) sb.Append("Command failed.");
                return McpToolResult.Error(sb.ToString());
            }

            string body = output.Length > 0 ? output : "(command succeeded, no output)";
            // If the command activated/deactivated commands (e.g. machine.start
            // brings cpu.* / trace.* online), tell the LLM to re-discover. MCP's
            // list_changed only covers the MCP TOOL list, not the cli_run command
            // surface, so this inline nudge is the equivalent for that layer.
            if (before >= 0 && after >= 0 && before != after)
            {
                body += "\n\n[note] The available command set changed ("
                    + before.ToString(CultureInfo.InvariantCulture) + " -> "
                    + after.ToString(CultureInfo.InvariantCulture)
                    + " commands). Run cli_commands to see the current commands.";
            }
            return McpToolResult.Ok(body);
        }

        /// <summary>Count the commands currently active for the live context (gates / attachment state applied).</summary>
        private int CountActiveCommands()
        {
            IReadOnlyList<ICommandDescriptor>? cmds = _dispatcher.GetActiveCommands(_context);
            return cmds != null ? cmds.Count : 0;
        }

        // ── CPU-tracing tool handlers (build a 'trace.*' command line) ─────

        private McpToolResult TraceOn(JsonElement arguments)
        {
            StringBuilder cmd = new StringBuilder("trace.on");
            int? ring = GetOptionalIntOrNull(arguments, "ring");
            if (ring.HasValue) cmd.Append(" --ring=").Append(ring.Value.ToString(CultureInfo.InvariantCulture));
            string? pc = GetOptionalAddrToken(arguments, "pc");
            if (pc != null) cmd.Append(" --pc=").Append(pc);
            return RunCommandLine(cmd.ToString());
        }

        private McpToolResult TraceOff(JsonElement arguments) => RunCommandLine("trace.off");

        private McpToolResult TraceFilter(JsonElement arguments)
        {
            string? pc = GetOptionalAddrToken(arguments, "pc");
            return RunCommandLine(pc != null ? "trace.filter " + pc : "trace.filter");
        }

        private McpToolResult TraceDump(JsonElement arguments)
        {
            int? count = GetOptionalIntOrNull(arguments, "count");
            return RunCommandLine(count.HasValue ? "trace --count=" + count.Value.ToString(CultureInfo.InvariantCulture) : "trace");
        }

        // ── Bus-trace tool handlers (build a 'bus.*' command line) ─────────

        private McpToolResult BusList(JsonElement arguments) => RunCommandLine("bus.list");

        private McpToolResult BusTraceOn(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;

            // The filter goes first, so the trace never records a moment with the old one.
            string? filter = GetOptionalString(arguments, "filter");
            string filterOutput = string.Empty;
            if (filter != null)
            {
                McpToolResult set = RunCommandLine("bus.filter " + bus + " " + filter.Trim());
                if (set.IsError) return set;
                filterOutput = set.Text;
            }

            StringBuilder cmd = new StringBuilder("bus.trace on ").Append(bus);
            int? ring = GetOptionalIntOrNull(arguments, "ring");
            if (ring.HasValue) cmd.Append(" --ring=").Append(ring.Value.ToString(CultureInfo.InvariantCulture));
            string? mode = GetOptionalString(arguments, "mode");
            if (!string.IsNullOrWhiteSpace(mode)) cmd.Append(" --mode=").Append(mode!.Trim());
            McpToolResult on = RunCommandLine(cmd.ToString());
            if (on.IsError || filterOutput.Length == 0) return on;
            return McpToolResult.Ok(filterOutput + "\n" + on.Text);
        }

        private McpToolResult BusTraceOff(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            return bus == null ? refused : RunCommandLine("bus.trace off " + bus);
        }

        private McpToolResult BusTraceFilter(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            string? filter = GetOptionalString(arguments, "filter");
            return RunCommandLine(string.IsNullOrWhiteSpace(filter) ? "bus.filter " + bus : "bus.filter " + bus + " " + filter!.Trim());
        }

        private McpToolResult BusTraceDump(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            StringBuilder cmd = new StringBuilder("bus.dump ").Append(bus);
            int? count = GetOptionalIntOrNull(arguments, "count");
            if (count.HasValue) cmd.Append(' ').Append(count.Value.ToString(CultureInfo.InvariantCulture));
            if (GetOptionalBool(arguments, "last")) cmd.Append(" --last");
            long? since = GetOptionalLongOrNull(arguments, "since");
            if (since.HasValue) cmd.Append(" --since=").Append(since.Value.ToString(CultureInfo.InvariantCulture));
            if (GetOptionalBool(arguments, "raw")) cmd.Append(" --raw");
            AppendShow(cmd, arguments);
            return RunCommandLine(cmd.ToString());
        }

        private McpToolResult BusTraceClear(JsonElement arguments)
        {
            string? bus = GetOptionalString(arguments, "bus");
            return RunCommandLine(string.IsNullOrWhiteSpace(bus) ? "bus.clear" : "bus.clear " + bus!.Trim());
        }

        private McpToolResult BusTraceMark(JsonElement arguments)
        {
            string? text = GetOptionalString(arguments, "text");
            if (string.IsNullOrWhiteSpace(text))
            {
                return McpToolResult.Error("bus_trace_mark needs 'text', what the marker says.");
            }
            // One line: a line break would end the command and start another.
            string words = text!.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return RunCommandLine("bus.mark " + words);
        }

        // The required 'bus' argument as one command-line word, or the error to hand back.
        private static string? GetBusToken(JsonElement arguments, out McpToolResult refused)
        {
            refused = default;
            string? bus = GetOptionalString(arguments, "bus");
            if (string.IsNullOrWhiteSpace(bus))
            {
                refused = McpToolResult.Error("The 'bus' argument is required: a bus id as bus_list shows it, e.g. 'isa'.");
                return null;
            }
            string trimmed = bus!.Trim();
            if (trimmed.IndexOf(' ') >= 0)
            {
                refused = McpToolResult.Error("The 'bus' argument is one word, a bus id as bus_list shows it (e.g. 'isa'), not '" + trimmed + "'.");
                return null;
            }
            return trimmed;
        }

        // ── Following a bus: what a running bus does, as it does it ─────────

        private void RegisterBusEventTools(McpServer server)
        {
            const string busArgument = "\"bus\":{\"type\":\"string\",\"description\":\"Bus id as bus_list shows it, e.g. 'iec'.\"}";
            const string jsonArgument = "\"json\":{\"type\":\"boolean\",\"description\":\"True to answer in JSON.\"}";
            const string eventArgument = "\"event\":{\"type\":\"string\",\"description\":\"The event; all words given must fit. IEC: transfer-end, error, device:<0-30>, channel:<0-15>, dir:in,out (in = to the computer), command:listen,unlisten,talk,untalk,open,close,secondary, byte:<hex>, text:\\\"READ ERROR\\\", line:atn,clk,data,srq,reset. Any other bus: its filter words, as bus_filter_fields lists them, a minus sign in front to leave events out (ISA: kind:irq irq:5), and text:\\\"words in a record\\\". Example: error device:8\"}";

            server.AddTool(new McpTool(
                "bus_read",
                "Read what a bus recorded after a record you know, to follow it: give 'after' the number of the last record you read. bus 'all' reads every bus and the CPU trace in order. 'show' gives only what a filter shows. It answers at once; bus_follow waits for what comes next. Wraps 'bus.read'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"after\":{\"type\":\"integer\",\"description\":\"Only records with a higher number than this.\"},\"count\":{\"type\":\"integer\",\"description\":\"The most records to give (default 200).\"}," + ShowArgument + "," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusRead));

            server.AddTool(new McpTool(
                "bus_follow",
                "Stream a bus's events while the machine runs: gives the records after 'after'; when there is none yet, the call waits until one comes or the time is up, then answers. Call it again and again with the 'after' of the last answer to get the events as they come. Without 'after' it starts behind the newest record, so only what happens from now on comes. 'show' gives only what a filter shows and only such an event ends the wait. The bus's trace must be on (bus_trace_on). With json the answer is {clockHz, after, records:[{record, cycles, seconds, bus, text}]}. Wraps 'bus.follow'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"after\":{\"type\":\"integer\",\"description\":\"Only records with a higher number than this; omit to start behind the newest record.\"},\"count\":{\"type\":\"integer\",\"description\":\"The most records to give (default 200).\"}," + ShowArgument + ",\"timeoutMs\":{\"type\":\"integer\",\"description\":\"The longest time to wait for something new, in milliseconds of real time (default 10000, most 600000, 0 does not wait).\"}," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusFollow));

            server.AddTool(new McpTool(
                "bus_filter_fields",
                "Read a bus's filter and what it can be filtered on: the filter its trace records with now, every filter word of the bus with its values, and the filters saved for this kind of bus. The same words go to bus_trace_filter (what is recorded) and to 'show' of bus_trace_dump, bus_read and bus_follow (what is given). With json: {bus, kind, tracing, filter, fields:[{key, otherKeys, description, form, values or lowest and highest}], saved:[{name, filter}]}. Wraps 'bus.fields'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + "," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusFilterFields));

            server.AddTool(new McpTool(
                "bus_filter_save",
                "Save a filter under a name, for the kind of bus named (every IEC bus of every machine); the bus monitor window shows the same saved filters. Without 'filter' the filter the bus records with now is saved. Wraps 'bus.filter.save'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"name\":{\"type\":\"string\",\"description\":\"The name: letters, digits, - and _.\"},\"filter\":{\"type\":\"string\",\"description\":\"The filter, e.g. 'kind:bytes -command:unlisten'. Omit to save the filter the bus records with.\"}},\"required\":[\"bus\",\"name\"]}",
                BusFilterSave));

            server.AddTool(new McpTool(
                "bus_filter_load",
                "Record with a saved filter: the same as bus_trace_filter with the saved terms. To only show through a saved filter, give '@name' as 'show'. Wraps 'bus.filter.load'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"name\":{\"type\":\"string\",\"description\":\"The name the filter was saved under.\"}},\"required\":[\"bus\",\"name\"]}",
                BusFilterLoad));

            server.AddTool(new McpTool(
                "bus_filter_list",
                "List the saved filters: kind of bus, name, filter. Give 'bus' for only those of its kind. Wraps 'bus.filter.list'.",
                "{\"type\":\"object\",\"properties\":{\"bus\":{\"type\":\"string\",\"description\":\"A bus id; omit for the filters of every kind of bus.\"}," + jsonArgument + "}}",
                BusFilterList));

            server.AddTool(new McpTool(
                "bus_filter_delete",
                "Take a saved filter away. Wraps 'bus.filter.delete'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"name\":{\"type\":\"string\",\"description\":\"The name the filter was saved under.\"}},\"required\":[\"bus\",\"name\"]}",
                BusFilterDelete));

            server.AddTool(new McpTool(
                "bus_wait",
                "Wait until something happens on a bus; the machine runs on meanwhile and the call answers when the event comes or the time is up. Give 'command' to run a command line once the waiting has begun (for example typing a LOAD at the machine), so the event cannot be missed. The bus's trace must be on (bus_trace_on). Wraps 'bus.wait'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + "," + eventArgument + ",\"timeoutMs\":{\"type\":\"integer\",\"description\":\"The longest time to wait, in milliseconds of real time (default 10000, most 600000).\"},\"command\":{\"type\":\"string\",\"description\":\"A command line to run once the waiting has begun.\"}," + jsonArgument + "},\"required\":[\"bus\",\"event\"]}",
                BusWait));

            server.AddTool(new McpTool(
                "console_wait",
                "Wait until a machine console prints a text, such as a login prompt; the machine runs on meanwhile and the call answers when the text comes or the time is up, then with the end of what was printed. Give 'command' to run a command line once the waiting has begun (for example console.queue, to type the line that is answered), so the answer cannot be missed. Wraps 'console.wait'.",
                "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\",\"description\":\"The text to wait for; upper and lower case count as the same.\"},\"console\":{\"type\":\"string\",\"description\":\"A name from console.list; omit for the machine's main console.\"},\"timeoutMs\":{\"type\":\"integer\",\"description\":\"The longest time to wait, in milliseconds of real time (default 60000, most 600000).\"},\"new\":{\"type\":\"boolean\",\"description\":\"True to count only what is printed from now on; else text printed before counts too.\"},\"command\":{\"type\":\"string\",\"description\":\"A command line to run once the waiting has begun.\"}},\"required\":[\"text\"]}",
                ConsoleWait));

            server.AddTool(new McpTool(
                "bus_stop",
                "Stop the machine each time something happens on a bus, as a breakpoint does; the machine is paused and the reason says what came. The bus's trace must be on. Wraps 'bus.stop'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + "," + eventArgument + "},\"required\":[\"bus\",\"event\"]}",
                BusStop));

            server.AddTool(new McpTool(
                "bus_stop_list",
                "List the bus events that stop the machine, how often each came, and why one cannot come now. Wraps 'bus.stop.list'.",
                "{\"type\":\"object\",\"properties\":{" + jsonArgument + "}}",
                arguments => RunCommandLine("bus.stop.list" + JsonFlag(arguments))));

            server.AddTool(new McpTool(
                "bus_stop_clear",
                "Take away one bus event that stops the machine, or all when 'number' is omitted. Wraps 'bus.stop.clear'.",
                "{\"type\":\"object\",\"properties\":{\"number\":{\"type\":\"integer\",\"description\":\"The number bus_stop_list shows.\"}}}",
                BusStopClear));

            server.AddTool(new McpTool(
                "bus_lines",
                "Show the lines of a bus now: low or high, and which device holds a low one. Works with the trace off. The IEC bus has it. Wraps 'bus.lines'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + "," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusLines));

            server.AddTool(new McpTool(
                "iec_state",
                "Show each device on a Commodore machine's serial bus as it is now: its disk, and for a drive with its real ROM the track and side of the head, the motor and the lights. Wraps 'machine.iec.state'.",
                "{\"type\":\"object\",\"properties\":{\"device\":{\"type\":\"integer\",\"description\":\"Only this device number; omit for all.\"}," + jsonArgument + "}}",
                IecState));

            server.AddTool(new McpTool(
                "bus_transfers",
                "List what a bus did in the words of its user, the newest last: LOAD, SAVE, directory, disk command, status, print, each with result, bytes and how long it took. The bus's trace must have been on. The IEC bus has it. Start here when a LOAD or SAVE goes wrong. 'show' gives only the transfers a filter shows, in words that are the same on every bus. Wraps 'bus.transfers'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"count\":{\"type\":\"integer\",\"description\":\"How many of the newest (default 20, 0 = all).\"},\"errors\":{\"type\":\"boolean\",\"description\":\"True for those that went wrong only.\"},\"show\":{\"type\":\"string\",\"description\":\"Give only the transfers this filter shows, e.g. 'device:8 -result:ok'. Words: device:, channel:, result:ok,failed,note,going, bytes:, block:, text:\\\"words\\\"; a minus sign in front hides; '@name' is a saved filter for transfers.\"}," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusTransfers));

            server.AddTool(new McpTool(
                "bus_transfer",
                "Show one transfer with its steps, and with 'bytes' its data. Wraps 'bus.transfer'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"number\":{\"type\":\"integer\",\"description\":\"The number bus_transfers shows; omit for the newest.\"},\"bytes\":{\"type\":\"boolean\",\"description\":\"True to give the data bytes too.\"}," + jsonArgument + "},\"required\":[\"bus\"]}",
                BusTransfer));

            server.AddTool(new McpTool(
                "bus_save",
                "Save what a bus recorded, or 'all', to a file on the machine RetroCore runs on. The form follows the file name (.csv, .json, else text) or 'format'. Wraps 'bus.save'.",
                "{\"type\":\"object\",\"properties\":{" + busArgument + ",\"file\":{\"type\":\"string\",\"description\":\"The file to write.\"},\"format\":{\"type\":\"string\",\"enum\":[\"text\",\"csv\",\"json\"]},\"transfers\":{\"type\":\"boolean\",\"description\":\"True to save the transfers with steps and bytes, not the records.\"},\"replace\":{\"type\":\"boolean\",\"description\":\"True to write over a file that is there.\"}},\"required\":[\"bus\",\"file\"]}",
                BusSave));
        }

        private McpToolResult IecState(JsonElement arguments)
        {
            int? device = GetOptionalIntOrNull(arguments, "device");
            return RunCommandLine("machine.iec.state"
                + (device.HasValue ? " " + device.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + JsonFlag(arguments));
        }

        private McpToolResult BusRead(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            StringBuilder cmd = new StringBuilder("bus.read ").Append(bus);
            long? after = GetOptionalLongOrNull(arguments, "after");
            if (after.HasValue) cmd.Append(" --after=").Append(after.Value.ToString(CultureInfo.InvariantCulture));
            int? count = GetOptionalIntOrNull(arguments, "count");
            if (count.HasValue) cmd.Append(" --count=").Append(count.Value.ToString(CultureInfo.InvariantCulture));
            AppendShow(cmd, arguments);
            return RunCommandLine(cmd.Append(JsonFlag(arguments)).ToString());
        }

        // Waits for the machine like bus_wait, so it runs outside the machine's lock.
        private McpToolResult BusFollow(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            StringBuilder cmd = new StringBuilder("bus.follow ").Append(bus);
            long? after = GetOptionalLongOrNull(arguments, "after");
            if (after.HasValue) cmd.Append(" --after=").Append(after.Value.ToString(CultureInfo.InvariantCulture));
            int? count = GetOptionalIntOrNull(arguments, "count");
            if (count.HasValue) cmd.Append(" --count=").Append(count.Value.ToString(CultureInfo.InvariantCulture));
            AppendShow(cmd, arguments);
            int? timeout = GetOptionalIntOrNull(arguments, "timeoutMs");
            if (timeout.HasValue) cmd.Append(" --timeout=").Append(timeout.Value.ToString(CultureInfo.InvariantCulture));
            return RunWaitingCommandLine(cmd.Append(JsonFlag(arguments)).ToString());
        }

        private McpToolResult BusFilterFields(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            return bus == null ? refused : RunCommandLine("bus.fields " + bus + JsonFlag(arguments));
        }

        private McpToolResult BusFilterSave(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            string? name = GetFilterName(arguments, "bus_filter_save", out refused);
            if (name == null) return refused;
            string? filter = GetOptionalString(arguments, "filter");
            return RunCommandLine("bus.filter.save " + bus + " " + name
                + (string.IsNullOrWhiteSpace(filter) ? string.Empty : " " + CommandLineText.OneLine(filter!)));
        }

        private McpToolResult BusFilterLoad(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            string? name = GetFilterName(arguments, "bus_filter_load", out refused);
            return name == null ? refused : RunCommandLine("bus.filter.load " + bus + " " + name);
        }

        private McpToolResult BusFilterList(JsonElement arguments)
        {
            string? given = GetOptionalString(arguments, "bus");
            if (string.IsNullOrWhiteSpace(given))
            {
                return RunCommandLine("bus.filter.list" + JsonFlag(arguments));
            }
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            return bus == null ? refused : RunCommandLine("bus.filter.list " + bus + JsonFlag(arguments));
        }

        private McpToolResult BusFilterDelete(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            string? name = GetFilterName(arguments, "bus_filter_delete", out refused);
            return name == null ? refused : RunCommandLine("bus.filter.delete " + bus + " " + name);
        }

        // The 'name' of a saved filter: one word, so it cannot carry an option or a second command.
        private static string? GetFilterName(JsonElement arguments, string tool, out McpToolResult refused)
        {
            refused = default!;
            string name = (GetOptionalString(arguments, "name") ?? string.Empty).Trim();
            bool good = name.Length > 0;
            for (int i = 0; good && i < name.Length; i++)
            {
                char c = name[i];
                good = char.IsLetterOrDigit(c) || c == '-' || c == '_';
            }
            if (!good || name[0] == '-')
            {
                refused = McpToolResult.Error(tool + " needs 'name': letters, digits, - and _, starting with a letter or digit.");
                return null;
            }
            return name;
        }

        // Adds --show="..." when the tool was given 'show'.
        private static void AppendShow(StringBuilder cmd, JsonElement arguments)
        {
            string? show = GetOptionalString(arguments, "show");
            if (!string.IsNullOrWhiteSpace(show))
            {
                cmd.Append(" --show=").Append(CommandLineText.Quote(show!));
            }
        }

        private McpToolResult BusWait(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            StringBuilder cmd = new StringBuilder("bus.wait");
            int? timeout = GetOptionalIntOrNull(arguments, "timeoutMs");
            if (timeout.HasValue) cmd.Append(" --timeout=").Append(timeout.Value.ToString(CultureInfo.InvariantCulture));
            string? command = GetOptionalString(arguments, "command");
            if (!string.IsNullOrWhiteSpace(command)) cmd.Append(" --run=").Append(CommandLineText.Quote(command!));
            cmd.Append(JsonFlag(arguments)).Append(' ').Append(bus).Append(' ').Append(CommandLineText.OneLine(GetString(arguments, "event")));
            return RunWaitingCommandLine(cmd.ToString());
        }

        private McpToolResult ConsoleWait(JsonElement arguments)
        {
            string text = CommandLineText.OneLine(GetString(arguments, "text"));
            if (string.IsNullOrWhiteSpace(text)) return McpToolResult.Error("console_wait needs 'text', the text to wait for.");
            StringBuilder cmd = new StringBuilder("console.wait");
            string? console = GetOptionalString(arguments, "console");
            if (!string.IsNullOrWhiteSpace(console)) cmd.Append(" --console=").Append(CommandLineText.Quote(console!));
            int? timeout = GetOptionalIntOrNull(arguments, "timeoutMs");
            if (timeout.HasValue) cmd.Append(" --timeout=").Append(timeout.Value.ToString(CultureInfo.InvariantCulture));
            if (GetOptionalBool(arguments, "new")) cmd.Append(" --new");
            string? command = GetOptionalString(arguments, "command");
            if (!string.IsNullOrWhiteSpace(command)) cmd.Append(" --run=").Append(CommandLineText.Quote(command!));
            return RunWaitingCommandLine(cmd.Append(' ').Append(text).ToString());
        }

        private McpToolResult BusStop(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            return bus == null ? refused : RunCommandLine("bus.stop " + bus + " " + CommandLineText.OneLine(GetString(arguments, "event")));
        }

        private McpToolResult BusStopClear(JsonElement arguments)
        {
            int? number = GetOptionalIntOrNull(arguments, "number");
            return RunCommandLine(number.HasValue ? "bus.stop.clear " + number.Value.ToString(CultureInfo.InvariantCulture) : "bus.stop.clear");
        }

        private McpToolResult BusLines(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            return bus == null ? refused : RunCommandLine("bus.lines " + bus + JsonFlag(arguments));
        }

        private McpToolResult BusTransfers(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            int? count = GetOptionalIntOrNull(arguments, "count");
            StringBuilder cmd = new StringBuilder("bus.transfers ").Append(bus);
            if (count.HasValue) cmd.Append(' ').Append(count.Value.ToString(CultureInfo.InvariantCulture));
            if (GetOptionalBool(arguments, "errors")) cmd.Append(" --errors");
            AppendShow(cmd, arguments);
            return RunCommandLine(cmd.Append(JsonFlag(arguments)).ToString());
        }

        private McpToolResult BusTransfer(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            int? number = GetOptionalIntOrNull(arguments, "number");
            return RunCommandLine("bus.transfer " + bus
                + (number.HasValue ? " " + number.Value.ToString(CultureInfo.InvariantCulture) : string.Empty)
                + (GetOptionalBool(arguments, "bytes") ? " --bytes" : string.Empty) + JsonFlag(arguments));
        }

        private McpToolResult BusSave(JsonElement arguments)
        {
            string? bus = GetBusToken(arguments, out McpToolResult refused);
            if (bus == null) return refused;
            string file = GetString(arguments, "file");
            if (string.IsNullOrWhiteSpace(file)) return McpToolResult.Error("bus_save needs 'file', the file to write.");
            string? format = GetOptionalString(arguments, "format");
            string line = "bus.save " + bus + " " + CommandLineText.Quote(file)
                + (string.IsNullOrWhiteSpace(format) ? string.Empty : " --format=" + format!.Trim())
                + (GetOptionalBool(arguments, "transfers") ? " --transfers" : string.Empty)
                + (GetOptionalBool(arguments, "replace") ? " --replace" : string.Empty);

            // Not on the host thread: the command writes the file without holding the machine up.
            return RunWaitingCommandLine(line);
        }

        private static string JsonFlag(JsonElement arguments) => GetOptionalBool(arguments, "json") ? " --json" : string.Empty;

        private McpToolResult ListCommands(JsonElement arguments)
        {
            string? filter = GetOptionalString(arguments, "filter");
            bool details = GetOptionalBool(arguments, "details");

            IReadOnlyList<ICommandDescriptor>? commands = null;
            RunOnHost(() => commands = _dispatcher.GetActiveCommands(_context));
            if (commands == null) return McpToolResult.Ok("(no commands)");

            StringBuilder sb = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < commands.Count; i++)
            {
                ICommandDescriptor d = commands[i];
                if (d.Hidden) continue;
                if (!string.IsNullOrEmpty(filter)
                    && d.Path.IndexOf(filter!, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (shown > 0) sb.Append('\n');
                AppendUsage(sb, d);
                if (!string.IsNullOrEmpty(d.Description)) sb.Append("  —  ").Append(d.Description);
                if (details) AppendDetails(sb, d);
                shown++;
            }

            if (shown == 0) return McpToolResult.Ok("(no matching commands)");
            return McpToolResult.Ok(sb.ToString());
        }

        /// <summary>
        /// Append a one-line usage signature: <c>path &lt;reqArg&gt; [optArg]
        /// [--opt=VALUE] [--flag]</c>. Lets an LLM see how to call the command
        /// without a separate help round-trip.
        /// </summary>
        private static void AppendUsage(StringBuilder sb, ICommandDescriptor d)
        {
            sb.Append(d.Path);

            IReadOnlyList<IParameterDescriptor> ps = d.Parameters;
            if (ps != null)
            {
                for (int i = 0; i < ps.Count; i++)
                {
                    IParameterDescriptor p = ps[i];
                    sb.Append(' ').Append(p.Required ? "<" + p.Name + ">" : "[" + p.Name + "]");
                }
            }

            IReadOnlyList<IOptionDescriptor> opts = d.Options;
            if (opts != null)
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    IOptionDescriptor o = opts[i];
                    sb.Append(o.IsFlag ? " [--" + o.Name + "]" : " [--" + o.Name + "=VALUE]");
                }
            }
        }

        /// <summary>
        /// Append per-parameter / per-option detail lines (name, required,
        /// aliases, description) plus command aliases and detailed help — the
        /// full surface an LLM needs to call the command correctly.
        /// </summary>
        private static void AppendDetails(StringBuilder sb, ICommandDescriptor d)
        {
            IReadOnlyList<IParameterDescriptor> ps = d.Parameters;
            if (ps != null)
            {
                for (int i = 0; i < ps.Count; i++)
                {
                    IParameterDescriptor p = ps[i];
                    sb.Append("\n    ").Append(p.Required ? "<" + p.Name + ">" : "[" + p.Name + "]")
                      .Append(p.Required ? "  (required)" : "  (optional)");
                    if (!string.IsNullOrEmpty(p.Description)) sb.Append("  — ").Append(p.Description);
                }
            }

            IReadOnlyList<IOptionDescriptor> opts = d.Options;
            if (opts != null)
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    IOptionDescriptor o = opts[i];
                    sb.Append("\n    --").Append(o.Name);
                    if (!o.IsFlag) sb.Append("=VALUE");
                    if (o.Aliases != null && o.Aliases.Count > 0)
                    {
                        sb.Append("  (aliases: ");
                        for (int a = 0; a < o.Aliases.Count; a++)
                        {
                            if (a > 0) sb.Append(", ");
                            sb.Append(o.Aliases[a]);
                        }
                        sb.Append(')');
                    }
                    if (!string.IsNullOrEmpty(o.Description)) sb.Append("  — ").Append(o.Description);
                }
            }

            if (d.Aliases != null && d.Aliases.Count > 0)
            {
                sb.Append("\n    aliases: ");
                for (int a = 0; a < d.Aliases.Count; a++)
                {
                    if (a > 0) sb.Append(", ");
                    sb.Append(d.Aliases[a]);
                }
            }

            if (!string.IsNullOrEmpty(d.DetailedHelp))
            {
                sb.Append("\n    ").Append(d.DetailedHelp);
            }
        }

        private McpToolResult ReadOutput(JsonElement arguments)
        {
            if (_outputReader == null)
                return McpToolResult.Error("This host did not wire a scrollback reader.");

            int maxLines = GetOptionalInt(arguments, "maxLines", 50);
            if (maxLines < 1) maxLines = 1;

            string text = string.Empty;
            RunOnHost(() => text = _outputReader(maxLines) ?? string.Empty);
            return McpToolResult.Ok(text.Length > 0 ? text : "(no output yet)");
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private void RunOnHost(McpMarshalledAction action)
        {
            if (_marshaller != null) _marshaller(() => action());
            else action();
        }

        private static string GetString(JsonElement args, string name)
        {
            return GetOptionalString(args, name) ?? string.Empty;
        }

        private static string? GetOptionalString(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object) return null;
            if (!args.TryGetProperty(name, out JsonElement v)) return null;
            return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static int GetOptionalInt(JsonElement args, string name, int fallback)
        {
            if (args.ValueKind != JsonValueKind.Object) return fallback;
            if (!args.TryGetProperty(name, out JsonElement v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return n;
            // Tolerate a numeric string ("50") — some clients stringify args.
            if (v.ValueKind == JsonValueKind.String
                && int.TryParse(v.GetString(), out int parsed)) return parsed;
            return fallback;
        }

        /// <summary>Read an optional boolean argument (JSON bool or "true"/"false" string); false when absent.</summary>
        private static bool GetOptionalBool(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object) return false;
            if (!args.TryGetProperty(name, out JsonElement v)) return false;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out bool b)) return b;
            return false;
        }

        /// <summary>Read an optional integer argument, or null when absent/unparseable.</summary>
        private static int? GetOptionalIntOrNull(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object) return null;
            if (!args.TryGetProperty(name, out JsonElement v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return n;
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int parsed)) return parsed;
            return null;
        }

        /// <summary>
        /// Read an optional whole number that can pass the 32-bit range, such as a bus record
        /// number; null when absent or not a whole number.
        /// </summary>
        private static long? GetOptionalLongOrNull(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object) return null;
            if (!args.TryGetProperty(name, out JsonElement v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n)) return n;
            if (v.ValueKind == JsonValueKind.String
                && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)) return parsed;
            return null;
        }

        /// <summary>
        /// Read an optional address argument as a CLI token. A JSON number is
        /// rendered as <c>0xHEX</c> (unambiguous regardless of the CLI radix);
        /// a JSON string is passed through verbatim (the CLI's Numeric parser
        /// accepts <c>0x</c> / <c>$</c> / decimal forms). Returns null when the
        /// argument is absent or empty.
        /// </summary>
        private static string? GetOptionalAddrToken(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object) return null;
            if (!args.TryGetProperty(name, out JsonElement v)) return null;
            if (v.ValueKind == JsonValueKind.String)
            {
                string? s = v.GetString();
                return string.IsNullOrWhiteSpace(s) ? null : s!.Trim();
            }
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long num) && num >= 0)
            {
                return "0x" + num.ToString("X", CultureInfo.InvariantCulture);
            }
            return null;
        }

        /// <summary>
        /// Wraps the live <see cref="ICommandContext"/> but redirects
        /// <see cref="Output"/> to a capturing sink, so a command's text output
        /// is captured for the MCP reply instead of going to the interactive
        /// scrollback. Everything else (host, state, services, thread
        /// marshalling, host-changed event) delegates to the inner context.
        /// </summary>
        private sealed class CaptureContext : ICommandContext
        {
            private readonly ICommandContext _inner;
            private readonly ICommandOutputSink _output;

            public CaptureContext(ICommandContext inner, ICommandOutputSink output)
            {
                _inner = inner;
                _output = output;
            }

            public object? Host => _inner.Host;
            public ICommandOutputSink Output => _output;
            public IDictionary<string, object?> State => _inner.State;
            public IServiceProvider Services => _inner.Services;

            // The bridge has already marshalled onto the host thread before
            // invoking the dispatcher, so report true to keep the dispatcher
            // from double-marshalling RequiresMachineThread commands.
            public bool IsOnMachineThread => true;

            public event ContextChanged? HostChanged
            {
                add { _inner.HostChanged += value; }
                remove { _inner.HostChanged -= value; }
            }

            public void InvokeOnMachineThread(MachineThreadAction action) => _inner.InvokeOnMachineThread(action);
        }

        /// <summary>
        /// The context for a command that waits: its caller is this server's own thread, which does not
        /// hold the machine's lock. Everything but the output is the live context's.
        /// </summary>
        private sealed class WaitingContext : IWaitingCommandContext
        {
            private readonly CliMcpBridge _bridge;
            private readonly ICommandContext _inner;
            private readonly CapturingOutputSink _output;

            public WaitingContext(CliMcpBridge bridge, ICommandContext inner, CapturingOutputSink output)
            {
                _bridge = bridge;
                _inner = inner;
                _output = output;
            }

            public event ContextChanged? HostChanged
            {
                add { _inner.HostChanged += value; }
                remove { _inner.HostChanged -= value; }
            }

            public object? Host => _inner.Host;

            public ICommandOutputSink Output => _output;

            public IDictionary<string, object?> State => _inner.State;

            public IServiceProvider Services => _inner.Services;

            public bool IsOnMachineThread => _inner.IsOnMachineThread;

            public void InvokeOnMachineThread(MachineThreadAction action) => _inner.InvokeOnMachineThread(action);

            public string RunCommand(string line)
            {
                McpToolResult result = _bridge.RunCommandLine(line);
                if (result.IsError)
                {
                    return result.Text;
                }
                _output.WriteLine(result.Text);
                return string.Empty;
            }
        }
    }
}
