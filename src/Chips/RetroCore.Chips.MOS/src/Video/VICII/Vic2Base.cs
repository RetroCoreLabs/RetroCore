//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.Intrinsics;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The shared cycle-accurate VIC-II engine. Concrete subclasses
    /// (<see cref="MOS6569"/> PAL, <see cref="MOS6567"/> NTSC) supply only a
    /// <see cref="VicTiming"/> descriptor; everything else — the register file,
    /// the per-cycle memory-access engine, the pixel decoder, sprite/badline DMA
    /// and the IRQ logic — is identical between variants.
    /// </summary>
    /// <remarks>
    /// The chip is attached to the system bus by the owning machine via
    /// <c>MachineBuilder.Memory().Chip(...)</c>; register selection uses the low
    /// 6 bits of the offset from <c>StartAddress</c> (the VIC
    /// only decodes 6 address lines, so its registers mirror every 64 bytes).
    /// The VIC fetches its own video memory through the
    /// <see cref="SetMemoryFetcher"/> callback, not through the bus.
    /// </remarks>
    public abstract class Vic2Base : DisplayChipBase, IMemoryDevice, IInterruptSource
    {
        /// <summary>
        /// Per-register writable-bit masks. Unused bits read back as 1 (pulled
        /// high) and are dropped on write, matching real VIC-II behaviour.
        /// </summary>
        private static readonly byte[] RegisterMask =
        {
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,     /* mob 0..3 xy */
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,     /* mob 4..7 xy */
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,                 /* msbx, ctrl1, raster, lpx, lpy, mob enable */
            0x3F,                                               /* ctrl2 */
            0xFF,                                               /* mob y expansion */
            0xFE,                                               /* memory pointers */
            0x8F,                                               /* interrupt latch */
            0x0F,                                               /* interrupt enable mask */
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF,                       /* mob pri, multicolor, x expand, mob-mob, mob-data */
            0x0F,                                               /* border color */
            0x0F, 0x0F, 0x0F, 0x0F,                             /* background colors */
            0x0F, 0x0F,                                         /* sprite multicolor 0,1 */
            0x0F, 0x0F, 0x0F, 0x0F, 0x0F, 0x0F, 0x0F, 0x0F,     /* sprite colors */
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,     /* unused 0..7 */
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,     /* unused 8..15 */
            0x00                                                /* unused 16 */
        };

        /// <summary>Raised when the IRQ output line changes state.</summary>
        public event InterruptLineChanged? OnInterruptChanged;

        /// <summary>The per-variant raster timing + geometry descriptor.</summary>
        protected readonly VicTiming Timing;

        /// <summary>All VIC-II runtime state (registers + units).</summary>
        protected readonly VicState state = new VicState();

        // The work of each cycle of a raster line.
        private readonly VicCycleTable _cycles;

        // Byte read by the latest g-access.
        private byte _graphicsData;

        // $D011 as it was one cycle ago: the g-access still sees a BMM bit that just went off.
        private byte _previousCtrl1;

        // Cycles BA must still be low before the VIC-II has the second half of a cycle.
        private int _busWait = BusWait;

        // What the CPU last put on, or read from, the chip's data pins; $FF when it left them alone.
        private byte _dataPins = OpenPins;

        // Whether the c-access of this cycle takes the byte the CPU exchanges with one of the chip's registers
        // in it. That access comes after this chip's clock, so the byte is put in at the start of the next one.
        // Seen at 2 MHz only: the photos of the 2mhztest program show the byte written to $D030 as a
        // character. Not known for 1 MHz, where the access keeps its $FF.
        private bool _matrixReadsPins;

        // Set by a colour register write. The dots see it from the second dot of the next cycle.
        private bool _coloursChanged;

        // The register of that write.
        private VReg _colourWritten;

        private bool _isLaterChip;

        // What the later chip shows for the first dot of a colour register that is being written.
        private const byte LightGrey = 0x0F;

        // Dots for which $D01E/$D01F still stay empty after they were read.
        private int _spriteBlindDots, _dataBlindDots;

        // After a read of a collision register the chip misses the collisions of the next 12 dots.
        // The spritevssprite program of the C64 test collection measures it for $D01E: windows of
        // 20 dots between two reads 4 cycles (32 dots) apart. Assumed to be the same for $D01F.
        private const int BlindDots = 12;

        // True in cycle 1 after the last line of a frame.
        private bool _frameEnds;

        // Light pen input. A pulse is taken once per frame.
        private bool _lightPenLow, _lightPenArrived, _lightPenTaken;

        private byte _refreshCounter = 0xFF;
        private ushort _firstHalfAddress;
        private VicCpuDataBus? _cpuDataBus;

        private const byte OpenPins = 0xFF;

        // The cycle in which BA goes low counts as the first of the three cycles the CPU may still use.
        private const int BusWait = 4;

        /// <summary>True while the VIC-II IRQ output is asserted.</summary>
        public bool FlagIrq { get; private set; }

        /// <summary>
        /// True while the VIC is stealing the bus (BA low) — a Bad Line or sprite
        /// DMA. The owning machine halts the CPU while this is set.
        /// </summary>
        public bool BaActive { get; private set; }

        /// <summary>
        /// Whether the CPU has the bus in both halves of the cycle, as the 8502 of a C128 has at 2 MHz. The
        /// chip then goes on as always, bad lines and sprites included, but it cannot take the bus: its
        /// own accesses find what the CPU put there. The machine's fetch callback gives that byte for the
        /// first half; for the second half the chip asks for the CPU's data bus itself.
        /// </summary>
        /// <remarks>
        /// Checked against photos of a real C128D (the 2mhztest program of the public C64 and C128 test
        /// collection), where the operand of each instruction is drawn as dots, in the colour given by the
        /// low four bits of its opcode.
        /// </remarks>
        public bool CpuHasWholeBus { get; set; }

        /// <summary>
        /// The test bit of the VIC-IIe ($D030 bit 1). While it is on, the raster counter moves one line on in
        /// every clock; the place within the line runs on as always. A picture loses as many lines as the bit
        /// was on for clocks.
        /// </summary>
        /// <remarks>
        /// Commodore's documents do not describe the bit. The rule is from the notes with the Interlace
        /// program in the public C128 test collection ("it skips 1 complete raster for every cycle
        /// it is 'on'", tried on a real C128) and from the lines the d030tester programs count.
        /// </remarks>
        public bool TestBit { get; set; }

        /// <summary>Whether the next clock is one of the five of a raster line that refresh the memory.</summary>
        public bool RefreshIsNext
        {
            get
            {
                int next = state.rs.h_count >= Timing.LastCycle ? 1 : state.rs.h_count + 1;
                return (_cycles.Events[next] & VicCycleEvents.RefreshAccess) != 0;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether this is the later chip of the C64C (8565 for PAL) and not the
        /// first one (6569). The two run the same cycles. They differ in when a new mode, a new colour or a
        /// sprite's colour mode reaches the dots, in the address of the graphics access after a change, and in
        /// the X position of the light pen.
        /// </summary>
        public bool IsLaterChip
        {
            get => _isLaterChip;
            set
            {
                _isLaterChip = value;
                state.gunit.IsLaterChip = value;
                state.sunit.IsLaterChip = value;
                state.mem.IsLaterChip = value;
            }
        }

        /// <summary>
        /// Construct the engine. The chip occupies 64 register bytes from
        /// <paramref name="startAddress"/> (mirrored across the rest of the page
        /// by incomplete address decoding, which the machine maps separately).
        /// </summary>
        /// <param name="startAddress">Base address of the register block (e.g. $D000).</param>
        /// <param name="timing">Per-variant timing descriptor.</param>
        /// <param name="name">Diagnostic name.</param>
        protected Vic2Base(uint startAddress, VicTiming timing, string name)
            : base(startAddress, (uint)VReg.NUM_REGS, name)
        {
            Timing = timing;
            _cycles = new VicCycleTable(timing.LastCycle, timing.Sprite0Cycle);
            ApplyRegisters();
            state.crt.InitCrtState(timing.VisibleX, timing.VisibleY, timing.VisibleW, timing.VisibleH);
            _displayBuffer = state.crt.rgba8_buffer;

            _capabilities = new DisplayCapabilities
            {
                Width = timing.VisibleW,
                Height = timing.VisibleH,
                XFactor = 0,
                YFactor = 0,
                ScaleFactor = 2,
                RefreshRate = timing.RefreshRate,
                ColorDepth = 16,
                DisplayName = name,
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Standard Text",
                RenderingMode = DisplayRenderingMode.Pixel
            };
        }

        /// <summary>Install the machine's video-memory fetch callback.</summary>
        /// <param name="fetcher">Callback reading the VIC's 16 KB bank.</param>
        /// <param name="secondHalf">
        /// The same for the reads the chip makes in the CPU's half of a cycle, when the machine shows
        /// other memory then; <see langword="null"/> when it does not.
        /// </param>
        /// <param name="look">
        /// Reads the same as <paramref name="fetcher"/> without being an access of the chip, for a machine that tells its
        /// bus of each access; <see langword="null"/> when there is no difference.
        /// </param>
        /// <param name="lookInSecondHalf">
        /// The same for <paramref name="secondHalf"/>.
        /// </param>
        public void SetMemoryFetcher(VicMemoryFetch fetcher, VicMemoryFetch? secondHalf = null, VicMemoryFetch? look = null,
            VicMemoryFetch? lookInSecondHalf = null)
        {
            state.mem.SetMemoryFetcher(fetcher, secondHalf, look, lookInSecondHalf);
        }

        /// <summary>
        /// Installs the callbacks for the rare accesses that depend on more than the video memory.
        /// Without them the chip reads $FF from a bus the CPU still has.
        /// </summary>
        /// <param name="characterRom">Tells where the chip sees the character ROM.</param>
        /// <param name="cpuData">Gives the byte the CPU has on the data bus.</param>
        public void SetBusCallbacks(VicCharacterRomTest characterRom, VicCpuDataBus cpuData)
        {
            state.mem.SetCharacterRomTest(characterRom);
            _cpuDataBus = cpuData;
        }

        /// <summary>
        /// The byte the chip read in the first half of the current cycle. It stays on the data bus,
        /// so the CPU reads it at an address where nothing answers.
        /// </summary>
        /// <returns>The byte.</returns>
        public byte FirstHalfByte()
        {
            return state.mem.Peek(_firstHalfAddress);
        }

        /// <summary>
        /// Reads the 40 x 25 text screen as text: the video matrix the VIC fetches its character
        /// codes from (the c-access address, from the video matrix bits of $D018 and the bank the
        /// machine's fetch callback selects), turned into characters. A debug read: no register is
        /// read with a side effect and no VIC state changes.
        /// </summary>
        /// <returns>
        /// 25 rows of 40 characters, or an empty array while the VIC is in bitmap mode (no text to
        /// read). Screen codes are those of the C64 and C128 character ROM (Commodore 64
        /// Programmer's Reference Guide, Appendix B, "Screen display codes"): set 1 (upper case and
        /// graphics) while the character base is $1000 / $9000, set 2 (lower and upper case) while
        /// it is $1800 / $9800. Bit 7 (reversed) is ignored. A graphics character reads as '?'.
        /// </returns>
        public string[] ReadTextScreen()
        {
            if ((state.reg[VReg.SCROLY_ctrl_1] & VicConstants.CTRL1_BMM) != 0)
            {
                return Array.Empty<string>();
            }

            // Character base bits CB13..CB11 of $D018: 0b011 is $1800, the lower-case set of the ROM.
            bool lowerCase = (state.reg[VReg.VMCSB_mem_ptrs] & 0x0E) == 0x06;
            string[] rows = new string[TextRows];
            Span<char> line = stackalloc char[TextColumns];
            for (int row = 0; row < TextRows; row++)
            {
                for (int col = 0; col < TextColumns; col++)
                {
                    byte code = state.mem.PeekVideoMatrix(row * TextColumns + col);
                    line[col] = ScreenCodeToChar(code, lowerCase);
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        // ── MemoryBase register read/write (the bus interface) ──

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            // The VIC decodes only 6 address bits, so the register block repeats
            // every 64 bytes through the rest of the I/O page.
            VReg register = (VReg)(address & ((uint)VReg.NUM_REGS - 1));
            byte data;

            switch (register)
            {
                case VReg.SCROLY_ctrl_1:
                    // bit 7 of $D011 is bit 8 of the current raster counter
                    data = (byte)((state.reg[VReg.SCROLY_ctrl_1] & 0x7F) | (byte)((state.rs.v_count & 0x100) >> 1));
                    break;

                case VReg.RASTER:
                    // reading $D012 returns the low 8 bits of the raster position
                    data = (byte)state.rs.v_count;
                    break;

                case VReg.SPSPCL_mcm:
                case VReg.SPFGCL_mcd:
                    // the collision registers ($D01E/$D01F) are cleared on read
                    data = state.reg[register];
                    if (register == VReg.SPSPCL_mcm)
                    {
                        _spriteBlindDots = BlindDots;
                    }
                    else
                    {
                        _dataBlindDots = BlindDots;
                    }
                    break;

                default:
                    // unused bits read as 1 (pulled high) on real hardware
                    data = (byte)(state.reg[register] | ~RegisterMask[(int)register]);
                    break;
            }

            if (register > VReg.CLKRATE)
            {
                data = 0xFF;
            }
            _dataPins = data;
            return data;
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            VReg register = (VReg)(address & ((uint)VReg.NUM_REGS - 1));
            byte data = (byte)(value & RegisterMask[(int)register]);
            VicRegisters r = state.reg;
            bool write = true;
            _dataPins = value;

            switch (register)
            {
                case VReg.SP0X:
                    state.sunit.UpdateSpritePositions(0, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP1X:
                    state.sunit.UpdateSpritePositions(1, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP2X:
                    state.sunit.UpdateSpritePositions(2, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP3X:
                    state.sunit.UpdateSpritePositions(3, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP4X:
                    state.sunit.UpdateSpritePositions(4, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP5X:
                    state.sunit.UpdateSpritePositions(5, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP6X:
                    state.sunit.UpdateSpritePositions(6, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;
                case VReg.SP7X:
                    state.sunit.UpdateSpritePositions(7, data, r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    break;

                case VReg.SP0Y:
                case VReg.SP1Y:
                case VReg.SP2Y:
                case VReg.SP3Y:
                case VReg.SP4Y:
                case VReg.SP5Y:
                case VReg.SP6Y:
                case VReg.SP7Y:
                    // Y is read directly from the register during raster ticking.
                    break;

                case VReg.MSIGX_mx8:
                    for (int i = 0; i < 8; i++)
                    {
                        state.sunit.UpdateSpritePositions(i, r[VReg.SP0X + (i * 2)], data, r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
                    }
                    break;

                case VReg.SCROLY_ctrl_1:
                    state.rs.UpdateRasterIrqLine(data, state.reg[VReg.RASTER]);
                    state.brd.UpdateBorderRSEL(data);
                    state.mem.UpdateMemoryPointers(r[VReg.VMCSB_mem_ptrs], data);
                    state.gunit.UpdateMode(data, r[VReg.SCROLX_ctrl_2]);
                    // A changed YSCROLL can make or end a Bad Line; the next cycle looks at it.
                    break;

                case VReg.RASTER:
                    state.rs.UpdateRasterIrqLine(r[VReg.SCROLY_ctrl_1], data);
                    break;

                case VReg.SCROLX_ctrl_2:
                    state.brd.UpdateBorderCSEL(data);
                    state.gunit.UpdateMode(state.reg[VReg.SCROLY_ctrl_1], data);
                    break;

                case VReg.XPAND_mye:
                    state.sunit.WriteExpansion(data, (_cycles.Events[state.rs.h_count] & VicCycleEvents.SpriteCrunch) != 0);
                    for (int i = 0; i < 8; i++)
                    {
                        state.sunit.UpdateSpritePositions(i, r[VReg.SP0X + (i * 2)], r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], data);
                    }
                    break;

                case VReg.VMCSB_mem_ptrs:
                    state.mem.UpdateMemoryPointers(data, r[VReg.SCROLY_ctrl_1]);
                    break;

                case VReg.VICIRQ_int_latch:
                    // interrupt latch: write a 1-bit to clear the matching flag
                    r[VReg.VICIRQ_int_latch] = (byte)((r[VReg.VICIRQ_int_latch] & ~data) & RegisterMask[(byte)VReg.VICIRQ_int_latch]);
                    write = false;
                    break;

                case VReg.XXPAND_mxe:
                    for (int i = 0; i < 8; i++)
                    {
                        state.sunit.UpdateSpritePositions(i, r[VReg.SP0X + (i * 2)], r[VReg.MSIGX_mx8], data, r[VReg.XPAND_mye]);
                    }
                    break;

                case VReg.SPSPCL_mcm:
                case VReg.SPFGCL_mcd:
                    // collision registers cannot be written
                    write = false;
                    break;

                case VReg.EXTCOL_ec:
                case VReg.BGCOL0:
                case VReg.BGCOL1:
                case VReg.BGCOL2:
                case VReg.BGCOL3:
                case VReg.SPMCO:
                case VReg.SPMC1:
                case VReg.SP0COL:
                case VReg.SP1COL:
                case VReg.SP2COL:
                case VReg.SP3COL:
                case VReg.SP4COL:
                case VReg.SP5COL:
                case VReg.SP6COL:
                case VReg.SP7COL:
                    _coloursChanged = true;
                    _colourWritten = register;
                    break;

                case VReg.LPENX:
                case VReg.LPENY:
                    write = false;   // the light pen registers cannot be written
                    break;

                case VReg.CLKRATE:
                    // Bit 0 controls the C128 2 MHz fast mode — handled by the C128 machine.
                    break;
            }

            if (register > VReg.CLKRATE)
            {
                write = false;
            }
            if (write)
            {
                r[register] = data;
            }
            if (register == VReg.VICIRQ_int_latch || register == VReg.IRQMSK_int_mask)
            {
                UpdateIrqOutput();   // the output follows the two registers without a delay
            }
        }

        /// <summary>
        /// Side-effect-free register read for the debugger / CLI chip browser.
        /// Unlike <see cref="Read"/>, it never clears the collision registers.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>The register value with no observable side effects.</returns>
        public byte PeekByte(uint address)
        {
            VReg register = (VReg)(address & ((uint)VReg.NUM_REGS - 1));
            if (register > VReg.CLKRATE)
            {
                return 0xFF;
            }

            switch (register)
            {
                case VReg.SCROLY_ctrl_1:
                    return (byte)((state.reg[VReg.SCROLY_ctrl_1] & 0x7F) | (byte)((state.rs.v_count & 0x100) >> 1));
                case VReg.RASTER:
                    return (byte)state.rs.v_count;
                default:
                    return (byte)(state.reg[register] | ~RegisterMask[(int)register]);
            }
        }

        // ── Scheduler tick: advance one VIC dot-clock cycle ──

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Tick();

        /// <inheritdoc/>
        public override void Tick()
        {
            RunCycle();

            if (state.rs.vsync_flag)
            {
                HasFrame();
                VSync();
                RecordFrameRendered();
                state.rs.vsync_flag = false;
            }

            if (state.rs.hsync_flag)
            {
                HSync();
                state.rs.hsync_flag = false;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            state.reg.Reset();
            state.rs.Reset();
            state.crt.Reset();
            state.brd.Reset();
            state.mem.Reset();
            state.vm.Reset();
            state.gunit.Reset();
            state.sunit.Reset();
            state.reg.InitRegisterConfig();
            ApplyRegisters();
            ResetVideoChip();

            _graphicsData = 0;
            _previousCtrl1 = state.reg[VReg.SCROLY_ctrl_1];
            _refreshCounter = 0xFF;
            _busWait = BusWait;
            _dataPins = OpenPins;
            _spriteBlindDots = 0;
            _dataBlindDots = 0;
            _frameEnds = false;
            _lightPenLow = false;
            _lightPenArrived = false;
            _lightPenTaken = false;
            _matrixReadsPins = false;
            BaActive = false;
            UpdateIrqOutput();
        }

        /// <summary>
        /// Sets the light pen input (LP). A falling edge latches the beam position in $D013/$D014
        /// and the light pen interrupt, once per frame ("vic-ii.txt" 3.11).
        /// </summary>
        /// <param name="low">True while the input is low.</param>
        public void SetLightPen(bool low)
        {
            if (low && !_lightPenLow)
            {
                _lightPenArrived = true;
            }
            _lightPenLow = low;
        }

        // ── The per-cycle memory-access + render engine ──

        /// <summary>
        /// Puts register values that the units keep in their own form into the units.
        /// </summary>
        private void ApplyRegisters()
        {
            VicRegisters r = state.reg;
            state.brd.UpdateBorderRSEL(r[VReg.SCROLY_ctrl_1]);
            state.brd.UpdateBorderCSEL(r[VReg.SCROLX_ctrl_2]);
            state.gunit.UpdateMode(r[VReg.SCROLY_ctrl_1], r[VReg.SCROLX_ctrl_2]);
            state.mem.UpdateMemoryPointers(r[VReg.VMCSB_mem_ptrs], r[VReg.SCROLY_ctrl_1]);
            for (int i = 0; i < VicConstants.NUM_MOBS; i++)
            {
                state.sunit.UpdateSpritePositions(i, r[VReg.SP0X + (i * 2)], r[VReg.MSIGX_mx8], r[VReg.XXPAND_mxe], r[VReg.XPAND_mye]);
            }
            LoadColours();
        }

        /// <summary>Takes the colour registers over into the units that draw with them.</summary>
        private void LoadColours()
        {
            const uint NoAlpha = 0x00FFFFFF;
            VicRegisters r = state.reg;
            _coloursChanged = false;
            state.brd.bc_index = r[VReg.EXTCOL_ec];
            state.brd.bc_rgba8 = VicPalette.Colors[r[VReg.EXTCOL_ec]];
            for (int i = 0; i < 4; i++)
            {
                // In the multicolour modes $D021 and $D022 count as background (alpha clear) and
                // $D023 as foreground (alpha set).
                byte index = r[VReg.BGCOL0 + i];
                state.gunit.bg_index[i] = index;
                state.gunit.bg_rgba8[i] = i < 2 ? VicPalette.Colors[index] & NoAlpha : VicPalette.Colors[index];
            }
            state.gunit.ColoursChanged();
            for (int i = 0; i < VicConstants.NUM_MOBS; i++)
            {
                state.sunit.colors[i, 1] = VicPalette.Colors[r[VReg.SPMCO]] & NoAlpha;
                state.sunit.colors[i, 2] = VicPalette.Colors[r[VReg.SP0COL + i]] & NoAlpha;
                state.sunit.colors[i, 3] = VicPalette.Colors[r[VReg.SPMC1]] & NoAlpha;
            }
        }

        /// <summary>
        /// Works out bit 7 of $D019 and the IRQ output from the interrupt latch and the mask.
        /// </summary>
        private void UpdateIrqOutput()
        {
            VicRegisters r = state.reg;
            bool asserted = (r[VReg.VICIRQ_int_latch] & r[VReg.IRQMSK_int_mask] & 0x0F) != 0;
            if (asserted)
            {
                r[VReg.VICIRQ_int_latch] |= VicConstants.INT_IRQ;
            }
            else
            {
                r[VReg.VICIRQ_int_latch] &= unchecked((byte)~VicConstants.INT_IRQ);
            }
            if (asserted != FlagIrq)
            {
                FlagIrq = asserted;
                OnInterruptChanged?.Invoke(asserted);
            }
        }

        /// <summary>
        /// Runs one clock cycle. The CPU's access of the cycle comes after this call, so a register
        /// write is first seen by the next call.
        /// </summary>
        /// <remarks>
        /// The second half of a cycle belongs to the CPU or to a c- or s-access. The s-accesses of
        /// the previous cycle are done first here, so that they read what the CPU wrote before them.
        /// </remarks>
        private void RunCycle()
        {
            RasterUnit rs = state.rs;
            VicRegisters r = state.reg;
            int previous = rs.h_count;
            bool vicHasBus = _busWait == 0;

            int lastSprite = Math.Max(_cycles.PointerSprite[previous], _cycles.DataSprite[previous]);
            if (lastSprite >= 0)
            {
                state.mem.s_access((uint)lastSprite, state.sunit, vicHasBus, _dataPins);
            }
            if (_matrixReadsPins)
            {
                state.vm.line[state.vm.vmli] = (ushort)((state.vm.line[state.vm.vmli] & 0x0F00) | _dataPins);
                _matrixReadsPins = false;
            }
            _dataPins = OpenPins;

            int cycle = previous >= Timing.LastCycle ? 1 : previous + 1;
            rs.h_count = (byte)cycle;
            VicCycleEvents events = _cycles.Events[cycle];

            // First half: the VIC-II's own access.
            if ((events & VicCycleEvents.GraphicsAccess) != 0)
            {
                _graphicsData = state.mem.g_i_access(r[VReg.SCROLY_ctrl_1], _previousCtrl1, rs, state.vm);
            }
            else if (_cycles.PointerSprite[cycle] >= 0)
            {
                state.mem.p_access((uint)_cycles.PointerSprite[cycle], state.sunit);
            }
            else if (_cycles.DataSprite[cycle] >= 0)
            {
                state.mem.s_i_access((uint)_cycles.DataSprite[cycle], state.sunit);
            }
            else if ((events & VicCycleEvents.RefreshAccess) != 0)
            {
                state.mem.r_access(_refreshCounter--);
            }
            else
            {
                state.mem.UnusedAccess();
            }
            _firstHalfAddress = state.mem.last_address;

            // The border comparison values count the cycle whose dots are drawn now.
            state.brd.Left((uint)previous, rs.v_count, r[VReg.SCROLY_ctrl_1]);
            state.brd.Right((uint)previous);
            DrawDots(previous);

            CountLines(cycle);
            rs.CheckIRQ(r);
            if (cycle == 1)
            {
                state.brd.End(rs.v_count, r[VReg.SCROLY_ctrl_1]);
            }
            else
            {
                state.brd.CompareLine(rs.v_count, r[VReg.SCROLY_ctrl_1]);
            }

            if ((events & VicCycleEvents.SpriteDataBase) != 0)
            {
                state.sunit.UpdateMCBase();
            }
            if ((events & VicCycleEvents.SpriteDmaCheck) != 0)
            {
                state.sunit.Start(r, rs.v_count);
            }
            if ((events & VicCycleEvents.SpriteExpansion) != 0)
            {
                state.sunit.ToggleExpansion(r[VReg.XPAND_mye]);
            }
            if ((events & VicCycleEvents.SpriteDisplayCheck) != 0)
            {
                state.sunit.UpdateMCDispEnable(r, rs.v_count);
            }

            rs.UpdateBadline(r[VReg.SCROLY_ctrl_1]);
            if ((events & VicCycleEvents.LoadVideoCounter) != 0)
            {
                rs.Rewind_vc_vmli_rc(state.vm);
            }
            if ((events & VicCycleEvents.CountRow) != 0)
            {
                rs.UpdateDisplayState();
            }

            // Second half: ask for the bus, and use it when the CPU has had its three cycles.
            bool matrixRequest = rs.badline && (events & VicCycleEvents.MatrixBusRequest) != 0;
            BaActive = matrixRequest || (state.sunit.DmaBits() & _cycles.SpriteBusRequest[cycle]) != 0;
            if (!BaActive || CpuHasWholeBus)
            {
                _busWait = BusWait;
            }
            else if (_busWait > 0)
            {
                _busWait--;
            }
            if ((events & VicCycleEvents.MatrixAccess) != 0)
            {
                bool busTaken = _busWait == 0;
                // While the CPU still has the bus, the colour lines carry the low bits of its data.
                byte colourPins = rs.badline && !busTaken && _cpuDataBus != null ? _cpuDataBus() : OpenPins;
                state.mem.c_access(rs, state.vm, busTaken, colourPins);
                _matrixReadsPins = rs.badline && CpuHasWholeBus;
            }

            _previousCtrl1 = r[VReg.SCROLY_ctrl_1];
            if (_lightPenArrived)
            {
                // The later chip latches one step of X earlier: the lightpen program of the C64 test collection
                // read it from a real 6569 and a real 8565. A pen held low over the frame gives both $D1.
                LatchLightPen((byte)((_cycles.FirstDotX[cycle] / 2) + (_isLaterChip ? 1 : 2)), cycle);
            }
            UpdateIrqOutput();
        }

        /// <summary>
        /// Moves to the next raster line in cycle 1, or in every cycle while the test bit is on. The first
        /// line of a frame begins one cycle later ("vic-ii.txt" 3.12: the raster interrupt of line 0 comes in
        /// cycle 1, not 0).
        /// </summary>
        /// <param name="cycle">The current cycle.</param>
        /// <remarks>
        /// That late cycle counts with the test bit too: the d030tester programs cut one whole frame less a few
        /// lines, and come out at 312 lines only when passing the end of the frame costs one cycle more.
        /// </remarks>
        private void CountLines(int cycle)
        {
            RasterUnit rs = state.rs;
            if (!_frameEnds)
            {
                if (cycle != 1 && !TestBit)
                {
                    return;
                }
                _frameEnds = rs.v_count == Timing.VTotal - 1;
                if (_frameEnds)
                {
                    return;
                }
                // The DEN bit is looked at until the very end of line $30.
                rs.LatchDisplayEnable(state.reg[VReg.SCROLY_ctrl_1]);
                rs.MoveToNextRasterline(Timing.VTotal);
            }
            else
            {
                _frameEnds = false;
                rs.MoveToNextRasterline(Timing.VTotal);
                _refreshCounter = 0xFF;   // "vic-ii.txt" 3.13
                _lightPenTaken = false;
                if (_lightPenLow)
                {
                    // A pen input that stays low counts again in each frame, three steps of X further
                    // on than a pulse in this cycle would: $D1 on a 6569, as the lightpen program of
                    // the C64 test collection read from real ones.
                    LatchLightPen((byte)((_cycles.FirstDotX[cycle] / 2) + 5), cycle);
                }
            }
        }

        /// <summary>
        /// Latches a light pen pulse: X has a resolution of 2 dots.
        /// </summary>
        /// <param name="x">Beam X / 2.</param>
        /// <param name="cycle">The current cycle.</param>
        private void LatchLightPen(byte x, int cycle)
        {
            _lightPenArrived = false;
            bool pastLastLine = state.rs.v_count == Timing.VTotal - 1 && cycle > 1;
            if (_lightPenTaken || pastLastLine)
            {
                return;
            }
            _lightPenTaken = true;
            state.reg[VReg.LPENX] = x;
            state.reg[VReg.LPENY] = (byte)state.rs.v_count;
            state.reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_ILP;
        }

        /// <summary>
        /// Draws the 8 dots of a cycle: the graphics and sprite sequencers, the priority
        /// multiplexer and the border. The sequencers and the collisions run for every dot of the
        /// frame, also outside the picture and under the border.
        /// </summary>
        /// <param name="drawn">The cycle the dots belong to.</param>
        private void DrawDots(int drawn)
        {
            CrtState crt = state.crt;
            GraphicsUnit gunit = state.gunit;
            SpriteUnit sunit = state.sunit;
            VicRegisters r = state.reg;

            crt.x++;
            if (drawn == FirstPictureCycle)
            {
                crt.NextCrtline(state.rs.v_count == Timing.VRetracePos && !TestBit, Timing.VTotal);
            }
            uint[]? picture = crt.rgba8_buffer;
            bool visible = picture != null &&
                crt.x >= crt.vis_x0 && crt.x < crt.vis_x1 &&
                crt.y >= crt.vis_y0 && crt.y < crt.vis_y1;
            int target = visible ? (((crt.y - crt.vis_y0) * crt.vis_w) + (crt.x - crt.vis_x0)) * 8 : 0;

            VicCycleEvents events = _cycles.Events[drawn];
            bool displayCheck = (events & VicCycleEvents.SpriteDisplayCheck) != 0;
            int pointerSprite = _cycles.PointerSprite[drawn];
            int dataSprite = _cycles.DataSprite[drawn];
            int cell = (_cycles.FirstDotX[drawn] / 8) + SpriteUnit.FirstCell;
            int border = state.brd.CoveredDots(r[VReg.SCROLX_ctrl_2]);

            bool sprites = displayCheck || pointerSprite >= 0 || dataSprite >= 0 || sunit.ShowsIn(cell);
            Span<uint> dots = stackalloc uint[8];
            if (_coloursChanged && _isLaterChip)
            {
                ShowGreyDot();
            }
            int first = 0;
            int end = _coloursChanged ? 1 : 8;   // a new colour is seen from the second dot on
            while (first < 8)
            {
                gunit.Draw(first, end, dots);
                for (int dot = first; sprites && dot < end; dot++)
                {
                    byte latch = r[VReg.VICIRQ_int_latch];
                    uint sprite = sunit.Decode(cell, dot, pointerSprite, dataSprite, displayCheck, r);
                    if (sprite != 0)
                    {
                        sunit.TestMobDataCollision(dots[dot], sprite, r);
                        dots[dot] = sunit.ColorMultiplexer(dots[dot], sprite, sunit.Behind);
                    }
                    HideCollisions(ref _spriteBlindDots, VReg.SPSPCL_mcm, VicConstants.INT_IMMC, latch);
                    HideCollisions(ref _dataBlindDots, VReg.SPFGCL_mcd, VicConstants.INT_IMBC, latch);
                }
                if (visible)
                {
                    ShowDots(dots, first, end, border, picture.AsSpan(target, 8));
                }
                if (_coloursChanged)
                {
                    LoadColours();
                }
                first = end;
                end = 8;
            }
            if (!sprites)
            {
                sunit.SkipCell(r);
                for (int dot = 0; dot < 8 && (_spriteBlindDots | _dataBlindDots) != 0; dot++)
                {
                    HideCollisions(ref _spriteBlindDots, VReg.SPSPCL_mcm, 0, 0);
                    HideCollisions(ref _dataBlindDots, VReg.SPFGCL_mcd, 0, 0);
                }
            }

            bool open = (events & VicCycleEvents.MatrixAccess) != 0 && !state.brd.vert;
            gunit.Next(open, state.rs.display_state, _graphicsData, (byte)(r[VReg.SCROLX_ctrl_2] & VicConstants.CTRL2_XSCROLL), state.vm);
            sunit.LatchPositions();
        }

        // The later chip shows light grey in place of a colour for the dot in which its register is written, also
        // when the colour stays the same (the greydot program of the C64 test collection).
        private void ShowGreyDot()
        {
            VicRegisters r = state.reg;
            byte colour = r[_colourWritten];
            r[_colourWritten] = LightGrey;
            LoadColours();
            r[_colourWritten] = colour;
            _coloursChanged = true;     // the colour itself comes with the next dot
        }

        // Puts dots into the picture, or the border where it covers them (one bit for each dot).
        private void ShowDots(ReadOnlySpan<uint> dots, int first, int end, int border, Span<uint> picture)
        {
            uint borderColour = state.brd.bc_rgba8;
            if (first == 0 && end == 8 && (border == 0 || border == 0xFF))
            {
                if (border != 0)
                {
                    picture.Fill(borderColour);
                }
                else
                {
                    (Vector256.Create(dots) | Vector256.Create(Opaque)).CopyTo(picture);
                }
                return;
            }
            for (int dot = first; dot < end; dot++)
            {
                picture[dot] = (border & (1 << dot)) != 0 ? borderColour : dots[dot] | Opaque;
            }
        }

        // Empties a collision register over the dots after a read, and takes back the interrupt a
        // collision in those dots raised.
        private void HideCollisions(ref int blindDots, VReg register, byte interrupt, byte latchBefore)
        {
            if (blindDots == 0)
            {
                return;
            }
            blindDots--;
            VicRegisters r = state.reg;
            r[register] = 0;
            r[VReg.VICIRQ_int_latch] = (byte)((r[VReg.VICIRQ_int_latch] & ~interrupt) | (latchBefore & interrupt));
        }

        // The cycle whose dots begin a line of the picture. It lies in the horizontal blanking, and
        // puts the first dot of the 40-column window (cycle 17) at dot 32 of the picture.
        private const int FirstPictureCycle = 5;

        private const uint Opaque = 0xFF000000;

        // ── Text screen read (debug) ──

        // The text screen is always 40 x 25 cells in the video matrix (the 38-column / 24-row
        // modes only narrow the border; the matrix stays the same).
        private const int TextColumns = 40;
        private const int TextRows = 25;

        // A screen code as a character (Programmer's Reference Guide, Appendix B).
        private static char ScreenCodeToChar(byte code, bool lowerCase)
        {
            int c = code & 0x7F;
            if (c == 0x00) return '@';
            if (c <= 0x1A) return (char)((lowerCase ? 'a' : 'A') + c - 1);
            switch (c)
            {
                case 0x1B: return '[';
                case 0x1C: return '£';   // pound sign
                case 0x1D: return ']';
                case 0x1E: return '↑';   // up arrow
                case 0x1F: return '←';   // left arrow
            }
            if (c <= 0x3F) return (char)c;    // space, punctuation and digits are ASCII here
            if (lowerCase && c >= 0x41 && c <= 0x5A) return (char)('A' + c - 0x41);
            return '?';
        }
    }
}
