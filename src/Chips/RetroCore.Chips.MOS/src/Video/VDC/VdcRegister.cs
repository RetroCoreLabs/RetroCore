//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;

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
        [Description("Horizontal total")]
        HT = 0,

        /// <summary>1 — visible horizontal character positions.</summary>
        [Description("Horizontal displayed")]
        HD = 1,

        /// <summary>2 — horizontal sync position.</summary>
        [Description("Horizontal sync position")]
        HP = 2,

        /// <summary>3 — horizontal + vertical sync width.</summary>
        [Description("Horizontal/vertical sync width")]
        VW = 3,

        /// <summary>4 — total number of screen rows (vertical total).</summary>
        [Description("Vertical total")]
        VT = 4,

        /// <summary>5 — vertical fine adjustment.</summary>
        [Description("Vertical total adjust")]
        VA = 5,

        /// <summary>6 — number of visible screen rows.</summary>
        [Description("Vertical displayed")]
        VD = 6,

        /// <summary>7 — vertical sync position.</summary>
        [Description("Vertical sync position")]
        VP = 7,

        /// <summary>8 — interlace mode control.</summary>
        [Description("Interlace mode")]
        IM = 8,

        /// <summary>9 — scan lines per character.</summary>
        [Description("Character total vertical (scanlines per char)")]
        CTV = 9,

        /// <summary>10 — cursor mode control.</summary>
        [Description("Cursor mode / start scanline")]
        CM = 10,

        /// <summary>11 — ending scan line for cursor.</summary>
        [Description("Cursor end scanline")]
        CE = 11,

        /// <summary>12 — screen memory start address (high byte).</summary>
        [Description("Display start address high")]
        DS_HI = 12,

        /// <summary>13 — screen memory start address (low byte).</summary>
        [Description("Display start address low")]
        DS_LO = 13,

        /// <summary>14 — cursor position address (high byte).</summary>
        [Description("Cursor position high")]
        CP_HI = 14,

        /// <summary>15 — cursor position address (low byte).</summary>
        [Description("Cursor position low")]
        CP_LO = 15,

        /// <summary>16 — light pen vertical position.</summary>
        [Description("Light pen vertical")]
        LPV = 16,

        /// <summary>17 — light pen horizontal position.</summary>
        [Description("Light pen horizontal")]
        LPH = 17,

        /// <summary>18 — current memory address (high byte).</summary>
        [Description("Update address high")]
        UA_HI = 18,

        /// <summary>19 — current memory address (low byte).</summary>
        [Description("Update address low")]
        UA_LO = 19,

        /// <summary>20 — attribute memory start address (high byte).</summary>
        [Description("Attribute start address high")]
        AA_HI = 20,

        /// <summary>21 — attribute memory start address (low byte).</summary>
        [Description("Attribute start address low")]
        AA_LO = 21,

        /// <summary>22 — character horizontal size control.</summary>
        [Description("Character total horizontal / displayed")]
        CTH = 22,

        /// <summary>23 — character vertical size control.</summary>
        [Description("Character displayed vertical")]
        CDV = 23,

        /// <summary>24 — vertical smooth scroll + block-copy/fill mode.</summary>
        [Description("Vertical smooth scroll / copy mode")]
        VSS = 24,

        /// <summary>25 — horizontal smooth scroll + attribute/mode control.</summary>
        [Description("Horizontal smooth scroll / mode control")]
        HSS = 25,

        /// <summary>26 — foreground/background colour register.</summary>
        [Description("Foreground/background colour")]
        FG = 26,

        /// <summary>27 — address increment per row.</summary>
        [Description("Address increment per row")]
        AI = 27,

        /// <summary>28 — character set address + RAM type.</summary>
        [Description("Character base address / RAM type")]
        CB = 28,

        /// <summary>29 — underline scan-line position.</summary>
        [Description("Underline scanline")]
        UL = 29,

        /// <summary>30 — word count for block write/copy (initiates the operation).</summary>
        [Description("Block word count (initiates copy/fill)")]
        WC = 30,

        /// <summary>31 — memory read/write data register (auto-increments the address).</summary>
        [Description("Memory read/write data register")]
        DR = 31,

        /// <summary>32 — block-copy source address (high byte).</summary>
        [Description("Block copy source high")]
        BA_HI = 32,

        /// <summary>33 — block-copy source address (low byte).</summary>
        [Description("Block copy source low")]
        BA_LO = 33,

        /// <summary>34 — beginning position for horizontal blanking.</summary>
        [Description("Display enable begin")]
        DEB = 34,

        /// <summary>35 — ending position for horizontal blanking.</summary>
        [Description("Display enable end")]
        DEE = 35,

        /// <summary>36 — DRAM refresh cycles per scan line.</summary>
        [Description("DRAM refresh rate")]
        DRR = 36,

        /// <summary>Number of internal registers (37).</summary>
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
