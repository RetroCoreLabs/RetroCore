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

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Raised when the VIC-II IRQ output line changes state. Wire to the CPU IRQ
    /// input in the owning machine.
    /// </summary>
    /// <param name="asserted">New state of the IRQ output (true = asserted).</param>
    public delegate void VicInterruptOutput(bool asserted);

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
    public abstract class Vic2Base : DisplayChipBase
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
        public event VicInterruptOutput? OnInterruptChanged;

        /// <summary>The per-variant raster timing + geometry descriptor.</summary>
        protected readonly VicTiming Timing;

        /// <summary>All VIC-II runtime state (registers + units).</summary>
        protected readonly VicState state = new VicState();

        private bool _lastIrq;

        /// <summary>True while the VIC-II IRQ output is asserted.</summary>
        public bool FlagIrq { get; private set; }

        /// <summary>
        /// True while the VIC is stealing the bus (BA low) — a Bad Line or sprite
        /// DMA. The owning machine halts the CPU while this is set.
        /// </summary>
        public bool BaActive { get; private set; }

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
        public void SetMemoryFetcher(VicMemoryFetch fetcher)
        {
            state.mem.SetMemoryFetcher(fetcher);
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
                    state.reg[register] = 0;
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
            return data;
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            VReg register = (VReg)(address & ((uint)VReg.NUM_REGS - 1));
            byte data = (byte)(value & RegisterMask[(int)register]);
            VicRegisters r = state.reg;
            bool write = true;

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
                    // A Bad Line can be created/removed mid-line by changing YSCROLL.
                    state.rs.UpdateBadline(data);
                    break;

                case VReg.RASTER:
                    state.rs.UpdateRasterIrqLine(r[VReg.SCROLY_ctrl_1], data);
                    break;

                case VReg.SCROLX_ctrl_2:
                    state.brd.UpdateBorderCSEL(data);
                    state.gunit.UpdateMode(state.reg[VReg.SCROLY_ctrl_1], data);
                    break;

                case VReg.XPAND_mye:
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
                    state.brd.bc_index = (byte)(data & 0xF);
                    state.brd.bc_rgba8 = VicPalette.Colors[data & 0xF];
                    break;

                case VReg.BGCOL0:
                case VReg.BGCOL1:
                    // background colours (alpha clear — they count as MCM BG colours)
                    state.gunit.bg_index[(int)register - 0x21] = (byte)(data & 0xF);
                    state.gunit.bg_rgba8[(int)register - 0x21] = VicPalette.Colors[data & 0xF] & 0x00FFFFFF;
                    break;

                case VReg.BGCOL2:
                case VReg.BGCOL3:
                    // background colours (alpha set — they count as MCM FG colours)
                    state.gunit.bg_index[(int)register - 0x21] = (byte)(data & 0xF);
                    state.gunit.bg_rgba8[(int)register - 0x21] = VicPalette.Colors[data & 0xF];
                    break;

                case VReg.SPMCO:
                    for (int i = 0; i < 8; i++)
                    {
                        state.sunit.colors[i, 1] = VicPalette.Colors[data & 0xF] & 0x00FFFFFF;
                    }
                    break;

                case VReg.SPMC1:
                    for (int i = 0; i < 8; i++)
                    {
                        state.sunit.colors[i, 3] = VicPalette.Colors[data & 0xF] & 0x00FFFFFF;
                    }
                    break;

                case VReg.SP0COL:
                case VReg.SP1COL:
                case VReg.SP2COL:
                case VReg.SP3COL:
                case VReg.SP4COL:
                case VReg.SP5COL:
                case VReg.SP6COL:
                case VReg.SP7COL:
                    state.sunit.colors[(int)register - 0x27, 2] = VicPalette.Colors[data & 0xF] & 0x00FFFFFF;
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
            ulong pins = TickOneCycle(0);

            BaActive = (pins & VicConstants.PIN_BA) != 0;

            if (FlagIrq != _lastIrq)
            {
                _lastIrq = FlagIrq;
                OnInterruptChanged?.Invoke(FlagIrq);
            }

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
            ResetVideoChip();

            FlagIrq = false;
            BaActive = false;
            if (_lastIrq)
            {
                _lastIrq = false;
                OnInterruptChanged?.Invoke(false);
            }
        }

        // ── The per-cycle memory-access + render engine ──

        /// <summary>
        /// Advance the VIC by one dot-clock cycle: run the cycle's hard-wired
        /// memory accesses, update the IRQ line, and decode 8 pixels into the
        /// framebuffer. Returns the virtual-pin field for this cycle.
        /// </summary>
        /// <param name="pins">Incoming pin field (normally 0).</param>
        /// <returns>The pin field after this cycle's accesses.</returns>
        private ulong TickOneCycle(ulong pins)
        {
            FlagIrq = false;
            pins &= ~VicConstants.PIN_BA;
            byte g_data = 0x00;

            state.rs.UpdateBadline(state.reg[VReg.SCROLY_ctrl_1]);

            state.rs.h_count++;
            state.crt.x++;

            // Map the absolute cycle to the legacy 63-cycle (PAL) cycle map. PAL is
            // identity; NTSC inserts `offset` extra idle cycles after cycle 56 (the
            // "g g g i i i i 0" right-border idle from app-note §3.6.3), so cycles
            // 57..(56+offset) are idle and everything after shifts down by offset.
            int offset = Timing.LastCycle - 63;
            int h = state.rs.h_count;
            int legacyCycle = h;
            if (offset > 0 && h >= 57)
            {
                legacyCycle = (h <= 56 + offset) ? 57 : (h - offset);
            }

            g_data = RunCycle(legacyCycle, ref pins, g_data);

            // ── main interrupt bit ──
            if ((state.reg[VReg.VICIRQ_int_latch] & state.reg[VReg.IRQMSK_int_mask] & 0x0F) != 0)
            {
                state.reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IRQ;
            }
            else
            {
                state.reg[VReg.VICIRQ_int_latch] &= unchecked((byte)~VicConstants.INT_IRQ);
            }

            if ((state.reg[VReg.VICIRQ_int_latch] & VicConstants.INT_IRQ) != 0)
            {
                pins |= VicConstants.PIN_IRQ;
                FlagIrq = true;
            }

            // ── decode 8 pixels into the framebuffer ──
            if (state.crt.rgba8_buffer is not null &&
                state.crt.x >= state.crt.vis_x0 && state.crt.x < state.crt.vis_x1 &&
                state.crt.y >= state.crt.vis_y0 && state.crt.y < state.crt.vis_y1)
            {
                int x = state.crt.x - state.crt.vis_x0;
                int y = state.crt.y - state.crt.vis_y0;
                int w = state.crt.vis_w;
                uint dst_offset = (uint)((y * w + x) * 8);
                DecodePixels(g_data, state.crt.rgba8_buffer, dst_offset, state.rs.h_count);
            }

            state.vm.vmli = state.vm.next_vmli;
            return pins;
        }

        /// <summary>
        /// Execute the hard-wired memory accesses for one cycle (numbered in the
        /// 63-cycle PAL scheme). Shared by both variants; NTSC maps its 65 cycles
        /// onto this scheme before calling.
        /// </summary>
        /// <param name="cycle">Cycle in the 1..63 PAL numbering.</param>
        /// <param name="pins">Pin field, updated in place.</param>
        /// <param name="g_data">Current graphics data byte.</param>
        /// <returns>The (possibly updated) graphics data byte.</returns>
        private byte RunCycle(int cycle, ref ulong pins, byte g_data)
        {
            switch (cycle)
            {
                case 1: // Sprite pointer 3
                    state.mem.p_access(3, state.sunit);
                    state.mem.s_access(3, state.sunit);
                    break;
                case 2: // Sprite data 3
                    g_data = state.mem.s_i_access(3, state.sunit);
                    state.mem.s_access(3, state.sunit);
                    break;
                case 3: // Sprite pointer 4
                    state.mem.p_access(4, state.sunit);
                    state.mem.s_access(4, state.sunit);
                    break;
                case 4: // Sprite data 4
                    state.crt.NextCrtline(state.rs.v_count, Timing.VRetracePos);
                    g_data = state.mem.s_i_access(4, state.sunit);
                    state.mem.s_access(4, state.sunit);
                    break;
                case 5: // Sprite pointer 5
                    state.mem.p_access(5, state.sunit);
                    state.mem.s_access(5, state.sunit);
                    break;
                case 6: // Sprite data 5
                    g_data = state.mem.s_i_access(5, state.sunit);
                    state.mem.s_access(5, state.sunit);
                    break;
                case 7: // Sprite pointer 6
                    state.mem.p_access(6, state.sunit);
                    state.mem.s_access(6, state.sunit);
                    break;
                case 8: // Sprite data 6
                    g_data = state.mem.s_i_access(6, state.sunit);
                    state.mem.s_access(6, state.sunit);
                    break;
                case 9: // Sprite pointer 7
                    state.mem.p_access(7, state.sunit);
                    state.mem.s_access(7, state.sunit);
                    break;
                case 10: // Sprite data 7
                    g_data = state.mem.s_i_access(7, state.sunit);
                    state.mem.s_access(7, state.sunit);
                    break;
                case 11:
                    break;
                case 12:
                case 13:
                case 14:
                    pins = state.rs.RaiseBaOnBadline(pins);
                    break;
                case 15:
                    pins = state.rs.RaiseBaOnBadline(pins);
                    pins = RaiseAec(pins);
                    state.rs.Rewind_vc_vmli_rc(state.vm);
                    break;
                case 16:
                    pins = state.rs.RaiseBaOnBadline(pins);
                    pins = RaiseAec(pins);
                    state.gunit.enabled = state.rs.display_state;
                    state.gunit.Rewind((byte)(state.reg[VReg.SCROLX_ctrl_2] & VicConstants.CTRL2_XSCROLL));
                    state.sunit.UpdateMCBase();
                    state.mem.c_access(state.rs, state.vm);
                    g_data = state.mem.g_i_access(state.reg[VReg.SCROLY_ctrl_1], state.rs, state.vm);
                    state.brd.Left(16, state.rs.v_count, state.reg[VReg.SCROLY_ctrl_1]);
                    break;
                case 17:
                    pins = state.rs.RaiseBaOnBadline(pins);
                    pins = RaiseAec(pins);
                    state.gunit.enabled = state.rs.display_state;
                    state.sunit.DmaDispDisable();
                    state.mem.c_access(state.rs, state.vm);
                    g_data = state.mem.g_i_access(state.reg[VReg.SCROLY_ctrl_1], state.rs, state.vm);
                    state.brd.Left(17, state.rs.v_count, state.reg[VReg.SCROLY_ctrl_1]);
                    break;
                case 55:
                    pins = RaiseAec(pins);
                    state.gunit.enabled = state.rs.display_state;
                    state.mem.c_access(state.rs, state.vm);
                    g_data = state.mem.g_i_access(state.reg[VReg.SCROLY_ctrl_1], state.rs, state.vm);
                    pins = state.sunit.SpriteDmaSetBA(0, pins);
                    state.brd.Right(55);
                    break;
                case 56:
                    state.gunit.enabled = false;
                    state.sunit.Start(state.reg, state.rs.v_count);
                    g_data = state.mem.i_access();
                    pins = state.sunit.SpriteDmaSetBA(0, pins);
                    state.brd.Right(56);
                    break;
                case 57:
                    g_data = state.mem.i_access();
                    pins = state.sunit.SpriteDmaSetBA(0, pins);
                    pins = state.sunit.SpriteDmaSetBA(1, pins);
                    break;
                case 58:
                    state.sunit.UpdateMCDispEnable(state.reg, state.rs.v_count);
                    state.mem.p_access(0, state.sunit);
                    state.mem.s_access(0, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(0, pins);
                    pins = state.sunit.SpriteDmaSetBA(0, pins);
                    pins = state.sunit.SpriteDmaSetBA(1, pins);
                    break;
                case 59:
                    state.rs.UpdateDisplayState();
                    g_data = state.mem.s_i_access(0, state.sunit);
                    state.mem.s_access(0, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(0, pins);
                    pins = state.sunit.SpriteDmaSetBA(0, pins);
                    pins = state.sunit.SpriteDmaSetBA(1, pins);
                    pins = state.sunit.SpriteDmaSetBA(2, pins);
                    break;
                case 60:
                    state.mem.p_access(1, state.sunit);
                    state.mem.s_access(1, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(1, pins);
                    pins = state.sunit.SpriteDmaSetBA(1, pins);
                    pins = state.sunit.SpriteDmaSetBA(2, pins);
                    break;
                case 61:
                    g_data = state.mem.s_i_access(1, state.sunit);
                    state.mem.s_access(1, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(1, pins);
                    pins = state.sunit.SpriteDmaSetBA(1, pins);
                    pins = state.sunit.SpriteDmaSetBA(2, pins);
                    pins = state.sunit.SpriteDmaSetBA(3, pins);
                    break;
                case 62:
                    state.mem.p_access(2, state.sunit);
                    state.mem.s_access(2, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(2, pins);
                    pins = state.sunit.SpriteDmaSetBA(2, pins);
                    pins = state.sunit.SpriteDmaSetBA(3, pins);
                    break;
                case 63: // HTOTAL (last cycle)
                    state.rs.MoveToNextRasterline(Timing.VTotal);
                    state.rs.CheckIRQ(state.reg);
                    g_data = state.mem.s_i_access(2, state.sunit);
                    state.mem.s_access(2, state.sunit);
                    pins = state.sunit.SpriteDmaSetAEC(2, pins);
                    pins = state.sunit.SpriteDmaSetBA(2, pins);
                    pins = state.sunit.SpriteDmaSetBA(3, pins);
                    pins = state.sunit.SpriteDmaSetBA(4, pins);
                    state.brd.End(state.rs.v_count, state.reg[VReg.SCROLY_ctrl_1]);
                    break;
                default:
                    // cycles 18..54: graphics fetch window (40 columns)
                    if (cycle >= 18 && cycle <= 54)
                    {
                        pins = state.rs.RaiseBaOnBadline(pins);
                        pins = RaiseAec(pins);
                        state.gunit.enabled = state.rs.display_state;
                        state.mem.c_access(state.rs, state.vm);
                        g_data = state.mem.g_i_access(state.reg[VReg.SCROLY_ctrl_1], state.rs, state.vm);
                    }
                    break;
            }
            return g_data;
        }

        private static ulong RaiseAec(ulong pins) => pins | VicConstants.PIN_AEC;

        /// <summary>
        /// Decode 8 pixels for the current cycle into <paramref name="dst"/>,
        /// running the graphics + sprite sequencers and the priority multiplexer.
        /// </summary>
        /// <param name="g_data">The graphics data byte for this cycle.</param>
        /// <param name="dst">Destination framebuffer.</param>
        /// <param name="dst_offset">Pixel offset into the framebuffer.</param>
        /// <param name="hpos">Current cycle within the line.</param>
        private void DecodePixels(byte g_data, uint[] dst, uint dst_offset, byte hpos)
        {
            SpriteUnit su = state.sunit;

            for (int i = 0; i < 8; i++)
            {
                if (su.disp_enabled[i] && (hpos == su.h_first[i]))
                {
                    su.delay_count[i] = su.h_offset[i];
                    su.outp2_count[i] = 0;
                    su.xexp_count[i] = 0;
                }
            }

            // The vertical/main border flip-flops gate the graphics output; the
            // border (when set) overlays graphics + sprites with the highest
            // priority. Otherwise the priority multiplexer picks graphics/sprite.
            bool brd = state.brd.vert | state.brd.main;
            uint brd_color = state.brd.main ? state.brd.bc_rgba8 : state.gunit.bg_rgba8[0];
            byte mdp = state.reg[VReg.SPBGPR_mdp];
            byte mode = state.gunit.mode;
            uint bmc = 0;

            for (int i = 0; i < 8; i++)
            {
                uint sc = state.sunit.Decode(hpos, state.reg);

                state.gunit.Tick(state.vm, g_data);
                switch (mode)
                {
                    case 0: bmc = state.gunit.DecodeMode0(); break;
                    case 1: bmc = state.gunit.DecodeMode1(); break;
                    case 2: bmc = state.gunit.DecodeMode2(); break;
                    case 3: bmc = state.gunit.DecodeMode3(); break;
                    case 4: bmc = state.gunit.DecodeMode4(); break;
                }
                state.sunit.TestMobDataCollision(bmc, sc, state.reg);
                dst[i + dst_offset] = brd ? brd_color : state.sunit.ColorMultiplexer(bmc, sc, mdp);
            }
        }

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
