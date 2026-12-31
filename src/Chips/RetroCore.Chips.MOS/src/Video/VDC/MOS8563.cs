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
        public byte PeekByte(uint address)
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
        /// Render the current screen into the ARGB framebuffer, using the
        /// register-driven geometry (R1 columns, R6 rows, R9 scan-lines/char). With
        /// register 25 bit 7 clear this is the text screen (screen, attribute and
        /// character-definition pointers in VRAM); with it set the frame is a bitmap,
        /// drawn by <see cref="RenderBitmap"/>.
        /// </summary>
        /// <remarks>
        /// This is a per-frame text snapshot for the C128's secondary (80-column)
        /// display, not a cycle-exact rasteriser. The register/attribute decode
        /// is as follows (not measured):
        ///
        /// - Screen RAM base = (R12 &lt;&lt; 8) | R13; one screen-code byte per cell.
        /// - Attribute RAM base = (R20 &lt;&lt; 8) | R21; one attribute byte per cell
        ///   when attribute mode is enabled (R25 bit 6). Low nibble = foreground
        ///   colour; bit 4 = flash/blink, bit 5 = underline, bit 6 = reverse,
        ///   bit 7 = alternate character set.
        /// - When attributes are off, the global R26 register supplies fg (high
        ///   nibble) and bg (low nibble).
        /// - Character-definition base = (R28 &lt;&lt; 8) &amp; 0xE000. Each glyph occupies
        ///   <c>bytes_per_char</c> bytes (16 for ≤16-line chars, 32 above), and the
        ///   alternate charset lives <c>0x100 * bytes_per_char</c> bytes further on.
        /// - Visible glyph height = (R9 &amp; 0x1F) + 1 scan-lines; rows beyond R23
        ///   (vertical character size) are blanked, the underline is forced at the
        ///   R29 scan-line, and the whole screen reverses when R24 bit 6 is set.
        /// - The cursor (R14/R15 position, R10/R11 start/end scan-line + blink rate
        ///   in R10 bits 5-6) reverses the cell it sits on.
        ///
        /// - From one row to the next the screen and attribute addresses step by
        ///   R1 + R27 (R27 = extra address step per row; oxyron.de VDC register table, not
        ///   measured).
        ///
        /// Blink/flash and the cursor blink are driven by a free-running frame
        /// counter so a long-lived host sees the editor cursor pulse. Smooth scroll
        /// (R24/R25 low bits), interlace (R8), double width pixels and gap fill
        /// (R25 bits 4 and 5) are not built.
        ///
        /// The frame holds only the displayed area: R1 x 8 pixels wide and
        /// R6 x (R9 + 1) lines high, with no border. So GEOS 128 gives 640x200, and
        /// 640x176 in its colour mode 1 (22 rows). Hosts read the size from
        /// <c>Capabilities.Width</c> / <c>Height</c> after the frame is drawn.
        /// </remarks>
        public void RenderFrame()
        {
            // ── Geometry from the registers ──
            int columns = _regs[VdcRegister.HD];                 // R1  horizontal displayed
            int rows = _regs[VdcRegister.VD];                    // R6  vertical displayed

            // Display-enable / blank gate. A VDC that has not been programmed to display anything (no
            // displayed columns or rows — R1 or R6 = 0) is NOT driving a text screen. The reference VDC
            // blanks such a screen to the idle background colour; we must do the same rather than INVENT
            // an 80x25 screen and paint it from un-cleared VRAM. That invented-from-garbage path is what
            // produced the "blue noise" on the C128's VDC when CP/M runs on the 40-column VIC console and
            // never sets the VDC up. (When CP/M / BASIC 80-column DOES program the VDC, R1/R6 are the real
            // 80/25 and this gate is not taken, so the normal text render is unaffected.)
            if (columns < 1 || rows < 1)
            {
                BlankFramebuffer();
                return;
            }
            // Defensive clamp for an over-large (mis-)programmed geometry — keeps the framebuffer bounded
            // without inventing a screen from a ZERO geometry (which the gate above already handled).
            if (columns > MaxColumns)
            {
                columns = DefaultColumns;
            }
            int charHeight = (_regs[VdcRegister.CTV] & 0x1F) + 1; // R9  scan-lines per char
            if (charHeight < 1 || charHeight > MaxCharHeight)
            {
                charHeight = DefaultCharHeight;
            }
            if (rows * charHeight > MaxFrameLines)
            {
                rows = DefaultRows;
            }

            int width = columns * GlyphWidth;
            int height = rows * charHeight;
            uint[] buffer = EnsureFramebuffer(width, height);

            // R27: extra address step from one row (text) or one line (bitmap) to the next.
            int rowStep = columns + _regs[VdcRegister.AI];

            bool bitmap = (_regs[VdcRegister.HSS] & ModeBitmap) != 0;   // R25 bit 7
            SetVideoModeText(bitmap, width, height);
            if (bitmap)
            {
                RenderBitmap(buffer, columns, rows, charHeight, rowStep);
                return;
            }

            // ── Address / mode pointers ──
            int screenBase = (_regs[VdcRegister.DS_HI] << 8) | _regs[VdcRegister.DS_LO];
            int attrBase = (_regs[VdcRegister.AA_HI] << 8) | _regs[VdcRegister.AA_LO];
            // Character set address = (R28 << 8) & 0xE000: bits 5-7 of R28.
            int charBase = (_regs[VdcRegister.CB] << 8) & 0xE000;
            // Bytes per character: 16 for glyphs up to 16 lines tall, 32 above.
            int bytesPerChar = charHeight <= 16 ? 16 : 32;
            int altCharOffset = 0x100 * bytesPerChar;

            bool attrEnable = (_regs[VdcRegister.HSS] & ModeAttributes) != 0;   // R25 bit 6
            bool screenReverse = (_regs[VdcRegister.VSS] & ReverseScreen) != 0; // R24 bit 6 (whole-screen reverse)
            int verticalCharSize = _regs[VdcRegister.CDV] & 0x1F;      // R23 — blank beyond this line
            int underlineLine = _regs[VdcRegister.UL] & 0x1F;          // R29 — underline scan-line

            int bg = _regs[VdcRegister.FG] & 0x0F;                 // R26 low nibble — background
            int fgDefault = (_regs[VdcRegister.FG] >> 4) & 0x0F;   // R26 high nibble — foreground

            // ── Cursor: position + blink + scan-line span ──
            int cursorAddr = (_regs[VdcRegister.CP_HI] << 8) | _regs[VdcRegister.CP_LO];
            int cursorCell = (cursorAddr - screenBase) & 0xFFFF;   // cell offset within the screen
            int cursorStart = _regs[VdcRegister.CM] & 0x1F;        // R10 bits 0-4 — start scan-line
            int cursorEnd = _regs[VdcRegister.CE] & 0x1F;          // R11 bits 0-4 — end scan-line
            int cursorMode = (_regs[VdcRegister.CM] >> 5) & 0x03;  // R10 bits 5-6 — blink rate
            bool cursorPhaseOn = CursorBlinkVisible(cursorMode);

            // ── Render every visible cell ──
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    int cell = row * rowStep + col;
                    byte screenCode = _vram[MapVideoRamAddress(screenBase + cell)];

                    int fg = fgDefault;
                    bool reverse = screenReverse;
                    bool underline = false;
                    bool blank = false;
                    bool altSet = false;
                    if (attrEnable)
                    {
                        byte attr = _vram[MapVideoRamAddress(attrBase + cell)];
                        fg = attr & AttrColorMask;
                        // The reverse attribute is XORed with the whole-screen reverse. Not measured.
                        reverse = ((attr & AttrReverse) != 0) ^ screenReverse;
                        underline = (attr & AttrUnderline) != 0;
                        altSet = (attr & AttrAltCharset) != 0;
                        // Flash: the cell blanks to background on the "off" blink phase.
                        if ((attr & AttrFlash) != 0 && !AttributeBlinkVisible())
                        {
                            blank = true;
                        }
                    }

                    int glyphBase = charBase + screenCode * bytesPerChar + (altSet ? altCharOffset : 0);
                    bool isCursorCell = cell == cursorCell;

                    for (int line = 0; line < charHeight; line++)
                    {
                        // Glyph pixel bits for this scan-line, blanked beyond R23.
                        byte bits;
                        if (blank || line > verticalCharSize)
                        {
                            bits = 0x00;
                        }
                        else
                        {
                            bits = _vram[MapVideoRamAddress(glyphBase + line)];
                        }

                        // Underline: force a solid line at the R29 scan-line (it still
                        // obeys reverse/cursor below).
                        if (underline && line == underlineLine)
                        {
                            bits = 0xFF;
                        }

                        if (reverse)
                        {
                            bits = (byte)~bits;
                        }

                        // The cursor reverses the cell on the scan-lines it spans, on
                        // its visible blink phase.
                        if (isCursorCell && cursorPhaseOn && CursorCoversLine(line, cursorStart, cursorEnd))
                        {
                            bits = (byte)~bits;
                        }

                        int py = row * charHeight + line;
                        int rowBase = py * width + col * GlyphWidth;
                        for (int px = 0; px < GlyphWidth; px++)
                        {
                            int colorIndex = (bits & (0x80 >> px)) != 0 ? fg : bg;
                            buffer[rowBase + px] = VdcPalette.Colors[colorIndex];
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Draw a bitmap frame: one bit per pixel straight from video RAM, 8 pixels per
        /// byte, leftmost pixel in bit 7.
        /// </summary>
        /// <param name="buffer">Frame buffer, already sized columns x 8 by rows x charHeight.</param>
        /// <param name="columns">Bytes shown per line (R1).</param>
        /// <param name="rows">Rows shown (R6). A row is one cell of attribute colour high.</param>
        /// <param name="charHeight">Scan-lines per row (R9 + 1).</param>
        /// <param name="rowStep">Address step from one line to the next (R1 + R27).</param>
        /// <remarks>
        /// Source: the oxyron.de VDC register table; not measured.
        ///
        ///  - The first line starts at the display start address (R12/R13). Every
        ///    scan-line, of every row, steps on by R1 + R27 bytes.
        ///  - Attributes off (R25 bit 6 clear): a 1 bit takes the R26 high nibble
        ///    (foreground), a 0 bit the R26 low nibble (background).
        ///  - Attributes on: one attribute byte per 8 pixel wide, R9 + 1 line high cell,
        ///    from the attribute start address (R20/R21), stepping R1 + R27 bytes per row.
        ///    Low nibble = colour of 1 bits (foreground), high nibble = colour of 0 bits
        ///    (background). The blink, underline, reverse and character set bits that the
        ///    high nibble means in text mode do not exist in bitmap mode.
        ///  - Reverse screen (R24 bit 6) flips the 8 bits before the colour is chosen.
        ///    GEOS 128 runs with it on, so there a 1 bit shows the background colour.
        ///  - On scan-lines of a row after line R23, the byte counts as 0 (and is then
        ///    still flipped by reverse screen).
        ///  - No cursor is drawn in bitmap mode.
        ///
        /// The pixel shift of horizontal smooth scroll (R25 bits 0-3) is not built: the
        /// frame is drawn at the rest position. GEOS writes the rest value on chips of
        /// version 1 and 2.
        /// </remarks>
        private void RenderBitmap(uint[] buffer, int columns, int rows, int charHeight, int rowStep)
        {
            int width = columns * GlyphWidth;
            int bitmapBase = (_regs[VdcRegister.DS_HI] << 8) | _regs[VdcRegister.DS_LO];
            int attrBase = (_regs[VdcRegister.AA_HI] << 8) | _regs[VdcRegister.AA_LO];

            bool attrEnable = (_regs[VdcRegister.HSS] & ModeAttributes) != 0;   // R25 bit 6
            bool screenReverse = (_regs[VdcRegister.VSS] & ReverseScreen) != 0; // R24 bit 6
            int lastDataLine = _regs[VdcRegister.CDV] & 0x1F;                   // R23

            uint fg = VdcPalette.Colors[(_regs[VdcRegister.FG] >> 4) & 0x0F];   // R26 high nibble
            uint bg = VdcPalette.Colors[_regs[VdcRegister.FG] & 0x0F];          // R26 low nibble

            for (int row = 0; row < rows; row++)
            {
                int attrRowAddress = attrBase + (row * rowStep);
                for (int line = 0; line < charHeight; line++)
                {
                    int py = (row * charHeight) + line;
                    int lineAddress = bitmapBase + (py * rowStep);
                    bool showData = line <= lastDataLine;
                    int pixel = py * width;

                    for (int col = 0; col < columns; col++)
                    {
                        byte bits = showData ? _vram[MapVideoRamAddress(lineAddress + col)] : (byte)0x00;
                        if (screenReverse)
                        {
                            bits = (byte)~bits;
                        }
                        if (attrEnable)
                        {
                            byte attr = _vram[MapVideoRamAddress(attrRowAddress + col)];
                            fg = VdcPalette.Colors[attr & 0x0F];
                            bg = VdcPalette.Colors[(attr >> 4) & 0x0F];
                        }

                        for (int px = 0; px < GlyphWidth; px++)
                        {
                            buffer[pixel + px] = (bits & (0x80 >> px)) != 0 ? fg : bg;
                        }
                        pixel += GlyphWidth;
                    }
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

        /// <summary>
        /// True when the per-cell flash (blink) attribute is currently on its visible
        /// phase. The rate used is one change every 16 frames, off the free-running frame
        /// counter. Not measured.
        /// </summary>
        /// <returns><see langword="true"/> when flashing cells are shown this frame.</returns>
        private bool AttributeBlinkVisible() => (_frameCounter & 0x10) != 0;

        /// <summary>
        /// Resolve whether the cursor is on its visible blink phase for the current
        /// R10 cursor mode (bits 5-6): 0 = solid (always on), 1 = invisible,
        /// 2 = blink fast (~1/16 frames), 3 = blink slow (~1/32 frames).
        /// </summary>
        /// <param name="cursorMode">The two-bit cursor mode from R10 bits 5-6.</param>
        /// <returns><see langword="true"/> when the cursor is drawn this frame.</returns>
        private bool CursorBlinkVisible(int cursorMode)
        {
            switch (cursorMode)
            {
                case 0: return true;                       // non-blink, always on
                case 1: return false;                      // cursor disabled
                case 2: return (_frameCounter & 0x10) != 0; // fast blink
                default: return (_frameCounter & 0x20) != 0; // slow blink
            }
        }

        /// <summary>
        /// True when the given glyph scan-line falls inside the cursor's start/end
        /// span. Handles the wrap-around case (start &gt; end) exactly as the VDC does
        /// (the cursor spans from start to the bottom and wraps to the top through
        /// end).
        /// </summary>
        /// <param name="line">Glyph scan-line being drawn.</param>
        /// <param name="start">Cursor start scan-line (R10 bits 0-4).</param>
        /// <param name="end">Cursor end scan-line (R11 bits 0-4).</param>
        /// <returns><see langword="true"/> when the cursor covers this scan-line.</returns>
        private static bool CursorCoversLine(int line, int start, int end)
        {
            if (start == end)
            {
                return line == start;
            }
            if (start < end)
            {
                return line >= start && line <= end;
            }
            // Wrap-around: start > end → cover [start, bottom] ∪ [top, end].
            return line >= start || line <= end;
        }
    }
}
