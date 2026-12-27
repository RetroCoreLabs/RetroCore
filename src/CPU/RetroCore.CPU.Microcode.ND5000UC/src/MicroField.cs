//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// One named bit field of the ND-5000 128-bit microword.
    /// </summary>
    /// <remarks>
    /// Bit numbering follows ND-05.022.1: bit 127 is the most significant bit of the word;
    /// byte 0 of a <c>.DATA</c> image holds bits 127-120 (big-endian). Field instances are
    /// declared in the generated <see cref="MicroFields"/> tables.
    /// </remarks>
    public readonly struct MicroField
    {
        /// <summary>
        /// The field name as defined in microcode-5000-def.json (for example <c>ALU_TRUE</c>).
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// The most significant microword bit of the field (0-127).
        /// </summary>
        public readonly int HighBit;

        /// <summary>
        /// The least significant microword bit of the field (0-127).
        /// </summary>
        public readonly int LowBit;

        /// <summary>
        /// Creates a field descriptor.
        /// </summary>
        /// <param name="name">
        /// The JSON field name.
        /// </param>
        /// <param name="highBit">
        /// The most significant microword bit.
        /// </param>
        /// <param name="lowBit">
        /// The least significant microword bit.
        /// </param>
        public MicroField(string name, int highBit, int lowBit)
        {
            Name = name;
            HighBit = highBit;
            LowBit = lowBit;
        }

        /// <summary>
        /// Gets the field width in bits.
        /// </summary>
        public int Width => HighBit - LowBit + 1;

        /// <summary>
        /// Gets the highest value that fits in the field.
        /// </summary>
        public ulong MaxValue => Width >= 64 ? ulong.MaxValue : (1UL << Width) - 1;
    }
}
