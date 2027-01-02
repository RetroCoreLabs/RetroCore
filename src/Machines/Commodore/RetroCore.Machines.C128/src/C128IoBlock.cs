//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Machines.Base.Expansion;
using RetroCore.SystemBus.Paging;

namespace RetroCore.Machines.C128
{
    /// <summary>What the <c>$D000-$DFFF</c> window currently shows on the C128.</summary>
    public enum C128IoMode
    {
        /// <summary>The I/O chips — VIC-IIe, SID, colour RAM, CIA1, CIA2, VDC, MMU, expansion I/O.</summary>
        Io,

        /// <summary>The character generator ROM.</summary>
        CharGen,

        /// <summary>Plain RAM.</summary>
        Ram
    }

    /// <summary>
    /// The C128's <c>$D000-$DFFF</c> banking window. Depending on the current
    /// <see cref="Mode"/> (driven by the MMU configuration register, not the C64's
    /// 6510 port) the same addresses resolve to the I/O chips, the character ROM, or
    /// the RAM underneath.
    /// </summary>
    /// <remarks>
    /// Modelled exactly on the C64's <c>C64IoBlock</c>: on the SystemBus a fast-RAM
    /// range would always shadow a memory-mapped device, so this single device
    /// resolves the three-way overlap itself rather than relying on overlay
    /// precedence. It owns the 1 KB of colour RAM, and routes I/O accesses to the chips by
    /// sub-region:
    ///  - <c>$D000-$D3FF</c> VIC-IIe (mirrors every 64 bytes),
    ///  - <c>$D400-$D4FF</c> SID (mirrors every 32 bytes),
    ///  - <c>$D500-$D5FF</c> MMU registers (the I/O-block MMU window),
    ///  - <c>$D600-$D7FF</c> VDC (two external registers at $D600/$D601, mirrored),
    ///  - <c>$D800-$DBFF</c> colour RAM (4-bit; high nibble reads open),
    ///  - <c>$DC00-$DCFF</c> CIA1, <c>$DD00-$DDFF</c> CIA2 (mirror every 16 bytes),
    ///  - <c>$DE00-$DFFF</c> expansion I/O (<see cref="Expansion"/>; open bus with nothing plugged in).
    ///
    /// Note the two extra C128 chips compared with the C64: the MMU at <c>$D500</c>
    /// and the VDC at <c>$D600</c>. Both are passed in as <see cref="IMemoryDevice"/>
    /// so the routing here is identical in shape to the C64 block.
    ///
    /// <para><b>The RAM under the window is the machine's RAM, not a copy.</b> There is one
    /// RAM at <c>$D000-$DFFF</c> in each 64 KB block. In <see cref="C128IoMode.Ram"/> and
    /// <see cref="C128IoMode.CharGen"/> mode (C64 mode with the 6510 port banking the I/O out)
    /// this block reads and writes that RAM through the machine's paged memory
    /// (<see cref="AttachRam"/>), in the 64 KB block the MMU gives the processor. In native
    /// mode the paged memory itself serves the RAM whenever the MMU has the I/O banked out, so
    /// both modes and the VIC see the same bytes. (This block used to keep a 4 KB array of its
    /// own for the RAM "under" the I/O; the processor's native-mode writes never reached it, so
    /// the VIC fetched stale bytes from <c>$D000-$DFFF</c>.)</para>
    ///
    /// <para><b>A write to an I/O register does not reach the RAM under it.</b> The C64 PLA
    /// turns the RAM off for every access that selects the I/O chips, reads and writes alike
    /// (C64 PLA logic equations, Marko Makela and others, 1994: the terms of the CASRAM output
    /// hold the I/O accesses; "The C64 PLA Dissected", Thomas Giesel, p.14). For the C128's own
    /// PLA in native mode no source was at hand; the same rule is used there (INFERRED).</para>
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // "Bit 0 (zero) in the Configuration Register specifies whether I/O Registers are available, or whether ROM (High) is
    // present in the memory range $D000 through $DFFF": Commodore 128 Programmer's Reference Guide, page 460.
    [Chip(0,
        Name = "I/O area $D000-$DFFF",
        Description = "The addresses $D000-$DFFF of the C128, which show the I/O chips with the colour RAM, the character ROM or the RAM under them, as the MMU sets it.")]
    public sealed class C128IoBlock : IMemoryDevice, IChipHost
    {
        private const uint Base = 0xD000;

        // VIC-IIe extension register $D030 (system-control). On the C128 this
        // register does NOT exist on the plain C64 VIC-II (6569) — it is a
        // VIC-IIe (8564/8566) addition — so the C128 captures it in this layer
        // rather than in the shared MOS6569 chip, which keeps the C64 untouched.
        // Bit 0 = FAST (2 MHz CPU); bit 1 = TEST. All other bits read back as 1.
        // The rules of both bits are at Vic2Base.CpuHasWholeBus and Vic2Base.TestBit.
        private const uint D030Address = 0xD030;
        private const byte D030FastBit = 0x01;
        private const byte D030TestBit = 0x02;
        private const byte D030ReadMask = 0xFC;  // bits 2-7 float high on a real VIC-IIe

        // VIC-IIe extended-keyboard-row select register $D02F (the "K-line" register).
        // This register, like $D030, exists ONLY on the VIC-IIe (8564/8566) and NOT on
        // the plain C64 VIC-II (6569) — so the C128 captures it in this layer rather
        // than in the shared MOS6569 chip, keeping the C64 untouched. Bits 0-2 drive the
        // three extra keyboard scan columns K0/K1/K2 (active low) which the C128's 8502
        // strobes to read the EXTENDED keys (numeric keypad, ESC, TAB, ALT, HELP, LINE
        // FEED, NO SCROLL and the dedicated four-way cursor cluster) on CIA1 Port B.
        // Bits 3-7 are unused and float high.
        // (Commodore 128 Programmer's Reference Guide, chapter 16, "Extended keyboard scanning": bits 0-2 go straight
        // to the lines K0 to K2, bits 3-7 are unused and return high when read.)
        private const uint D02FAddress = 0xD02F;
        private const byte D02FReadMask = 0xF8;  // bits 3-7 float high on a real VIC-IIe

        private readonly Vic2Base _vic;
        private readonly IMemoryDevice _sid;
        private readonly IMemoryDevice _mmu;
        private readonly IMemoryDevice _vdc;
        private readonly IMemoryDevice _cia1;
        private readonly IMemoryDevice _cia2;

        // The machine's RAM, for the RAM under $D000-$DFFF (see AttachRam). Null until attached:
        // RAM-mode reads then return $FF and writes are dropped.
        private PagedMemoryMapper? _ram;
        private IRamBankController? _ramBlocks;

        private readonly byte[] _colorRam = new byte[0x0400]; // $D800-$DBFF (low nibble)
        private readonly byte[] _charGen;                     // character ROM (8 KB on C128)

        private ushort _memoryType;

        // The latched VIC-IIe $D030 value (only bits 0-1 are meaningful). Stored
        // so reads of $D030 reflect what was written (bit 0 = FAST), per the real
        // VIC-IIe which keeps the register value behind a read-or-mask of $FC.
        private byte _d030;

        // Raised when the FAST (2 MHz) state changes via a $D030 bit-0 write, so the
        // machine can re-pace the CPU clock and halve the device-scheduler tick rate.
        private FastModeChanged? _onFastModeChanged;

        // The latched VIC-IIe $D02F value (only bits 0-2 are meaningful — the K0/K1/K2
        // extended-keyboard-row select lines). Stored so reads of $D02F reflect what was
        // written, behind a read-or-mask of $F8 (bits 3-7 always read 1).
        private byte _d02f;

        // Raised when a $D02F write changes the K-line select bits, so the machine can
        // forward them to the keyboard matrix's extended-column model.
        private ExtendedKeyboardRowSelect? _onExtendedKeyboardRowSelect;

        /// <summary>Signature of the callback fired when the VIC-IIe $D030 FAST (2 MHz) bit changes.</summary>
        /// <param name="fast"><see langword="true"/> when the 8502 is to run at ~2 MHz; <see langword="false"/> at ~1 MHz.</param>
        public delegate void FastModeChanged(bool fast);

        /// <summary>
        /// Signature of the callback fired when the VIC-IIe <c>$D02F</c> extended-keyboard
        /// K-line select register is written. The machine forwards the value to the
        /// keyboard matrix so the C128-only extended keys (keypad / cursor cluster / ESC /
        /// TAB / ALT / HELP / LINE FEED / NO SCROLL) scan correctly.
        /// </summary>
        /// <param name="d02f">
        /// The raw <c>$D02F</c> value written. Bits 0-2 are the K0/K1/K2 select lines
        /// (active low); bits 3-7 are unused.
        /// </param>
        public delegate void ExtendedKeyboardRowSelect(byte d02f);

        /// <summary>
        /// Construct the I/O block with its chips and the character ROM.
        /// </summary>
        /// <param name="vic">VIC-IIe chip (mapped at $D000).</param>
        /// <param name="sid">SID chip (mapped at $D400).</param>
        /// <param name="mmu">MOS 8722 MMU I/O-block registers (mapped at $D500).</param>
        /// <param name="vdc">MOS 8563 VDC external registers (mapped at $D600).</param>
        /// <param name="cia1">CIA1 (mapped at $DC00).</param>
        /// <param name="cia2">CIA2 (mapped at $DD00).</param>
        /// <param name="charGen">Character generator ROM (8 KB on the C128).</param>
        public C128IoBlock(Vic2Base vic, IMemoryDevice sid, IMemoryDevice mmu, IMemoryDevice vdc,
            IMemoryDevice cia1, IMemoryDevice cia2, byte[] charGen)
        {
            _vic = vic;
            _sid = sid;
            _mmu = mmu;
            _vdc = vdc;
            _cia1 = cia1;
            _cia2 = cia2;
            _charGen = charGen;
        }

        /// <summary>
        /// Fires when a write to the VIC-IIe <c>$D030</c> register toggles the FAST
        /// (2 MHz) bit. The machine subscribes to re-pace the 8502 and the device
        /// scheduler. Declared as a named delegate (project convention forbids bare
        /// <c>Action</c> / <c>EventArgs</c>).
        /// </summary>
        public event FastModeChanged OnFastModeChanged
        {
            add => _onFastModeChanged += value;
            remove => _onFastModeChanged -= value;
        }

        /// <summary>
        /// Fires when a write to the VIC-IIe <c>$D02F</c> register changes the extended
        /// keyboard K-line select bits (K0/K1/K2). The machine subscribes to forward the
        /// value to the keyboard matrix's extended-column model. Declared as a named
        /// delegate (project convention forbids bare <c>Action</c> / <c>EventArgs</c>).
        /// </summary>
        public event ExtendedKeyboardRowSelect OnExtendedKeyboardRowSelect
        {
            add => _onExtendedKeyboardRowSelect += value;
            remove => _onExtendedKeyboardRowSelect -= value;
        }

        /// <summary>
        /// The expansion port's I/O area <c>$DE00-$DFFF</c> and the device plugged in. The same
        /// class serves the C64 (shared code in <see cref="CommodoreExpansionIo"/>).
        /// </summary>
        public CommodoreExpansionIo Expansion { get; } = new CommodoreExpansionIo();

        /// <inheritdoc/>
        /// <remarks>
        /// The device in the expansion port, if there is one.
        /// </remarks>
        public IReadOnlyList<object> ChipsOnBoard
            => Expansion.Device != null ? new object[] { Expansion.Device } : Array.Empty<object>();

        /// <summary>Handler for writes to $DE00-$DFFF, or <c>null</c> when nothing listens (same shape as the C64's).</summary>
        public CommodoreExpansionWrite? OnExpansionWrite
        {
            get => Expansion.OnExpansionWrite;
            set => Expansion.OnExpansionWrite = value;
        }

        /// <summary>Handler for reads from $DE00-$DFFF, or <c>null</c> (open bus) when none (same shape as the C64's).</summary>
        public CommodoreExpansionRead? OnExpansionRead
        {
            get => Expansion.OnExpansionRead;
            set => Expansion.OnExpansionRead = value;
        }

        /// <summary>The current window mode (set by the machine's banking logic).</summary>
        public C128IoMode Mode { get; set; } = C128IoMode.Io;

        /// <summary>
        /// <see langword="true"/> when the VIC-IIe <c>$D030</c> FAST bit (bit 0) is set,
        /// i.e. the 8502 is requested to run at ~2 MHz. Diagnostic / test surface.
        /// </summary>
        public bool Fast => (_d030 & D030FastBit) != 0;

        /// <summary>
        /// The latched VIC-IIe <c>$D02F</c> extended-keyboard K-line select value (bits
        /// 0-2 are the K0/K1/K2 lines, active low). Diagnostic / test surface — reads back
        /// the raw latched bits without the read-time <c>$F8</c> high-mask.
        /// </summary>
        public byte ExtendedKeyboardRowSelectValue => _d02f;

        /// <summary>The colour RAM (low nibble per cell), for the VIC to read directly.</summary>
        public byte[] ColorRam => _colorRam;

        /// <summary>
        /// Gives the block the machine's RAM, for the RAM under <c>$D000-$DFFF</c>. Called once by
        /// the machine after the memory is built (the block is made first, because the memory
        /// builder needs it).
        /// </summary>
        /// <param name="ram">The machine's paged memory, which holds the RAM blocks.</param>
        /// <param name="ramBlocks">The MMU: turns a processor address into the address inside the processor's 64 KB block.</param>
        public void AttachRam(PagedMemoryMapper ram, IRamBankController ramBlocks)
        {
            _ram = ram;
            _ramBlocks = ramBlocks;
        }

        /// <summary>
        /// Whether the processor can reach the MMU's registers, at <c>$D500</c> and at
        /// <c>$FF00-$FF04</c>. True in native mode, false in C64 mode: "The MMU is not present at
        /// all in the C64 memory map" (Commodore 128 Programmer's Reference Guide, p. 460).
        /// </summary>
        public bool MmuPresent { get; set; } = true;

        /// <inheritdoc/>
        public string Name => "C128-IO";

        /// <inheritdoc/>
        public string ChipType => "C128IoBlock";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public void Reset()
        {
            for (int i = 0; i < _colorRam.Length; i++)
            {
                _colorRam[i] = 0;
            }
            Mode = C128IoMode.Io;

            // Power-on / reset clears the FAST bit — the 8502 boots at 1 MHz. Notify
            // any listener so a re-pace after a warm reset cannot strand the CPU at
            // the previous speed.
            bool wasFast = Fast;
            _d030 = 0;
            _vic.TestBit = false;
            if (wasFast)
            {
                _onFastModeChanged?.Invoke(false);
            }

            // Power-on / reset clears the K-line select latch. On a real VIC-IIe the
            // register reads $F8 (all K-lines deselected) after reset, so no extended
            // column is strobed until the KERNAL drives one low. Notify the matrix so a
            // warm reset cannot strand a previously-selected K-line.
            _d02f = 0;
            _onExtendedKeyboardRowSelect?.Invoke(0);
        }

        /// <inheritdoc/>
        public uint StartAddress => Base;

        /// <inheritdoc/>
        public uint EndAddress => 0xDFFF;

        /// <inheritdoc/>
        public uint Size => 0x1000;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= Base && address <= 0xDFFF;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, peek: false);

        /// <summary>
        /// What a read would give, without what a read does: each chip is asked for its peek, so looking at
        /// <c>$DC0D</c> leaves the interrupt flags of the CIA. The debugger uses it, and so does the VIC to see
        /// what is on the data bus.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte PeekByte(uint address) => Read(address, peek: true);

        private byte Read(uint address, bool peek)
        {
            int off = (int)(address - Base) & 0x0FFF;
            switch (Mode)
            {
                case C128IoMode.Ram:
                    return ReadRamUnder(address);
                case C128IoMode.CharGen:
                    // The character ROM is 8 KB but only the low 4 KB falls in this
                    // window; mask to the ROM size to stay in range.
                    return _charGen[off & (_charGen.Length - 1)];
                default:
                    return ReadIo(address, off, peek);
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            int off = (int)(address - Base) & 0x0FFF;
            switch (Mode)
            {
                case C128IoMode.Ram:
                case C128IoMode.CharGen:
                    // Character ROM is not writable; the write lands in the RAM beneath.
                    WriteRamUnder(address, value);
                    break;
                default:
                    // The chip only: the RAM is off while the I/O chips are selected (see the
                    // class remarks for the source).
                    WriteIo(address, off, value);
                    break;
            }
        }

        // The machine RAM at this address, in the 64 KB block the MMU gives the processor. Also
        // used for $FF00-$FF04 in C64 mode (C128MmuWindow).
        internal byte ReadRamUnder(uint address)
        {
            if (_ram == null || _ramBlocks == null)
            {
                return 0xFF;
            }
            return _ram.ReadVideoByte(_ramBlocks.MapRamAddress(address));
        }

        internal void WriteRamUnder(uint address, byte value)
        {
            if (_ram == null || _ramBlocks == null)
            {
                return;
            }
            _ram.WriteDmaByte(_ramBlocks.MapRamAddress(address), value);
        }

        /// <summary>
        /// Always decode <paramref name="address"/> ($D000-$DFFF) to the I/O chips, IGNORING the
        /// current banking <see cref="Mode"/>. This is the Z80 I/O-cycle path: on the C128 the Z80's
        /// <c>IN/OUT (C)</c> instructions perform an I/O cycle that decodes the $D000-$DFFF chips
        /// regardless of whether the MEMORY map currently banks RAM/CharGen there (the Z80 BIOS polls
        /// the VDC at $D600 and the CIA at $DC00 this way while its memory map shows RAM at $Dxxx).
        /// The 8502 uses the banking-aware <see cref="ReadByte"/> instead; only the Z80 port path uses this.
        /// </summary>
        public byte ReadIoDirect(uint address)
        {
            int off = (int)(address - Base) & 0x0FFF;
            return ReadIo(address, off, peek: false);
        }

        /// <summary>
        /// Always decode an I/O WRITE to the $D000-$DFFF chips, ignoring the banking <see cref="Mode"/>
        /// (the Z80 I/O-cycle write path; see <see cref="ReadIoDirect"/>). An I/O cycle hits only the
        /// chip.
        /// </summary>
        public void WriteIoDirect(uint address, byte value)
        {
            int off = (int)(address - Base) & 0x0FFF;
            WriteIo(address, off, value);
        }

        private static byte ReadChip(IMemoryDevice chip, uint address, bool peek)
            => peek ? chip.PeekByte(address) : chip.ReadByte(address);

        private byte ReadIo(uint address, int off, bool peek)
        {
            if (off < 0x0400)
            {
                // The VIC window mirrors every 64 bytes ($D000-$D03F). $D030 is the
                // VIC-IIe-only system-control register — capture it here so the plain
                // MOS6569 (shared with the C64) never sees it. Match the mirror by
                // masking the low 6 bits of the address against the register number.
                if ((address & 0x3F) == (D030Address & 0x3F))
                {
                    // Real VIC-IIe floats bits 2-7 high on read; only bits 0-1 latch.
                    return (byte)(_d030 | D030ReadMask);
                }
                if ((address & 0x3F) == (D02FAddress & 0x3F))
                {
                    // Real VIC-IIe floats bits 3-7 high on read; only bits 0-2 (the
                    // K0/K1/K2 select lines) latch. Captured here so the shared MOS6569
                    // (used by the C64) never sees this VIC-IIe-only register.
                    return (byte)(_d02f | D02FReadMask);
                }
                return ReadChip(_vic, address, peek);
            }
            if (off < 0x0500)
            {
                return ReadChip(_sid, address, peek);
            }
            if (off < 0x0600)
            {
                // $D500-$D5FF — MMU I/O-block registers. In C64 mode the MMU is gone
                // (MmuPresent); what a real machine gives there instead is not known, so the
                // read is taken as an open bus.
                return MmuPresent ? ReadChip(_mmu, address, peek) : (byte)0xFF;
            }
            if (off < 0x0800)
            {
                // $D600-$D7FF — VDC (two external registers, address-decoded mod 2).
                return ReadChip(_vdc, address, peek);
            }
            if (off < 0x0C00)
            {
                // Colour RAM: low nibble is real, high nibble floats (open bus).
                return (byte)(_colorRam[off & 0x03FF] | 0xF0);
            }
            if (off < 0x0D00)
            {
                return ReadChip(_cia1, address, peek);
            }
            if (off < 0x0E00)
            {
                return ReadChip(_cia2, address, peek);
            }
            // $DE00-$DFFF expansion I/O — the device on the expansion port answers, else open bus.
            return peek ? Expansion.Peek(address) : Expansion.Read(address);
        }

        private void WriteIo(uint address, int off, byte value)
        {
            if (off < 0x0400)
            {
                // $D030 (mirrored every 64 bytes) is the VIC-IIe system-control
                // register; bit 0 = FAST (2 MHz CPU). Latch it here — NOT into the
                // shared MOS6569 - so the C64's VIC-II is unaffected. Bits 0-1 are kept raw
                // and the high mask goes on at the read, so the FAST/TEST state round-trips exactly.
                if ((address & 0x3F) == (D030Address & 0x3F))
                {
                    bool wasFast = Fast;
                    _d030 = value;
                    _vic.WriteByte(address, value);   // no register of the shared chip, but the byte is on its pins
                    _vic.TestBit = (value & D030TestBit) != 0;
                    bool nowFast = Fast;
                    if (nowFast != wasFast)
                    {
                        _onFastModeChanged?.Invoke(nowFast);
                    }
                    return;
                }
                if ((address & 0x3F) == (D02FAddress & 0x3F))
                {
                    // $D02F (mirrored every 64 bytes) is the VIC-IIe extended-keyboard
                    // K-line select register; bits 0-2 = K0/K1/K2 (active low). Latch it
                    // here — NOT into the shared MOS6569 — and forward it to the keyboard
                    // matrix so the C128-only extended keys scan. Bits 0-2 are
                    // kept as written and the high mask of bits 3-7 is applied
                    // only on read, so the select state round-trips exactly.
                    _d02f = value;
                    _onExtendedKeyboardRowSelect?.Invoke(value);
                    return;
                }
                _vic.WriteByte(address, value);
            }
            else if (off < 0x0500)
            {
                _sid.WriteByte(address, value);
            }
            else if (off < 0x0600)
            {
                // $D500-$D5FF — MMU I/O-block registers, gone in C64 mode (MmuPresent).
                if (MmuPresent)
                {
                    _mmu.WriteByte(address, value);
                }
            }
            else if (off < 0x0800)
            {
                // $D600-$D7FF — VDC external registers.
                _vdc.WriteByte(address, value);
            }
            else if (off < 0x0C00)
            {
                _colorRam[off & 0x03FF] = (byte)(value & 0x0F);
            }
            else if (off < 0x0D00)
            {
                _cia1.WriteByte(address, value);
            }
            else if (off < 0x0E00)
            {
                _cia2.WriteByte(address, value);
            }
            else
            {
                // $DE00-$DFFF expansion I/O — the device on the expansion port, if any.
                Expansion.Write(address, value);
            }
        }
    }
}
