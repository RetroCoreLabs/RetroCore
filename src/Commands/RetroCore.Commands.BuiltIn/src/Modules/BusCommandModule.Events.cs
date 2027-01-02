//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The part of the <c>bus.*</c> commands that follows a running bus: read on from a record, wait
    /// for an event, stop the machine at one, the lines now, the transfers, and saving to a file.
    /// </summary>
    public sealed partial class BusCommandModule
    {
        /// <summary>How long bus.wait waits when no time is given, in milliseconds.</summary>
        public const int DefaultWaitMilliseconds = 10000;

        /// <summary>The longest bus.wait waits, in milliseconds.</summary>
        public const int LongestWaitMilliseconds = 600000;

        /// <summary>The most records bus.read gives when no count is given.</summary>
        public const int DefaultReadCount = 200;

        private const int DefaultTransferCount = 20;

        /// <summary>
        /// Reads the records after one that was read before, to follow a bus.
        /// </summary>
        /// <param name="bus">The bus's id or name, or <c>all</c>.</param>
        /// <param name="after">The number of the last record read; from the oldest kept when omitted.</param>
        /// <param name="count">The most records to give.</param>
        /// <param name="show">A filter for what is given.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.read", Description = "Read what a bus recorded after a record you know, to follow it: bus.read iec --after 1200. Give the number of the last record you read; the answer ends with the number to give next time. all reads every bus and the CPU trace in order. --show=\"kind:bytes -command:unlisten\" gives only what that filter shows, in the bus's filter words (bus.fields) or @name of a saved filter. To wait for what comes next, use bus.follow. --json gives {clockHz, records:[{record, cycles, seconds, bus, text}]}.", RequiresMachineThread = true)]
        public void Read(
            [Arg(Name = "bus", Description = "The bus id or name, or all.", Required = true)] string bus,
            [Opt(Name = "after", Description = "Only records with a higher number than this.")] string after,
            [Opt(Name = "count", Description = "The most records to give (default 200).")] string count,
            [Opt(Name = "show", Description = "Give only what this filter shows, in the bus's filter words (bus.fields), or @name of a saved filter. What is recorded stays as it is.")] string show,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            long from = 0;
            if (!string.IsNullOrWhiteSpace(after)
                && !long.TryParse(after.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out from))
            {
                ctx.Output.WriteError("bus.read: --after is a record number, not '" + after + "'.");
                return;
            }
            int wanted = DefaultReadCount;
            if (!string.IsNullOrWhiteSpace(count)
                && (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out wanted) || wanted < 1))
            {
                ctx.Output.WriteError("bus.read: --count is a number from 1, not '" + count + "'.");
                return;
            }
            if (!TryGetShownTimeline(ctx, "bus.read", bus, show, out BusTraceTimeline? timeline, out bool all) || !TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>();
            timeline!.Read(from + 1, false, 0, wanted, entries);
            StringWriter text = new StringWriter();
            BusTraceWriter.Write(text, entries, json ? BusTraceFormat.Json : BusTraceFormat.Text, machine.CpuClockHz, all);
            WriteLines(ctx, text);
            if (!json)
            {
                long last = entries.Count > 0 ? entries[entries.Count - 1].Number : from;
                ctx.Output.WriteLine((entries.Count == 0 ? "Nothing new. " : string.Empty) + "Read on with --after " + last.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        /// <summary>
        /// Waits for an event on a bus while the machine runs.
        /// </summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="what">The event.</param>
        /// <param name="timeout">The longest time to wait, in milliseconds.</param>
        /// <param name="run">A command to run once the waiting has begun.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.wait", Description = "Wait until something happens on a bus: bus.wait iec error device:8. The machine runs on. Options go before the event: bus.wait --timeout 30000 iec text:\"READ ERROR\". IEC events: transfer-end, error, device:, channel:, dir:in,out, command:listen,talk,open,..., byte:<hex>, text:\"...\", line:atn,clk,data,srq,reset; all that are given must fit. Other buses: text:\"words in a record\". The bus's trace must be on. Typed in the window it returns at once and writes a line when the event comes or the time is up; the MCP tool bus_wait answers then.")]
        public void Wait(
            [Arg(Name = "bus", Description = "The bus id or name.", Required = true)] string bus,
            [Arg(Name = "event", Description = "The event, e.g. error device:8.", Rest = true)] string what,
            [Opt(Name = "timeout", Description = "The longest time to wait, in milliseconds of real time (default 10000).")] string timeout,
            [Opt(Name = "run", Description = "A command to run once the waiting has begun, so its event cannot be missed. For the MCP tool.")] string run,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            int milliseconds = DefaultWaitMilliseconds;
            if (!string.IsNullOrWhiteSpace(timeout)
                && (!int.TryParse(timeout, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds) || milliseconds > LongestWaitMilliseconds))
            {
                ctx.Output.WriteError("bus.wait: --timeout is a number of milliseconds up to " + LongestWaitMilliseconds.ToString(CultureInfo.InvariantCulture) + ", not '" + timeout + "'.");
                return;
            }
            if (ctx.IsOnMachineThread)
            {
                ctx.Output.WriteError("bus.wait cannot wait here: the machine stands still until this command is done. Use the MCP tool bus_wait, or type it in the window.");
                return;
            }
            IWaitingCommandContext? caller = ctx as IWaitingCommandContext;
            if (caller == null && !string.IsNullOrWhiteSpace(run))
            {
                ctx.Output.WriteError("bus.wait: --run is for the MCP tool; here, type the command after bus.wait.");
                return;
            }

            LaterAnswer? later = caller == null ? new LaterAnswer(ctx, what, json) : null;
            BusEventWait? wait = null;
            double clockHz = 0;
            ctx.InvokeOnMachineThread(() =>
            {
                if (TryGetTrace(ctx, bus, out IBusTraceSource trace) && TryGetMachine(ctx, out MachineBase machine))
                {
                    clockHz = machine.CpuClockHz;
                    if (later != null)
                    {
                        later.ClockHz = clockHz;
                    }
                    if (!BusEventWait.TryStart(trace, what, later != null ? later.Found : null, out wait, out string error))
                    {
                        ctx.Output.WriteError("bus.wait: " + error + EventHelp(trace, what));
                    }
                }
            });
            if (wait == null)
            {
                return;
            }
            if (later != null)
            {
                ctx.Output.WriteLine("Waiting for " + what.Trim() + ", up to " + SecondsOf(milliseconds) + " s.");
                later.Start(wait, milliseconds);
                return;
            }

            string trouble = string.IsNullOrWhiteSpace(run) ? string.Empty : caller!.RunCommand(run);
            if (trouble.Length > 0)
            {
                ctx.Output.WriteError("bus.wait: the command '" + run + "' went wrong: " + trouble);
            }
            else
            {
                wait.Wait(milliseconds);
            }
            ctx.InvokeOnMachineThread(wait.Stop);
            if (trouble.Length == 0)
            {
                WriteAnswer(ctx, wait, what, json, clockHz, milliseconds);
            }
            wait.Dispose();
        }

        /// <summary>
        /// Stops the machine each time an event comes on a bus.
        /// </summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="what">The event.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.stop", Description = "Stop the machine each time something happens on a bus: bus.stop iec error device:8. The same events as bus.wait. The machine is paused after the present instruction, as at a breakpoint, and the reason says what came; machine.run goes on. The bus's trace must be on. See bus.stop.list and bus.stop.clear.", RequiresMachineThread = true)]
        public void Stop(
            [Arg(Name = "bus", Description = "The bus id or name.", Required = true)] string bus,
            [Arg(Name = "event", Description = "The event, e.g. error device:8.", Rest = true)] string what,
            ICommandContext ctx)
        {
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace) || !TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            DebugBusEntry entry = EntryOf(machine, trace);
            if (!machine.DebugBuses.Stops.TryAdd(machine, in entry, what, out BusEventStop? stop, out string error))
            {
                ctx.Output.WriteError("bus.stop: " + error + EventHelp(trace, what));
                return;
            }
            ctx.Output.WriteLine("Stop " + stop!.Number.ToString(CultureInfo.InvariantCulture) + ": the machine stops at " + stop.Text + " on " + stop.BusId + ".");
        }

        /// <summary>Lists the events that stop the machine.</summary>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.stop.list", Description = "List the bus events that stop the machine: number, bus, event, how often it came, why the machine stands still if one stopped it, and why one cannot come now if the trace is off or its filter leaves it out.", RequiresMachineThread = true)]
        public void StopList(
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            IReadOnlyList<BusEventStop> stops = machine.DebugBuses.Stops.All;
            if (json)
            {
                StringWriter text = new StringWriter();
                BusTraceWriter.WriteStops(text, stops, machine.DebugBuses.Stops.Reason);
                WriteLines(ctx, text);
                return;
            }
            string reason = machine.DebugBuses.Stops.Reason;
            if (reason.Length > 0)
            {
                ctx.Output.WriteLine("The machine stands still. " + reason);
            }
            if (stops.Count == 0)
            {
                ctx.Output.WriteLine("No bus event stops the machine.");
                return;
            }
            for (int i = 0; i < stops.Count; i++)
            {
                string whyNot = stops[i].WhyNot();
                ctx.Output.WriteLine(stops[i].Number.ToString(CultureInfo.InvariantCulture) + "  " + stops[i].BusId + "  " + stops[i].Text
                    + "  came " + stops[i].Hits.ToString(CultureInfo.InvariantCulture) + (stops[i].Hits == 1 ? " time" : " times")
                    + (whyNot.Length > 0 ? "  cannot come now: " + whyNot : string.Empty));
            }
        }

        /// <summary>Takes away one event that stops the machine, or all.</summary>
        /// <param name="number">Its number; all when omitted.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.stop.clear", Description = "Take away a bus event that stops the machine: bus.stop.clear 2. Omit the number to take them all away.", RequiresMachineThread = true)]
        public void StopClear(
            [Arg(Name = "number", Description = "The number bus.stop.list shows; omit for all.", Required = false)] string number,
            ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine))
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(number))
            {
                int gone = machine.DebugBuses.Stops.Clear();
                ctx.Output.WriteLine(gone.ToString(CultureInfo.InvariantCulture) + (gone == 1 ? " stop" : " stops") + " taken away.");
                return;
            }
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int wanted) || !machine.DebugBuses.Stops.Remove(wanted))
            {
                ctx.Output.WriteError("bus.stop.clear: there is no stop " + number + "; see bus.stop.list.");
                return;
            }
            ctx.Output.WriteLine("Stop " + number + " taken away.");
        }

        /// <summary>Shows the lines of a bus as they are now, and who holds each.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.lines", Description = "Show the lines of a bus now: low or high, and which device holds a low one: bus.lines iec. Works with the trace off. The IEC bus has it. --json gives {lines:[{line, low, heldBy:[device numbers, -1 the computer]}]}.", RequiresMachineThread = true)]
        public void Lines(
            [Arg(Name = "bus", Description = "The bus id or name.", Required = true)] string bus,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace))
            {
                return;
            }
            if (trace is not IBusLineSource source)
            {
                ctx.Output.WriteError("bus.lines: the " + trace.Name + " bus does not show its lines.");
                return;
            }
            List<BusLineState> lines = new List<BusLineState>();
            source.ReadLines(lines);
            StringWriter text = new StringWriter();
            BusTraceWriter.WriteLines(text, trace as IBusTransferSource, lines, json);
            WriteLines(ctx, text);
        }

        /// <summary>Lists the newest transfers on a bus.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="count">How many; 0 for all.</param>
        /// <param name="errors">True for those that went wrong only.</param>
        /// <param name="show">A filter in the words for transfers, or @name of a saved one; empty for all.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.transfers", Description = "List what a bus did in the words of its user, the newest last: LOAD, SAVE, directory, disk command, status and print on the IEC bus; reads, writes and questions to the disks on SCSI and ATA; messages on Econet; the work of each card on ISA. bus.transfers iec 50 gives the last 50 (default 20, 0 = all); --errors only those that went wrong. --show gives only the transfers a filter shows, in words that are the same on every bus: bus.transfers iec --show \"device:8 -result:ok\" (device:, channel:, result:ok,failed,note,going, bytes:, block:, text:\"words\"; a minus sign in front hides; @name is a filter saved from the story of the Bus Activity window). Each line: number, time, what, result, bytes, how long, how, records. The bus's trace must have been on. The memory has none. --json gives {clockHz, transfers:[...]}.", RequiresMachineThread = true)]
        public void Transfers(
            [Arg(Name = "bus", Description = "The bus id or name.", Required = true)] string bus,
            [Arg(Name = "count", Description = "How many of the newest (default 20, 0 = all).", Required = false)] string count,
            [Opt(Name = "errors", Description = "Only transfers that went wrong.")] bool errors,
            [Opt(Name = "show", Description = "Give only the transfers this filter shows, e.g. \"device:8 -result:ok\", or @name of a saved filter for transfers.")] string show,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            int wanted = DefaultTransferCount;
            if (!TryGetTransfersShown(ctx, show, out BusTransferShown shown))
            {
                return;
            }
            if (!string.IsNullOrWhiteSpace(count) && !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out wanted))
            {
                ctx.Output.WriteError("bus.transfers: the count is a whole number, not '" + count + "'.");
                return;
            }
            if (!TryGetTransfers(ctx, "bus.transfers", bus, out IBusTransferSource? source, out double clockHz))
            {
                return;
            }
            IReadOnlyList<BusTransfer> all = source!.Transfers;
            List<BusTransfer> chosen = new List<BusTransfer>();
            for (int i = all.Count - 1; i >= 0 && (wanted == 0 || chosen.Count < wanted); i--)
            {
                if ((!errors || all[i].IsFailed) && (shown.IsEmpty || shown.Shows(new BusTransferRow(source, all[i], clockHz))))
                {
                    chosen.Add(all[i]);
                }
            }
            chosen.Reverse();
            if (chosen.Count == 0 && !json)
            {
                ctx.Output.WriteLine(!shown.IsEmpty ? "No transfer fits the filter " + shown.Text + "." : errors ? "No transfer went wrong." : "No transfer yet.");
                return;
            }
            StringWriter text = new StringWriter();
            BusTraceWriter.WriteTransfers(text, source, chosen, json ? BusTraceFormat.Json : BusTraceFormat.Text, clockHz, false, false);
            WriteLines(ctx, text);
        }

        // The filter of --show for transfers: the words themselves, or @name of one saved for transfers.
        private bool TryGetTransfersShown(ICommandContext ctx, string? show, out BusTransferShown shown)
        {
            string text = (show ?? string.Empty).Trim();
            if (text.StartsWith("@", StringComparison.Ordinal))
            {
                string name = text.Substring(1);
                if (!FilterStore.TryGet(BusTransferShown.SavedKind, name, out text))
                {
                    shown = BusTransferShown.Everything;
                    ctx.Output.WriteError("bus.transfers: no filter '" + name + "' is saved for transfers.");
                    return false;
                }
            }
            if (!BusTransferShown.TryMake(text, out shown, out string error))
            {
                ctx.Output.WriteError("bus.transfers: " + error);
                return false;
            }
            return true;
        }

        /// <summary>Shows one transfer with its steps.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="number">Its number; the newest when omitted.</param>
        /// <param name="bytes">True to give the data bytes too.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.transfer", Description = "Show one transfer with its steps: bus.transfer iec 12. Omit the number for the newest. --bytes gives the data bytes too, in hex and characters. See bus.transfers for the numbers.", RequiresMachineThread = true)]
        public void Transfer(
            [Arg(Name = "bus", Description = "The bus id or name.", Required = true)] string bus,
            [Arg(Name = "number", Description = "The number bus.transfers shows; omit for the newest.", Required = false)] string number,
            [Opt(Name = "bytes", Description = "Give the data bytes too.")] bool bytes,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            if (!TryGetTransfers(ctx, "bus.transfer", bus, out IBusTransferSource? source, out double clockHz))
            {
                return;
            }
            IReadOnlyList<BusTransfer> all = source!.Transfers;
            BusTransfer? found = string.IsNullOrWhiteSpace(number) && all.Count > 0 ? all[all.Count - 1] : null;
            if (found == null && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int wanted))
            {
                for (int i = 0; i < all.Count && found == null; i++)
                {
                    found = all[i].Id == wanted ? all[i] : null;
                }
            }
            if (found == null)
            {
                ctx.Output.WriteError(all.Count == 0
                    ? "bus.transfer: no transfer yet."
                    : "bus.transfer: there is no transfer '" + number + "'; kept are " + all[0].Id.ToString(CultureInfo.InvariantCulture)
                        + " to " + all[all.Count - 1].Id.ToString(CultureInfo.InvariantCulture) + ".");
                return;
            }
            StringWriter text = new StringWriter();
            BusTraceWriter.WriteTransfers(text, source, new[] { found }, json ? BusTraceFormat.Json : BusTraceFormat.Text, clockHz, true, bytes);
            WriteLines(ctx, text);
        }

        /// <summary>Saves what a bus recorded to a file.</summary>
        /// <param name="bus">The bus's id or name, or <c>all</c>.</param>
        /// <param name="file">The file.</param>
        /// <param name="format">text, csv or json; from the file name's ending when omitted.</param>
        /// <param name="transfers">True to save the transfers and not the records.</param>
        /// <param name="replace">True to write over a file that is there.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.save", Description = "Save what a bus recorded to a file: bus.save iec trace.csv. all saves every bus and the CPU trace in order. The form follows the file name (.csv, .json, else text) or --format. --transfers saves the transfers with their steps and bytes and not the records (a CSV has one line for each transfer, without steps and bytes). A file that is there is not written over without --replace.")]
        public void Save(
            [Arg(Name = "bus", Description = "The bus id or name, or all.", Required = true)] string bus,
            [Arg(Name = "file", Description = "The file to write.", Required = true)] string file,
            [Opt(Name = "format", Description = "text, csv or json.")] string format,
            [Opt(Name = "transfers", Description = "Save the transfers, not the records.")] bool transfers,
            [Opt(Name = "replace", Description = "Write over a file that is there.")] bool replace,
            ICommandContext ctx)
        {
            string path = Path.GetFullPath(file);
            string wanted = string.IsNullOrWhiteSpace(format) ? EndingFormat(path) : format;
            if (!BusTraceWriter.TryParseFormat(wanted, out BusTraceFormat form))
            {
                ctx.Output.WriteError("bus.save: --format is text, csv or json, not '" + format + "'.");
                return;
            }
            if (File.Exists(path) && !replace)
            {
                ctx.Output.WriteError("bus.save: " + path + " is there already. Give another name, or --replace to write over it.");
                return;
            }

            // Read under the machine's lock, write the file after it, so the machine does not wait for
            // the disk.
            StringWriter text = new StringWriter();
            int count = -1;
            if (ctx.IsOnMachineThread)
            {
                count = ReadForSave(ctx, bus, form, transfers, text);
            }
            else
            {
                ctx.InvokeOnMachineThread(() => count = ReadForSave(ctx, bus, form, transfers, text));
            }
            if (count < 0)
            {
                return;
            }
            try
            {
                using StreamWriter output = new StreamWriter(path, false);
                output.Write(text.GetStringBuilder());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ctx.Output.WriteError("bus.save: " + ex.Message);
                return;
            }
            ctx.Output.WriteLine("Saved " + count.ToString(CultureInfo.InvariantCulture) + (transfers ? " transfers to " : " records to ") + path + ".");
        }

        private static string EndingFormat(string path)
        {
            string ending = Path.GetExtension(path);
            return ending.Equals(".csv", StringComparison.OrdinalIgnoreCase) ? "csv"
                : ending.Equals(".json", StringComparison.OrdinalIgnoreCase) ? "json" : "text";
        }

        // Puts what bus.save writes into text; -1 after an error, which is then written.
        private int ReadForSave(ICommandContext ctx, string bus, BusTraceFormat form, bool transfers, StringWriter text)
        {
            if (transfers)
            {
                if (!TryGetTransfers(ctx, "bus.save", bus, out IBusTransferSource? source, out double clock))
                {
                    return -1;
                }
                BusTraceWriter.WriteTransfers(text, source!, source!.Transfers, form, clock, true, true);
                return source.Transfers.Count;
            }
            if (!TryGetTimeline(ctx, bus, out BusTraceTimeline? timeline, out bool all) || !TryGetMachine(ctx, out MachineBase machine))
            {
                return -1;
            }
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>();
            timeline!.Read(0, false, 0, int.MaxValue, entries);
            BusTraceWriter.Write(text, entries, form, machine.CpuClockHz, all);
            return entries.Count;
        }

        // One bus's records, or with "all" those of every bus and the CPU trace.
        private bool TryGetTimeline(ICommandContext ctx, string bus, out BusTraceTimeline? timeline, out bool all)
        {
            timeline = null;
            all = string.Equals(bus.Trim(), "all", StringComparison.OrdinalIgnoreCase);
            if (all)
            {
                if (!TryGetMachine(ctx, out MachineBase machine))
                {
                    return false;
                }
                timeline = new BusTraceTimeline(machine.DebugBuses.Buses, machine.Cpu);
                return true;
            }
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace))
            {
                return false;
            }
            timeline = TimelineOf(trace);
            return true;
        }

        private bool TryGetTransfers(ICommandContext ctx, string command, string bus, out IBusTransferSource? source, out double clockHz)
        {
            source = null;
            clockHz = 0;
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace) || !TryGetMachine(ctx, out MachineBase machine))
            {
                return false;
            }
            source = trace as IBusTransferSource;
            clockHz = machine.CpuClockHz;
            if (source == null)
            {
                ctx.Output.WriteError(command + ": the " + trace.Name + " bus does not group its records into transfers; read them with bus.dump.");
                return false;
            }
            return true;
        }

        private static DebugBusEntry EntryOf(MachineBase machine, IBusTraceSource trace)
        {
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            int at = 0;
            while (!ReferenceEquals(buses[at].Trace, trace))
            {
                at++;
            }
            return buses[at];
        }

        // After a refused event: what the bus knows, and the usual mistake of an option behind it.
        private static string EventHelp(IBusTraceSource trace, string? what)
        {
            return (what != null && what.Contains("--", StringComparison.Ordinal) ? " Options go before the event." : string.Empty)
                + " This bus knows: " + BusTraceWatch.HelpFor(trace) + ".";
        }

        private static void WriteLines(ICommandContext ctx, StringWriter text)
        {
            string[] lines = text.ToString().TrimEnd('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines.Length > 1 || lines[i].Length > 0)
                {
                    ctx.Output.WriteLine(lines[i].TrimEnd('\r'));
                }
            }
        }

        private static void WriteAnswer(ICommandContext ctx, BusEventWait wait, string what, bool json, double clockHz, int milliseconds)
        {
            if (json)
            {
                StringWriter text = new StringWriter();
                BusTraceWriter.WriteWait(text, wait, what.Trim(), clockHz);
                WriteLines(ctx, text);
                return;
            }
            ctx.Output.WriteLine(wait.IsFound
                ? "It came: #" + wait.Record.ToString(CultureInfo.InvariantCulture) + "  t=" + wait.Time.ToString(CultureInfo.InvariantCulture) + "  " + wait.Words
                : "It did not come within " + SecondsOf(milliseconds) + " s: " + what.Trim() + ". A machine that is paused makes no events.");
        }

        private static string SecondsOf(int milliseconds) => (milliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        /// A bus.wait typed in the window: the command is long done when the event comes or the time is
        /// up, and one of the two writes the answer.
        /// </summary>
        private sealed class LaterAnswer
        {
            private readonly ICommandContext _ctx;
            private readonly string _what;
            private readonly bool _json;
            private Timer? _timer;
            private int _answered;

            public LaterAnswer(ICommandContext ctx, string what, bool json)
            {
                _ctx = ctx;
                _what = what;
                _json = json;
            }

            public double ClockHz { get; set; }

            public void Start(BusEventWait wait, int milliseconds)
            {
                _timer = new Timer(_ => TimeIsUp(wait, milliseconds), null, milliseconds, Timeout.Infinite);
            }

            // On the machine's thread, right when the event comes.
            public void Found(BusEventWait wait)
            {
                Answer(wait, 0);
            }

            private void TimeIsUp(BusEventWait wait, int milliseconds)
            {
                _ctx.InvokeOnMachineThread(wait.Stop);
                Answer(wait, milliseconds);
                _timer!.Dispose();
                wait.Dispose();
            }

            private void Answer(BusEventWait wait, int milliseconds)
            {
                if (Interlocked.Exchange(ref _answered, 1) == 0)
                {
                    WriteAnswer(_ctx, wait, _what, _json, ClockHz, milliseconds);
                }
            }
        }
    }
}
