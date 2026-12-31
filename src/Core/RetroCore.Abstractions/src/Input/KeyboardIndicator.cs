//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// The static definition of one indicator lamp (LED) on a virtual keyboard: where it
    /// sits, what it is called, and the colours it shows when lit and unlit.
    /// </summary>
    /// <remarks>
    /// This is the DEFINITION only — it carries no live on/off value. The lamp's current
    /// state is reported separately and live by the owning machine
    /// (<c>IVirtualKeyboardMachine.TryGetIndicatorState</c>), which the machine pushes in
    /// from a chip signal (e.g. a 74LS259 addressable-latch output line, or a cassette
    /// motor relay). Keeping the definition and the live state apart lets the layout be
    /// built once and the lamp blink from hardware state without rebuilding it.
    /// <para>
    /// Placement (see <see cref="IndicatorPlacement"/>):
    ///  - <see cref="IndicatorPlacement.OnKey"/> — the lamp is drawn inside a key whose
    ///    <c>KeyDefinition.Indicator</c> references this same <see cref="Id"/>; the
    ///    <see cref="Row"/> / <see cref="Column"/> are ignored (the key positions it).
    ///  - <see cref="IndicatorPlacement.Standalone"/> — the lamp is free-standing and
    ///    positioned by its own <see cref="Row"/> / <see cref="Column"/> in key-units.
    /// </para>
    /// </remarks>
    public sealed class KeyboardIndicator
    {
        /// <summary>
        /// Initializes a new <see cref="KeyboardIndicator"/>.
        /// </summary>
        /// <param name="id">
        /// A stable id (for example <c>capslock</c>) the machine reports live state for.
        /// </param>
        /// <param name="label">
        /// A short human-readable label printed by the lamp (for example <c>CAPS LOCK</c>).
        /// </param>
        /// <param name="placement">
        /// Whether the lamp is drawn inside a key or stands alone.
        /// </param>
        /// <param name="row">
        /// Row position in key-units for a standalone lamp (ignored for an on-key lamp).
        /// </param>
        /// <param name="column">
        /// Column position in key-units for a standalone lamp (ignored for an on-key lamp).
        /// </param>
        /// <param name="onColorArgb">
        /// The lit colour, packed 0xAARRGGBB.
        /// </param>
        /// <param name="offColorArgb">
        /// The unlit colour, packed 0xAARRGGBB.
        /// </param>
        /// <param name="onKeyX">
        /// Where the middle of an on-key lamp sits across the key, from 0 (left edge) to 1 (right edge);
        /// not a number for the top right corner.
        /// </param>
        /// <param name="onKeyY">
        /// Where the middle of an on-key lamp sits down the key, from 0 (top edge) to 1 (bottom edge);
        /// not a number for the top right corner.
        /// </param>
        public KeyboardIndicator(string id, string label, IndicatorPlacement placement,
            double row, double column, uint onColorArgb, uint offColorArgb,
            double onKeyX = double.NaN, double onKeyY = double.NaN)
        {
            Id = id;
            Label = label;
            Placement = placement;
            Row = row;
            Column = column;
            OnColorArgb = onColorArgb;
            OffColorArgb = offColorArgb;
            OnKeyX = onKeyX;
            OnKeyY = onKeyY;
        }

        /// <summary>Gets the stable id the machine reports live state for.</summary>
        /// <value>The indicator id.</value>
        public string Id { get; }

        /// <summary>Gets the short human-readable label.</summary>
        /// <value>The label text.</value>
        public string Label { get; }

        /// <summary>Gets whether the lamp is drawn inside a key or stands alone.</summary>
        /// <value>The placement.</value>
        public IndicatorPlacement Placement { get; }

        /// <summary>Gets the standalone row position in key-units (ignored when on-key).</summary>
        /// <value>The row position.</value>
        public double Row { get; }

        /// <summary>Gets the standalone column position in key-units (ignored when on-key).</summary>
        /// <value>The column position.</value>
        public double Column { get; }

        /// <summary>Gets the lit colour packed as 0xAARRGGBB.</summary>
        /// <value>The on colour.</value>
        public uint OnColorArgb { get; }

        /// <summary>Gets the unlit colour packed as 0xAARRGGBB.</summary>
        /// <value>The off colour.</value>
        public uint OffColorArgb { get; }

        /// <summary>
        /// Gets where the middle of an on-key lamp sits across the key.
        /// </summary>
        /// <value>
        /// From 0 (left edge) to 1 (right edge); not a number for the top right corner.
        /// </value>
        public double OnKeyX { get; }

        /// <summary>
        /// Gets where the middle of an on-key lamp sits down the key.
        /// </summary>
        /// <value>
        /// From 0 (top edge) to 1 (bottom edge); not a number for the top right corner.
        /// </value>
        public double OnKeyY { get; }
    }
}
