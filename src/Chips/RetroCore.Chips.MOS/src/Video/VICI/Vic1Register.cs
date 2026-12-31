//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// The 16 VIC-I registers (<c>$9000-$900F</c> on the VIC-20). The VIC-I is a
    /// combined video + sound chip with no sprites — a character-cell display plus
    /// three tone voices, a noise voice, and two A/D converters.
    /// </summary>
    /// <remarks>
    /// Register meanings follow the VIC-20 Programmer's Reference Guide and the
    /// c64-wiki VIC register map. The colour and screen/character base fields are
    /// decoded by <see cref="Vic1Registers"/>; the VIC-20 address scrambling that
    /// turns those fields into real memory addresses is the owning machine's
    /// concern (handled in its memory-fetch callback).
    /// </remarks>
    public enum Vic1Register
    {
        /// <summary>$9000 — horizontal origin (bits 0-6); interlace on the NTSC 6560 (bit 7).</summary>
        [Description("Where the picture begins, horizontally")]
        [ChipRegisterBits(typeof(Vic1OriginXBits), Access = RegisterAccess.ReadWrite)]
        ORIGIN_X = 0x00,

        /// <summary>$9001 — vertical origin.</summary>
        [Description("Where the picture begins, vertically, in steps of two lines")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ORIGIN_Y = 0x01,

        /// <summary>$9002 — number of video columns (bits 0-6) + screen-memory address bit 9 (bit 7).</summary>
        [Description("Number of columns")]
        [ChipRegisterBits(typeof(Vic1ColumnsBits), Access = RegisterAccess.ReadWrite)]
        COLUMNS = 0x02,

        /// <summary>$9003 — raster bit 0 (read), rows (bits 1-6), character size 8x8/8x16 (bit 7).</summary>
        [Description("Number of rows, and the height of a character")]
        [ChipRegisterBits(typeof(Vic1RowsBits), Access = RegisterAccess.ReadWrite)]
        ROWS = 0x03,

        /// <summary>$9004 — current raster line bits 8-1 (read-only).</summary>
        [Description("Raster line being drawn, bits 8 to 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RASTER = 0x04,

        /// <summary>$9005 — character-memory base (bits 0-3) + screen-memory base (bits 4-7).</summary>
        [Description("Where the screen and the character set lie")]
        [ChipRegisterBits(typeof(Vic1MemoryBits), Access = RegisterAccess.ReadWrite)]
        MEMORY = 0x05,

        /// <summary>$9006 — light-pen horizontal position (read-only).</summary>
        [Description("Light pen X position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LIGHTPEN_X = 0x06,

        /// <summary>$9007 — light-pen vertical position (read-only).</summary>
        [Description("Light pen Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LIGHTPEN_Y = 0x07,

        /// <summary>$9008 — potentiometer 1 / paddle X (read-only A/D).</summary>
        [Description("Paddle X position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTX = 0x08,

        /// <summary>$9009 — potentiometer 2 / paddle Y (read-only A/D).</summary>
        [Description("Paddle Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTY = 0x09,

        /// <summary>$900A — bass voice: frequency (bits 0-6) + enable (bit 7).</summary>
        [Description("Low voice: on or off, and frequency")]
        [ChipRegisterBits(typeof(Vic1SoundBits), Access = RegisterAccess.ReadWrite)]
        SOUND_BASS = 0x0A,

        /// <summary>$900B — alto voice: frequency + enable.</summary>
        [Description("Middle voice: on or off, and frequency")]
        [ChipRegisterBits(typeof(Vic1SoundBits), Access = RegisterAccess.ReadWrite)]
        SOUND_ALTO = 0x0B,

        /// <summary>$900C — soprano voice: frequency + enable.</summary>
        [Description("High voice: on or off, and frequency")]
        [ChipRegisterBits(typeof(Vic1SoundBits), Access = RegisterAccess.ReadWrite)]
        SOUND_SOPRANO = 0x0C,

        /// <summary>$900D — noise voice: frequency + enable.</summary>
        [Description("Noise: on or off, and frequency")]
        [ChipRegisterBits(typeof(Vic1SoundBits), Access = RegisterAccess.ReadWrite)]
        SOUND_NOISE = 0x0D,

        /// <summary>$900E — sound volume (bits 0-3) + auxiliary colour (bits 4-7).</summary>
        [Description("Volume, and the auxiliary colour")]
        [ChipRegisterBits(typeof(Vic1VolumeBits), Access = RegisterAccess.ReadWrite)]
        VOLUME_AUX = 0x0E,

        /// <summary>$900F — border colour (bits 0-2), reverse (bit 3), background colour (bits 4-7).</summary>
        [Description("Border and background colour")]
        [ChipRegisterBits(typeof(Vic1ColorBits), Access = RegisterAccess.ReadWrite)]
        COLORS = 0x0F,

        /// <summary>Number of registers (16).</summary>
        [System.ComponentModel.Browsable(false)] // a count, not a register
        NUM_REGS = 0x10
    }

    /// <summary>
    /// Backing store for the 16 VIC-I registers with an indexer and decode helpers
    /// for the packed fields (geometry, colours, sound enable/frequency).
    /// </summary>
    public sealed class Vic1Registers
    {
        private readonly byte[] _reg = new byte[(int)Vic1Register.NUM_REGS];

        /// <summary>Indexer access to a register by enum offset.</summary>
        /// <param name="register">Register to access.</param>
        public byte this[Vic1Register register]
        {
            get => _reg[(int)register];
            set => _reg[(int)register] = value;
        }

        /// <summary>Horizontal origin (character columns).</summary>
        public int OriginX => _reg[(int)Vic1Register.ORIGIN_X] & 0x7F;

        /// <summary>Vertical origin (raster lines).</summary>
        public int OriginY => _reg[(int)Vic1Register.ORIGIN_Y];

        /// <summary>Number of displayed character columns (bits 0-6 of $9002).</summary>
        public int Columns => _reg[(int)Vic1Register.COLUMNS] & 0x7F;

        /// <summary>Number of displayed character rows (bits 1-6 of $9003).</summary>
        public int Rows => (_reg[(int)Vic1Register.ROWS] >> 1) & 0x3F;

        /// <summary>True when characters are 8x16 (double height), false for 8x8.</summary>
        public bool DoubleHeight => (_reg[(int)Vic1Register.ROWS] & 0x80) != 0;

        /// <summary>Character cell height in scan lines (8 or 16).</summary>
        public int CharHeight => DoubleHeight ? 16 : 8;

        /// <summary>
        /// Screen (video-matrix) base address as the chip sees it: bits 4-7 of
        /// $9005 form the high bits, and bit 7 of $9002 adds address bit 9.
        /// </summary>
        public int ScreenBase => (((_reg[(int)Vic1Register.MEMORY] & 0xF0) >> 4) << 10) | ((_reg[(int)Vic1Register.COLUMNS] & 0x80) << 2);

        /// <summary>Character-memory base address (bits 0-3 of $9005, in 1 KB units).</summary>
        public int CharBase => (_reg[(int)Vic1Register.MEMORY] & 0x0F) << 10;

        /// <summary>Border colour index (bits 0-2 of $900F).</summary>
        public int BorderColor => _reg[(int)Vic1Register.COLORS] & 0x07;

        /// <summary>True when the display is in normal (non-reversed) video (bit 3 of $900F).</summary>
        public bool NormalVideo => (_reg[(int)Vic1Register.COLORS] & 0x08) != 0;

        /// <summary>Background colour index (bits 4-7 of $900F).</summary>
        public int BackgroundColor => (_reg[(int)Vic1Register.COLORS] >> 4) & 0x0F;

        /// <summary>Auxiliary colour index (bits 4-7 of $900E) — the 4th multicolour entry.</summary>
        public int AuxColor => (_reg[(int)Vic1Register.VOLUME_AUX] >> 4) & 0x0F;

        /// <summary>Sound master volume (bits 0-3 of $900E).</summary>
        public int Volume => _reg[(int)Vic1Register.VOLUME_AUX] & 0x0F;

        /// <summary>Clear every register to zero.</summary>
        public void Reset()
        {
            for (int i = 0; i < _reg.Length; i++)
            {
                _reg[i] = 0;
            }
        }
    }
}
