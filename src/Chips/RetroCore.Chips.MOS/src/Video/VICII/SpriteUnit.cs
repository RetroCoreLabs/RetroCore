//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The 8-sprite (MOB) sequencer: per-sprite DMA/display state, 24-bit
    /// shifters, the per-pixel decode + priority logic, and the two collision
    /// detectors (sprite-sprite and sprite-data).
    /// </summary>
    /// <remarks>
    /// The sequencer follows the sprite rules in the C64 VIC-II reference
    /// (zimmers.net "vic-ii.txt" §3.8) with the display-disable correction noted
    /// in the VICE VIC-Addendum (display is turned off in cycle 58, not cycle 16,
    /// otherwise a sprite's last line is dropped).
    /// </remarks>
    public sealed class SpriteUnit
    {
        /// <summary>First horizontal visible cycle, per sprite.</summary>
        public byte[] h_first = new byte[8];

        /// <summary>Last horizontal visible cycle, per sprite.</summary>
        public byte[] h_last = new byte[8];

        /// <summary>X-offset within the 8-pixel raster, per sprite.</summary>
        public byte[] h_offset = new byte[8];

        /// <summary>Pointer byte read by the p-access, per sprite.</summary>
        public byte[] p_data = new byte[8];

        /// <summary>Sprite DMA enabled, per sprite.</summary>
        public bool[] dma_enabled = new bool[8];

        /// <summary>Sprite display enabled, per sprite.</summary>
        public bool[] disp_enabled = new bool[8];

        /// <summary>Vertical expansion flip-flop, per sprite.</summary>
        public bool[] expand = new bool[8];

        /// <summary>6-bit MOB-data counter, per sprite.</summary>
        public byte[] mc = new byte[8];

        /// <summary>6-bit MOB-data counter base, per sprite.</summary>
        public byte[] mc_base = new byte[8];

        /// <summary>Pixel delay count (0-7), per sprite.</summary>
        public byte[] delay_count = new byte[8];

        /// <summary>Half-frequency output toggle counter, per sprite.</summary>
        public byte[] outp2_count = new byte[8];

        /// <summary>X-expansion shift gate counter, per sprite.</summary>
        public byte[] xexp_count = new byte[8];

        /// <summary>24-bit shift register, per sprite.</summary>
        public uint[] shift = new uint[8];

        /// <summary>Current shifter output (bit 31), per sprite.</summary>
        public uint[] outp = new uint[8];

        /// <summary>Half-frequency shifter output (bits 31/30), per sprite.</summary>
        public uint[] outp2 = new uint[8];

        /// <summary>
        /// Per-sprite colours: [sprite, slot] where slot 0 unused, 1 = multicolour
        /// 0, 2 = main colour, 3 = multicolour 1. The alpha channel is cleared and
        /// reused as a bitmask marking which sprite produced the colour.
        /// </summary>
        public uint[,] colors = new uint[8, 4];

        /// <summary>Reset all per-sprite state.</summary>
        public void Reset()
        {
            for (int i = 0; i < 8; i++)
            {
                h_first[i] = 0;
                h_last[i] = 0;
                h_offset[i] = 0;
                p_data[i] = 0;
                dma_enabled[i] = false;
                disp_enabled[i] = false;
                expand[i] = false;
                mc[i] = 0;
                mc_base[i] = 0;
                delay_count[i] = 0;
                outp2_count[i] = 0;
                xexp_count[i] = 0;
                shift[i] = 0;
                outp[i] = 0;
                outp2[i] = 0;
                for (int j = 0; j < 4; j++)
                {
                    colors[i, j] = 0;
                }
            }
        }

        /// <summary>
        /// Cycle-55/56 sprite setup: toggle expansion flip-flops, and for each
        /// enabled sprite whose Y matches the current raster, switch DMA on and
        /// clear MCBASE.
        /// </summary>
        /// <param name="reg">Register file.</param>
        /// <param name="v_count">Current raster line.</param>
        public void Start(VicRegisters reg, uint v_count)
        {
            byte me = reg[VReg.SPENA_me];   // sprite enable
            byte mye = reg[VReg.XPAND_mye]; // sprite Y expansion

            for (byte i = 0; i < 8; i++)
            {
                byte mask = (byte)(1 << i);
                if ((mye & mask) != 0)
                {
                    expand[i] = !expand[i];
                }

                if (((me & mask) != 0) && (v_count & 0xFF) == reg[VReg.SP0Y + (i * 2)])
                {
                    if (!dma_enabled[i])
                    {
                        dma_enabled[i] = true;
                        mc_base[i] = 0;
                        if ((mye & mask) != 0)
                        {
                            expand[i] = false;
                        }
                    }
                }

                // NOTE: differs from the recipe — disable display here when DMA is off.
                if (!dma_enabled[i])
                {
                    disp_enabled[i] = false;
                }
            }
        }

        /// <summary>
        /// Cycle-58 update: load MC from MCBASE for every sprite and enable display
        /// for any DMA-active sprite whose Y matches the current raster.
        /// </summary>
        /// <param name="reg">Register file.</param>
        /// <param name="v_count">Current raster line.</param>
        public void UpdateMCDispEnable(VicRegisters reg, ushort v_count)
        {
            for (byte i = 0; i < 8; i++)
            {
                mc[i] = mc_base[i];
                if (dma_enabled[i] && (v_count & 0xFF) == reg[VReg.SP0Y + (i * 2)])
                {
                    disp_enabled[i] = true;
                }
            }
        }

        /// <summary>Cycle-15 update: increment MCBASE by 2 for expanded sprites.</summary>
        public void UpdateMCBase()
        {
            for (byte i = 0; i < 8; i++)
            {
                if (expand[i])
                {
                    mc_base[i] = (byte)((mc_base[i] + 2) & 0x3F);
                }
            }
        }

        /// <summary>
        /// Cycle-16 update: increment MCBASE by 1 for expanded sprites, then turn
        /// off DMA for any sprite whose MCBASE reached 63.
        /// </summary>
        public void DmaDispDisable()
        {
            for (int i = 0; i < 8; i++)
            {
                if (expand[i])
                {
                    mc_base[i] = (byte)((mc_base[i] + 1) & 0x3F);
                }
                if (mc_base[i] == 0x3F)
                {
                    dma_enabled[i] = false;
                }
            }
        }

        /// <summary>Assert the BA pin if the given sprite's DMA is enabled.</summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="pins">Current virtual-pin field.</param>
        /// <returns>The pin field with BA possibly asserted.</returns>
        public ulong SpriteDmaSetBA(uint s_index, ulong pins)
        {
            if (dma_enabled[s_index])
            {
                pins |= VicConstants.PIN_BA;
            }
            return pins;
        }

        /// <summary>Assert the AEC pin if the given sprite's DMA is enabled.</summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="pins">Current virtual-pin field.</param>
        /// <returns>The pin field with AEC possibly asserted.</returns>
        public ulong SpriteDmaSetAEC(uint s_index, ulong pins)
        {
            if (dma_enabled[s_index])
            {
                pins |= VicConstants.PIN_AEC;
            }
            return pins;
        }

        /// <summary>
        /// Tick every sprite for one pixel and return the highest-priority sprite
        /// colour, or 0 if none produced a colour. The alpha bits carry a bitmask
        /// of which sprite produced the colour. Also latches sprite-sprite
        /// collisions.
        /// </summary>
        /// <param name="hpos">Current cycle within the line.</param>
        /// <param name="reg">Register file.</param>
        /// <returns>The multiplexed sprite colour (alpha = producer bitmask).</returns>
        public uint Decode(byte hpos, VicRegisters reg)
        {
            uint c = 0;
            bool collision = false;
            byte mxe = reg[VReg.XXPAND_mxe];
            byte mmc = reg[VReg.SPMC_mmc];

            for (byte i = 0; i < 8; i++)
            {
                if (disp_enabled[i] && (hpos >= h_first[i]) && (hpos <= h_last[i]))
                {
                    if (delay_count[i] == 0)
                    {
                        if ((0 == (xexp_count[i]++ & 1)) || (0 == (mxe & (1 << i))))
                        {
                            // bit 31 of outp is the current shifter output
                            outp[i] = shift[i];
                            // bits 31/30 of outp2 is the half-frequency output
                            if (0 == (outp2_count[i]++ & 1))
                            {
                                outp2[i] = shift[i];
                            }
                            shift[i] <<= 1;
                        }
                        if ((mmc & (1 << i)) != 0)
                        {
                            // multicolour mode
                            uint ci = (uint)((outp2[i] & ((1u << 31) | (1u << 30))) >> 30);
                            if (ci != 0)
                            {
                                // don't overwrite higher-priority colours
                                if (0 == c)
                                {
                                    c = colors[i, ci];
                                }
                                else
                                {
                                    collision = true;
                                }
                                c |= (uint)(1 << (24 + i));
                            }
                        }
                        else
                        {
                            // standard colour mode
                            if ((outp[i] & (1u << 31)) != 0)
                            {
                                if (0 == c)
                                {
                                    c = colors[i, 2] | (uint)(1 << (24 + i));
                                }
                                else
                                {
                                    collision = true;
                                }
                                c |= (uint)(1 << (24 + i));
                            }
                        }
                    }
                    else
                    {
                        delay_count[i]--;
                    }
                }
            }

            if (collision)
            {
                reg[VReg.SPSPCL_mcm] |= (byte)(c >> 24);
                reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IMMC;
            }
            return c;
        }

        /// <summary>
        /// Check for a sprite-to-data collision between the bitmap colour
        /// (alpha = foreground) and the sprite colour (alpha = producer bitmask),
        /// latching the collision register and the IMBC interrupt.
        /// </summary>
        /// <param name="bmc">Bitmap/graphics colour.</param>
        /// <param name="sc">Sprite colour.</param>
        /// <param name="reg">Register file.</param>
        public void TestMobDataCollision(uint bmc, uint sc, VicRegisters reg)
        {
            if ((sc & bmc & 0xFF000000) != 0)
            {
                reg[VReg.SPFGCL_mcd] |= (byte)(sc >> 24);
                reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IMBC;
            }
        }

        /// <summary>
        /// The graphics/sprite priority multiplexer. Resolves the final pixel from
        /// the bitmap colour, the sprite colour, and the per-sprite data-priority
        /// bits.
        /// </summary>
        /// <param name="bmc">Bitmap colour (alpha 0 = background, 0xFF = foreground).</param>
        /// <param name="sc">Sprite colour (alpha = producer bitmask, 0 = none).</param>
        /// <param name="mdp">Sprite data-priority register ($D01B).</param>
        /// <returns>The final opaque pixel.</returns>
        public uint ColorMultiplexer(uint bmc, uint sc, byte mdp)
        {
            uint c;
            if (sc == 0)
            {
                c = bmc; // no sprite colour, use the bitmap colour
            }
            else if (((sc >> 24) & mdp) != 0)
            {
                if ((bmc & 0xFF000000) == 0) // data priority set, sprite behind foreground
                {
                    c = sc; // bitmap is background, use sprite colour
                }
                else
                {
                    c = bmc; // bitmap colour is foreground
                }
            }
            else
            {
                c = sc; // sprite is in front of the bitmap colour
            }
            return c | 0xFF000000;
        }

        /// <summary>
        /// Recompute a sprite's horizontal extent and offsets when a position /
        /// MSB / expansion register changes.
        /// </summary>
        /// <param name="i">Sprite index 0-7.</param>
        /// <param name="mx">Sprite X low byte.</param>
        /// <param name="mx8">Sprite X MSB register ($D010).</param>
        /// <param name="mxe">Sprite X-expansion register ($D01D).</param>
        /// <param name="mye">Sprite Y-expansion register ($D017).</param>
        public void UpdateSpritePositions(int i, byte mx, byte mx8, byte mxe, byte mye)
        {
            // mxb: MSB for each X position
            ushort xpos = (ushort)(((mx8 & (1 << i)) << (8 - i)) | mx);

            int hFirst = (xpos / 8) + 13;
            h_first[i] = (byte)hFirst;
            h_offset[i] = (byte)(xpos & 7);

            bool xExpanded = (mxe & (1 << i)) != 0;
            int w = (xExpanded ? 5 : 2) + ((h_offset[i] != 0) ? 1 : 0);

            // Clamp to byte range to prevent wraparound for sprites near the right edge.
            int hLast = hFirst + w;
            h_last[i] = (byte)(hLast > 255 ? 255 : hLast);

            // 1. The expansion flip flop is set as long as the MxYE bit is cleared.
            if ((mye & (1 << i)) == 0)
            {
                expand[i] = true;
            }
        }
    }
}
