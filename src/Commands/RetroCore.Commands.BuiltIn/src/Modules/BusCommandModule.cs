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
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>bus.*</c> commands: list the buses the attached machine registered, switch a bus's trace
    /// on and off, set what it records, and read back what it recorded.
    /// </summary>
    /// <remarks>
    /// <para>The commands work on any registered bus whose registry entry has a trace
    /// (<see cref="DebugBusEntry.Trace"/>): the ISA bus, the memory bus, the ATA / IDE channels,
    /// the SCSI buses, the IEC bus and the Econet bus. A bus without one is listed, and a trace
    /// command on it says plainly that it has no recorder yet.</para>
    /// <para>The state belongs to the bus, not to this module: the bus activity window and the MCP
    /// tools switch and filter the same instance, so a trace started in one is seen by the
    /// others.</para>
    /// <para>Every command is also a line for a machine's .ini startup script, since those
    /// scripts are lists of commands: for example <c>bus.filter isa card:2</c> then
    /// <c>bus.trace on isa</c> starts a filtered trace at boot.</para>
    /// <para>A bus is named by its id (its registered name in lower case without spaces or
    /// <c>#</c>, as <c>bus.list</c> shows it: <c>isa</c>, <c>ide2</c>) or by its registered name.</para>
    /// </remarks>
    [CommandModule(Name = "bus", Category = CommandCategories.Hardware, Description = "Bus traces — list the machine's buses, switch a trace on or off, filter what is recorded, dump and clear it. Works in .ini scripts.")]
    public sealed partial class BusCommandModule
    {
        private readonly IMachineSession? _session;

        /// <summary>
        /// The most records <c>bus.dump</c> prints when no count is given.
        /// </summary>
        public const int DefaultDumpCount = 100;

        /// <summary>
        /// Builds the module with no session; every command then says no machine is attached. Used
        /// by the reflection discoverer.
        /// </summary>
        public BusCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Builds the module on the shared machine session.
        /// </summary>
        /// <param name="session">
        /// The session whose current machine is the attached one.
        /// </param>
        public BusCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Lists every bus the attached machine registered, with its trace state.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.list", Description = "List the attached machine's buses as a tree (each bus under the bus it hangs off, its name moved in): id, name, kind, and for a bus that can record, whether its trace is on, records kept, events lost, the size, what it does when full, and its filter.", RequiresMachineThread = true)]
        public void List(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            if (machine.DebugBuses.Buses.Count == 0)
            {
                ctx.Output.WriteLine("This machine registers no bus.");
                return;
            }
            // As a tree: each bus under the bus it hangs off, its name moved in two spaces a step.
            // The same rows the bus activity window's tree shows (BusTraceTree).
            List<BusTraceTreeRow> rows = new List<BusTraceTreeRow>();
            BusTraceTree.Read(machine.DebugBuses, rows);
            TableModel table = new TableModel("Id", "Name", "Kind", "Trace", "Records", "Lost", "Size", "When full", "Filter");
            for (int i = 0; i < rows.Count; i++)
            {
                BusTraceTreeRow row = rows[i];
                DebugBusEntry entry = row.Entry;
                string name = new string(' ', 2 * row.Depth) + entry.Name;
                if (row.HasTrace)
                {
                    table.AddRow(
                        entry.Id,
                        name,
                        entry.Kind.ToString(),
                        row.IsTracing ? "on" : "off",
                        row.Count.ToString(CultureInfo.InvariantCulture),
                        row.Lost.ToString(CultureInfo.InvariantCulture),
                        row.Capacity.ToString(CultureInfo.InvariantCulture),
                        ModeName(row.Mode),
                        row.FilterText.Length > 0 ? row.FilterText : "(everything)");
                }
                else
                {
                    table.AddRow(entry.Id, name, entry.Kind.ToString(), "no recorder yet", "", "", "", "", "");
                }
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>
        /// Switches a bus's trace on or off.
        /// </summary>
        /// <param name="state">
        /// <c>on</c> or <c>off</c>.
        /// </param>
        /// <param name="bus">
        /// The bus's id or name.
        /// </param>
        /// <param name="ring">
        /// When given with <c>on</c>, the number of records to keep; changing it forgets what was
        /// recorded.
        /// </param>
        /// <param name="mode">
        /// When given with <c>on</c>: <c>first</c> keeps the first records once full,
        /// <c>newest</c> keeps the newest; left as it is when omitted.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.trace", Description = "Switch a bus's trace on or off: bus.trace on isa, bus.trace off isa. --ring N sets how many records it keeps (default 65536; a new size forgets what was kept). --mode says what happens when it is full: first keeps the first records, newest drops the oldest; as it is set until changed, first at the start and newest on the IEC bus, which keeps its line changes apart from its commands and bytes, each kind up to N. Switching on keeps what was recorded before; use bus.clear to start again.", RequiresMachineThread = true)]
        public void Trace(
            [Arg(Name = "state", Description = "on or off.", Required = true)] string state,
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it (e.g. isa).", Required = true)] string bus,
            [Opt(Name = "ring", Description = "Records to keep (1 to 16777216). Only with on.")] string ring,
            [Opt(Name = "mode", Description = "When full: first (keep the first records) or newest (drop the oldest). Unchanged when omitted; at the start first, on the IEC bus newest. Only with on.")] string mode,
            ICommandContext ctx)
        {
            bool on;
            if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase))
            {
                on = true;
            }
            else if (string.Equals(state, "off", StringComparison.OrdinalIgnoreCase))
            {
                on = false;
            }
            else
            {
                ctx.Output.WriteError("bus.trace: the first word must be on or off, not '" + state + "'.");
                return;
            }
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace))
            {
                return;
            }

            BusTraceRecorder recorder = trace.Recorder;
            if (!on)
            {
                if (!string.IsNullOrWhiteSpace(ring) || !string.IsNullOrWhiteSpace(mode))
                {
                    ctx.Output.WriteError("bus.trace off takes no --ring or --mode.");
                    return;
                }
                trace.SetTracing(false);
                ctx.Output.WriteLine(trace.Name + " trace: off. " + BusTraceStores.Count(trace).ToString(CultureInfo.InvariantCulture)
                    + " records kept, " + BusTraceStores.Lost(trace).ToString(CultureInfo.InvariantCulture) + " lost.");
                return;
            }

            BusTraceFullMode fullMode = recorder.Mode;
            if (!string.IsNullOrWhiteSpace(mode))
            {
                if (string.Equals(mode, "first", StringComparison.OrdinalIgnoreCase))
                {
                    fullMode = BusTraceFullMode.KeepFirst;
                }
                else if (string.Equals(mode, "newest", StringComparison.OrdinalIgnoreCase))
                {
                    fullMode = BusTraceFullMode.KeepNewest;
                }
                else
                {
                    ctx.Output.WriteError("bus.trace: --mode is first or newest, not '" + mode + "'.");
                    return;
                }
            }
            int capacity = recorder.Capacity;
            if (!string.IsNullOrWhiteSpace(ring))
            {
                if (!int.TryParse(ring, NumberStyles.None, CultureInfo.InvariantCulture, out capacity)
                    || capacity < 1 || capacity > BusTraceRecorder.MaxCapacity)
                {
                    ctx.Output.WriteError("bus.trace: --ring is a number of records from 1 to "
                        + BusTraceRecorder.MaxCapacity.ToString(CultureInfo.InvariantCulture) + ", not '" + ring + "'.");
                    return;
                }
            }

            BusTraceStores.SetUp(trace, capacity, fullMode);
            trace.SetTracing(true);
            ctx.Output.WriteLine(trace.Name + " trace: on, keeps " + recorder.Capacity.ToString(CultureInfo.InvariantCulture)
                + (trace.LineRecorder != null ? " line changes and as many other records, " : " records, ") + ModeName(recorder.Mode) + " when full, records "
                + (trace.FilterText.Length > 0 ? "only " + trace.FilterText : "everything") + ".");
        }

        /// <summary>
        /// Replaces what a bus's trace records.
        /// </summary>
        /// <param name="bus">
        /// The bus's id or name.
        /// </param>
        /// <param name="terms">
        /// The filter terms; nothing records everything.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.filter", Description = "Set what a bus's trace records (not just what is shown): bus.filter isa card:2 kind:io,irq. Terms are separated by spaces and all must match; values inside a term by commas, and any may match. No terms records everything again. A minus sign in front of a term takes those events away: bus.filter isa -port:60,64 -kind:irq. bus.fields <bus> lists every word a bus knows with its values; the list here names the common ones. ISA: card:<slot, card id or part of its name> port:<hex port or range, e.g. 3F8-3FF> kind:io,in,out,irq,dma. Memory: addr:<hex address or range, e.g. 400-4FF> kind:read,write,fetch,in,out,io,dma space:<space name or number>. IDE: reg:<register name, control, or 0-8> kind:read,write,data,command drive:0,1. SCSI: kind:control,data,command phase:data-out,data-in,command,status,msg-out,msg-in target:0-7. IEC: kind:lines,bytes,fastload line:atn,clk,data,srq,reset. Econet: station:<0-255> port:<hex>.", RequiresMachineThread = true)]
        public void Filter(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it (e.g. isa).", Required = true)] string bus,
            [Arg(Name = "terms", Description = "Filter terms, e.g. card:2 port:3F8-3FF kind:io,irq. Omit to record everything.", Rest = true)] string terms,
            ICommandContext ctx)
        {
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace))
            {
                return;
            }
            if (!trace.TrySetFilter(terms, out string error))
            {
                ctx.Output.WriteError("bus.filter: " + error + " This bus knows: " + trace.FilterHelp
                    + (trace is IBusFilterFields known ? " Every word, also with a minus sign in front to take events away: " + BusRecordFilter.DescribeKeys(known) + " (bus.fields " + bus.Trim() + " lists the values)." : string.Empty));
                return;
            }
            if (trace.FilterText.Length == 0)
            {
                ctx.Output.WriteLine(trace.Name + " trace records everything. Terms this bus knows: " + trace.FilterHelp);
            }
            else
            {
                ctx.Output.WriteLine(trace.Name + " trace records only: " + trace.FilterText);
            }
        }

        /// <summary>
        /// Prints records a bus's trace kept, oldest first, decoded into words; or, for
        /// <c>all</c>, every bus and the CPU trace merged by record number.
        /// </summary>
        /// <param name="bus">
        /// The bus's id or name, or <c>all</c>.
        /// </param>
        /// <param name="count">
        /// How many records to print; all kept when 0, <see cref="DefaultDumpCount"/> when omitted.
        /// </param>
        /// <param name="last">
        /// True to print the last records kept rather than the first.
        /// </param>
        /// <param name="since">
        /// When given, only records with this record number or a later one.
        /// </param>
        /// <param name="show">
        /// A filter for what is printed, in the bus's filter words; nothing is changed in what is recorded.
        /// </param>
        /// <param name="raw">
        /// True to print each record's stored fields instead of the bus's words for it.
        /// </param>
        /// <param name="decoded">
        /// True for the bus's words (the default); given only to say so.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.dump", Description = "Print what a bus's trace kept, oldest first, in words: bus.dump isa 50. bus.dump all merges every bus of the machine, and the CPU trace (trace.on) as bus cpu, into one list by record number, each line naming its bus. N is how many records (default 100, 0 = all); --show=\"kind:bytes -command:unlisten\" prints only what that filter shows, in the bus's filter words (bus.fields) or @name of a saved filter, and changes nothing in what is recorded; --last prints the last N instead of the first N; --since ORDER starts at that record number (the number on each line). --raw prints each record's stored fields (kind, address, value, member) instead of words; --decoded is the default. Each line: record number, time (CPU cycles), then the event; a marker from bus.mark reads 'mark: text'. Every bus of a machine takes its record numbers from one counter, so the numbers order events across buses; a gap on one bus is another bus's record or a lost event (bus.list gives the lost count).", RequiresMachineThread = true)]
        public void Dump(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it (e.g. isa), or all for every bus and the CPU trace merged.", Required = true)] string bus,
            [Arg(Name = "count", Description = "How many records (default 100, 0 = all).", Required = false)] string count,
            [Opt(Name = "last", Description = "Print the last N records instead of the first N.")] bool last,
            [Opt(Name = "since", Description = "Only records with this record number or a later one.")] string since,
            [Opt(Name = "show", Description = "Print only what this filter shows, in the bus's filter words (bus.fields), or @name of a saved filter. What is recorded stays as it is.")] string show,
            [Opt(Name = "raw", Description = "Print the stored fields of each record, not the bus's words for it.")] bool raw,
            [Opt(Name = "decoded", Description = "Print each record in the bus's words (the default).")] bool decoded,
            ICommandContext ctx)
        {
            int wanted = DefaultDumpCount;
            if (!string.IsNullOrWhiteSpace(count)
                && !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out wanted))
            {
                ctx.Output.WriteError("bus.dump: the count is a whole number, not '" + count + "'.");
                return;
            }
            long from = 0;
            if (!string.IsNullOrWhiteSpace(since)
                && !long.TryParse(since.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out from))
            {
                ctx.Output.WriteError("bus.dump: --since is a record number, as the dump prints it after #, not '" + since + "'.");
                return;
            }
            if (raw && decoded)
            {
                ctx.Output.WriteError("bus.dump: --raw and --decoded cannot both be given.");
                return;
            }
            DumpOptions options = new DumpOptions(wanted, last, from, raw);
            if (string.Equals(bus.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                DumpAll(ctx, options, show);
                return;
            }
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace)
                || !TryGetShownTimeline(ctx, "bus.dump", bus, show, out BusTraceTimeline? one, out _))
            {
                return;
            }

            BusTraceRecorder recorder = trace.Recorder;
            int kept = BusTraceStores.Count(trace);
            long lost = BusTraceStores.Lost(trace);
            ctx.Output.WriteLine(trace.Name + " trace: " + (trace.IsTracing ? "on" : "off") + ", "
                + kept.ToString(CultureInfo.InvariantCulture) + " records kept, "
                + lost.ToString(CultureInfo.InvariantCulture) + " lost ("
                + ModeName(recorder.Mode) + " when full), filter "
                + (trace.FilterText.Length > 0 ? trace.FilterText : "(everything)") + "."
                + (one!.ShownText.Length > 0 ? " Showing only: " + one.ShownText : string.Empty));
            if (kept == 0)
            {
                ctx.Output.WriteLine(trace.IsTracing
                    ? "(nothing recorded yet)"
                    : "(nothing recorded; switch the trace on with: bus.trace on " + BusDebugRegistry.IdOf(trace.Name) + ")");
                return;
            }

            int shown = PrintMerged(ctx, one, options, false, out int total);
            if (total == 0)
            {
                ctx.Output.WriteLine(one.ShownText.Length > 0
                    ? "(the filter shows no record from #" + from.ToString(CultureInfo.InvariantCulture) + " on)"
                    : "(no record from #" + from.ToString(CultureInfo.InvariantCulture) + " on)");
                return;
            }
            if (lost > 0 && recorder.Mode == BusTraceFullMode.KeepFirst && (!last || shown == total))
            {
                ctx.Output.WriteLine("... then " + lost.ToString(CultureInfo.InvariantCulture)
                    + " more events were lost because the trace was full.");
            }
        }

        /// <summary>
        /// Forgets what one bus's trace, or every bus's, recorded.
        /// </summary>
        /// <param name="bus">
        /// The bus's id or name; omit for every bus that can record.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.clear", Description = "Forget what a bus's trace recorded and reset its lost count: bus.clear isa. Omit the bus to clear every bus that records. The trace stays on or off as it was.", RequiresMachineThread = true)]
        public void Clear(
            [Arg(Name = "bus", Description = "The bus id or name; omit for all.", Required = false)] string bus,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(bus))
            {
                if (!TryGetTrace(ctx, bus, out IBusTraceSource trace))
                {
                    return;
                }
                BusTraceStores.Clear(trace);
                ctx.Output.WriteLine(trace.Name + " trace cleared.");
                return;
            }

            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            int cleared = 0;
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? each = buses[i].Trace;
                if (each != null)
                {
                    BusTraceStores.Clear(each);
                    cleared++;
                }
            }
            ctx.Output.WriteLine(cleared == 0
                ? "No bus on this machine records yet."
                : "Cleared " + cleared.ToString(CultureInfo.InvariantCulture) + (cleared == 1 ? " bus trace." : " bus traces."));
        }

        /// <summary>
        /// Puts one marker record on every bus whose trace is on, to line a trace up with a step
        /// of a test or a session.
        /// </summary>
        /// <param name="text">
        /// What the marker says.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("bus.mark", Description = "Put a marker on every bus whose trace is on: bus.mark login prompt seen. The marker takes one record number from the machine's counter, so it sits in order among the records of every bus, and bus.dump shows it as 'mark: text' (once in bus.dump all, with the buses it is on). A bus that is off gets no marker. Works in .ini scripts, e.g. bus.mark boot starts after bus.trace on isa.", RequiresMachineThread = true)]
        public void Mark(
            [Arg(Name = "text", Description = "What the marker says.", Rest = true)] string text,
            ICommandContext ctx)
        {
            string words = text == null ? string.Empty : text.Trim();
            if (words.Length == 0)
            {
                ctx.Output.WriteError("bus.mark needs the text of the marker, e.g. bus.mark step 2.");
                return;
            }
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            BusDebugRegistry registry = machine.DebugBuses;
            IReadOnlyList<DebugBusEntry> buses = registry.Buses;
            int on = 0;
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? each = buses[i].Trace;
                if (each != null && each.IsTracing)
                {
                    on++;
                }
            }
            if (on == 0)
            {
                ctx.Output.WriteError("No bus trace is on, so the marker has nowhere to go. Switch one on first, e.g. bus.trace on isa.");
                return;
            }

            long number = registry.Order.Next();
            BusTraceClock? clock = registry.Clock;
            ulong time = clock != null ? clock() : 0;
            StringBuilder ids = new StringBuilder();
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? each = buses[i].Trace;
                if (each != null && each.IsTracing)
                {
                    each.Recorder.AddMarker(number, time, words);
                    if (ids.Length > 0) ids.Append(", ");
                    ids.Append(buses[i].Id);
                }
            }
            ctx.Output.WriteLine("Marker #" + number.ToString(CultureInfo.InvariantCulture) + " on "
                + on.ToString(CultureInfo.InvariantCulture) + (on == 1 ? " bus: " : " buses: ") + ids + ".");
        }

        // bus.dump all: every bus that can record, and the CPU trace, merged by record number.
        private void DumpAll(ICommandContext ctx, DumpOptions options, string? show)
        {
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            ctx.Output.WriteLine("All buses, merged by record number:");
            string firstId = string.Empty;
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? each = buses[i].Trace;
                if (each == null)
                {
                    continue;
                }
                if (firstId.Length == 0)
                {
                    firstId = buses[i].Id;
                }
                ctx.Output.WriteLine("  " + buses[i].Id + ": " + (each.IsTracing ? "on" : "off") + ", "
                    + BusTraceStores.Count(each).ToString(CultureInfo.InvariantCulture) + " records kept, "
                    + BusTraceStores.Lost(each).ToString(CultureInfo.InvariantCulture) + " lost, filter "
                    + (each.FilterText.Length > 0 ? each.FilterText : "(everything)") + ".");
            }

            // The CPU trace joins in when its ring keeps entries (trace.on).
            BusTraceTimeline timeline = new BusTraceTimeline(buses, machine.Cpu);
            if (show != null && show.TrimStart().StartsWith('@'))
            {
                ctx.Output.WriteError("bus.dump: a saved filter is for one kind of bus; name the bus, not all.");
                return;
            }
            if (!timeline.TrySetShown(show, out string shownError))
            {
                ctx.Output.WriteError("bus.dump: --show: " + shownError);
                return;
            }
            if (timeline.ShownText.Length > 0)
            {
                ctx.Output.WriteLine("  Showing only: " + timeline.ShownText + " (a bus that does not know these words shows nothing).");
            }
            RetroCore.CPU.Base.CpuBase? cpu = machine.Cpu;
            if (cpu != null && cpu.TraceRingBufferEnabled)
            {
                ctx.Output.WriteLine("  " + BusTraceTimeline.CpuId + ": " + (cpu.TracingEnabled ? "on" : "off") + ", "
                    + timeline.CpuEntries.ToString(CultureInfo.InvariantCulture) + " instructions kept (the newest "
                    + cpu.TraceRingBufferCapacity.ToString(CultureInfo.InvariantCulture) + ").");
            }

            if (timeline.StreamCount == 0)
            {
                ctx.Output.WriteLine("(no bus on this machine records yet)");
                return;
            }
            PrintMerged(ctx, timeline, options, true, out int total);
            if (total == 0)
            {
                ctx.Output.WriteLine(options.Since > 0
                    ? "(no record from #" + options.Since.ToString(CultureInfo.InvariantCulture) + " on)"
                    : "(nothing recorded; switch a trace on with: bus.trace on " + (firstId.Length > 0 ? firstId : "<bus>") + ")");
            }
        }

        // Prints the merged entries from options.Since on, the first or last options.Count of
        // them. Gives how many entries the whole list has, and returns how many were printed.
        private static int PrintMerged(ICommandContext ctx, BusTraceTimeline timeline, DumpOptions options, bool nameBus, out int total)
        {
            total = timeline.Count(options.Since);
            if (total == 0)
            {
                return 0;
            }
            int wanted = options.Count;
            int shown = wanted == 0 || wanted > total ? total : wanted;
            if (shown < total)
            {
                ctx.Output.WriteLine("Showing " + (options.Last ? "the last " : "the first ") + shown.ToString(CultureInfo.InvariantCulture)
                    + " of " + total.ToString(CultureInfo.InvariantCulture) + ".");
            }
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>(shown);
            timeline.Read(options.Since, options.Raw, options.Last ? total - shown : 0, shown, entries);
            StringBuilder line = new StringBuilder(96);
            for (int i = 0; i < entries.Count; i++)
            {
                BusTraceTimelineEntry entry = entries[i];
                line.Clear();
                BusTraceWriter.AppendLine(line, in entry, nameBus);
                ctx.Output.WriteLine(line.ToString());
            }
            return shown;
        }

        // One bus is a merge of its own stores; the entry's kind is not used by the merge.
        private static BusTraceTimeline TimelineOf(IBusTraceSource trace)
        {
            DebugBusEntry[] one = { new DebugBusEntry(trace.Name, BusKind.Memory, trace, trace) };
            return new BusTraceTimeline(one, null);
        }

        // "first" or "newest", as the commands write the mode.
        private static string ModeName(BusTraceFullMode mode)
        {
            return mode == BusTraceFullMode.KeepNewest ? "keeps the newest" : "keeps the first";
        }

        // The attached machine, or an error saying there is none.
        private bool TryGetMachine(ICommandContext ctx, out MachineBase machine)
        {
            MachineBase? current = _session?.Current as MachineBase;
            if (current == null)
            {
                machine = null!;
                ctx.Output.WriteError("No machine attached.");
                return false;
            }
            machine = current;
            return true;
        }

        // The named bus's trace, or an error saying which buses there are.
        private bool TryGetTrace(ICommandContext ctx, string bus, out IBusTraceSource trace)
        {
            trace = null!;
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return false;
            }
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            string wanted = bus == null ? string.Empty : bus.Trim();
            StringBuilder ids = new StringBuilder();
            for (int i = 0; i < buses.Count; i++)
            {
                DebugBusEntry entry = buses[i];
                if (ids.Length > 0) ids.Append(", ");
                ids.Append(entry.Id);
                if (!string.Equals(entry.Id, wanted, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(entry.Name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IBusTraceSource? found = entry.Trace;
                if (found != null)
                {
                    trace = found;
                    return true;
                }
                ctx.Output.WriteError("The " + entry.Name + " bus has no recorder yet; only View > Bus activity can watch it.");
                return false;
            }
            ctx.Output.WriteError("This machine has no bus called '" + wanted + "'. Its buses: "
                + (ids.Length > 0 ? ids.ToString() : "none") + ".");
            return false;
        }

        // What bus.dump was asked for.
        private readonly struct DumpOptions
        {
            public DumpOptions(int count, bool last, long since, bool raw)
            {
                Count = count;
                Last = last;
                Since = since;
                Raw = raw;
            }

            public int Count { get; }

            public bool Last { get; }

            public long Since { get; }

            public bool Raw { get; }
        }
    }
}
