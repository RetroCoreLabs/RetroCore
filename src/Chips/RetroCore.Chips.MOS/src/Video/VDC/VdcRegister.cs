//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VDC
{
    /// <summary>
    /// The 37 internal VDC registers, indexed indirectly through the address
    /// register at <c>$D600</c> and accessed via the data register at <c>$D601</c>.
    /// </summary>
    /// <remarks>
    /// Register names and meanings follow the MOS 8563 datasheet and the
    /// Commodore 128 Programmer's Reference Guide. Unlike the VIC-II these are not
    /// memory-mapped — the CPU only sees the two external registers.
    /// </remarks>
    public enum VdcRegister
    {
        /// <summary>0 — total horizontal character positions.</summary>
        [Description("Length of a line, in characters, minus 1")]
        HT = 0,

        /// <summary>1 — visible horizontal character positions.</summary>
        [Description("Characters shown on a line")]
        HD = 1,

        /// <summary>2 — horizontal sync position.</summary>
        [Description("Character at which the horizontal sync begins")]
        HP = 2,

        /// <summary>3 — horizontal + vertical sync width.</summary>
        [Description("Widths of the sync pulses")]
        [ChipRegisterBits(typeof(VdcSyncWidthBits))]
        VW = 3,

        /// <summary>4 — total number of screen rows (vertical total).</summary>
        [Description("Height of the picture, in rows, minus 1")]
        VT = 4,

        /// <summary>5 — vertical fine adjustment.</summary>
        [Description("Extra lines after the last row")]
        [ChipRegisterBits(typeof(VdcFiveBits))]
        VA = 5,

        /// <summary>6 — number of visible screen rows.</summary>
        [Description("Rows shown")]
        VD = 6,

        /// <summary>7 — vertical sync position.</summary>
        [Description("Row at which the vertical sync begins")]
        VP = 7,

        /// <summary>8 — interlace mode control.</summary>
        [Description("Interlace")]
        [ChipRegisterBits(typeof(VdcInterlaceBits))]
        IM = 8,

        /// <summary>9 — scan lines per character.</summary>
        [Description("Lines in a character row, minus 1")]
        [ChipRegisterBits(typeof(VdcFiveBits))]
        CTV = 9,

        /// <summary>10 — cursor mode control.</summary>
        [Description("Cursor: how it blinks, and its first line")]
        [ChipRegisterBits(typeof(VdcCursorBits))]
        CM = 10,

        /// <summary>11 — ending scan line for cursor.</summary>
        [Description("Cursor: last line")]
        [ChipRegisterBits(typeof(VdcFiveBits))]
        CE = 11,

        /// <summary>12 — screen memory start address (high byte).</summary>
        [Description("Start of the screen in video memory, high byte")]
        DS_HI = 12,

        /// <summary>13 — screen memory start address (low byte).</summary>
        [Description("Start of the screen in video memory, low byte")]
        DS_LO = 13,

        /// <summary>14 — cursor position address (high byte).</summary>
        [Description("Cursor address, high byte")]
        CP_HI = 14,

        /// <summary>15 — cursor position address (low byte).</summary>
        [Description("Cursor address, low byte")]
        CP_LO = 15,

        /// <summary>16 — light pen vertical position.</summary>
        [Description("Light pen row")]
        LPV = 16,

        /// <summary>17 — light pen horizontal position.</summary>
        [Description("Light pen column")]
        LPH = 17,

        /// <summary>18 — current memory address (high byte).</summary>
        [Description("Update address, high byte: where register 31 reads and writes")]
        UA_HI = 18,

        /// <summary>19 — current memory address (low byte).</summary>
        [Description("Update address, low byte")]
        UA_LO = 19,

        /// <summary>20 — attribute memory start address (high byte).</summary>
        [Description("Start of the attributes in video memory, high byte")]
        AA_HI = 20,

        /// <summary>21 — attribute memory start address (low byte).</summary>
        [Description("Start of the attributes in video memory, low byte")]
        AA_LO = 21,

        /// <summary>22 — character horizontal size control.</summary>
        [Description("Width of a character")]
        [ChipRegisterBits(typeof(VdcCharacterWidthBits))]
        CTH = 22,

        /// <summary>23 — character vertical size control.</summary>
        [Description("Lines of a character shown, minus 1")]
        [ChipRegisterBits(typeof(VdcFiveBits))]
        CDV = 23,

        /// <summary>24 — vertical smooth scroll + block-copy/fill mode.</summary>
        [Description("Vertical scroll, blink speed, reverse screen, copy or fill")]
        [ChipRegisterBits(typeof(VdcVerticalScrollBits))]
        VSS = 24,

        /// <summary>25 — horizontal smooth scroll + attribute/mode control.</summary>
        [Description("Horizontal scroll, and the mode")]
        [ChipRegisterBits(typeof(VdcHorizontalScrollBits))]
        HSS = 25,

        /// <summary>26 — foreground/background colour register.</summary>
        [Description("Foreground and background colour")]
        [ChipRegisterBits(typeof(VdcColorBits))]
        FG = 26,

        /// <summary>27 — address increment per row.</summary>
        [Description("Bytes skipped after each row")]
        AI = 27,

        /// <summary>28 — character set address + RAM type.</summary>
        [Description("Character set address, and the kind of memory chips")]
        [ChipRegisterBits(typeof(VdcCharacterBaseBits))]
        CB = 28,

        /// <summary>29 — underline scan-line position.</summary>
        [Description("Line of the underline")]
        [ChipRegisterBits(typeof(VdcFiveBits))]
        UL = 29,

        /// <summary>30 — word count for block write/copy (initiates the operation).</summary>
        [Description("Number of bytes to copy or fill; writing it starts the work")]
        WC = 30,

        /// <summary>31 — memory read/write data register (auto-increments the address).</summary>
        [Description("Data at the update address")]
        DR = 31,

        /// <summary>32 — block-copy source address (high byte).</summary>
        [Description("Address to copy from, high byte")]
        BA_HI = 32,

        /// <summary>33 — block-copy source address (low byte).</summary>
        [Description("Address to copy from, low byte")]
        BA_LO = 33,

        /// <summary>34 — beginning position for horizontal blanking.</summary>
        [Description("Character at which the picture begins on a line")]
        DEB = 34,

        /// <summary>35 — ending position for horizontal blanking.</summary>
        [Description("Character at which the picture ends on a line")]
        DEE = 35,

        /// <summary>36 — DRAM refresh cycles per scan line.</summary>
        [Description("Memory refresh cycles in each line")]
        [ChipRegisterBits(typeof(VdcFourBits))]
        DRR = 36,

        /// <summary>Number of internal registers (37).</summary>
        [System.ComponentModel.Browsable(false)] // a count, not a register
        NUM_REGS = 37
    }

    /// <summary>
    /// Backing store for the 37 internal VDC registers, with an indexer keyed by
    /// <see cref="VdcRegister"/>.
    /// </summary>
    public sealed class VdcRegisters
    {
        private readonly byte[] _reg = new byte[(int)VdcRegister.NUM_REGS];

        /// <summary>Read a register by enum offset.</summary>
        /// <param name="register">Register to read.</param>
        /// <returns>The stored register value.</returns>
        public byte Read(VdcRegister register) => _reg[(int)register];

        /// <summary>Write a register by enum offset.</summary>
        /// <param name="register">Register to write.</param>
        /// <param name="value">Value to store.</param>
        public void Write(VdcRegister register, byte value) => _reg[(int)register] = value;

        /// <summary>Indexer access to a register by enum offset.</summary>
        /// <param name="register">Register to access.</param>
        public byte this[VdcRegister register]
        {
            get => _reg[(int)register];
            set => _reg[(int)register] = value;
        }

        /// <summary>Clear every register to zero.</summary>
        public void Reset()
        {
            for (VdcRegister i = 0; i < VdcRegister.NUM_REGS; i++)
            {
                this[i] = 0;
            }
        }
    }
}
