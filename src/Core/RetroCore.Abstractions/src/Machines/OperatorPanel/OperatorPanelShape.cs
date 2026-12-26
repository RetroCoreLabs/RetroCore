//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>What a printed or inert part of a panel looks like.</summary>
    public enum OperatorPanelShapeKind
    {
        /// <summary>A white outline.</summary>
        WhiteBox,

        /// <summary>A black outline.</summary>
        BlackBox,

        /// <summary>A black strip with white text.</summary>
        Strip,

        /// <summary>A paper card with black text, one line per text line.</summary>
        Card,

        /// <summary>Text in the panel's ink, centred in the width.</summary>
        Text,

        /// <summary>A black line from the top left to the bottom right corner of the area.</summary>
        Line,

        /// <summary>A knob that does nothing here, its name above it.</summary>
        Knob,

        /// <summary>A lever switch that does nothing here.</summary>
        Lever,

        /// <summary>A key that does nothing here.</summary>
        Key,

        /// <summary>A red pull knob with its text.</summary>
        Pull,

        /// <summary>A lamp that is never lit: the emulator has nothing that drives it.</summary>
        DarkLamp,

        /// <summary>A pointer meter, not driven.</summary>
        Meter,

        /// <summary>An hour meter, not driven; its text is the printed digits.</summary>
        HourMeter,

        /// <summary>A key lock.</summary>
        KeyLock,
    }

    /// <summary>
    /// A printed or inert part of a drawn panel: lines, boxes, names, and the maintenance parts of
    /// the real panel that have no function in an emulator. Nothing here can be clicked.
    /// </summary>
    public readonly struct OperatorPanelShape
    {
        /// <summary>Make one.</summary>
        /// <param name="kind">What it looks like.</param>
        /// <param name="x">Left edge, panel units.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="text">Its text; lines separated by a line feed.</param>
        /// <param name="size">Text size, panel units.</param>
        public OperatorPanelShape(OperatorPanelShapeKind kind, double x, double y, double width, double height, string text, double size)
        {
            Kind = kind;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Text = text ?? string.Empty;
            Size = size;
        }

        /// <summary>Gets what it looks like.</summary>
        public OperatorPanelShapeKind Kind { get; }

        /// <summary>Gets the left edge.</summary>
        public double X { get; }

        /// <summary>Gets the top edge.</summary>
        public double Y { get; }

        /// <summary>Gets the width.</summary>
        public double Width { get; }

        /// <summary>Gets the height.</summary>
        public double Height { get; }

        /// <summary>Gets the text.</summary>
        public string Text { get; }

        /// <summary>Gets the text size.</summary>
        public double Size { get; }
    }

    /// <summary>One position of a roller: the legend printed on it.</summary>
    public sealed class OperatorRollerLegend
    {
        /// <summary>Make one.</summary>
        /// <param name="headings">Headings over runs of lamps, as "first-last:text" separated by a line feed.</param>
        /// <param name="captions">One caption per lamp from the left, separated by '|'; missing ones are blank.</param>
        public OperatorRollerLegend(string headings, string captions)
        {
            Headings = headings.Length == 0 ? System.Array.Empty<string>() : headings.Split('\n');
            Captions = captions.Length == 0 ? System.Array.Empty<string>() : captions.Split('|');
        }

        /// <summary>Gets the headings, each "first-last:text".</summary>
        public string[] Headings { get; }

        /// <summary>Gets the caption of each lamp from the left.</summary>
        public string[] Captions { get; }
    }
}
