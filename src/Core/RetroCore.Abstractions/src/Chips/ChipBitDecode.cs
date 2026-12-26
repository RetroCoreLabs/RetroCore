//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// One decoded bit (or multi-bit field) of a register value, produced by
    /// <see cref="ChipRegisterInspection.DecodeBits"/> from the register's
    /// <see cref="ChipRegisterBitsAttribute.BitsEnum"/>.
    /// </summary>
    public readonly struct ChipBitDecode
    {
        /// <summary>
        /// Build one decoded bit.
        /// </summary>
        /// <param name="name">Enum member name.</param>
        /// <param name="mask">The member's bit mask.</param>
        /// <param name="bitIndex">Bit number for a single-bit mask, -1 for a multi-bit field.</param>
        /// <param name="fieldValue">The register value masked and shifted down to the field's lowest bit.</param>
        /// <param name="description">The <c>[Description]</c> text, or empty.</param>
        public ChipBitDecode(string name, ulong mask, int bitIndex, ulong fieldValue, string description)
        {
            Name = name;
            Mask = mask;
            BitIndex = bitIndex;
            FieldValue = fieldValue;
            Description = description;
        }

        /// <summary>Enum member name (e.g. <c>DEN</c>, <c>VBlank</c>).</summary>
        public string Name { get; }

        /// <summary>The bit mask the enum member carries.</summary>
        public ulong Mask { get; }

        /// <summary>Bit number when <see cref="Mask"/> has exactly one bit set; -1 for a multi-bit field.</summary>
        public int BitIndex { get; }

        /// <summary>
        /// The register bits under <see cref="Mask"/>, shifted so the field's lowest bit is bit 0.
        /// For a single bit this is 0 or 1.
        /// </summary>
        public ulong FieldValue { get; }

        /// <summary>True when any bit under the mask is set.</summary>
        public bool IsSet
        {
            get { return FieldValue != 0; }
        }

        /// <summary>Human-readable description, or empty.</summary>
        public string Description { get; }
    }
}
