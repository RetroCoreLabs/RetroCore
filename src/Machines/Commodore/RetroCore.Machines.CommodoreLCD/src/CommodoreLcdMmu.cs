//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/commodore/clcd.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, smf, Mike Naberezny
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// The Commodore LCD custom MMU gate array — the heart of the machine. It owns the full
    /// 18-bit (256 KB) physical address space and banks it into the 65C02's 64 KB window, decodes
    /// the on-chip I/O, and exposes the MMU/LCD control registers that hide under the top of KERNAL.
    /// </summary>
    /// <remarks>
    /// <para><b>Physical space (256 KB, <c>$00000-$3FFFF</c>).</b> Lower half is RAM, upper half ROM:
    ///  - <c>$00000</c>..<c>$1FFFF</c> — RAM (stock 32 KB, expandable to 128 KB). Reads above the
    ///    fitted size return <c>$FF</c>.
    ///  - <c>$20000</c>..<c>$3FFFF</c> — 128 KB ROM (U105 / U104 / U103 / U102; KERNAL = U102 at the top).</para>
    ///
    /// <para><b>CPU window (64 KB).</b>
    ///  - <c>$0000</c>..<c>$0FFF</c> — fixed RAM (always physical <c>$00000-$00FFF</c>).
    ///  - <c>$1000</c>..<c>$3FFF</c> — banked window 1.
    ///  - <c>$4000</c>..<c>$7FFF</c> — banked window 2.
    ///  - <c>$8000</c>..<c>$BFFF</c> — banked window 3.
    ///  - <c>$C000</c>..<c>$F7FF</c> — banked window 4.
    ///  - <c>$F800</c>..<c>$F9FF</c> — I/O (VIA0 / VIA1 / ACIA), forwarded to the attached chips.
    ///  - <c>$FA00</c>..<c>$FFFF</c> — READS the top 1.5 KB of KERNAL ROM (so the reset / IRQ vectors and
    ///    KERNAL jump table are always present); WRITES hit the MMU / LCD control registers below.</para>
    ///
    /// <para><b>Banking.</b> Each window's physical base is set at 1 KB granularity by a bank number:
    /// <c>base = ((defaultBank + offset) &amp; 0xFF) * 0x400</c>, where the offset register supplies address
    /// bits A10-A17. A CPU access at <c>addr</c> in a window starting at <c>wstart</c> resolves to physical
    /// <c>(base + (addr - wstart)) &amp; 0x3FFFF</c>. The four MMU modes pick which banks the windows use:
    ///  - KERN — window 1 = identity low RAM, window 2 = the offset-5 "KERNAL window", windows 3-4 = KERNAL ROM (<c>$38000</c>/<c>$3C000</c>).
    ///  - APPL — all four windows banked by offset registers 1-4 (the four application windows).
    ///  - RAM  — all four windows identity-mapped to low RAM.
    ///  - TEST — windows map to the offset-register read region (diagnostic; lets the CPU read back the offsets).</para>
    ///
    /// <para><b>Control registers (writes to <c>$FA00-$FFFF</c>, mirrored every 128 bytes).</b>
    ///  - <c>$FA00</c> select KERN · <c>$FA80</c> select APPL · <c>$FB00</c> select RAM.
    ///  - <c>$FB80</c> recall saved mode · <c>$FC00</c> save current mode · <c>$FC80</c> select TEST.
    ///  - <c>$FD00</c>/<c>$FD80</c>/<c>$FE00</c>/<c>$FE80</c>/<c>$FF00</c> — offset registers 1-5.
    ///  - <c>$FF80</c>..<c>$FF83</c> — LCD scrollX / scrollY / mode / size (forwarded to the LCD gate array).</para>
    ///
    /// <para>Sources: Commodore's schematics and the scans of its MMU specification, and MAME's
    /// <c>clcd.cpp</c> (see THIRD-PARTY-NOTICES.txt).</para>
    /// </remarks>
    [Chip(0,
        Name = "Commodore LCD MMU",
        Description = "Custom MMU gate array — banks the 256 KB physical space into the 65C02's 64 KB window and decodes the MMU/LCD control registers",
        Manufacturer = "Commodore",
        PartNumber = "CLCD-MMU",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(CommodoreLcdMmuRegister))]
    public sealed class CommodoreLcdMmu : ChipBase, IMemoryDevice, IBatteryBackedMemory, IIndirectRegisterFile
    {
        // ── Constants ──────────────────────────────────────────────────────
        /// <summary>Total physical address space: 18-bit, 256 KB.</summary>
        public const int PhysicalSize = 0x40000;

        /// <summary>First physical ROM address — the upper 128 KB of the space.</summary>
        public const uint RomBase = 0x20000;

        /// <summary>Size of the assembled ROM image (128 KB: four 32 KB sockets).</summary>
        public const int RomSize = 0x20000;

        // Bank granularity (the MMU banks at 1 KB resolution; the offset register is A10-A17).
        private const uint BankUnit = 0x400;

        // MMU modes.
        private const int ModeKern = 0;
        private const int ModeAppl = 1;
        private const int ModeRam = 2;
        private const int ModeTest = 3;

        // Default bank numbers for each window (window-start / 0x400).
        private const int DefaultBank1 = 0x1000 / 0x400; // 0x04  ($1000-$3FFF)
        private const int DefaultBank2 = 0x4000 / 0x400; // 0x10  ($4000-$7FFF)
        private const int DefaultBank3 = 0x8000 / 0x400; // 0x20  ($8000-$BFFF)
        private const int DefaultBank4 = 0xC000 / 0x400; // 0x30  ($C000-$F7FF)

        // ── Delegates ──────────────────────────────────────────────────────
        /// <summary>Raised when the guest writes an LCD control register at <c>$FF80-$FF83</c>.</summary>
        /// <param name="register">0 = scrollX, 1 = scrollY, 2 = mode, 3 = size.</param>
        /// <param name="value">The byte written.</param>
        public delegate void LcdRegisterWrite(int register, byte value);

        // ── Events ─────────────────────────────────────────────────────────
        /// <summary>Fires on every write to an LCD control register; the LCD gate array subscribes (Phase 2).</summary>
        public event LcdRegisterWrite? OnLcdRegisterWrite;

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly byte[] _ram;
        private readonly byte[] _rom;
        private readonly int _ramSize;

        // I/O devices mapped at $F800-$F9FF — attached by the machine in later phases. Null in
        // Phase 0/1 (reads return $FF, writes are ignored) so the MMU is independently testable.
        private IMemoryDevice? _via0;
        private IMemoryDevice? _via1;
        private IMemoryDevice? _acia;

        // MMU state.
        private int _mode;
        private int _savedMode;
        private byte _offset1, _offset2, _offset3, _offset4, _offset5;

        // Precomputed physical bases for the four banked windows (recomputed on every mode/offset change).
        private uint _base1, _base2, _base3, _base4;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // NVRAM (battery-backed) dirty tracking — set on any guest RAM write.
        private bool _nvramDirty;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Construct the MMU over a freshly assembled physical space.
        /// </summary>
        /// <param name="rom">The 128 KB assembled ROM image (U105/U104/U103/U102, low-to-high). Must be exactly <see cref="RomSize"/> bytes.</param>
        /// <param name="ramSize">Fitted RAM, in bytes (32 KB / 64 KB / 128 KB). Clamped to the 128 KB physical RAM region.</param>
        public CommodoreLcdMmu(byte[] rom, int ramSize)
        {
            if (rom == null) throw new ArgumentNullException(nameof(rom));
            if (rom.Length != RomSize)
                throw new ArgumentException($"ROM image must be exactly {RomSize} bytes (got {rom.Length}).", nameof(rom));
            if (ramSize <= 0 || ramSize > 0x20000)
                throw new ArgumentException("RAM size must be in (0, 128 KB].", nameof(ramSize));

            Name = "Commodore LCD MMU";
            _rom = rom;
            _ramSize = ramSize;
            _ram = new byte[0x20000];          // back the full 128 KB region; reads above _ramSize return $FF
            _startAddress = 0x0000;
            _endAddress = 0xFFFF;

            Reset();
        }

        // ── Properties ─────────────────────────────────────────────────────
        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>The current MMU mode (0 = KERN, 1 = APPL, 2 = RAM, 3 = TEST).</summary>
        public int Mode => _mode;

        /// <summary>Direct access to the fitted RAM array (diagnostic / test use).</summary>
        public byte[] Ram => _ram;

        // ── Public methods ─────────────────────────────────────────────────
        /// <summary>
        /// Attach the on-chip I/O devices decoded at <c>$F800-$F9FF</c>. Called by the machine once the
        /// VIAs and ACIA exist; until then the MMU answers the I/O window with <c>$FF</c> on reads.
        /// </summary>
        /// <param name="via0">VIA0 at <c>$F800</c> (keyboard / IEC / power).</param>
        /// <param name="via1">VIA1 at <c>$F880</c> (RTC / Centronics).</param>
        /// <param name="acia">ACIA at <c>$F980</c> (RS-232 / modem). May be null until Phase 5.</param>
        public void AttachIo(IMemoryDevice via0, IMemoryDevice via1, IMemoryDevice? acia)
        {
            _via0 = via0;
            _via1 = via1;
            _acia = acia;
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint addr = address & 0xFFFF;

            if (addr <= 0x0FFF)
                return _ram[addr];                       // fixed low RAM

            if (addr <= 0xF7FF)
                return ReadBanked(addr);                 // four banked windows

            if (addr <= 0xF9FF)
                return ReadIo(addr);                     // VIA0 / VIA1 / ACIA

            // $FA00-$FFFF: always reads the top 1.5 KB of KERNAL ROM (physical $3FA00 + offset).
            return _rom[0x1FA00 + (addr - 0xFA00)];
        }

        /// <summary>
        /// Reads a byte for a debugger. Memory and ROM change nothing when they are read; the two
        /// VIAs and the ACIA are asked for their own peek, so a look clears no interrupt flag.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint addr = address & 0xFFFF;
            return addr > 0xF7FF && addr <= 0xF9FF ? PeekIo(addr) : ReadByte(address);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint addr = address & 0xFFFF;

            if (addr <= 0x0FFF)
            {
                _ram[addr] = value;                      // fixed low RAM
                _nvramDirty = true;
                return;
            }

            if (addr <= 0xF7FF)
            {
                WriteBanked(addr, value);                // four banked windows
                return;
            }

            if (addr <= 0xF9FF)
            {
                WriteIo(addr, value);                    // VIA0 / VIA1 / ACIA
                return;
            }

            // $FA00-$FFFF writes hit the MMU / LCD control registers (the ROM is read-only).
            WriteControlRegister(addr, value);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((CommodoreLcdMmuRegister)registerIndex)
            {
                case CommodoreLcdMmuRegister.Mode: return (byte)_mode;
                case CommodoreLcdMmuRegister.SavedMode: return (byte)_savedMode;
                case CommodoreLcdMmuRegister.Offset1: return _offset1;
                case CommodoreLcdMmuRegister.Offset2: return _offset2;
                case CommodoreLcdMmuRegister.Offset3: return _offset3;
                case CommodoreLcdMmuRegister.Offset4: return _offset4;
                case CommodoreLcdMmuRegister.Offset5: return _offset5;
                default: return 0;
            }
        }

        /// <summary>Reset to the power-on MMU configuration: KERN mode, all offsets cleared.</summary>
        public override void Reset()
        {
            _mode = ModeKern;
            _savedMode = ModeKern;
            _offset1 = _offset2 = _offset3 = _offset4 = _offset5 = 0;
            RecomputeBanks();
        }

        // ── Private methods ────────────────────────────────────────────────
        // Resolve a banked-window access ($1000-$F7FF) to a physical address and route it.
        private byte ReadBanked(uint addr)
        {
            uint phys = ResolveBanked(addr, out bool testRegister, out byte testValue);
            if (testRegister) return testValue;          // TEST mode reads the offset registers
            return ReadPhysical(phys);
        }

        private void WriteBanked(uint addr, byte value)
        {
            uint phys = ResolveBanked(addr, out bool testRegister, out _);
            if (testRegister) return;                    // offset-register region is read-only
            WritePhysical(phys, value);
        }

        // Compute the physical address for a window access. In TEST mode the window maps to the
        // diagnostic offset-register read region ($81000-$8F7FF) instead of real memory.
        private uint ResolveBanked(uint addr, out bool testRegister, out byte testValue)
        {
            testRegister = false;
            testValue = 0;

            uint baseAddr;
            uint wstart;
            if (addr <= 0x3FFF) { baseAddr = _base1; wstart = 0x1000; }
            else if (addr <= 0x7FFF) { baseAddr = _base2; wstart = 0x4000; }
            else if (addr <= 0xBFFF) { baseAddr = _base3; wstart = 0x8000; }
            else { baseAddr = _base4; wstart = 0xC000; }

            uint raw = baseAddr + (addr - wstart);

            // TEST mode: bases sit at $81000+ so the access lands in the offset-register region.
            if (_mode == ModeTest && raw >= 0x81000 && raw <= 0x8F7FF)
            {
                testRegister = true;
                if (raw <= 0x83FFF) testValue = _offset1;
                else if (raw <= 0x87FFF) testValue = _offset2;
                else if (raw <= 0x8BFFF) testValue = _offset3;
                else if (raw <= 0x8DFFF) testValue = _offset4;
                else testValue = _offset5;
                return 0;
            }

            return raw & (PhysicalSize - 1);             // wrap into the 256 KB space
        }

        // Route a resolved physical address to RAM or ROM.
        private byte ReadPhysical(uint phys)
        {
            if (phys < RomBase)
                return phys < (uint)_ramSize ? _ram[phys] : (byte)0xFF;
            return _rom[phys - RomBase];
        }

        private void WritePhysical(uint phys, byte value)
        {
            if (phys < RomBase)
            {
                if (phys < (uint)_ramSize)
                {
                    _ram[phys] = value;
                    _nvramDirty = true;
                }
                return;
            }
            // ROM region is read-only — writes are dropped.
        }

        // The same decode for a debugger: each chip is asked for its peek.
        private byte PeekIo(uint addr)
        {
            if (addr <= 0xF87F) return _via0 != null ? _via0.PeekByte(addr) : (byte)0xFF;
            if (addr <= 0xF8FF) return _via1 != null ? _via1.PeekByte(addr) : (byte)0xFF;
            if (addr <= 0xF97F) return 0xFF;
            return _acia != null ? _acia.PeekByte(addr) : (byte)0xFF;
        }

        // $F800-$F9FF I/O decode. Forwards to the attached chip; $FF when none is attached yet.
        private byte ReadIo(uint addr)
        {
            if (addr <= 0xF87F) return _via0 != null ? _via0.ReadByte(addr) : (byte)0xFF;   // VIA0 (mirror $70)
            if (addr <= 0xF8FF) return _via1 != null ? _via1.ReadByte(addr) : (byte)0xFF;   // VIA1 (mirror $70)
            if (addr <= 0xF97F) return 0xFF;                                                  // external expansion
            return _acia != null ? _acia.ReadByte(addr) : (byte)0xFF;                         // ACIA (mirror $7C)
        }

        private void WriteIo(uint addr, byte value)
        {
            if (addr <= 0xF87F) { _via0?.WriteByte(addr, value); return; }
            if (addr <= 0xF8FF) { _via1?.WriteByte(addr, value); return; }
            if (addr <= 0xF97F) { return; }                                                   // external expansion
            _acia?.WriteByte(addr, value);
        }

        // $FA00-$FFFF control-register decode (writes only; reads return KERNAL ROM above).
        private void WriteControlRegister(uint addr, byte value)
        {
            if (addr >= 0xFF80)
            {
                // LCD registers $FF80-$FF83 (mirrored across $FF80-$FFFF by the low two bits).
                OnLcdRegisterWrite?.Invoke((int)(addr & 0x03), value);
                return;
            }

            // The MMU/offset registers each occupy a 128-byte block from $FA00.
            int block = (int)((addr - 0xFA00) >> 7);
            switch (block)
            {
                case 0: SetMode(ModeKern); break;        // $FA00 select KERN
                case 1: SetMode(ModeAppl); break;        // $FA80 select APPL
                case 2: SetMode(ModeRam); break;         // $FB00 select RAM
                case 3: SetMode(_savedMode); break;      // $FB80 recall saved mode
                case 4: _savedMode = _mode; break;       // $FC00 save current mode
                case 5: SetMode(ModeTest); break;        // $FC80 select TEST
                case 6: _offset1 = value; RecomputeBanks(); break;  // $FD00
                case 7: _offset2 = value; RecomputeBanks(); break;  // $FD80
                case 8: _offset3 = value; RecomputeBanks(); break;  // $FE00
                case 9: _offset4 = value; RecomputeBanks(); break;  // $FE80
                case 10: _offset5 = value; RecomputeBanks(); break; // $FF00
                default: break;
            }
        }

        private void SetMode(int mode)
        {
            if (_mode == mode) return;
            _mode = mode;
            RecomputeBanks();
        }

        // Recompute the four window bases from the current mode and offset registers.
        private void RecomputeBanks()
        {
            switch (_mode)
            {
                case ModeKern:
                    _base1 = (uint)DefaultBank1 * BankUnit;                                  // identity $1000
                    _base2 = (uint)((DefaultBank2 + _offset5) & 0xFF) * BankUnit;            // offset-5 KERNAL window
                    _base3 = 0x38000;                                                        // KERNAL low
                    _base4 = 0x3C000;                                                        // KERNAL high
                    break;

                case ModeAppl:
                    _base1 = (uint)((DefaultBank1 + _offset1) & 0xFF) * BankUnit;
                    _base2 = (uint)((DefaultBank2 + _offset2) & 0xFF) * BankUnit;
                    _base3 = (uint)((DefaultBank3 + _offset3) & 0xFF) * BankUnit;
                    _base4 = (uint)((DefaultBank4 + _offset4) & 0xFF) * BankUnit;
                    break;

                case ModeRam:
                    _base1 = (uint)DefaultBank1 * BankUnit;                                  // $1000
                    _base2 = (uint)DefaultBank2 * BankUnit;                                  // $4000
                    _base3 = (uint)DefaultBank3 * BankUnit;                                  // $8000
                    _base4 = (uint)DefaultBank4 * BankUnit;                                  // $C000
                    break;

                case ModeTest:
                    // Bases point into the diagnostic offset-register region ($81000+).
                    _base1 = 0x81000;
                    _base2 = 0x84000;
                    _base3 = 0x88000;
                    _base4 = 0x8C000;
                    break;
            }
        }

        // ── IBatteryBackedMemory (the LCD's whole RAM is battery-backed) ────
        /// <inheritdoc/>
        public string NvramId => "nvram";

        /// <inheritdoc/>
        public int NvramSize => _ram.Length;

        /// <inheritdoc/>
        public bool NvramDirty => _nvramDirty;

        // One-shot replacement for the next snapshot. The machine stamps a restorable suspend image (the
        // KERNAL validity marker) into a copy and parks it here so the framework's SaveNonVolatileMemory —
        // which reads GetNvramSnapshot() — persists THAT instead of a raw, non-restorable RAM dump.
        private byte[]? _snapshotOverride;

        /// <summary>
        /// Park a pre-built image to be returned by the very next <see cref="GetNvramSnapshot"/> call
        /// (consumed once, then cleared). Used by the machine to persist a marker-stamped suspend image
        /// through the framework's standard save path.
        /// </summary>
        /// <param name="image">The image to hand back on the next snapshot read.</param>
        public void SetSnapshotOverride(byte[] image) => _snapshotOverride = image;

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            if (_snapshotOverride != null)
            {
                byte[] parked = _snapshotOverride;
                _snapshotOverride = null;     // consume once
                return parked;
            }
            byte[] copy = new byte[_ram.Length];
            Array.Copy(_ram, copy, _ram.Length);
            return copy;
        }

        /// <inheritdoc/>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            int n = Math.Min(data.Length, _ram.Length);
            for (int i = 0; i < n; i++) _ram[i] = data[i];
            // Restoring the coin-cell contents is not a guest write.
        }

        /// <inheritdoc/>
        public void ClearNvramDirty() => _nvramDirty = false;

        // ── ROM assembly helper ────────────────────────────────────────────
        /// <summary>
        /// Assemble the 128 KB ROM image from the four 32 KB socket images, placed low-to-high so the
        /// KERNAL (U102) lands at the top of the physical space where the reset vectors live.
        /// </summary>
        /// <param name="u105">SS,CALC ROM (32 KB) — physical <c>$20000</c>.</param>
        /// <param name="u104">WP,T,M ROM (32 KB) — physical <c>$28000</c>.</param>
        /// <param name="u103">Applications ROM (32 KB) — physical <c>$30000</c>.</param>
        /// <param name="u102">KERNAL ROM (32 KB) — physical <c>$38000</c>.</param>
        /// <returns>The assembled 128 KB image (ROM index = physical address minus <see cref="RomBase"/>).</returns>
        public static byte[] AssembleRom(byte[] u105, byte[] u104, byte[] u103, byte[] u102)
        {
            byte[] rom = new byte[RomSize];
            CopySocket(rom, 0x00000, u105);
            CopySocket(rom, 0x08000, u104);
            CopySocket(rom, 0x10000, u103);
            CopySocket(rom, 0x18000, u102);
            return rom;
        }

        private static void CopySocket(byte[] rom, int destOffset, byte[] socket)
        {
            if (socket == null) throw new ArgumentNullException(nameof(socket));
            if (socket.Length != 0x8000)
                throw new ArgumentException($"ROM socket image must be 32 KB (got {socket.Length}).", nameof(socket));
            Array.Copy(socket, 0, rom, destOffset, 0x8000);
        }
    }
}
