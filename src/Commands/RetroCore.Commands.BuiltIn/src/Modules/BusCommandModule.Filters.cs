//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Commands.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The <c>bus.*</c> commands of the bus monitor filter: what a bus can be filtered on, the filters saved under a
    /// name, and following a bus through a filter.
    /// </summary>
    public sealed partial class BusCommandModule
    {
        private BusFilterStore? _filterStore;

        /// <summary>How long bus.follow waits for something new when no time is given, in milliseconds.</summary>
        public const int DefaultFollowMilliseconds = 10000;

        /// <summary>
        /// Gets or sets where the saved filters are kept; the user's own file in the settings folder until a test
        /// names another.
        /// </summary>
        public BusFilterStore FilterStore
        {
            get => _filterStore ??= BusFilterStore.ForUser();
            set => _filterStore = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// Prints the filter a bus records with, every filter word the bus knows and the filters saved for it.
        /// </summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.fields", Description = "Show what a bus can be filtered on: bus.fields iec. Prints the filter the bus records with now, every filter word of the bus with its values (the same words set what is recorded with bus.filter and what is shown with --show), and the filters saved for this kind of bus. --json gives {bus, kind, tracing, filter, fields:[{key, otherKeys, description, form, values:[{name, description, otherNames}] or lowest and highest}], saved:[{name, filter}]}.", RequiresMachineThread = true)]
        public void Fields(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it (e.g. iec).", Required = true)] string bus,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            if (!TryGetEntry(ctx, bus, out DebugBusEntry entry))
            {
                return;
            }
            List<BusSavedFilter> saved = new List<BusSavedFilter>();
            FilterStore.List(BusFilterStore.KindName(entry.Kind), saved);
            StringWriter text = new StringWriter();
            BusFilterWriter.Write(text, in entry, saved, json);
            WriteLines(ctx, text);
        }

        /// <summary>Saves a filter under a name, for the kind of bus named.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="name">The name to save under.</param>
        /// <param name="terms">The filter; the one the bus records with when omitted.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.filter.save", Description = "Save a filter under a name: bus.filter.save iec loads kind:bytes -command:unlisten. Without terms the filter the bus records with now is saved. A filter is saved for the kind of bus (every IEC bus of every machine), in the file bus-filters.txt of the settings folder; the bus monitor window shows the same ones. A name is letters, digits, - and _. Saving under a name that is taken replaces it.", RequiresMachineThread = true)]
        public void FilterSave(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it.", Required = true)] string bus,
            [Arg(Name = "name", Description = "The name to save under.", Required = true)] string name,
            [Arg(Name = "terms", Description = "The filter, e.g. kind:bytes -command:unlisten. Omit to save the filter the bus records with.", Rest = true)] string terms,
            ICommandContext ctx)
        {
            if (!TryGetEntry(ctx, bus, out DebugBusEntry entry))
            {
                return;
            }
            string text = string.IsNullOrWhiteSpace(terms) ? entry.Trace!.FilterText : terms.Trim();
            if (text.Length == 0)
            {
                ctx.Output.WriteError("bus.filter.save: there is no filter to save. Give the terms, or set one first with bus.filter.");
                return;
            }
            if (!BusTraceFilterText.TryParseShown(text, new List<BusTraceFilterTerm>(), out string error)
                || !FilterStore.TrySave(BusFilterStore.KindName(entry.Kind), name.Trim(), text, out error))
            {
                ctx.Output.WriteError("bus.filter.save: " + error);
                return;
            }
            ctx.Output.WriteLine("Saved '" + name.Trim() + "' for " + BusFilterStore.KindName(entry.Kind) + " buses: " + text);
        }

        /// <summary>Makes a saved filter the one a bus records with.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="name">The name the filter was saved under.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.filter.load", Description = "Record with a saved filter: bus.filter.load iec loads. The same as bus.filter with the saved terms. To only show through a saved filter, and record as before, give @name to --show: bus.dump iec --show=@loads.", RequiresMachineThread = true)]
        public void FilterLoad(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it.", Required = true)] string bus,
            [Arg(Name = "name", Description = "The name the filter was saved under.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!TryGetEntry(ctx, bus, out DebugBusEntry entry) || !TryGetSaved(ctx, "bus.filter.load", in entry, name, out string text))
            {
                return;
            }
            IBusTraceSource trace = entry.Trace!;
            if (!trace.TrySetFilter(text, out string error))
            {
                ctx.Output.WriteError("bus.filter.load: the saved filter '" + text + "' was refused: " + error);
                return;
            }
            ctx.Output.WriteLine(trace.Name + " trace records only: " + trace.FilterText);
        }

        /// <summary>Lists the saved filters.</summary>
        /// <param name="bus">The bus whose kind to list; every kind when omitted.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.filter.list", Description = "List the saved filters: kind of bus, name, filter. Give a bus to list only those of its kind: bus.filter.list iec. --json gives {saved:[{kind, name, filter}]}.", RequiresMachineThread = true)]
        public void FilterList(
            [Arg(Name = "bus", Description = "A bus id or name; omit for the filters of every kind of bus.", Required = false)] string bus,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            string? kind = null;
            if (!string.IsNullOrWhiteSpace(bus))
            {
                if (!TryGetEntry(ctx, bus, out DebugBusEntry entry))
                {
                    return;
                }
                kind = BusFilterStore.KindName(entry.Kind);
            }
            List<BusSavedFilter> saved = new List<BusSavedFilter>();
            FilterStore.List(kind, saved);
            StringWriter text = new StringWriter();
            BusFilterWriter.WriteSaved(text, saved, json);
            WriteLines(ctx, text);
        }

        /// <summary>Takes a saved filter away.</summary>
        /// <param name="bus">The bus's id or name.</param>
        /// <param name="name">The name the filter was saved under.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.filter.delete", Description = "Take a saved filter away: bus.filter.delete iec loads. What the bus records with now stays as it is.", RequiresMachineThread = true)]
        public void FilterDelete(
            [Arg(Name = "bus", Description = "The bus id or name, as bus.list shows it.", Required = true)] string bus,
            [Arg(Name = "name", Description = "The name the filter was saved under.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!TryGetEntry(ctx, bus, out DebugBusEntry entry))
            {
                return;
            }
            string kind = BusFilterStore.KindName(entry.Kind);
            if (FilterStore.TryDelete(kind, name.Trim(), out string error))
            {
                ctx.Output.WriteLine("The saved filter '" + name.Trim() + "' for " + kind + " buses is gone.");
                return;
            }
            ctx.Output.WriteError("bus.filter.delete: " + (error.Length > 0 ? error : "no filter '" + name.Trim() + "' is saved for " + kind + " buses." + SavedNames(kind)));
        }

        /// <summary>
        /// Follows a bus: gives what came after a record, and when nothing did, waits for the next event while the
        /// machine runs.
        /// </summary>
        /// <param name="bus">The bus's id or name, or <c>all</c>.</param>
        /// <param name="after">The number of the last record read; the newest one kept when omitted.</param>
        /// <param name="count">The most records to give.</param>
        /// <param name="show">A filter for what is given.</param>
        /// <param name="timeout">The longest time to wait for something new, in milliseconds.</param>
        /// <param name="json">True for JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bus.follow", Description = "Follow a bus while the machine runs: bus.follow iec --after=1200 --show=\"kind:bytes dir:in\". Gives the records after the one you name; when there is none yet, it waits until one comes or the time is up (--timeout, milliseconds of real time, default 10000, 0 does not wait). Without --after it starts behind the newest record kept, so only what happens from now on comes. --show takes the bus's filter words (bus.fields) or @name of a saved filter and changes nothing in what is recorded. The answer ends with the number to give as --after next time; call it again and again to get the events as they come. all follows every bus; the CPU trace does not end a wait. --json gives {clockHz, after, records:[{record, cycles, seconds, bus, text}]}. Waiting is for the MCP tool bus_follow; typed in the window, use bus.read.")]
        public void Follow(
            [Arg(Name = "bus", Description = "The bus id or name, or all.", Required = true)] string bus,
            [Opt(Name = "after", Description = "Only records with a higher number than this; omit to start behind the newest record.")] string after,
            [Opt(Name = "count", Description = "The most records to give (default 200).")] string count,
            [Opt(Name = "show", Description = "Give only what this filter shows, in the bus's filter words, or @name of a saved filter.")] string show,
            [Opt(Name = "timeout", Description = "The longest time to wait for something new, in milliseconds of real time (default 10000, 0 does not wait).")] string timeout,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            long from = -1;
            if (!string.IsNullOrWhiteSpace(after)
                && !long.TryParse(after.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out from))
            {
                ctx.Output.WriteError("bus.follow: --after is a record number, not '" + after + "'.");
                return;
            }
            int wanted = DefaultReadCount;
            if (!string.IsNullOrWhiteSpace(count)
                && (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out wanted) || wanted < 1))
            {
                ctx.Output.WriteError("bus.follow: --count is a number from 1, not '" + count + "'.");
                return;
            }
            int milliseconds = DefaultFollowMilliseconds;
            if (!string.IsNullOrWhiteSpace(timeout)
                && (!int.TryParse(timeout, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds) || milliseconds > LongestWaitMilliseconds))
            {
                ctx.Output.WriteError("bus.follow: --timeout is a number of milliseconds up to " + LongestWaitMilliseconds.ToString(CultureInfo.InvariantCulture) + ", not '" + timeout + "'.");
                return;
            }
            if (milliseconds > 0 && (ctx.IsOnMachineThread || !(ctx is IWaitingCommandContext)))
            {
                ctx.Output.WriteError("bus.follow cannot wait here: the machine or the window would stand still until it is done. Use the MCP tool bus_follow, give --timeout=0, or read with bus.read.");
                return;
            }

            // The machine runs on its own thread while this waits, so every look at it goes through that thread.
            BusTraceTimeline? timeline = null;
            bool all = false;
            double clockHz = 0;
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>();
            using ManualResetEventSlim news = new ManualResetEventSlim();
            BusTimelineRecorded tell = news.Set;
            ctx.InvokeOnMachineThread(() =>
            {
                if (!TryGetShownTimeline(ctx, "bus.follow", bus, show, out BusTraceTimeline? made, out all) || !TryGetMachine(ctx, out MachineBase machine))
                {
                    return;
                }
                if (milliseconds > 0 && !all && TryGetTrace(ctx, bus, out IBusTraceSource trace) && !trace.IsTracing)
                {
                    ctx.Output.WriteError("bus.follow: the " + trace.Name + " trace is off, so nothing new can come. Switch it on with: bus.trace on " + BusDebugRegistry.IdOf(trace.Name) + ".");
                    return;
                }
                timeline = made;
                clockHz = machine.CpuClockHz;
                if (from < 0)
                {
                    from = made!.NewestNumber();
                }
                made!.TellWhenRecorded(tell);
                made.Read(from + 1, false, 0, wanted, entries);
            });
            if (timeline == null)
            {
                return;
            }
            BusTraceTimeline reader = timeline;
            Stopwatch clock = Stopwatch.StartNew();
            while (entries.Count == 0)
            {
                long left = milliseconds - clock.ElapsedMilliseconds;
                if (left <= 0 || !news.Wait((int)left))
                {
                    break;
                }
                news.Reset();
                ctx.InvokeOnMachineThread(() => reader.Read(from + 1, false, 0, wanted, entries));
            }
            ctx.InvokeOnMachineThread(() => reader.TellWhenRecorded(null));

            long last = entries.Count > 0 ? entries[entries.Count - 1].Number : from;
            StringWriter text = new StringWriter();
            BusTraceWriter.Write(text, entries, json ? BusTraceFormat.Json : BusTraceFormat.Text, clockHz, all, last);
            WriteLines(ctx, text);
            if (!json)
            {
                ctx.Output.WriteLine((entries.Count == 0 ? "Nothing new. " : string.Empty) + "Read on with --after " + last.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }

        // The bus named, as the machine registered it, or an error saying which buses there are.
        private bool TryGetEntry(ICommandContext ctx, string bus, out DebugBusEntry entry)
        {
            entry = default;
            if (!TryGetTrace(ctx, bus, out IBusTraceSource trace) || !TryGetMachine(ctx, out MachineBase machine))
            {
                return false;
            }
            entry = EntryOf(machine, trace);
            return true;
        }

        // The saved filter of this name for the bus's kind, or an error naming the ones there are.
        private bool TryGetSaved(ICommandContext ctx, string command, in DebugBusEntry entry, string name, out string text)
        {
            string kind = BusFilterStore.KindName(entry.Kind);
            if (FilterStore.TryGet(kind, name.Trim(), out text))
            {
                return true;
            }
            ctx.Output.WriteError(command + ": no filter '" + name.Trim() + "' is saved for " + kind + " buses." + SavedNames(kind));
            return false;
        }

        // " Saved: a, b." for an error, or a hint how to save when there is none.
        private string SavedNames(string kind)
        {
            List<BusSavedFilter> saved = new List<BusSavedFilter>();
            FilterStore.List(kind, saved);
            if (saved.Count == 0)
            {
                return " None is saved yet (bus.filter.save).";
            }
            System.Text.StringBuilder names = new System.Text.StringBuilder(" Saved: ");
            for (int i = 0; i < saved.Count; i++)
            {
                names.Append(i > 0 ? ", " : string.Empty).Append(saved[i].Name);
            }
            return names.Append('.').ToString();
        }

        // The timeline of a bus, or of all, with the filter for what is shown set: the bus's filter words, or @name
        // of a saved filter. An error is written when the bus or the filter is not known.
        private bool TryGetShownTimeline(ICommandContext ctx, string command, string bus, string? show, out BusTraceTimeline? timeline, out bool all)
        {
            if (!TryGetTimeline(ctx, bus, out timeline, out all))
            {
                return false;
            }
            string text = show == null ? string.Empty : show.Trim();
            if (text.Length == 0)
            {
                return true;
            }
            if (text[0] == '@')
            {
                if (all)
                {
                    ctx.Output.WriteError(command + ": a saved filter is for one kind of bus; name the bus, not all.");
                    return false;
                }
                if (!TryGetEntry(ctx, bus, out DebugBusEntry entry) || !TryGetSaved(ctx, command, in entry, text.Substring(1), out text))
                {
                    return false;
                }
            }
            if (!timeline!.TrySetShown(text, out string error))
            {
                ctx.Output.WriteError(command + ": --show: " + error + (all ? string.Empty : " See the words of this bus with: bus.fields " + bus.Trim() + "."));
                return false;
            }
            return true;
        }
    }
}
