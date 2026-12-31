//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source: Cirrus Logic, CL-GD542X Technical Reference Manual, January 1994 (the "TRM" below;
// page numbers are the manual's own). Chapter 9 gives every extension register; appendix D1
// the extended modes and the bank registers; chapter 3 section 4 the configuration pins.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Ibm.Video.Vga;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The Cirrus Logic CL-GD5428 super-VGA chip (1993), built on the IBM VGA chip: every
    /// standard VGA register works as on the VGA, and the extension registers sit at indexes
    /// the VGA does not use, locked until software writes the unlock value to SR6.
    /// </summary>
    /// <remarks>
    /// <para><b>What is built.</b> The unlock register SR6 and the chip ID CR27 (TRM 9-5, 9-71);
    /// every Sequencer extension SR7-SR1F, Graphics Controller extension GR9-GR39 and CRT
    /// controller extension CR19-CR27 as storage the guest reads back, with the read-only bits
    /// the TRM names; the bank registers GR9/GRA and their single/dual-bank and 4 KB/16 KB
    /// modes (GRB bits 0 and 5, TRM 9-29 to 9-33); the extended address wrap and display start
    /// and offset bits of CR1B (9-67); the packed-pixel addressing of SR7 bit 0 (9-7); the
    /// hidden DAC register reached by four reads of 3C6h (9-72); and the extended picture
    /// modes: packed 256-colour, 15-, 16- and 24-bit direct colour (TRM appendix D1) and the
    /// 3-3-2 and grayscale DAC modes (appendix B6); the
    /// hardware cursor and the three extra DAC colours (SR10-SR13, TRM appendix D3); BY8/BY16
    /// addressing, extended write modes 4 and 5 and the eight-byte latches (GRB, TRM appendix D6);
    /// the BitBLT engine GR20-GR39 (TRM appendix D8).</para>
    /// <para><b>What is not built yet</b> and stops the machine with a
    /// <see cref="CirrusNotModeledException"/> when the guest reaches it: the extended write
    /// paths and BitBLT forms the TRM does not describe (see CirrusGd5428.WriteModes.cs and
    /// CirrusGd5428.Blt.cs), the linear memory window (SR7 bits 7:4), the signature generator
    /// (SR18 bit 0), and the hidden-DAC power-down setting (drawn black). Each is
    /// a row in Nuget/BUGS.md.</para>
    /// <para><b>Memory.</b> 1 MB of display memory, or 2 MB on a card with the second bank
    /// (<see cref="SetInstalledMemory"/>; SRF bit 7 puts that bank on RAS1*, TRM 9-12 and
    /// appendix B7). One bank is 1 MB (four 256K x 4 DRAMs on a 32-bit bus, TRM
    /// appendix B7), stored in packed-pixel order. The CL-GD5428 routes CPU address bits 16 and
    /// 17 to DRAM address bits 0 and 1 in chain-4 mode with the extended wrap on (TRM 9-68);
    /// that routing is not modelled, so a planar read of data written in a packed mode does not
    /// see the chip's DRAM layout (BUGS.md row).</para>
    /// <para><b>Configuration pins.</b> The chip latches CF[14:0] from the memory data pins at
    /// reset (TRM 3-37). Cirrus's preliminary data book v7.0 (May 1995, section 4.2 and table
    /// 4-5, page 3-45) says each pin reads 1 at reset through an internal 250 kOhm pull-up
    /// unless the card fits a 6.8 kOhm pull-down. The card's pull-downs are not known, so every
    /// pin reads 1: ISA bus (SR17 bits 5:3 = 111, table 4-5; 110 would be VL-bus, which an ISA
    /// card cannot have), and SRF bits 2:0 = 111 (6-MCLK RAS cycle, 37.58523 MHz MCLK, same
    /// table). The fitting of a real card is an assumption, in BUGS.md.</para>
    /// </remarks>
    [Chip(25_175_000,
        Name = "Cirrus Logic CL-GD5428",
        Description = "Super-VGA: IBM VGA superset with extension registers (unlock SR6, ID CR27), 1 or 2 MB display memory with two bank registers, packed 256-colour and 15/16/24-bit modes, hardware cursor, colour-expanding write modes, BitBLT engine",
        Manufacturer = "Cirrus Logic",
        PartNumber = "CL-GD5428",
        Year = 1993)]
    // Every register but a few lies behind an index register, as on the IBM VGA.
    [ChipIndirectRegisterMap(typeof(CirrusGd5428Register))]
    public partial class CirrusGd5428 : IbmVgaCard
    {
        // ── Constants ──

        /// <summary>
        /// The display memory a card carries unless it is given more: 1 MB.
        /// </summary>
        public const int MemoryBytes = 1024 * 1024;

        /// <summary>
        /// The most display memory the CL-GD5428 addresses: 2 MB, a second bank of DRAMs on the
        /// RAS1* pin (TRM 9-12, SRF bit 7; appendix B7, tables B7-11 to B7-13).
        /// </summary>
        public const int MaxMemoryBytes = 2 * 1024 * 1024;

        /// <summary>
        /// What a read of display memory gives where no DRAM answers: every memory data pin
        /// MD[31:0] has an internal 250 kOhm pull-up (Cirrus preliminary data book v7.0, table
        /// 1-5, pages 3-17 and 3-18), so the undriven bus reads all ones.
        /// </summary>
        public const uint AbsentMemoryCell = 0xFFFFFFFFu;

        /// <summary>
        /// The chip ID CR27 reads: bits 7:2 = 100110 for the CL-GD5428 (TRM 9-71). Bits 1:0 the
        /// TRM calls reserved; the TRM's own identification example (D1-19) shifts them away as
        /// "revision level bits". Their value on a real part is not known, so they read 0.
        /// </summary>
        public const byte ChipIdValue = 0x98;

        // SR6 (TRM 9-5): the unlock pattern xxx1x010 and what SR6 reads back.
        private const byte UnlockMask = 0x17;
        private const byte UnlockPattern = 0x12;
        private const byte UnlockedReadback = 0x12;
        private const byte LockedReadback = 0x0F;

        // The configuration pins CF[14:0] as the chip's pull-ups leave them (see the remarks):
        // SR17 bits 5:3 = CF[14,7,5] = 111 (ISA), SRF bits 2:0 = CF[11], CF[10:9] = 111.
        private const byte Sr17BusBits = 0x38;
        private const byte SrfPinBits = 0x07;

        // SRF bit 7, DRAM bank select: OE* becomes RAS1* for the second megabyte (TRM 9-12).
        private const byte DramBankSelect = 0x80;

        // The extension index ranges.
        private const int SequencerIndexCount = 0x20;
        private const int GraphicsIndexCount = 0x40;
        private const int CrtcIndexCount = 0x40;
        private const int FirstSequencerExtension = 0x05;
        private const int FirstGraphicsExtension = 0x09;
        private const int FirstCrtcExtension = 0x19;

        // VGA port numbers this chip watches.
        private const uint SeqIndexPort = 0x3C4;
        private const uint SeqDataPort = 0x3C5;
        private const uint PelMaskPort = 0x3C6;
        private const uint DacReadIndexPort = 0x3C7;
        private const uint DacWriteIndexPort = 0x3C8;
        private const uint DacDataPort = 0x3C9;
        private const uint GfxIndexPort = 0x3CE;
        private const uint GfxDataPort = 0x3CF;
        private const uint CrtcIndexMonoPort = 0x3B4;
        private const uint CrtcDataMonoPort = 0x3B5;
        private const uint CrtcIndexColourPort = 0x3D4;
        private const uint CrtcDataColourPort = 0x3D5;

        // ── Fields ──

        // The extension registers, indexed by their register index (the VGA's own indexes are
        // never stored here).
        private readonly byte[] _seqExt = new byte[SequencerIndexCount];
        private readonly byte[] _gfxExt = new byte[GraphicsIndexCount];
        private readonly byte[] _crtcExt = new byte[CrtcIndexCount];

        // The index registers as the Cirrus chip keeps them: SR index bits 4:0 (bits 7:5 go to
        // the cursor position, TRM 9-14), GR and CR index bits 5:0 (TRM 7-3, 6-3).
        private byte _seqIndex;
        private byte _gfxIndex;
        private byte _crtcIndex;

        // Whether SR6 holds the unlock pattern.
        private bool _unlocked;

        // The low three bits of the cursor position, from index bits 7:5 of the last SR10 / SR11
        // write (TRM 9-14, 9-15).
        private byte _cursorXLow;
        private byte _cursorYLow;

        // The hidden DAC register and the count of 3C6h reads in a row (TRM 9-72).
        private byte _hiddenDac;
        private int _pelMaskReads;

        // ── Constructors ──

        /// <summary>
        /// Builds the chip with 1 MB of display memory.
        /// </summary>
        /// <param name="name">
        /// Diagnostic name for logging and the host UI.
        /// </param>
        /// <param name="cgaCompatiblePowerUp">
        /// As for <see cref="IbmVgaCard"/>: power up in a CGA-compatible text state. A card with
        /// this chip always carries the Cirrus BIOS, which programs every register, so a machine
        /// leaves it false.
        /// </param>
        public CirrusGd5428(string name = "Cirrus Logic CL-GD5428", bool cgaCompatiblePowerUp = false)
            : base(name, cgaCompatiblePowerUp, MemoryBytes)
        {
        }

        /// <summary>
        /// Gets the display memory the card carries: 1 MB (one bank of DRAMs) or 2 MB (two).
        /// </summary>
        public int InstalledMemoryBytes => DisplayMemoryBytes;

        /// <summary>
        /// Gets the display memory the chip addresses now: 2 MB while SRF bit 7 puts the second
        /// bank on the RAS1* pin, 1 MB while that pin is the DRAMs' OE* (TRM 9-12). On a 1 MB card
        /// with the bit set, the upper megabyte has no DRAM: it reads all ones and keeps nothing.
        /// </summary>
        public int AddressedMemoryBytes
            => (_seqExt[(int)CirrusSequencerRegister.DramControl] & DramBankSelect) != 0 ? MaxMemoryBytes : MemoryBytes;

        // ── Properties ──

        /// <summary>
        /// Gets whether the extension registers are unlocked (SR6 holds 12h).
        /// </summary>
        public bool ExtensionsUnlocked => _unlocked;

        /// <summary>
        /// Gets the hidden DAC register (TRM 9-72).
        /// </summary>
        public byte HiddenDac => _hiddenDac;

        /// <summary>
        /// Gets the graphics cursor position: X in pixels, 11 bits (TRM 9-14).
        /// </summary>
        public int CursorX => (_seqExt[(int)CirrusSequencerRegister.CursorX] << 3) | _cursorXLow;

        /// <summary>
        /// Gets the graphics cursor position: Y in scan lines, 11 bits (TRM 9-15).
        /// </summary>
        public int CursorY => (_seqExt[(int)CirrusSequencerRegister.CursorY] << 3) | _cursorYLow;

        /// <inheritdoc/>
        /// <remarks>
        /// SR7 bit 0: "true packed-pixel memory addressing is enabled" (TRM 9-7).
        /// </remarks>
        protected override bool ExtendedPackedAddressing
            => (_seqExt[(int)CirrusSequencerRegister.ExtendedSequencerMode] & (byte)CirrusExtendedSequencerModeBits.PackedPixel) != 0;

        // ── Public methods ──

        /// <summary>
        /// Fits the card's display memory: 1 MB or 2 MB, as a card is built with one or two
        /// banks of DRAMs. The memory is cleared; call it while no guest runs.
        /// </summary>
        /// <remarks>
        /// Nothing in the chip says how much memory is fitted: SRF bits 4:3 give the data bus
        /// width and bit 7 the second bank (TRM 9-12, 9-13), both written by software. The
        /// BIOS finds the size by writing a pattern into the second megabyte and reading it
        /// back; on a 1 MB card that read gives the floating data pins (all ones,
        /// <see cref="AbsentMemoryCell"/>), not the pattern.
        /// </remarks>
        /// <param name="bytes">
        /// <see cref="MemoryBytes"/> or <see cref="MaxMemoryBytes"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown for any other size.
        /// </exception>
        public void SetInstalledMemory(int bytes)
        {
            if (bytes != MemoryBytes && bytes != MaxMemoryBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "A CL-GD5428 card carries 1 MB or 2 MB of display memory.");
            }
            ResizeDisplayMemory(bytes);
            ApplyMemoryDecode();
        }

        /// <summary>
        /// Reads one byte of display memory by its address in the packed-pixel view (the
        /// address the BitBLT engine and the packed modes use), past the bank registers and
        /// with no side effect, for debuggers and tests.
        /// </summary>
        /// <param name="address">
        /// The byte address, 0 to 2 MB - 1; it wraps at the memory the chip addresses
        /// (<see cref="AddressedMemoryBytes"/>), and past the memory fitted it reads all ones.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte PeekDisplayMemory(uint address) => ReadDisplayMemory(address);

        /// <inheritdoc/>
        /// <remarks>
        /// The VGA registers reset as on the VGA; the extensions to their TRM reset states: SR6
        /// locked (reads 0Fh), the VCLK synthesisers to the four standard clocks (9-11), SR17
        /// bit 0 set (9-21), SR16 to F0h (9-19 of the 1995 edition), GRC to FFh (9-34), the hidden DAC to VGA mode (9-72).
        /// </remarks>
        public override void Reset()
        {
            base.Reset();
            Array.Clear(_seqExt, 0, _seqExt.Length);
            Array.Clear(_gfxExt, 0, _gfxExt.Length);
            Array.Clear(_crtcExt, 0, _crtcExt.Length);
            _seqIndex = 0;
            _gfxIndex = 0;
            _crtcIndex = 0;
            _unlocked = false;
            _cursorXLow = 0;
            _cursorYLow = 0;
            _hiddenDac = 0;
            _pelMaskReads = 0;
            Array.Clear(_extraDac, 0, _extraDac.Length);
            Array.Clear(_latches8, 0, _latches8.Length);
            _bltRunning = false;
            _bltSuspended = false;
            _bltSuspendAsked = false;
            _bltPadLeft = 0;

            // VCLK0-3 numerators and denominator/post-scalar values at reset (TRM 9-11).
            _seqExt[(int)CirrusSequencerRegister.Vclk0Numerator] = 0x66;
            _seqExt[(int)CirrusSequencerRegister.Vclk1Numerator] = 0x5B;
            _seqExt[(int)CirrusSequencerRegister.Vclk2Numerator] = 0x45;
            _seqExt[(int)CirrusSequencerRegister.Vclk3Numerator] = 0x7E;
            _seqExt[(int)CirrusSequencerRegister.Vclk0Denominator] = 0x3B;
            _seqExt[(int)CirrusSequencerRegister.Vclk1Denominator] = 0x2F;
            _seqExt[(int)CirrusSequencerRegister.Vclk2Denominator] = 0x30;
            _seqExt[(int)CirrusSequencerRegister.Vclk3Denominator] = 0x33;
            _seqExt[(int)CirrusSequencerRegister.DramControl] = SrfPinBits;
            _seqExt[(int)CirrusSequencerRegister.ConfigurationReadback] = Sr17BusBits | 0x01;
            // SR1F MCLK: the value the TRM's table gives for CF[10:9] = 11 (37.585 MHz), 15h (9-28);
            // the data book v7.0 gives the same 37.58523 MHz for CF[10:9] = 11 (table 4-5, 3-45).
            _seqExt[(int)CirrusSequencerRegister.McLkSelect] = 0x15;
            // SR16 F0h: bits 7:4 reset to 1, bits 3:0 to 0 (the 1995 edition of the TRM, 9-19,
            // a clean copy of the reset column the January 1994 scan does not show readably).
            _seqExt[(int)CirrusSequencerRegister.PerformanceTuning] = 0xF0;
            _gfxExt[(int)CirrusGraphicsRegister.ColourKey] = 0xFF;
            _crtcExt[(int)CirrusCrtcRegister.ChipId] = ChipIdValue;

            ApplyMemoryDecode();
            RecomputeConfig();
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override bool TryWriteExtensionPort(uint port, byte value)
        {
            switch (port)
            {
                case SeqIndexPort:
                    // Both keep the index: the VGA its bits 4:0, this chip all eight.
                    _seqIndex = value;
                    _pelMaskReads = 0;
                    return false;

                case SeqDataPort:
                    return WriteSequencerExtension(value);

                case GfxIndexPort:
                    _gfxIndex = (byte)(value & 0x3F);
                    _pelMaskReads = 0;
                    return false;

                case GfxDataPort:
                    return WriteGraphicsExtension(value);

                case CrtcIndexMonoPort:
                case CrtcIndexColourPort:
                    _crtcIndex = (byte)(value & 0x3F);
                    _pelMaskReads = 0;
                    return false;

                case CrtcDataMonoPort:
                case CrtcDataColourPort:
                    return WriteCrtcExtension(value);

                case PelMaskPort:
                    if (_pelMaskReads >= 4)
                    {
                        // The fifth access after four reads is the hidden DAC register; a
                        // write also resets the counter (TRM 9-72). The TRM gives this way in
                        // with no lock (9-80 and B6-1 in the 1995 edition), so SR6 does not
                        // gate it.
                        _hiddenDac = value;
                        _pelMaskReads = 0;
                        return true;
                    }
                    _pelMaskReads = 0;
                    return false;

                case DacReadIndexPort:
                case DacWriteIndexPort:
                    _pelMaskReads = 0;
                    return false;

                case DacDataPort:
                    _pelMaskReads = 0;
                    return WriteExtraDac(value);

                default:
                    _pelMaskReads = 0;
                    return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The numbers are those of <see cref="CirrusGd5428Register"/>. The extension registers show while they are locked
        /// too, and a look is not one of the four reads that open the hidden DAC register.
        /// </remarks>
        public override byte PeekIndirectRegister(int channel, int registerIndex)
        {
            int number = registerIndex & 0xFF;
            switch (registerIndex >> 8)
            {
                case 0:
                    if (number >= FirstCrtcExtension && number < _crtcExt.Length) return _crtcExt[number];
                    break;
                case 1:
                    if (number == (int)CirrusSequencerRegister.UnlockAllExtensions) return _unlocked ? UnlockedReadback : LockedReadback;
                    if (number >= FirstSequencerExtension && number < _seqExt.Length) return ReadSequencerExtensionValue(number);
                    break;
                case 2:
                    if (number == (int)CirrusGraphicsRegister.BltStartStatus) return ReadBltStartStatus();
                    if (number >= FirstGraphicsExtension && number < _gfxExt.Length) return _gfxExt[number];
                    break;
            }
            switch ((CirrusGd5428Register)registerIndex)
            {
                case CirrusGd5428Register.HiddenDac: return _hiddenDac;
                case CirrusGd5428Register.CursorXLow: return _cursorXLow;
                case CirrusGd5428Register.CursorYLow: return _cursorYLow;
                default: return base.PeekIndirectRegister(channel, registerIndex);
            }
        }

        /// <inheritdoc/>
        protected override bool TryReadExtensionPort(uint port, bool peek, out byte value)
        {
            value = 0;
            switch (port)
            {
                case SeqIndexPort:
                    if (!peek) _pelMaskReads = 0;
                    if (_unlocked && (_seqIndex & 0x1F) == (int)CirrusSequencerRegister.CursorX)
                    {
                        // Bits 7:5 read back the stored low bits of the cursor X (TRM 9-14).
                        value = (byte)((_cursorXLow << 5) | (int)CirrusSequencerRegister.CursorX);
                        return true;
                    }
                    if (_unlocked && (_seqIndex & 0x1F) == (int)CirrusSequencerRegister.CursorY)
                    {
                        value = (byte)((_cursorYLow << 5) | (int)CirrusSequencerRegister.CursorY);
                        return true;
                    }
                    return false;

                case SeqDataPort:
                    if (!peek) _pelMaskReads = 0;
                    return ReadSequencerExtension(out value);

                case GfxIndexPort:
                    if (!peek) _pelMaskReads = 0;
                    value = _gfxIndex;
                    return true;

                case GfxDataPort:
                    if (!peek) _pelMaskReads = 0;
                    return ReadGraphicsExtension(out value);

                case CrtcDataMonoPort:
                case CrtcDataColourPort:
                    if (!peek) _pelMaskReads = 0;
                    return ReadCrtcExtension(out value);

                case PelMaskPort:
                    if (_pelMaskReads >= 4)
                    {
                        // On the CL-GD5428 only, reading the hidden DAC register does not reset
                        // the counter (TRM 9-72): it stays reachable until another access.
                        value = _hiddenDac;
                        return true;
                    }
                    if (!peek)
                    {
                        _pelMaskReads++;
                    }
                    return false;

                case DacDataPort:
                    if (!peek) _pelMaskReads = 0;
                    return ReadExtraDac(peek, out value);

                default:
                    if (!peek) _pelMaskReads = 0;
                    return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <para>TRM 9-29 to 9-33: the display memory address XMA is the CPU address XA plus an
        /// offset register. XA is the offset into the window with bit 16 forced to 0 unless the
        /// window is the 128 KB one (GR6 bits 3:2 = 00), and bit 15 forced to 0 when dual
        /// banking (GRB bit 0) uses it to pick the offset register: GR9 for A0000h-A7FFFh, GRA
        /// for A8000h-AFFFFh. Without dual banking GR9 is always used.</para>
        /// <para>The offset is added at address bit 12 (4 KB steps), or with GRB bit 5 its bits
        /// 6:0 at address bit 14 (16 KB steps).</para>
        /// </remarks>
        protected override uint ToDisplayAddress(uint windowOffset)
        {
            byte modeExt = _gfxExt[(int)CirrusGraphicsRegister.ModeExtensions];
            bool dual = (modeExt & (byte)CirrusModeExtensionBits.DualBank) != 0;
            bool window128K = (GetGraphicsRegister((int)VgaGraphicsRegister.Miscellaneous) & (byte)VgaGraphicsMiscBits.MemoryMapMask) == 0;

            uint xa = windowOffset & 0x7FFF;
            if (window128K)
            {
                xa |= windowOffset & 0x10000;
            }
            byte offset = _gfxExt[(int)CirrusGraphicsRegister.Offset0];
            if (dual)
            {
                if ((windowOffset & 0x8000) != 0)
                {
                    offset = _gfxExt[(int)CirrusGraphicsRegister.Offset1];
                }
            }
            else
            {
                xa |= windowOffset & 0x8000;
            }
            uint add = (modeExt & (byte)CirrusModeExtensionBits.Granularity16K) != 0
                ? (uint)(offset & 0x7F) << 14
                : (uint)offset << 12;
            return xa + add;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// CR0C/CR0D plus CR1B bit 0 as start address bit 16, bit 2 as bit 17 and bit 3 as bit
        /// 18 (TRM 9-67, 9-68).
        /// </remarks>
        protected override uint GetStartAddress()
        {
            uint start = base.GetStartAddress();
            byte cr1b = _crtcExt[(int)CirrusCrtcRegister.ExtendedDisplayControls];
            if ((cr1b & (byte)CirrusExtendedDisplayBits.StartAddress16) != 0) start |= 0x10000;
            if ((cr1b & (byte)CirrusExtendedDisplayBits.StartAddress17) != 0) start |= 0x20000;
            if ((cr1b & (byte)CirrusExtendedDisplayBits.StartAddress18) != 0) start |= 0x40000;
            return start;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// CR13 with CR1B bit 4 as its bit 8 (TRM 9-68), times two as on the VGA.
        /// </remarks>
        protected override int GetRowStride()
        {
            int offset = GetCrtcRegister((int)VgaCrtcRegister.Offset);
            if ((_crtcExt[(int)CirrusCrtcRegister.ExtendedDisplayControls] & (byte)CirrusExtendedDisplayBits.Offset8) != 0)
            {
                offset |= 0x100;
            }
            return offset < 1 ? 0 : offset * 2;
        }

        // ── Private methods ──

        // A write to 3C5h: SR6 at all times, the other extensions only while unlocked.
        // Returns true when this chip took the write.
        private bool WriteSequencerExtension(byte value)
        {
            int index = _seqIndex & 0x1F;
            if (index == (int)CirrusSequencerRegister.UnlockAllExtensions)
            {
                _unlocked = (value & UnlockMask) == UnlockPattern;
                return true;
            }
            if (index < FirstSequencerExtension)
            {
                return false;
            }
            if (!_unlocked)
            {
                // Locked: the extension is neither written nor seen, as on a plain VGA.
                return true;
            }
            switch (index)
            {
                case (int)CirrusSequencerRegister.ExtendedSequencerMode:
                    if ((value & (byte)CirrusExtendedSequencerModeBits.LinearSegmentMask) != 0)
                    {
                        throw new CirrusNotModeledException("the linear memory window (SR7 bits 7:4 = "
                            + ((value >> 4) & 0x0F).ToString("X1") + "h): the chip would answer at "
                            + ((value >> 4) & 0x0F).ToString("X1") + "00000h, which the card cannot map yet.");
                    }
                    _seqExt[index] = value;
                    RecomputeConfig();
                    break;
                case (int)CirrusSequencerRegister.DramControl:
                    // Bits 2:0 are the configuration pins, read-only (TRM 9-12). Bit 7 turns the
                    // OE* pin into RAS1*, the second bank's row strobe, so the chip then forms
                    // display addresses up to 2 MB. Bits 4:3 (the data bus width) and 6:5 (FIFO
                    // depth, fast-page mode) are kept for the guest to read; the memory is
                    // always taken as the 32-bit bus the card is wired for.
                    _seqExt[index] = (byte)((value & 0xF8) | SrfPinBits);
                    ApplyMemoryDecode();
                    break;
                case (int)CirrusSequencerRegister.CursorX:
                    _seqExt[index] = value;
                    _cursorXLow = (byte)(_seqIndex >> 5);
                    break;
                case (int)CirrusSequencerRegister.CursorY:
                    _seqExt[index] = value;
                    _cursorYLow = (byte)(_seqIndex >> 5);
                    break;
                case (int)CirrusSequencerRegister.ConfigurationReadback:
                    // Bits 5:3 read-only (bus type); bit 0 writable. Bits 6, 2 and 1 are
                    // CL-GD5429 only, reserved here.
                    _seqExt[index] = (byte)(Sr17BusBits | (value & 0x01));
                    break;
                case (int)CirrusSequencerRegister.SignatureControl:
                    if ((value & 0x01) != 0)
                    {
                        throw new CirrusNotModeledException("the signature generator (SR18 bit 0): it would sum one frame of the pixel bus and then clear the bit.");
                    }
                    _seqExt[index] = value;
                    break;
                case (int)CirrusSequencerRegister.SignatureLow:
                case (int)CirrusSequencerRegister.SignatureHigh:
                    // Read-only results.
                    break;
                default:
                    _seqExt[index] = value;
                    break;
            }
            return true;
        }

        // A read of 3C5h. Returns true when this chip answered.
        private bool ReadSequencerExtension(out byte value)
        {
            value = 0;
            int index = _seqIndex & 0x1F;
            if (index == (int)CirrusSequencerRegister.UnlockAllExtensions)
            {
                value = _unlocked ? UnlockedReadback : LockedReadback;
                return true;
            }
            if (index < FirstSequencerExtension || !_unlocked)
            {
                return false;
            }
            value = ReadSequencerExtensionValue(index);
            return true;
        }

        // The value an unlocked extension Sequencer register reads.
        private byte ReadSequencerExtensionValue(int index)
        {
            if (index == (int)CirrusSequencerRegister.EepromControl)
            {
                // Bit 7 is the EEDI pin while bit 1 is set, else 0 (TRM 9-8). No EEPROM is
                // fitted on this card, so the pin is not driven; its level is not known and it
                // reads 0 (BUGS.md row).
                return (byte)(_seqExt[index] & 0x7F);
            }
            return _seqExt[index];
        }

        // A write to 3CFh. Returns true when this chip took the write.
        private bool WriteGraphicsExtension(byte value)
        {
            int index = _gfxIndex;
            if (index < FirstGraphicsExtension)
            {
                return false;
            }
            if (!_unlocked)
            {
                return true;
            }
            switch (index)
            {
                case (int)CirrusGraphicsRegister.ModeExtensions:
                    // Bits 7:6 reserved (9-32). Bits 4:1 change the CPU write path
                    // (CirrusGd5428.WriteModes.cs).
                    _gfxExt[index] = (byte)(value & 0x3F);
                    break;
                case (int)CirrusGraphicsRegister.BltStartStatus:
                    WriteBltStartStatus(value);
                    break;
                default:
                    _gfxExt[index] = value;
                    break;
            }
            return true;
        }

        // A read of 3CFh. Returns true when this chip answered.
        private bool ReadGraphicsExtension(out byte value)
        {
            value = 0;
            int index = _gfxIndex;
            if (index < FirstGraphicsExtension)
            {
                return false;
            }
            if (!_unlocked)
            {
                // Locked: nothing drives the bus, as for a register the VGA does not have.
                value = 0xFF;
                return true;
            }
            value = index == (int)CirrusGraphicsRegister.BltStartStatus ? ReadBltStartStatus() : _gfxExt[index];
            return true;
        }

        // A write to 3B5h/3D5h. Returns true when this chip took the write.
        private bool WriteCrtcExtension(byte value)
        {
            int index = _crtcIndex;
            if (index < FirstCrtcExtension || !_unlocked)
            {
                return false;
            }
            switch (index)
            {
                case (int)CirrusCrtcRegister.ChipId:
                case (int)CirrusCrtcRegister.PartStatus:
                    // Read-only.
                    break;
                case (int)CirrusCrtcRegister.ExtendedDisplayControls:
                    _crtcExt[index] = value;
                    ApplyAddressWrap();
                    break;
                default:
                    _crtcExt[index] = value;
                    break;
            }
            return true;
        }

        // A read of 3B5h/3D5h. Returns true when this chip answered.
        private bool ReadCrtcExtension(out byte value)
        {
            value = 0;
            int index = _crtcIndex;
            if (index < FirstCrtcExtension || !_unlocked)
            {
                return false;
            }
            value = _crtcExt[index];
            return true;
        }

        // CR1B bit 1 (TRM 9-68): clear, the display memory address wraps at 64 K per plane
        // (256 KB, VGA compatible); set, at the whole memory the chip addresses.
        private void ApplyAddressWrap()
        {
            bool extended = (_crtcExt[(int)CirrusCrtcRegister.ExtendedDisplayControls] & (byte)CirrusExtendedDisplayBits.ExtendedWrap) != 0;
            SetDisplayAddressWrap(extended ? AddressedMemoryBytes / 4 : 0x10000);
        }

        // The memory decode after SRF bit 7 changed or the memory was fitted: the chip forms
        // addresses up to 2 MB with the second bank on RAS1*, else up to 1 MB (address bit 20
        // has no DRAM pin to go to, so the upper megabyte is the lower one again). Where no
        // DRAM is fitted the data pins float high.
        private void ApplyMemoryDecode()
        {
            SetMemoryDecode(AddressedMemoryBytes, AbsentMemoryCell);
            ApplyAddressWrap();
        }
    }
}
