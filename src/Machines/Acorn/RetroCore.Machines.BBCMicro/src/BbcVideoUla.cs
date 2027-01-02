//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The BBC Micro Video ULA: the video control register at $FE20 and the palette at $FE21.
    /// It turns the bytes the 6845 addresses into pixels, and pixels into colours.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from chapter 19, "The video ULA", of The Advanced User Guide for the BBC
    /// Microcomputer (pages 377-383). "AUG" in the comments below is that book.
    /// </para>
    /// <para>
    /// The pixel path. Each display byte is loaded into an 8-bit shift register. Four of its bits,
    /// 7, 5, 3 and 1, form the 4-bit logical colour that addresses the palette, and the register
    /// moves one place left for each pixel. How often it moves is all that differs between a 2, a
    /// 4 and a 16 colour mode; the palette is always addressed with four bits. That is what the
    /// AUG describes from the outside: in a 2 colour mode bit 7 of the palette register is the
    /// logical colour and "bits 4, 5 and 6 must be programmed to all their possible values", in a
    /// 4 colour mode bits 7 and 5 are, and in a 16 colour mode all four (19.2.1, 19.2.2).
    /// </para>
    /// <para>
    /// Settled here because the AUG does not say it: ones enter the shift register from the right,
    /// and all palette entries are zero after a reset. The first shows only when a program gives
    /// different colours to the palette entries of one logical colour.
    /// </para>
    /// </remarks>
    [Chip(2_000_000,
        Name = "Video ULA",
        Description = "BBC Micro Video ULA (VIDPROC) — control + 16-colour palette for bitmap MODES 0-6",
        Manufacturer = "Ferranti",
        PartNumber = "Video ULA (Acorn 5C / 12C)",
        Year = 1981)]
    [ChipRegisterMap(typeof(BbcVideoUlaRegister))]
    [ChipIndirectRegisterMap(typeof(BbcVideoUlaPaletteEntry), RegionName = "Palette")]
    public sealed class BbcVideoUla : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        // The video control register (AUG 19.1).
        private const byte FlashSelectBit = 0x01;      // 19.1.1: 0 = first colour, 1 = second colour
        private const byte TeletextBit = 0x02;         // 19.1.2: 1 = RGB comes from the teletext chip
        private const int CharactersPerLineShift = 2;  // 19.1.3: bits 2-3
        private const byte FastClockBit = 0x10;        // 19.1.4: 1 = high frequency clock to the 6845
        private const byte CursorBits = 0xE0;          // 19.1.5 and 19.1.6: bits 5-7

        // The palette register (AUG 19.2): the logical colour in bits 4-7, the colour in bits 0-3.
        // The colour is sent with its three colour bits inverted and the flash bit as it is (19.2.3).
        private const int LogicalColourShift = 4;
        private const byte FlashingColourBit = 0x08;
        private const byte ColourBits = 0x07;

        private const int PaletteEntries = 16;

        // What a read of this write-only chip gives, the value the machine has for these addresses.
        private const byte WriteOnlyRead = 0xFE;

        private readonly uint _startAddress;
        private readonly uint _size;
        private ushort _memoryType;

        private byte _control;
        private byte _lastPaletteWrite;

        // The 64-bit palette RAM: 16 entries of 4 bits, as written (colour bits still inverted).
        private readonly byte[] _palette = new byte[PaletteEntries];

        /// <summary>
        /// Creates the ULA with both registers cleared.
        /// </summary>
        /// <param name="startAddress">First address of the chip.</param>
        /// <param name="length">Number of addresses; the two registers repeat through them.</param>
        /// <param name="name">Name shown in logs and chip lists.</param>
        public BbcVideoUla(uint startAddress = 0xFE20, uint length = 0x10, string name = "Video ULA")
        {
            Name = name;
            _startAddress = startAddress;
            _size = length;
        }

        // ── The control register ─────────────────────────────────────────────

        /// <summary>The last value written to the video control register.</summary>
        public byte Control => _control;

        /// <summary>True when the picture comes from the teletext chip (bit 1, MODE 7).</summary>
        public bool TeletextMode => (_control & TeletextBit) != 0;

        /// <summary>True when flashing colours show their second colour (bit 0).</summary>
        public bool FlashColourPhase => (_control & FlashSelectBit) != 0;

        /// <summary>True when the 6845 gets the high frequency clock (bit 4, MODES 0-3).</summary>
        public bool HighFrequencyClock => (_control & FastClockBit) != 0;

        /// <summary>Bits 2-3: 3 = 80 characters in a line, 2 = 40, 1 = 20, 0 = 10.</summary>
        public int ColourModeBits => (_control >> CharactersPerLineShift) & 3;

        /// <summary>The three cursor width bits, left in their places (bits 5-7).</summary>
        public byte CursorSegments => (byte)(_control & CursorBits);

        /// <summary>
        /// Steps of the fastest pixel rate used here in one display byte: 8 with the high frequency
        /// clock, 16 with the low one.
        /// </summary>
        /// <remarks>
        /// With the high frequency clock a byte lasts half as long. MODE 0 (high) shows 8 pixels in
        /// a byte and MODE 4 (low) also 8, each twice as wide, so for the low clock the step is
        /// half a MODE 4 pixel.
        /// </remarks>
        public int PixelsPerByte => HighFrequencyClock ? 8 : 16;

        // ── Pixels and colours ───────────────────────────────────────────────

        /// <summary>
        /// Gives the logical colour the shift register shows at one step of a display byte.
        /// </summary>
        /// <remarks>
        /// The number of characters in a line doubles with each step of the mode bits (AUG 19.1.3),
        /// and with it the pixel rate. At 80 characters the register moves at every step, at 40
        /// every second step, at 20 every fourth and at 10 every eighth.
        /// </remarks>
        /// <param name="modeBits">Bits 2-3 of the control register, 0 to 3.</param>
        /// <param name="data">The display byte.</param>
        /// <param name="column">The step in the byte, 0 to <see cref="PixelsPerByte"/> - 1.</param>
        /// <returns>The logical colour, 0 to 15.</returns>
        public int DecodeLogical(int modeBits, byte data, int column)
        {
            int moves = column >> (3 - (modeBits & 3));
            int register = (data << moves) | ((1 << moves) - 1);

            return ((register >> 4) & 8)    // bit 7
                 | ((register >> 3) & 4)    // bit 5
                 | ((register >> 2) & 2)    // bit 3
                 | ((register >> 1) & 1);   // bit 1
        }

        /// <summary>
        /// Gives the colour a logical colour has now, with the flash select bit applied.
        /// </summary>
        /// <param name="logical">Logical colour, 0 to 15.</param>
        /// <returns>The colour as $AARRGGBB.</returns>
        public uint Argb(int logical) => PhysicalArgb(DisplayedColour(_palette[logical & (PaletteEntries - 1)]));

        /// <summary>
        /// Copies the colour of all 16 logical colours as they are now, with the flash select bit
        /// applied. The values are for <see cref="PhysicalArgb"/>.
        /// </summary>
        /// <param name="dest">Takes 16 values, 0 to 7.</param>
        public void SnapshotPalette(Span<byte> dest)
        {
            for (int i = 0; i < PaletteEntries; i++) dest[i] = (byte)DisplayedColour(_palette[i]);
        }

        /// <summary>
        /// Gives the screen colour of a physical colour: bit 0 is red, bit 1 green and bit 2 blue
        /// (AUG 19.2.3).
        /// </summary>
        /// <param name="physical">Physical colour, 0 to 7.</param>
        /// <returns>The colour as $AARRGGBB.</returns>
        public uint PhysicalArgb(int physical)
        {
            uint argb = 0xFF000000;
            if ((physical & 1) != 0) argb |= 0x00FF0000;
            if ((physical & 2) != 0) argb |= 0x0000FF00;
            if ((physical & 4) != 0) argb |= 0x000000FF;
            return argb;
        }

        /// <summary>
        /// Turns a palette entry into the physical colour on the screen now.
        /// </summary>
        /// <remarks>
        /// The entry holds the colour inverted. Every flashing colour in the table of AUG 19.2.3 is
        /// a colour and its opposite (red-cyan, green-magenta and so on), so the second colour is
        /// the entry without the inversion.
        /// </remarks>
        private int DisplayedColour(byte entry)
        {
            bool secondColour = (entry & FlashingColourBit) != 0 && FlashColourPhase;
            return secondColour ? entry & ColourBits : ~entry & ColourBits;
        }

        // ── ChipBase ─────────────────────────────────────────────────────────

        /// <summary>
        /// Clears the control register and the palette. A palette entry of zero is white, because
        /// the colour bits are inverted.
        /// </summary>
        public override void Reset()
        {
            _control = 0;
            _lastPaletteWrite = 0;
            Array.Clear(_palette, 0, _palette.Length);
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Both registers are write only (AUG 19.1 and 19.2), so a read gives no register contents.
        /// </summary>
        /// <param name="address">Any address of the chip.</param>
        /// <returns>Always $FE.</returns>
        public byte ReadByte(uint address) => WriteOnlyRead;

        /// <summary>
        /// Shows a debugger the last value written to a register, which the processor cannot read.
        /// </summary>
        /// <param name="address">Even for the control register, odd for the palette register.</param>
        /// <returns>The last value written there.</returns>
        public override byte PeekByte(uint address) => (address & 1) == 0 ? _control : _lastPaletteWrite;

        /// <summary>
        /// Writes the control register (even address) or the palette (odd address).
        /// </summary>
        /// <param name="address">Address in the chip; only bit 0 is looked at.</param>
        /// <param name="value">The value.</param>
        public void WriteByte(uint address, byte value)
        {
            if ((address & 1) == 0) WriteControl(value);
            else WritePalette(value);
        }

        /// <summary>
        /// Writes the video control register, $FE20.
        /// </summary>
        /// <param name="value">The new value.</param>
        public void WriteControl(byte value) => _control = value;

        /// <summary>
        /// Writes one palette entry, $FE21.
        /// </summary>
        /// <param name="value">Logical colour in bits 4-7, flash in bit 3, inverted colour in bits 0-2.</param>
        public void WritePalette(byte value)
        {
            _lastPaletteWrite = value;
            _palette[value >> LogicalColourShift] = (byte)(value & (FlashingColourBit | ColourBits));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// An entry of the palette, as it was written.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < PaletteEntries ? _palette[registerIndex] : (byte)0;
        }
    }
}
