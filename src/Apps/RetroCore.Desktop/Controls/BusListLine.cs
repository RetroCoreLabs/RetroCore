//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>What a line in a list of the Bus Activity window is about, which gives it its sign.</summary>
    public enum BusListLineKind
    {
        /// <summary>It went as it should.</summary>
        Plain,

        /// <summary>It went wrong.</summary>
        Problem,

        /// <summary>It ended otherwise than wished, and that is no fault, e.g. no disc in the drive.</summary>
        Note,

        /// <summary>A mark the user put in.</summary>
        Mark,
    }

    /// <summary>One line of a list in the Bus Activity window: a line of the story, or one record.</summary>
    public sealed class BusListLine
    {
        private const string MarkIcon = "M3.5,14.5 L3.5,2 L12,2 L10,5 L12,8 L3.5,8";

        /// <summary>Gets the bus it was on.</summary>
        public string BusId { get; private init; } = string.Empty;

        /// <summary>Gets the number of the record it begins with, which puts it in order.</summary>
        public long Record { get; private init; }

        /// <summary>Gets the number of the transfer it begins with; 0 for a record or a mark.</summary>
        public int Id { get; private init; }

        /// <summary>Gets when, in seconds from the start of the machine.</summary>
        public string Time { get; private init; } = string.Empty;

        /// <summary>Gets the words in bold that begin it: who it is about.</summary>
        public string Lead { get; private init; } = string.Empty;

        /// <summary>Gets the words.</summary>
        public string Text { get; private init; } = string.Empty;

        /// <summary>Gets the second row: why it went wrong.</summary>
        public string Under { get; private init; } = string.Empty;

        /// <summary>Gets how long it took.</summary>
        public string Took { get; private init; } = string.Empty;

        /// <summary>Gets the name of the theme's brush for its icon or bar.</summary>
        public string BrushKey { get; private init; } = "SecondaryTextBrush";

        /// <summary>Gets the line icon; empty for a bar in the colour instead.</summary>
        public string Icon { get; private init; } = string.Empty;

        /// <summary>Gets what it is about.</summary>
        public BusListLineKind Kind { get; private init; }

        /// <summary>Gets the line of the story it shows; null for a record.</summary>
        public BusStoryLine? Story { get; private init; }

        /// <summary>Gets the trace of the bus a record's line is from; null for a transfer, a mark and the processor's trace.</summary>
        public RetroCore.Abstractions.Diagnostics.IBusTraceSource? Trace { get; private init; }

        /// <summary>Gets the record of a record's line; only when <see cref="Trace"/> is not null.</summary>
        public RetroCore.Abstractions.Diagnostics.BusTraceRecord RecordData { get; private init; }

        /// <summary>A line of the story.</summary>
        /// <param name="story">The line.</param>
        /// <param name="icon">The icon of the device.</param>
        /// <param name="brushKey">The colour of the device.</param>
        /// <param name="nameBus">Whether the bus is named, for a list of several buses.</param>
        /// <returns>The line.</returns>
        public static BusListLine Of(BusStoryLine story, string icon, string brushKey, bool nameBus)
        {
            BusListLineKind kind = story.IsMark ? BusListLineKind.Mark : story.IsFailed ? BusListLineKind.Problem
                : story.IsNote ? BusListLineKind.Note : BusListLineKind.Plain;
            // The sentence of a block device begins with its name and a colon, which stands out in bold.
            int colon = story.IsMark ? -1 : story.Text.IndexOf(": ", StringComparison.Ordinal);
            string lead = colon > 0 ? story.Text.Substring(0, colon + 1) : string.Empty;
            return new BusListLine
            {
                BusId = nameBus ? story.BusId : string.Empty,
                Record = story.Record,
                Id = story.First?.Id ?? 0,
                Time = story.Time,
                Lead = lead,
                Text = colon > 0 ? story.Text.Substring(colon + 1) : story.Text,
                Under = story.Cause,
                Took = story.Took,
                Icon = kind == BusListLineKind.Plain ? icon : kind == BusListLineKind.Mark ? MarkIcon : LineIcons.WarningSign,
                BrushKey = kind == BusListLineKind.Plain ? brushKey : kind == BusListLineKind.Problem ? "ErrorPanelTextBrush" : "WarningBrush",
                Kind = kind,
                Story = story,
            };
        }

        /// <summary>One record.</summary>
        /// <param name="entry">The record in words.</param>
        /// <param name="brushKey">The colour of its bus, or of its kind.</param>
        /// <param name="nameBus">Whether the bus is named, for a list of several buses.</param>
        /// <param name="clockHz">The clock of its time.</param>
        /// <returns>The line.</returns>
        public static BusListLine Of(in BusTraceTimelineEntry entry, string brushKey, bool nameBus, double clockHz)
        {
            return new BusListLine
            {
                BusId = nameBus && !entry.IsMarker ? entry.BusId : string.Empty,
                Record = entry.Number,
                Time = clockHz > 0 ? (entry.Time / clockHz).ToString("0.000000", CultureInfo.InvariantCulture) : entry.Time.ToString(CultureInfo.InvariantCulture),
                Lead = "#" + entry.Number.ToString(CultureInfo.InvariantCulture),
                Text = entry.IsMarker ? entry.Text + (nameBus ? " (on " + entry.MarkerBuses + ")" : string.Empty) : entry.Text,
                Icon = entry.IsMarker ? MarkIcon : string.Empty,
                BrushKey = entry.IsMarker ? "WarningBrush" : brushKey,
                Kind = entry.IsMarker ? BusListLineKind.Mark : BusListLineKind.Plain,
                Trace = entry.Trace,
                RecordData = entry.Record,
            };
        }

        /// <summary>Puts two lines in order of time.</summary>
        /// <param name="other">The other one.</param>
        /// <returns>Below 0 when this one is older, 0 when they are the same line.</returns>
        public int CompareTo(BusListLine other)
        {
            int order = Record.CompareTo(other.Record);
            if (order == 0) order = Id.CompareTo(other.Id);
            return order == 0 ? string.CompareOrdinal(BusId, other.BusId) : order;
        }

        /// <summary>Tells whether the other one draws the same.</summary>
        /// <param name="other">The other one.</param>
        /// <returns>True when nothing needs drawing again.</returns>
        public bool LooksAs(BusListLine other)
        {
            return Text == other.Text && Under == other.Under && Took == other.Took && Kind == other.Kind && Lead == other.Lead
                && Icon == other.Icon && BrushKey == other.BrushKey && Time == other.Time;
        }

        /// <summary>Gives the whole line in words.</summary>
        /// <returns>The words.</returns>
        public override string ToString()
        {
            return Time + "  " + (BusId.Length > 0 ? BusId + "  " : string.Empty) + (Kind == BusListLineKind.Mark ? "mark: " : string.Empty)
                + Lead + (Lead.Length > 0 && !Text.StartsWith(' ') ? " " : string.Empty) + Text
                + (Under.Length > 0 ? " (" + Under + ")" : string.Empty) + (Took.Length > 0 ? "  " + Took : string.Empty);
        }
    }
}
