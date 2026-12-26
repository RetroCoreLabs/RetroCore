//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// A labelled box on a drawn panel, such as "OPERATOR CONTROL" or "ROLLER INDICATORS".
    /// </summary>
    public sealed class OperatorPanelSection
    {
        /// <summary>Make a section.</summary>
        /// <param name="title">The printed title; empty for none.</param>
        /// <param name="x">Left edge in panel units.</param>
        /// <param name="y">Top edge in panel units.</param>
        /// <param name="width">Width in panel units.</param>
        /// <param name="height">Height in panel units.</param>
        public OperatorPanelSection(string title, int x, int y, int width, int height)
        {
            Title = title ?? string.Empty;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>
        /// Gets the printed title.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// Gets the left edge.
        /// </summary>
        public int X { get; }

        /// <summary>
        /// Gets the top edge.
        /// </summary>
        public int Y { get; }

        /// <summary>
        /// Gets the width.
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// Gets the height.
        /// </summary>
        public int Height { get; }
    }

    /// <summary>
    /// How a drawn panel looks: its size and labelled sections. Each element carries its own place
    /// (<see cref="OperatorPanelElement.X"/>, <see cref="OperatorPanelElement.Y"/>).
    /// </summary>
    /// <remarks>
    /// Written in C# in each machine's own package (Ronny 2026-12-02), after the original panel's
    /// grouping and labels. No picture of the original is shipped; the host draws it.
    /// </remarks>
    public sealed class OperatorPanelLayout
    {
        /// <summary>Make a layout.</summary>
        /// <param name="title">The panel's name, such as <c>IBM System/360 Model 65</c>.</param>
        /// <param name="width">Width in panel units (a unit is one pixel at 100 percent).</param>
        /// <param name="height">Height in panel units.</param>
        /// <param name="sections">The labelled boxes, drawn first.</param>
        public OperatorPanelLayout(string title, int width, int height, OperatorPanelSection[] sections)
        {
            Title = title ?? string.Empty;
            Width = width;
            Height = height;
            Sections = sections ?? Array.Empty<OperatorPanelSection>();
        }

        /// <summary>
        /// Gets the panel's name.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// Gets the width in panel units.
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// Gets the height in panel units.
        /// </summary>
        public int Height { get; }

        /// <summary>
        /// Gets the labelled sections.
        /// </summary>
        public OperatorPanelSection[] Sections { get; }

        /// <summary>
        /// Gets a value indicating whether the panel is drawn as its original: one flat face with the
        /// <see cref="Shapes"/> printed on it, and every element at its own <see cref="OperatorPanelElement.Width"/>.
        /// </summary>
        public bool IsOriginal { get; init; }

        /// <summary>Gets the printed and inert parts, drawn under the elements.</summary>
        public OperatorPanelShape[] Shapes { get; init; } = Array.Empty<OperatorPanelShape>();
    }

    /// <summary>
    /// A machine whose operator panel has live lamp values and a drawn layout, on top of the keys
    /// and lamps of <see cref="IOperatorPanelMachine"/>.
    /// </summary>
    /// <remarks>
    /// The element list and the layout may be replaced when a machine setting changes (the System/370
    /// panel model, for example); hosts compare the list reference and build again when it changes.
    /// </remarks>
    public interface IOperatorPanelLiveMachine : IOperatorPanelMachine
    {
        /// <summary>
        /// Gets the live lamp values.
        /// </summary>
        OperatorPanelValues PanelValues { get; }

        /// <summary>
        /// Gets how the panel is drawn, or null when it has no drawn layout.
        /// </summary>
        OperatorPanelLayout? PanelLayout { get; }

        /// <summary>
        /// Gets a value indicating whether the drawn operator panel is the machine's main display.
        /// </summary>
        /// <remarks>
        /// <para>True for a machine that has no screen of its own and whose operator panel is what
        /// a person looks at (the IBM System/360 and System/370: lamps, dials and keys; the
        /// operator's console is a separate typewriter device). A window host then shows the drawn
        /// panel, live and clickable, in its main display, and gives the machine's console ports
        /// their own terminal tabs, the same tabs serial ports get. A text host that cannot draw a
        /// panel ignores this and keeps the console as its main display.</para>
        /// <para>Only counts when <see cref="PanelLayout"/> is not null: with no drawn layout there
        /// is nothing to show. Hosts ask through <see cref="OperatorPanels.IsMainDisplay"/>.</para>
        /// </remarks>
        bool PanelIsMainDisplay { get; }

        /// <summary>
        /// Fill a snapshot from the machine's values now. Machine thread only.
        /// </summary>
        /// <param name="target">The snapshot, made for <see cref="OperatorPanelValues.Sources"/> values.</param>
        void CapturePanel(OperatorPanelSnapshot target);
    }
}
