//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// A single key on a virtual keyboard: where it sits, how it looks, and what it sends.
    /// </summary>
    /// <remarks>
    /// Geometry is in key-units relative to the owning <see cref="KeyboardSection"/> origin
    /// (1.0 = one standard key). Fractional <see cref="Column"/> allows row staggering; a
    /// <see cref="KeyCategory.Spacer"/> fills a gap. A modifier key sets <see cref="LatchModifier"/>;
    /// pressing it toggles that modifier so following key presses pick the matching
    /// <see cref="KeyOutput"/>.
    /// </remarks>
    public sealed class KeyDefinition
    {
        /// <summary>
        /// Initializes a new <see cref="KeyDefinition"/>.
        /// </summary>
        /// <param name="row">
        /// Row position in key-units within the section.
        /// </param>
        /// <param name="column">
        /// Column position in key-units within the section.
        /// </param>
        /// <param name="width">
        /// Width in key-units.
        /// </param>
        /// <param name="height">
        /// Height in key-units.
        /// </param>
        /// <param name="category">
        /// The key's classification.
        /// </param>
        /// <param name="renderMode">
        /// How the renderer should draw the key.
        /// </param>
        /// <param name="colorKey">
        /// An optional theme colour token, or the key's own colour as #RRGGBB.
        /// </param>
        /// <param name="latchModifier">
        /// The modifier this key latches, or <see cref="KeyModifier.None"/> for a normal key.
        /// </param>
        /// <param name="legends">
        /// The printed legends.
        /// </param>
        /// <param name="outputs">
        /// The per-modifier outputs.
        /// </param>
        /// <param name="matrixRow">
        /// The electrical matrix row, or -1 when not applicable.
        /// </param>
        /// <param name="matrixColumn">
        /// The electrical matrix column, or -1 when not applicable.
        /// </param>
        /// <param name="indicator">
        /// An optional indicator lamp drawn inside this key (an on-key LED, such as a
        /// CAPS LOCK key's own lamp), or <c>null</c> when the key carries no lamp. Its
        /// live on/off state is reported by the machine via the lamp's
        /// <see cref="KeyboardIndicator.Id"/>.
        /// </param>
        /// <param name="id">
        /// The key's name on the machine's own keyboard (a position such as <c>B54</c>), or
        /// <c>null</c> when the layout gives none.
        /// </param>
        /// <param name="pcKeys">
        /// The PC keys that press this key, or <c>null</c> when the layout does not say.
        /// </param>
        /// <param name="shape">
        /// The key's shape when it is not a plain rectangle in one colour, or <c>null</c>.
        /// </param>
        public KeyDefinition(
            double row,
            double column,
            double width,
            double height,
            KeyCategory category,
            KeyRenderMode renderMode,
            string? colorKey,
            KeyModifier latchModifier,
            IReadOnlyList<KeyLegend> legends,
            IReadOnlyList<KeyOutput> outputs,
            int matrixRow,
            int matrixColumn,
            KeyboardIndicator? indicator = null,
            string? id = null,
            IReadOnlyList<PcKey>? pcKeys = null,
            KeyShape? shape = null)
        {
            Row = row;
            Column = column;
            Width = width;
            Height = height;
            Category = category;
            RenderMode = renderMode;
            ColorKey = colorKey;
            LatchModifier = latchModifier;
            Legends = legends;
            Outputs = outputs;
            MatrixRow = matrixRow;
            MatrixColumn = matrixColumn;
            Indicator = indicator;
            Id = id;
            PcKeys = pcKeys ?? System.Array.Empty<PcKey>();
            Shape = shape;
        }

        /// <summary>Gets the row position in key-units within the section.</summary>
        /// <value>The row position.</value>
        public double Row { get; }

        /// <summary>Gets the column position in key-units within the section.</summary>
        /// <value>The column position.</value>
        public double Column { get; }

        /// <summary>Gets the width in key-units.</summary>
        /// <value>The key width.</value>
        public double Width { get; }

        /// <summary>Gets the height in key-units.</summary>
        /// <value>The key height.</value>
        public double Height { get; }

        /// <summary>Gets the key's classification.</summary>
        /// <value>The key category.</value>
        public KeyCategory Category { get; }

        /// <summary>Gets how the renderer should draw the key.</summary>
        /// <value>The render mode.</value>
        public KeyRenderMode RenderMode { get; }

        /// <summary>
        /// Gets the optional colour of the key.
        /// </summary>
        /// <value>
        /// A theme token, a colour as #RRGGBB, or <c>null</c>.
        /// </value>
        public string? ColorKey { get; }

        /// <summary>Gets the modifier this key latches, or <see cref="KeyModifier.None"/>.</summary>
        /// <value>The latched modifier, or <see cref="KeyModifier.None"/> for a normal key.</value>
        public KeyModifier LatchModifier { get; }

        /// <summary>Gets the printed legends.</summary>
        /// <value>The key's legends.</value>
        public IReadOnlyList<KeyLegend> Legends { get; }

        /// <summary>Gets the per-modifier outputs.</summary>
        /// <value>The key's outputs.</value>
        public IReadOnlyList<KeyOutput> Outputs { get; }

        /// <summary>Gets the electrical matrix row, or -1 when not applicable.</summary>
        /// <value>The matrix row.</value>
        public int MatrixRow { get; }

        /// <summary>Gets the electrical matrix column, or -1 when not applicable.</summary>
        /// <value>The matrix column.</value>
        public int MatrixColumn { get; }

        /// <summary>Gets the optional indicator lamp drawn inside this key, or <c>null</c>.</summary>
        /// <value>The on-key indicator, or <c>null</c> when the key has none.</value>
        public KeyboardIndicator? Indicator { get; }

        /// <summary>
        /// Gets the key's name on the machine's own keyboard, such as a position <c>B54</c>.
        /// </summary>
        /// <value>
        /// The name, or <c>null</c> when the layout gives none.
        /// </value>
        public string? Id { get; }

        /// <summary>
        /// Gets the PC keys that press this key.
        /// </summary>
        /// <value>
        /// The PC keys; empty when the layout does not say (never <c>null</c>).
        /// </value>
        public IReadOnlyList<PcKey> PcKeys { get; }

        /// <summary>
        /// Gets the key's shape when it is not a plain rectangle in one colour.
        /// </summary>
        /// <value>
        /// The shape, or <c>null</c> for a rectangle.
        /// </value>
        public KeyShape? Shape { get; }

        /// <summary>
        /// Gets a value indicating whether this key latches a modifier.
        /// </summary>
        /// <value>
        /// <c>true</c> when <see cref="LatchModifier"/> is not <see cref="KeyModifier.None"/>.
        /// </value>
        public bool IsModifier
        {
            get { return LatchModifier != KeyModifier.None; }
        }

        /// <summary>
        /// Finds the output for the given active modifier, falling back to the unmodified output.
        /// </summary>
        /// <param name="modifier">
        /// The active modifier.
        /// </param>
        /// <returns>
        /// The matching output, the <see cref="KeyModifier.None"/> output if there is no exact
        /// match, or <c>null</c> when the key has no outputs.
        /// </returns>
        public KeyOutput? ResolveOutput(KeyModifier modifier)
        {
            KeyOutput? fallback = null;
            for (int i = 0; i < Outputs.Count; i++)
            {
                KeyOutput output = Outputs[i];
                if (output.Modifier == modifier)
                {
                    return output;
                }

                if (output.Modifier == KeyModifier.None)
                {
                    fallback = output;
                }
            }

            return fallback;
        }
    }
}
