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
    /// Reads whether a lamp is lit. May be called from the UI thread, so it must only read one
    /// plain field (a bool) and change nothing.
    /// </summary>
    /// <returns>True when the lamp is lit.</returns>
    public delegate bool OperatorLampState();

    /// <summary>
    /// A single lamp on the operator panel, such as the LOAD, WAIT or SYSTEM lamp.
    /// </summary>
    /// <remarks>
    /// A lamp is a real light: hosts draw it in its own lamp colour, never in a theme colour, so lit
    /// and unlit look the same in every theme. A row of lamps showing an N-bit value (register,
    /// address) is a separate element kind still to come.
    /// </remarks>
    public sealed class OperatorLamp : OperatorPanelElement
    {
        private readonly OperatorLampState _state;

        /// <summary>Make a lamp.</summary>
        /// <param name="name">The name, such as <c>load</c>.</param>
        /// <param name="label">The text beside the lamp, such as <c>LOAD</c>.</param>
        /// <param name="help">What the lamp shows, in plain words.</param>
        /// <param name="state">Reads whether it is lit; a plain field read, safe from any thread.</param>
        public OperatorLamp(string name, string label, string help, OperatorLampState state)
            : base(name, label, help)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }

        /// <summary>Gets a value indicating whether the lamp is lit now.</summary>
        public bool IsLit => _state();

        /// <summary>
        /// Gets or sets the panel value (an index into <see cref="OperatorPanelValues"/>) whose bit
        /// drives this lamp's glow on a drawn panel; -1 when the lamp has no sampled value and is
        /// drawn fully on or off from <see cref="IsLit"/>.
        /// </summary>
        public int Source { get; init; } = -1;

        /// <summary>
        /// Gets or sets the bit of <see cref="Source"/> that drives the lamp (0 = lowest bit).
        /// </summary>
        public int Bit { get; init; }

        /// <summary>
        /// Gets or sets the colour of the lit lamp.
        /// </summary>
        public OperatorLampColour Colour { get; init; } = OperatorLampColour.WarmWhite;
    }
}
