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
    /// Tells why a panel element has no effect right now. Called often and from the UI thread: it
    /// must read plain fields and change nothing.
    /// </summary>
    /// <returns>The reason in plain words, or null when the element works now.</returns>
    public delegate string? OperatorInactiveReason();

    /// <summary>
    /// One thing on a machine's operator panel: a key, a lamp, and later lamp rows and switches.
    /// </summary>
    /// <remarks>
    /// <para>A machine describes its panel as a list of these (<see cref="IOperatorPanelMachine.OperatorPanel"/>).
    /// The window app draws them in one standard "Operator panel" strip and retrocore-cli offers them
    /// as the <c>panel.*</c> commands; neither host knows the machine.</para>
    /// <para><b>Adding a new kind later.</b> A new element (a row of lamps showing an N-bit value, a
    /// toggle switch, a row of toggle switches giving a value, a rotary switch with named positions)
    /// is a new class derived from this one. A host that does not know a kind skips it, so adding one
    /// breaks no machine and no host. See <c>src/docs/architecture/operator-panel.md</c>.</para>
    /// </remarks>
    public abstract class OperatorPanelElement
    {
        /// <summary>Left edge; -1 for not drawn.</summary>
        private int _x = -1;

        /// <summary>Top edge; -1 for not drawn.</summary>
        private int _y = -1;

        /// <summary>Width on an original panel.</summary>
        private int _width;

        /// <summary>Height on an original panel.</summary>
        private int _height;

        /// <summary>Make an element.</summary>
        /// <param name="name">The command name: lower case, no spaces, such as <c>load</c>.</param>
        /// <param name="label">The text on the panel, such as <c>LOAD</c>.</param>
        /// <param name="help">What it does, in plain words (tooltip and command help).</param>
        /// <exception cref="ArgumentException">When the name is empty or holds a space.</exception>
        protected OperatorPanelElement(string name, string label, string help)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf(' ') >= 0)
            {
                throw new ArgumentException("An operator panel name must be one word with no spaces, such as load.", nameof(name));
            }

            Name = name;
            Label = string.IsNullOrEmpty(label) ? name : label;
            Help = help ?? string.Empty;
        }

        /// <summary>Gets the command name (lower case, no spaces), used by <c>panel.press</c>.</summary>
        public string Name { get; }

        /// <summary>Gets the text shown on the panel.</summary>
        public string Label { get; }

        /// <summary>Gets what the element does, in plain words.</summary>
        public string Help { get; }

        /// <summary>
        /// Gets or sets the section of the panel the element belongs to, such as <c>System control</c>;
        /// null for none. Hosts may use it to group elements; today the strip shows one row.
        /// </summary>
        public string? Group { get; init; }

        /// <summary>
        /// Gets or sets what tells why the element has no effect right now; null for an element that
        /// always works. A host draws an element that has no effect slightly dimmed and does
        /// nothing on a click; the reason is its tooltip.
        /// </summary>
        public OperatorInactiveReason? Inactive { get; init; }

        /// <summary>
        /// Gets why the element has no effect right now, in plain words, or null when it works.
        /// </summary>
        public virtual string? InactiveReason => Inactive?.Invoke();

        /// <summary>
        /// Gets or sets the left edge of the element on a drawn panel, in panel units
        /// (<see cref="OperatorPanelLayout"/>); -1 when the element is not placed (the strip and
        /// the text panel do not need a place).
        /// </summary>
        public int X { get => _x; init => _x = value; }

        /// <summary>
        /// Gets or sets a value indicating whether the window app's toolbar strip shows the element
        /// (true by default). A full panel sets it false on controls that belong only on the drawn
        /// panel, so the toolbar keeps the few keys used every day.
        /// </summary>
        public bool OnStrip { get; init; } = true;

        /// <summary>
        /// Gets or sets the top edge of the element on a drawn panel, in panel units; -1 when the
        /// element is not placed.
        /// </summary>
        public int Y { get => _y; init => _y = value; }

        /// <summary>Gets the width on an original panel (<see cref="OperatorPanelLayout.IsOriginal"/>); 0 for the usual size.</summary>
        public int Width { get => _width; init => _width = value; }

        /// <summary>Gets the height on an original panel; 0 for the usual size.</summary>
        public int Height { get => _height; init => _height = value; }

        /// <summary>Put the element somewhere else, while its panel is being built.</summary>
        /// <param name="x">Left edge, panel units.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="width">Width; 0 for the usual size.</param>
        /// <param name="height">Height; 0 for the usual size.</param>
        public void PlaceAt(int x, int y, int width, int height)
        {
            _x = x;
            _y = y;
            _width = width;
            _height = height;
        }
    }
}
