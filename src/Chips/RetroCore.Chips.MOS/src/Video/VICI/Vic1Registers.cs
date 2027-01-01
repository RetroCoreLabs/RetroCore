//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// Backing store for the 16 VIC-I registers with an indexer and decode helpers
    /// for the packed fields (geometry, colours, sound enable/frequency).
    /// </summary>
    public sealed class Vic1Registers
    {
        private readonly byte[] _values = new byte[Count];

        /// <summary>
        /// Number of register slots.
        /// </summary>
        public const int Count = 0x10;

        /// <summary>
        /// Horizontal origin, in steps of four dots (bits 0-6 of $9000).
        /// </summary>
        public int OriginX => _values[(int)Vic1Register.ORIGIN_X] & 0x7F;

        /// <summary>
        /// Vertical origin as written to $9001; the data sheet counts it in steps of two lines.
        /// </summary>
        public int OriginY => _values[(int)Vic1Register.ORIGIN_Y];

        /// <summary>
        /// Number of displayed character columns (bits 0-6 of $9002).
        /// </summary>
        public int Columns => _values[(int)Vic1Register.COLUMNS] & 0x7F;

        /// <summary>
        /// Number of displayed character rows (bits 1-6 of $9003).
        /// </summary>
        public int Rows => (_values[(int)Vic1Register.ROWS] >> 1) & 0x3F;

        /// <summary>
        /// True when characters are 8x16 (double height), false for 8x8 (bit 0 of $9003).
        /// </summary>
        public bool DoubleHeight => (_values[(int)Vic1Register.ROWS] & 0x01) != 0;

        /// <summary>
        /// Character cell height in scan lines (8 or 16).
        /// </summary>
        public int CharacterHeight => DoubleHeight ? 16 : 8;

        /// <summary>
        /// Screen (video-matrix) base address as the chip sees it: bits 4-7 of
        /// $9005 form the high bits, and bit 7 of $9002 adds address bit 9.
        /// </summary>
        public int ScreenBase => (((_values[(int)Vic1Register.MEMORY] & 0xF0) >> 4) << 10) | ((_values[(int)Vic1Register.COLUMNS] & 0x80) << 2);

        /// <summary>
        /// Character-memory base address (bits 0-3 of $9005, in 1 KB units).
        /// </summary>
        public int CharacterBase => (_values[(int)Vic1Register.MEMORY] & 0x0F) << 10;

        /// <summary>
        /// Border colour index (bits 0-2 of $900F).
        /// </summary>
        public int BorderColor => _values[(int)Vic1Register.COLORS] & 0x07;

        /// <summary>
        /// True when the display is in normal (non-reversed) video (bit 3 of $900F).
        /// </summary>
        public bool NormalVideo => (_values[(int)Vic1Register.COLORS] & 0x08) != 0;

        /// <summary>
        /// Background colour index (bits 4-7 of $900F).
        /// </summary>
        public int BackgroundColor => (_values[(int)Vic1Register.COLORS] >> 4) & 0x0F;

        /// <summary>
        /// Auxiliary colour index (bits 4-7 of $900E) — the 4th multicolour entry.
        /// </summary>
        public int AuxiliaryColor => (_values[(int)Vic1Register.VOLUME_AUX] >> 4) & 0x0F;

        /// <summary>
        /// Sound master volume (bits 0-3 of $900E).
        /// </summary>
        public int Volume => _values[(int)Vic1Register.VOLUME_AUX] & 0x0F;

        /// <summary>
        /// Indexer access to a register by enum offset.
        /// </summary>
        /// <param name="register">
        /// Register to access.
        /// </param>
        /// <value>
        /// The byte stored in the register.
        /// </value>
        public byte this[Vic1Register register]
        {
            get => _values[(int)register];
            set => _values[(int)register] = value;
        }

        /// <summary>
        /// Clear every register to zero.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _values.Length; i++)
            {
                _values[i] = 0;
            }
        }
    }
}
