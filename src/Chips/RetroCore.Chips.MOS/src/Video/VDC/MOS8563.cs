//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Video.VDC
{
    /// <summary>
    /// The MOS 8563 / 8568 VDC (Video Display Controller) — the Commodore 128's
    /// 80-column RGBI text/graphics chip. It is a secondary display alongside the
    /// VIC-IIe 40-column output.
    /// </summary>
    /// <remarks>
    /// Unlike the VIC-II the VDC is not memory-mapped: the CPU sees only two
    /// external registers — an address/status register at <c>$D600</c> and a data
    /// register at <c>$D601</c>. The 37 internal registers and the chip's private
    /// 16 KB (64 KB on the 8568 / C128DCR) video RAM are reached indirectly:
    ///
    ///  - Write a register number to <c>$D600</c>, then read/write <c>$D601</c>.
    ///  - Reading <c>$D600</c> returns the status register (bit 7 = ready,
    ///    bit 5 = vertical blank, bits 0-2 = chip version).
    ///  - Register 31 (the data register) reads/writes video RAM at the current
    ///    address (registers 18/19) and auto-increments it.
    ///  - Writing register 30 (word count) triggers a block fill (from register 31)
    ///    or block copy (from registers 32/33), per the copy bit in register 24.
    ///
    /// The indirect-access mechanism, status register, VRAM auto-increment and
    /// block fill/copy are the verified, datasheet-documented core. The 80x25
    /// text renderer (<see cref="RenderFrame"/>) is a best-effort implementation
    /// derived from the documented register semantics; its exact attribute/colour
    /// decode is to be validated against the C128 ROM at the C128 machine stage.
    ///
    /// Bitmap mode (register 25 bit 7), the row step of register 27, the read-back
    /// of register bits that do not exist and the two ways register 28 bit 4 sends
    /// an address to the RAM chips were added for GEOS 128. What GEOS does with the
    /// chip, register by register, and which source each behaviour comes from, is in
    /// <c>GEOS128-VDC-NOTES.md</c> next to this file.
    ///
    /// Still not built: smooth scroll (registers 24 and 25 low bits), interlace
    /// (register 8), double width pixels and gap fill (register 25 bits 4 and 5), the
    /// light pen, and the short "not ready" time in status bit 7 after an access to
    /// video RAM (this model has no CPU clock to count it against; it always answers
    /// ready).
    /// </remarks>
    [Chip(2000000,
        Name = "MOS 8563 VDC",
        Description = "Video Display Controller (VDC) — C128 80-column RGBI text",
        Manufacturer = "MOS Technology (CSG)",
        PartNumber = "MOS8563",
        Year = 1985)]
    [ChipRegisterMap(typeof(VdcPort))]
    [ChipIndirectRegisterMap(typeof(VdcRegister), RegionName = "Internal registers")]
    public sealed class MOS8563 : DisplayChipBase, IMemoryDevice, ISchedulableDevice, IIndirectRegisterFile
    {
        // ── External register offsets (relative to StartAddress, e.g. $D600) ──
        private const uint ExtAddressStatus = 0x00; // $D600
        private const uint ExtData = 0x01;          // $D601

        // Status register bits.
        private const byte StatusReady = 0x80;      // bit 7 — register ready
        private const byte StatusVBlank = 0x20;     // bit 5 — vertical blank
        private const byte VersionMask = 0x07;      // bits 0-2 — chip version

        // ── Default / fallback geometry ──
        // The C128 KERNAL programmes the VDC for an 80x25 text screen of 8x8 glyphs
        // (8 px wide, 8 scan-lines tall) at boot. Until the geometry registers are
        // programmed we render at this fallback size so the host always has a buffer
        // of a sane shape.
        private const int DefaultColumns = 80;     // R1 horizontal-displayed default
        private const int DefaultRows = 25;         // R6 vertical-displayed default
        private const int DefaultCharHeight = 8;    // (R9 & 0x1F)+1 default
        private const int GlyphWidth = 8;           // a VDC text glyph is always 8 px wide
        private const int ScreenWidth = DefaultColumns * GlyphWidth;   // 640 — fallback width
        private const int ScreenHeight = DefaultRows * DefaultCharHeight; // 200 — fallback height

        // Clamp limits so a half-programmed register file can never make us allocate a
        // pathological framebuffer or walk wildly out of range. The VDC tops out near
        // ~100 text columns; we cap rows / char-height generously above the real chip.
        private const int MaxColumns = 100;
        private const int MaxCharHeight = 32;       // (R9 & 0x1F) max = 31 → 32 lines
        // Our choice, not a chip limit: the most scan-lines one frame may have before the
        // row count is taken as garbage. It was "64 rows" (64 x 32 lines), but GEOS 128
        // colour mode 4 shows 100 rows of 2 lines (register 6 = $64), so the limit is on
        // lines now and keeps the old worst case of 64 x 32.
        private const int MaxFrameLines = 64 * MaxCharHeight;

        // ── Register 25 (horizontal smooth scroll / mode) bits ──
        private const byte ModeBitmap = 0x80;       // bit 7 — bitmap mode
        private const byte ModeAttributes = 0x40;   // bit 6 — colours from attribute RAM

        // ── Register 24 bits ──
        private const byte ReverseScreen = 0x40;    // bit 6 — flip every pixel bit
        private const byte BlockCopy = 0x80;        // bit 7 — register 30 copies (1) or fills (0)

        // Register 28 bit 4: 0 = address the RAM chips as 16 KB parts (4416),
        // 1 = as 64 KB parts (4464). It does not say what is fitted.
        private const byte RamType64K = 0x10;

        private const int VideoRam16K = 16384;
        private const int VideoRam64K = 65536;

        // Text shown in Capabilities.VideoMode while the text renderer runs.
        private const string TextVideoMode = "80x25 Text";

        // Bits a register does not have read back as 1. One byte per register 0..36.
        // Source: footnote 1 of the oxyron.de VDC register table; not measured. Register 5:
        // the GEOS 128 start-up table holds $E0 as its read-back value
        // (GEOS source kernal/c128/vdc_init.s).
        private static readonly byte[] s_readOnes =
        {
            0x00, 0x00, 0x00, 0x00, 0x00, 0xE0, 0x00, 0x00,   // 0-7
            0xFC, 0xE0, 0x80, 0xE0, 0x00, 0x00, 0x00, 0x00,   // 8-15
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xE0,   // 16-23
            0x00, 0x00, 0x00, 0x00, 0x0F, 0xE0, 0x00, 0x00,   // 24-31
            0x00, 0x00, 0x00, 0x00, 0xF0,                     // 32-36
        };

        // The highest number the select port ($D600) can hold: it takes 6 bits.
        private const int HighestSelectNumber = 0x3F;

        // What a read of a register number above 36 gives: $FF. Not measured.
        private const byte NoSuchRegister = 0xFF;

        // ── Attribute byte bit layout (MOS 8563 datasheet / C128 PRG) ──
        // Low nibble = foreground colour; the high nibble carries per-cell flags.
        private const byte AttrFlash = 0x10;        // blink
        private const byte AttrUnderline = 0x20;
        private const byte AttrReverse = 0x40;
        private const byte AttrAltCharset = 0x80;
        private const byte AttrColorMask = 0x0F;

        // Not readonly: SetVideoRamSize and Version let the machine fit other RAM or
        // another chip version after the chip object is built.
        private byte[] _vram;
        private int _vramMask;
        private bool _vram64KFitted;
        private byte _version;

        private readonly VdcRegisters _regs = new VdcRegisters();
        private VdcRegister _selectedRegister;
        private ushort _updateAddress;   // current VRAM address (regs 18/19)
        private ushort _blockSource;     // block-copy source (regs 32/33)

        /// <summary>Debug counter: number of VDC block-COPY operations executed (reg 24 bit 7 set).</summary>
        public long BlockCopyCount { get; private set; }
        /// <summary>Debug counter: total bytes moved by VDC block-COPY operations.</summary>
        public long BlockCopyBytes { get; private set; }
        /// <summary>Debug counter: number of VDC block-FILL operations executed (reg 24 bit 7 clear).</summary>
        public long BlockFillCount { get; private set; }

        /// <summary>Debug ring of the most recent block ops (dest, source, count, isCopy) — for scroll tracing.</summary>
        public readonly (ushort Dst, ushort Src, int Count, bool Copy)[] RecentBlockOps = new (ushort, ushort, int, bool)[64];
        /// <summary>Total block ops recorded into <see cref="RecentBlockOps"/> (index = count % 64).</summary>
        public long RecentBlockOpTotal { get; private set; }
        private bool _vblank;

        // Current active framebuffer geometry. Recomputed from the registers each
        // RenderFrame; the backing array is only re-allocated when the pixel size
        // actually changes (a mode switch), so the steady-state render path never
        // allocates.
        private int _fbWidth = ScreenWidth;
        private int _fbHeight = ScreenHeight;

        // True while the last rendered frame was a bitmap frame; used to change the
        // Capabilities.VideoMode text only when the mode or the size changes.
        private bool _bitmapFrame;
        private int _bitmapWidth;
        private int _bitmapHeight;

        // Free-running frame counter that drives the cursor/flash blink cadence
        // (blink toggles every N frames).
        private int _frameCounter;

        // Simple frame pacing for the VBLANK flag + frame render cadence.
        private int _tickCounter;
        /// <summary>Ticks this chip expects per rendered frame.</summary>
        /// <remarks>
        /// PUBLIC because the machine has to know it. The VDC has no idea how often it is being
        /// ticked, so a machine that registers it at the CPU clock makes it render a full frame
        /// every 1000 CPU cycles — 985 frames a second on a C128, against the 60 it advertises.
        /// Register it at <c>TicksPerFrame * RefreshRate</c>, not at the CPU clock.
        /// </remarks>
        public const int TicksPerFrame = 1000;

        /// <summary>
        /// Construct a VDC mapped at <paramref name="startAddress"/> (typically
        /// <c>$D600</c> on the C128) with the given private video-RAM size.
        /// </summary>
        /// <param name="startAddress">Base address of the 2-byte external window.</param>
        /// <param name="vramSize">Private video RAM size in bytes (16384 = 8563, 65536 = 8568/DCR).</param>
        /// <param name="version">Chip version reported in status bits 0-2 (0 = early 8563).</param>
        /// <param name="name">Diagnostic name.</param>
        public MOS8563(uint startAddress = 0xD600, int vramSize = 16384, byte version = 0, string name = "MOS8563")
            : base(startAddress, 2, name)
        {
            _vram = new byte[vramSize];
            _vramMask = vramSize - 1;
            _vram64KFitted = vramSize == VideoRam64K;
            _version = (byte)(version & VersionMask);

            _displayBuffer = new uint[ScreenWidth * ScreenHeight];

            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                ScaleFactor = 1,
                // Pixel-aspect factors so a host sizes the VDC framebuffer from the VDC's OWN
                // capabilities (640x200), NOT the machine's primary (VIC) [Machine] dimensions.
                // Without these a host that falls back to the primary size mis-sizes the 640x200 VDC
                // buffer and blanks to black. YFactor=2 renders the 200 physical lines at 640x400 so the
                // 80-column text keeps a readable aspect (mirrors the VIC's 200->400 line doubling).
                XFactor = 1,
                YFactor = 2,
                RefreshRate = 60.0,
                ColorDepth = 4,
                DisplayName = name,
                Type = DisplayType.Secondary,  // 80-column output is the C128's secondary display
                IsActive = false,
                Priority = 50,
                VideoMode = TextVideoMode,
                RenderingMode = DisplayRenderingMode.Frame
            };
        }

        /// <summary>The chip's private video RAM (not visible in the CPU address space).</summary>
        /// <remarks>
        /// This is the RAM as fitted, indexed by the RAM chips' own address. With 16 KB
        /// fitted and register 28 bit 4 clear that is the chip address and 0x3FFF; in the
        /// other three cases see <see cref="MapVideoRamAddress"/>.
        /// </remarks>
        public ReadOnlySpan<byte> VideoRam => _vram;

        /// <summary>Size of the fitted video RAM in bytes (16384 or 65536).</summary>
        public int VideoRamSize => _vram.Length;

        /// <summary>
        /// The chip version shown in status bits 0-2. Only the low three bits are kept.
        /// </summary>
        /// <remarks>
        /// A program can read it: GEOS 128 writes a different value to register 25 when
        /// it is not 0 (GEOS source kernal/c128/vdc.s, _SetColorMode). Which number goes
        /// with which chip is not agreed between the sources read; see
        /// <c>GEOS128-VDC-NOTES.md</c>. A reset does not change it.
        /// </remarks>
        public byte Version
        {
            get => _version;
            set => _version = (byte)(value & VersionMask);
        }

        /// <summary>
        /// Fit 16 KB or 64 KB of video RAM. This stands for changing the RAM chips with
        /// the power off: the new RAM is empty (all zero, as after <see cref="Reset"/>).
        /// </summary>
        /// <param name="vramSize">16384 or 65536.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="vramSize"/> is not one of the two sizes the chip was built with.
        /// </exception>
        /// <remarks>
        /// It exists because a machine builds its chips before it reads its options. The
        /// plain C128 has 16 KB; the C128DCR, and a C128 with the RAM upgrade, has 64 KB.
        /// GEOS 128 needs 64 KB for its colour modes 2, 3 and 4.
        /// </remarks>
        public void SetVideoRamSize(int vramSize)
        {
            if (vramSize != VideoRam16K && vramSize != VideoRam64K)
            {
                throw new ArgumentOutOfRangeException(nameof(vramSize), vramSize, "The VDC has 16384 or 65536 bytes of video RAM.");
            }
            _vram = new byte[vramSize];
            _vramMask = vramSize - 1;
            _vram64KFitted = vramSize == VideoRam64K;
        }

        /// <summary>
        /// Turn a 16 bit chip address (as in registers 12/13, 18/19, 20/21, 32/33) into the
        /// index of the byte in <see cref="VideoRam"/> it reaches right now.
        /// </summary>
        /// <param name="address">Chip address; only the low 16 bits are used.</param>
        /// <returns>Index into <see cref="VideoRam"/>.</returns>
        /// <remarks>
        /// <para>The chip sends an address to the RAM in two halves over the eight pins DA0-DA7: first
        /// the row, then the column. The row is A0-A7 for both RAM types. The column depends on
        /// register 28 bit 4 (Commodore 128 Programmer's Reference Guide, page 333, "R28(4) 8563 RAM
        /// TYPE"):</para>
        /// <para> - pins 7 to 0, set for 4416: A15 A13 A12 A11 A10 A9 A8 A8.</para>
        /// <para> - pins 7 to 0, set for 4164: A15 A14 A13 A12 A11 A10 A9 A8.</para>
        /// <para>The 16 KB RAM (4416, 16K x 4) has eight row bits and six column bits, and takes the
        /// column from pins A1-A6 only; the 64 KB RAM (4464, 64K x 4) takes eight column bits from
        /// A0-A7 (Texas Instruments MOS Memory Data Book 1984, TMS4416 and TMS4464, "address"). With
        /// the setting that fits the RAM this gives a plain address. With the other one it gives:</para>
        /// <para> - 16 KB fitted, set for 64 KB: the RAM gets A0-A7 and A9-A14. A8 and A15 are lost.</para>
        /// <para> - 64 KB fitted, set for 16 KB: the RAM gets A0-A7, A8 twice, A9-A13 and A15. A14 is
        /// lost, and half of the RAM cannot be reached.</para>
        /// <para>The order of the bytes in <see cref="VideoRam"/> is that of the fitting setting.</para>
        /// </remarks>
        public int MapVideoRamAddress(int address)
        {
            bool setFor64K = (_regs[VdcRegister.CB] & RamType64K) != 0;
            if (setFor64K == _vram64KFitted)
            {
                return address & _vramMask;
            }

            if (setFor64K)
            {
                // 4416 fitted: its column pins A1-A6 carry A9-A14 in place of A8-A13.
                return (address & 0x00FF) | ((address >> 1) & 0x3F00);
            }

            // 4464 fitted: column pin A0 carries A8, A1-A6 carry A8-A13 (in place of A9-A14), A7 carries A15.
            return (address & 0x81FF) | ((address & 0x3F00) << 1);
        }

        /// <summary>
        /// Gives what a program would read from a register through the data port, without
        /// selecting the register: the register number at <c>$D600</c> and the update address
        /// stay as the running program left them. For tests and debug views.
        /// </summary>
        /// <param name="register">Register number, 0 to 36 (above 36 gives <c>$FF</c>, as the data port does).</param>
        /// <returns>The stored value with the bits the register does not have read as 1.</returns>
        /// <remarks>
        /// Register 31 (the data register) gives the byte last written to it, not the video RAM
        /// byte at the update address: a real read of register 31 moves the update address on,
        /// which this call must not do.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="register"/> is below 0 or above 63 (the select port is 6 bits).</exception>
        public byte PeekRegister(int register)
        {
            if (register < 0 || register > HighestSelectNumber)
            {
                throw new ArgumentOutOfRangeException(nameof(register), register, "The VDC register number is 0 to 63.");
            }
            return ReadRegister((VdcRegister)register);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < VdcRegisters.Count ? PeekRegister(registerIndex) : (byte)0;
        }

        // ── Bus interface (the two external registers) ──

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                return BuildStatus();
            }
            return ReadData();
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                // Only the low 6 bits select a register (0-36); bits 6-7 are unused.
                _selectedRegister = (VdcRegister)(value & 0x3F);
            }
            else
            {
                WriteData(value);
            }
        }

        /// <summary>
        /// Side-effect-free read of the external window for the debugger. The class names <see cref="IMemoryDevice"/>
        /// itself, or a caller that holds the chip as one would get the default of the interface, which is a read.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Status byte for <c>$D600</c>, or the selected register / VRAM byte for <c>$D601</c>.</returns>
        public override byte PeekByte(uint address)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                return BuildStatus();
            }
            if (_selectedRegister == VdcRegister.DR)
            {
                return _vram[MapVideoRamAddress(_updateAddress)];  // no auto-increment under peek
            }
            return ReadRegister(_selectedRegister);
        }

        // ── Indirect data-register access ──

        private byte BuildStatus()
        {
            // Bit 7 always ready (we have no inter-register latency), bit 5 VBLANK,
            // bits 0-2 the chip version.
            byte status = (byte)(StatusReady | _version);
            if (_vblank)
            {
                status |= StatusVBlank;
            }
            return status;
        }

        private byte ReadData()
        {
            if (_selectedRegister == VdcRegister.DR)
            {
                byte data = _vram[MapVideoRamAddress(_updateAddress)];
                IncrementUpdateAddress();
                return data;
            }
            return ReadRegister(_selectedRegister);
        }

        /// <summary>
        /// What the data port gives for a register other than 31: the stored value with
        /// the bits that register does not have forced to 1, or $FF for a number above 36.
        /// </summary>
        /// <param name="register">Selected register number (0-63: the select port is 6 bits).</param>
        /// <returns>The byte read.</returns>
        /// <remarks>
        /// GEOS 128 reads every register before it writes it and skips the write when the
        /// value is already there (GEOS source kernal/c128/vdc_init.s InitVDC and
        /// kernal/c128/vdc.s _SetColorMode). Its tables hold the read-back form, for
        /// example $E7 for "8 lines per row" in register 9.
        /// </remarks>
        private byte ReadRegister(VdcRegister register)
        {
            if ((int)register >= VdcRegisters.Count)
            {
                return NoSuchRegister;
            }
            return (byte)(_regs[register] | s_readOnes[(int)register]);
        }

        private void WriteData(byte value)
        {
            // The select port takes 6 bits but the chip has registers 0 to 36 only. A write
            // to a number above that has nowhere to go. (Register 37, sync polarity, exists
            // on the 8568 only and is not modelled.)
            if ((int)_selectedRegister >= VdcRegisters.Count)
            {
                return;
            }

            switch (_selectedRegister)
            {
                case VdcRegister.DR:
                    _vram[MapVideoRamAddress(_updateAddress)] = value;
                    _regs[VdcRegister.DR] = value;  // remember the fill byte
                    IncrementUpdateAddress();
                    break;

                case VdcRegister.UA_HI:
                    _regs[VdcRegister.UA_HI] = value;
                    _updateAddress = (ushort)((value << 8) | _regs[VdcRegister.UA_LO]);
                    break;

                case VdcRegister.UA_LO:
                    _regs[VdcRegister.UA_LO] = value;
                    _updateAddress = (ushort)((_regs[VdcRegister.UA_HI] << 8) | value);
                    break;

                case VdcRegister.BA_HI:
                    _regs[VdcRegister.BA_HI] = value;
                    _blockSource = (ushort)((value << 8) | _regs[VdcRegister.BA_LO]);
                    break;

                case VdcRegister.BA_LO:
                    _regs[VdcRegister.BA_LO] = value;
                    _blockSource = (ushort)((_regs[VdcRegister.BA_HI] << 8) | value);
                    break;

                case VdcRegister.WC:
                    _regs[VdcRegister.WC] = value;
                    ExecuteBlockOperation(value);
                    break;

                default:
                    _regs[_selectedRegister] = value;
                    break;
            }
        }

        private void IncrementUpdateAddress()
        {
            _updateAddress = (ushort)((_updateAddress + 1) & 0xFFFF);
            _regs[VdcRegister.UA_HI] = (byte)(_updateAddress >> 8);
            _regs[VdcRegister.UA_LO] = (byte)(_updateAddress & 0xFF);
        }

        private void IncrementBlockSource()
        {
            _blockSource = (ushort)((_blockSource + 1) & 0xFFFF);
            _regs[VdcRegister.BA_HI] = (byte)(_blockSource >> 8);
            _regs[VdcRegister.BA_LO] = (byte)(_blockSource & 0xFF);
        }

        /// <summary>
        /// Run a block fill or copy. The byte count is the value written to
        /// register 30 (a count of 0 means 256, the documented full-page case).
        /// Bit 7 of register 24 selects copy (set) versus fill (clear).
        /// </summary>
        private void ExecuteBlockOperation(byte count)
        {
            int n = count == 0 ? 256 : count;
            bool copy = (_regs[VdcRegister.VSS] & BlockCopy) != 0;
            // Debug counters (used by tests to confirm the console scroll issues VDC block copies).
            if (copy) { BlockCopyCount++; BlockCopyBytes += n; } else { BlockFillCount++; }
            RecentBlockOps[(int)(RecentBlockOpTotal % 64)] = (_updateAddress, _blockSource, n, copy);
            RecentBlockOpTotal++;

            if (copy)
            {
                for (int i = 0; i < n; i++)
                {
                    _vram[MapVideoRamAddress(_updateAddress)] = _vram[MapVideoRamAddress(_blockSource)];
                    IncrementUpdateAddress();
                    IncrementBlockSource();
                }
            }
            else
            {
                byte fill = _regs[VdcRegister.DR];
                for (int i = 0; i < n; i++)
                {
                    _vram[MapVideoRamAddress(_updateAddress)] = fill;
                    IncrementUpdateAddress();
                }
            }
        }

        // ── Scheduler tick: pace the VBLANK flag + render frames ──

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Tick();

        /// <inheritdoc/>
        public override void Tick()
        {
            _tickCounter++;
            if (_tickCounter >= TicksPerFrame)
            {
                _tickCounter = 0;
                _frameCounter++;   // advances the cursor/flash blink phase
                RenderFrame();
                _vblank = true;
                HasFrame();
                VSync();
                RecordFrameRendered();
            }
            else if (_tickCounter >= TicksPerFrame * 9 / 10)
            {
                _vblank = true;   // blank for the last ~10% of the frame
            }
            else
            {
                _vblank = false;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _regs.Reset();
            _selectedRegister = 0;
            _updateAddress = 0;
            _blockSource = 0;
            _vblank = false;
            _tickCounter = 0;
            _frameCounter = 0;
            SetVideoModeText(false, _fbWidth, _fbHeight);
            for (int i = 0; i < _vram.Length; i++)
            {
                _vram[i] = 0;
            }
            ResetVideoChip();
        }

        // ── Frame renderer: text mode here, bitmap mode in RenderBitmap ──

        /// <summary>
        /// Draws the whole frame the registers describe into the framebuffer.
        /// </summary>
        /// <remarks>
        /// PRG is the "Commodore 128 Programmer's Reference Guide" (1986), chapter 10; MAPPING is
        /// "Mapping the Commodore 128" (1986), registers 22 to 29. Rules:
        ///  - Registers 1 and 6 give the columns and rows, register 9 bits 4-0 plus 1 the scan lines
        ///    of a row, register 22 the width of a column (PRG p.328, see <see cref="CellShape"/>).
        ///  - Each row starts register 1 plus register 27 bytes after the one before, for the screen
        ///    and for the attributes (PRG p.323).
        ///  - Register 24 bits 4-0 move the picture up by that many lines; part of one more row comes
        ///    in at the bottom (PRG p.328-329).
        ///  - A character takes 16 bytes, or 32 when it has more than 16 lines. The second set of 256
        ///    follows the first. With 32 bytes only bits 7 and 6 of register 28 give the place (PRG
        ///    p.332).
        ///  - Lines after the one register 23 names show no pattern (PRG p.328).
        ///  - With attributes on, a character has its own foreground colour, set, underline, blinking
        ///    and reverse (PRG p.301-304); with attributes off register 26 gives the colour and only
        ///    the first set is there (MAPPING p.451).
        ///  - The reverse attribute, the cursor and register 24 bit 6 each exchange the two colours
        ///    once more (PRG p.329).
        ///
        /// Choices, no document says it: the underline and the exchange of colours cover the whole
        /// cell with its empty pixels and lines; the underline of a blinking character stays while
        /// the character is hidden. More columns or lines than <see cref="MaxColumns"/> and
        /// <see cref="MaxFrameLines"/> are taken as registers not set up yet and give 80 or 25.
        /// </remarks>
        public void RenderFrame()
        {
            int columns = _regs[VdcRegister.HD];
            int rows = _regs[VdcRegister.VD];
            if (columns == 0 || rows == 0)
            {
                BlankFramebuffer();
                return;
            }

            int charHeight = (_regs[VdcRegister.CTV] & 0x1F) + 1;
            if (columns > MaxColumns)
            {
                columns = DefaultColumns;
            }
            if (rows * charHeight > MaxFrameLines)
            {
                rows = DefaultRows;
            }

            byte mode = _regs[VdcRegister.HSS];
            bool isBitmap = (mode & ModeBitmap) != 0;
            CellShape shape = ReadCellShape();
            uint[] buffer = EnsureFramebuffer(columns * shape.Dots, rows * charHeight);
            SetVideoModeText(isBitmap, _fbWidth, _fbHeight);
            ClearMovedEdge(buffer, shape.FirstDot);

            int rowStep = columns + _regs[VdcRegister.AI];
            if (isBitmap)
            {
                RenderBitmap(buffer, columns, rows, charHeight, rowStep);
                return;
            }

            bool hasAttributes = (mode & ModeAttributes) != 0;
            bool isScreenReversed = (_regs[VdcRegister.VSS] & ReverseScreen) != 0;
            bool isBlinkShown = AttributeBlinkVisible();
            int underlineLine = _regs[VdcRegister.UL] & 0x1F;
            int lastShownLine = _regs[VdcRegister.CDV] & 0x1F;

            int cursorStart = _regs[VdcRegister.CM] & 0x1F;
            int cursorEnd = _regs[VdcRegister.CE] & 0x1F;
            int cursorAddress = CursorBlinkVisible((_regs[VdcRegister.CM] >> 5) & 0x03)
                ? (_regs[VdcRegister.CP_HI] << 8) | _regs[VdcRegister.CP_LO]
                : -1;

            int bytesEach = charHeight > 16 ? 32 : 16;
            int setBase = (_regs[VdcRegister.CB] & (charHeight > 16 ? 0xC0 : 0xE0)) << 8;
            int screenRow = (_regs[VdcRegister.DS_HI] << 8) | _regs[VdcRegister.DS_LO];
            int attributeRow = (_regs[VdcRegister.AA_HI] << 8) | _regs[VdcRegister.AA_LO];

            uint background = VdcPalette.Colors[_regs[VdcRegister.FG] & AttrColorMask];
            uint commonForeground = VdcPalette.Colors[_regs[VdcRegister.FG] >> 4];
            int cellCount = columns + shape.ExtraColumns;

            // The first line of the row in the picture; above it when the picture has moved up.
            for (int top = -(_regs[VdcRegister.VSS] & 0x1F); top < _fbHeight; top += charHeight)
            {
                int firstLine = top < 0 ? -top : 0;
                int endLine = Math.Min(charHeight, _fbHeight - top);
                for (int column = 0; firstLine < endLine && column < cellCount; column++)
                {
                    int cellAddress = (screenRow + column) & 0xFFFF;
                    int code = _vram[MapVideoRamAddress(cellAddress)];
                    int attribute = hasAttributes ? _vram[MapVideoRamAddress(attributeRow + column)] : 0;
                    uint foreground = hasAttributes ? VdcPalette.Colors[attribute & AttrColorMask] : commonForeground;

                    int pattern = setBase + (code * bytesEach) + ((attribute & AttrAltCharset) != 0 ? 256 * bytesEach : 0);
                    int endPattern = (attribute & AttrFlash) != 0 && !isBlinkShown ? 0 : lastShownLine + 1;
                    int underline = (attribute & AttrUnderline) != 0 ? underlineLine : -1;
                    bool isReversed = ((attribute & AttrReverse) != 0) != isScreenReversed;
                    bool hasCursor = cellAddress == cursorAddress;

                    int place = ((top + firstLine) * _fbWidth) + shape.FirstDot + (column * shape.Dots);
                    for (int line = firstLine; line < endLine; line++)
                    {
                        int pixels = line < endPattern ? shape.Widen(_vram[MapVideoRamAddress(pattern + line)]) : 0;
                        if (line == underline)
                        {
                            pixels = 0xFFFF;
                        }
                        if (isReversed != (hasCursor && CursorCoversLine(line, cursorStart, cursorEnd)))
                        {
                            pixels ^= 0xFFFF;
                        }
                        PaintCellLine(buffer, place, top + line, pixels, in shape, foreground, background);
                        place += _fbWidth;
                    }
                }
                screenRow += rowStep;
                attributeRow += rowStep;
            }
        }

        /// <summary>
        /// The size of a character cell and what the chip makes of the eight pixels of a byte in it:
        /// registers 22 and 25 and the version of the chip.
        /// </summary>
        /// <remarks>
        /// Rules, from PRG p.328-331 and MAPPING p.448-451:
        ///  - Register 22 bits 7-4 give the width of the cell in pixels minus 1; with double width
        ///    pixels (register 25 bit 4) the width itself, and the displayed part in bits 3-0 is then
        ///    one larger too.
        ///  - Bits 3-0 above the width minus 1: no empty pixels.
        ///  - Otherwise bits 3-0 are (displayed pixels plus register 25 bits 3-0) modulo the width.
        ///    So the displayed pixels are the difference of the two, modulo the width. For a picture
        ///    at rest on version 1 that is bits 3-0 plus 1, on version 0 bits 3-0 themselves. The
        ///    values of PRG, 7 and 4 for 5 of 8 pixels, are those of version 1. For version 0 the
        ///    rule is a choice: MAPPING calls bits 3-0 the number of pixels, which agrees with it.
        ///  - A byte has eight pixels; what the cell has beyond them is empty.
        ///  - Register 25 bit 5 repeats the last displayed pixel through the empty ones, not in a
        ///    bitmap.
        ///  - Version 1 and up: the picture is at rest when register 25 bits 3-0 equal register 22
        ///    bits 7-4, and each one less moves it a pixel to the left. Version 0: at rest at 0, and
        ///    each one more moves it a pixel to the right.
        ///
        /// Choices, no document says it: register 22 bits 7-4 at 0, as after a reset, give the usual 8
        /// pixels; a scroll value above the one for rest does not move the picture (version 1); what
        /// comes in at the left is the background colour of register 26 (version 0).
        /// </remarks>
        private readonly struct CellShape
        {
            /// <summary>
            /// Width of the cell in dots of the picture.
            /// </summary>
            public readonly int Dots;

            /// <summary>
            /// Where the first cell of a line starts: below 0 when the picture has moved to the left.
            /// </summary>
            public readonly int FirstDot;

            /// <summary>
            /// 1 when a cell comes in at the right of the line, 0 when not.
            /// </summary>
            public readonly int ExtraColumns;

            /// <summary>
            /// Dots of one pixel: 2 in double width, else 1.
            /// </summary>
            public readonly int DotsOfAPixel;

            private readonly int _shown;     // the pixels of a byte that are displayed
            private readonly int _lastShown; // the last of them, or 0 when it is not repeated
            private readonly int _empty;     // the pixels after it, of a cell of up to 16

            /// <summary>
            /// Works out the shape of a cell.
            /// </summary>
            /// <param name="size">
            /// Register 22.
            /// </param>
            /// <param name="mode">
            /// Register 25.
            /// </param>
            /// <param name="version">
            /// The version of the chip, bits 2-0 of its status.
            /// </param>
            public CellShape(byte size, byte mode, byte version)
            {
                int total = size >> 4;
                int displayed = size & 0x0F;
                int scroll = mode & 0x0F;
                bool isDouble = (mode & ModeDoubleWidth) != 0;
                int width = isDouble ? total : total + 1;
                if (total == 0)
                {
                    width = GlyphWidth;
                    displayed = 0x0F;
                }

                int lessOne = isDouble ? 1 : 0;
                int moved;
                int shown;
                if (version == 0)
                {
                    moved = scroll;
                    shown = displayed - lessOne - scroll;
                }
                else
                {
                    moved = Math.Min(scroll - total, 0);
                    shown = displayed - scroll;
                }

                shown = displayed - lessOne >= width ? width : ((shown % width) + width) % width;
                shown = Math.Min(shown, GlyphWidth);

                DotsOfAPixel = isDouble ? 2 : 1;
                Dots = width * DotsOfAPixel;
                FirstDot = moved * DotsOfAPixel;
                ExtraColumns = moved < 0 ? 1 : 0;
                _shown = (0xFF00 >> shown) & 0xFF;
                _lastShown = (mode & (ModeSemigraphic | ModeBitmap)) == ModeSemigraphic && shown > 0 ? 0x100 >> shown : 0;
                _empty = 0xFFFF >> shown;
            }

            /// <summary>
            /// Gives the pixels of the whole cell for a byte of a pattern or of the bitmap.
            /// </summary>
            /// <param name="pattern">
            /// The byte; bit 7 is the leftmost pixel.
            /// </param>
            /// <returns>
            /// The pixels, the leftmost in bit 15.
            /// </returns>
            public int Widen(byte pattern)
            {
                int pixels = (pattern & _shown) << 8;
                return (pattern & _lastShown) != 0 ? pixels | _empty : pixels;
            }
        }

        // Register 25: bit 4 makes every pixel two dots wide, bit 5 repeats the last displayed pixel
        // (PRG p.331, MAPPING p.450-451).
        private const byte ModeDoubleWidth = 0x10;
        private const byte ModeSemigraphic = 0x20;

        private CellShape ReadCellShape()
        {
            return new CellShape(_regs[VdcRegister.CTH], _regs[VdcRegister.HSS], _version);
        }

        // A picture that has moved to the right leaves dots at the left that no character covers.
        private void ClearMovedEdge(uint[] buffer, int dots)
        {
            if (dots <= 0)
            {
                return;
            }
            uint background = VdcPalette.Colors[_regs[VdcRegister.FG] & AttrColorMask];
            for (int start = 0; start < buffer.Length; start += _fbWidth)
            {
                buffer.AsSpan(start, Math.Min(dots, _fbWidth)).Fill(background);
            }
        }

        // One scan line of one cell. The place is that of its first dot; for a picture moved sideways
        // it can lie outside the line, and then only the dots inside are drawn.
        private void PaintCellLine(uint[] buffer, int place, int line, int pixels, in CellShape shape, uint foreground, uint background)
        {
            if (shape.Dots == GlyphWidth && shape.DotsOfAPixel == 1 && shape.FirstDot == 0)
            {
                // The usual cell: 8 dots, nothing cut off.
                Span<uint> dots = buffer.AsSpan(place, GlyphWidth);
                dots[7] = (pixels & 0x0100) != 0 ? foreground : background;
                dots[0] = (pixels & 0x8000) != 0 ? foreground : background;
                dots[1] = (pixels & 0x4000) != 0 ? foreground : background;
                dots[2] = (pixels & 0x2000) != 0 ? foreground : background;
                dots[3] = (pixels & 0x1000) != 0 ? foreground : background;
                dots[4] = (pixels & 0x0800) != 0 ? foreground : background;
                dots[5] = (pixels & 0x0400) != 0 ? foreground : background;
                dots[6] = (pixels & 0x0200) != 0 ? foreground : background;
                return;
            }

            int lineStart = line * _fbWidth;
            int first = Math.Max(lineStart - place, 0);
            int end = Math.Min(lineStart + _fbWidth - place, shape.Dots);
            int shift = shape.DotsOfAPixel - 1;
            for (int dot = first; dot < end; dot++)
            {
                buffer[place + dot] = ((pixels << (dot >> shift)) & 0x8000) != 0 ? foreground : background;
            }
        }

        /// <summary>
        /// Draws a bitmap frame: every byte of the screen memory is eight pixels of a scan line.
        /// </summary>
        /// <remarks>
        /// Rules, from PRG p.326 and the description of registers 25 and 27 there:
        ///  - The bytes of a scan line follow each other, and a line starts
        ///    <paramref name="rowStep"/> bytes after the one before. The attributes do the same, one
        ///    for each character cell.
        ///  - An attribute has the foreground colour in bits 3-0 and the background colour in bits
        ///    7-4, so there is no underline, blinking or reverse here. With attributes off register
        ///    26 gives both colours.
        ///  - There is no cursor and no semigraphic mode (MAPPING p.451, p.452).
        ///  - Register 23 and register 24 bits 6 and 4-0 work as for text.
        /// </remarks>
        /// <param name="buffer">
        /// The framebuffer.
        /// </param>
        /// <param name="columns">
        /// Bytes shown in a scan line.
        /// </param>
        /// <param name="rows">
        /// Character rows shown.
        /// </param>
        /// <param name="charHeight">
        /// Scan lines in a character row.
        /// </param>
        /// <param name="rowStep">
        /// Bytes from one scan line, or one row of attributes, to the next.
        /// </param>
        private void RenderBitmap(uint[] buffer, int columns, int rows, int charHeight, int rowStep)
        {
            CellShape shape = ReadCellShape();
            bool hasAttributes = (_regs[VdcRegister.HSS] & ModeAttributes) != 0;
            int reversed = (_regs[VdcRegister.VSS] & ReverseScreen) != 0 ? 0xFFFF : 0;
            int lastShownLine = _regs[VdcRegister.CDV] & 0x1F;
            int bitmap = (_regs[VdcRegister.DS_HI] << 8) | _regs[VdcRegister.DS_LO];
            int attributes = (_regs[VdcRegister.AA_HI] << 8) | _regs[VdcRegister.AA_LO];
            uint foreground = VdcPalette.Colors[_regs[VdcRegister.FG] >> 4];
            uint background = VdcPalette.Colors[_regs[VdcRegister.FG] & AttrColorMask];

            int cellCount = columns + shape.ExtraColumns;
            int lines = rows * charHeight;
            int moved = _regs[VdcRegister.VSS] & 0x1F;
            for (int y = 0; y < lines; y++)
            {
                (int row, int line) = Math.DivRem(y + moved, charHeight);
                int data = bitmap + ((y + moved) * rowStep);
                int colours = attributes + (row * rowStep);
                int place = (y * _fbWidth) + shape.FirstDot;
                for (int column = 0; column < cellCount; column++)
                {
                    if (hasAttributes)
                    {
                        int attribute = _vram[MapVideoRamAddress(colours + column)];
                        foreground = VdcPalette.Colors[attribute & AttrColorMask];
                        background = VdcPalette.Colors[attribute >> 4];
                    }
                    int pixels = line <= lastShownLine ? shape.Widen(_vram[MapVideoRamAddress(data + column)]) : 0;
                    PaintCellLine(buffer, place, y, pixels ^ reversed, in shape, foreground, background);
                    place += shape.Dots;
                }
            }
        }

        // ── Render-path helpers ──

        /// <summary>
        /// Keep the mode text in the capabilities in step with what was drawn. A new
        /// string is only made when the mode or the bitmap size changes, so a steady
        /// picture allocates nothing.
        /// </summary>
        /// <param name="bitmap">True when the frame is a bitmap frame.</param>
        /// <param name="width">Frame width in pixels.</param>
        /// <param name="height">Frame height in pixels.</param>
        private void SetVideoModeText(bool bitmap, int width, int height)
        {
            if (!bitmap)
            {
                if (_bitmapFrame)
                {
                    _capabilities.VideoMode = TextVideoMode;
                    _bitmapFrame = false;
                }
                return;
            }
            if (!_bitmapFrame || _bitmapWidth != width || _bitmapHeight != height)
            {
                _capabilities.VideoMode = $"{width}x{height} Bitmap";
                _bitmapFrame = true;
                _bitmapWidth = width;
                _bitmapHeight = height;
            }
        }

        /// <summary>
        /// Fill the framebuffer with the VDC's idle background colour (R26 low nibble). Used by the
        /// display-enable gate in <see cref="RenderFrame"/> when the VDC is not programmed to display a
        /// screen, so a not-displaying VDC shows a stable blank (matching the reference) instead of noise.
        /// Keeps the current framebuffer geometry — it does not resize on a blank frame.
        /// </summary>
        private void BlankFramebuffer()
        {
            uint background = VdcPalette.Colors[_regs[VdcRegister.FG] & 0x0F];
            uint[] buffer = EnsureFramebuffer(_fbWidth, _fbHeight);
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = background;
            }
        }

        /// <summary>
        /// Ensure the framebuffer matches the requested pixel geometry, re-allocating
        /// (and updating the advertised capabilities) only on an actual mode change so
        /// the steady-state render path never allocates.
        /// </summary>
        /// <param name="width">Required framebuffer width in pixels.</param>
        /// <param name="height">Required framebuffer height in pixels.</param>
        /// <returns>The (possibly re-allocated) framebuffer array.</returns>
        private uint[] EnsureFramebuffer(int width, int height)
        {
            if (_displayBuffer is null || _fbWidth != width || _fbHeight != height)
            {
                _displayBuffer = new uint[width * height];
                _fbWidth = width;
                _fbHeight = height;
                _capabilities.Width = width;
                _capabilities.Height = height;
            }
            return _displayBuffer;
        }

        // Blinking characters are shown for half of the time: 8 of 16 frames, or 16 of 32 with
        // register 24 bit 5 set (PRG p.329, MAPPING p.449). That both halves are as long is a choice,
        // and so is that the hidden half comes first after a reset.
        private bool AttributeBlinkVisible()
        {
            int half = (_regs[VdcRegister.VSS] & SlowCharacterBlink) != 0 ? 16 : 8;
            return (_frameCounter & half) != 0;
        }

        // Register 24 bit 5: characters blink at 1/32 of the frame rate, not 1/16.
        private const byte SlowCharacterBlink = 0x20;

        // Register 10 bits 6-5 (PRG p.326): 0 steady, 1 no cursor, 2 blinks at 1/16 of the frame rate,
        // 3 at 1/32. It is shown for half of the time; that the shown half comes first after a reset
        // is a choice.
        private bool CursorBlinkVisible(int cursorMode)
        {
            switch (cursorMode)
            {
                case 0:
                    return true;
                case 1:
                    return false;
                default:
                    return (_frameCounter & (cursorMode == 2 ? 8 : 16)) == 0;
            }
        }

        // The cursor covers the lines from register 10 bits 4-0 up to, not with, register 11: that one
        // holds "the last (bottom) scan line, plus 1" (PRG p.326). Choices, no document says it: two
        // equal values give that one line; a start past the end goes on to the bottom of the cell and
        // covers the lines from the top to the end too.
        private static bool CursorCoversLine(int line, int start, int end)
        {
            if (start == end)
            {
                return line == start;
            }
            if (start < end)
            {
                return line >= start && line < end;
            }
            return line >= start || line < end;
        }
    }
}
