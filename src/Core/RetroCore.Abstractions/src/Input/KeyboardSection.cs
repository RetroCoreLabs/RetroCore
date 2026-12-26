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
    /// A positioned cluster of keys, such as the main block, the numeric keypad, or a nav block.
    /// </summary>
    /// <remarks>
    /// Each key's row/column is relative to this section's origin, so detached clusters (a Sun /
    /// Macintosh keypad, a separate cursor block) are placed by offsetting the whole section rather
    /// than every key. All measurements are in key-units.
    /// </remarks>
    public sealed class KeyboardSection
    {
        /// <summary>
        /// Initializes a new <see cref="KeyboardSection"/>.
        /// </summary>
        /// <param name="name">
        /// A short name for the cluster (for example <c>main</c> or <c>keypad</c>).
        /// </param>
        /// <param name="originRow">
        /// Row offset of this cluster in key-units.
        /// </param>
        /// <param name="originColumn">
        /// Column offset of this cluster in key-units.
        /// </param>
        /// <param name="keys">
        /// The keys in this cluster.
        /// </param>
        public KeyboardSection(string name, double originRow, double originColumn, IReadOnlyList<KeyDefinition> keys)
        {
            Name = name;
            OriginRow = originRow;
            OriginColumn = originColumn;
            Keys = keys;
        }

        /// <summary>Gets the cluster name.</summary>
        /// <value>The section name.</value>
        public string Name { get; }

        /// <summary>Gets the row offset of this cluster in key-units.</summary>
        /// <value>The origin row.</value>
        public double OriginRow { get; }

        /// <summary>Gets the column offset of this cluster in key-units.</summary>
        /// <value>The origin column.</value>
        public double OriginColumn { get; }

        /// <summary>Gets the keys in this cluster.</summary>
        /// <value>The section's keys.</value>
        public IReadOnlyList<KeyDefinition> Keys { get; }
    }
}
