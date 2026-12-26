//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// VIC-II memory-fetch callback. The owning machine supplies the 14-bit VIC
    /// address (within the currently selected 16 KB bank) and returns the data
    /// the VIC reads off the bus.
    /// </summary>
    /// <remarks>
    /// For c-accesses the return value is 12 bits: the character/screen code in
    /// the low 8 bits and the colour-RAM nibble in bits 8-11 (the colour RAM is a
    /// separate 4-bit-wide static RAM the VIC reads in parallel). For g/p/s/i
    /// accesses only the low 8 bits are used.
    /// </remarks>
    /// <param name="address">14-bit VIC address within the selected bank.</param>
    /// <returns>The fetched bus value (12-bit for c-accesses, else 8-bit).</returns>
    public delegate ushort VicMemoryFetch(ushort address);

    /// <summary>
    /// The VIC-II memory-access unit. Computes the c/g/p/s/i fetch addresses from
    /// the memory-pointer register and the ECM bit, and performs the actual reads
    /// via the machine-supplied <see cref="VicMemoryFetch"/> callback.
    /// </summary>
    public sealed class MemoryUnit
    {
        /// <summary>OR-mask for c-accesses, computed from the memory pointers.</summary>
        public ushort c_addr_or;

        /// <summary>AND-mask for g-accesses (cleared bits 9/10 when ECM is set).</summary>
        public ushort g_addr_and;

        /// <summary>OR-mask for g-accesses, computed from the character base.</summary>
        public ushort g_addr_or;

        /// <summary>Address for i-accesses (0x3FFF, or 0x39FF when ECM is set).</summary>
        public ushort i_addr;

        /// <summary>OR-mask for p-accesses (sprite pointers).</summary>
        public ushort p_addr_or;

        private VicMemoryFetch? _memoryFetcher;

        private ushort Fetch(ushort address)
        {
            if (_memoryFetcher is not null)
            {
                return _memoryFetcher(address);
            }
            return 0x00;
        }

        /// <summary>
        /// Reads one video-matrix byte at the address a c-access uses
        /// (|VM13..VM10|index|), for a debug read of the text screen. Changes no VIC state.
        /// </summary>
        /// <param name="index">The cell, 0 to 999 (row * 40 + column).</param>
        /// <returns>The screen code in that cell.</returns>
        public byte PeekVideoMatrix(int index)
        {
            return (byte)Fetch((ushort)((index & 0x3FF) | c_addr_or));
        }

        /// <summary>Install the machine's memory-fetch callback.</summary>
        /// <param name="fetcher">Callback that reads the VIC's bank.</param>
        public void SetMemoryFetcher(VicMemoryFetch fetcher)
        {
            _memoryFetcher = fetcher;
        }

        /// <summary>Reset every computed address mask.</summary>
        public void Reset()
        {
            c_addr_or = 0;
            g_addr_and = 0;
            g_addr_or = 0;
            i_addr = 0;
            p_addr_or = 0;
        }

        /// <summary>Perform an idle (i) access through <see cref="i_addr"/>.</summary>
        /// <returns>The fetched byte.</returns>
        public byte i_access()
        {
            return (byte)Fetch(i_addr);
        }

        /// <summary>
        /// Perform a sprite data (s) access if the sprite's DMA is enabled,
        /// otherwise fall back to an i-access. Shifts the fetched byte into the
        /// sprite's 24-bit shifter and advances its data counter.
        /// </summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="su">Sprite unit holding the per-sprite state.</param>
        /// <returns>0 for an s-access, or the idle byte for an i-access.</returns>
        public byte s_i_access(uint s_index, SpriteUnit su)
        {
            if (su.dma_enabled[s_index])
            {
                ushort addr = (ushort)((su.p_data[s_index] << 6) | su.mc[s_index]);
                byte s_data = (byte)Fetch(addr);
                su.shift[s_index] = (su.shift[s_index] << 8) | s_data;
                su.mc[s_index] = (byte)((su.mc[s_index] + 1) & 0x3F);
                return 0;
            }

            return i_access();
        }

        /// <summary>
        /// Perform a sprite data (s) access when DMA is enabled. Address layout:
        /// |MP7..MP0|MC5..MC0|.
        /// </summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="su">Sprite unit holding the per-sprite state.</param>
        public void s_access(uint s_index, SpriteUnit su)
        {
            if (su.dma_enabled[s_index])
            {
                ushort addr = (ushort)((su.p_data[s_index] << 6) | su.mc[s_index]);
                byte s_data = (byte)Fetch(addr);
                su.shift[s_index] = (su.shift[s_index] << 8) | s_data;
                su.mc[s_index] = (byte)((su.mc[s_index] + 1) & 0x3F);
            }
        }

        /// <summary>
        /// Perform a character-pointer (c) access on a Bad Line, storing the
        /// 12-bit result into the video-matrix line buffer at VMLI.
        /// </summary>
        /// <param name="rs">Raster unit (for the badline flag + VC).</param>
        /// <param name="vm">Video-matrix buffer.</param>
        public void c_access(RasterUnit rs, VideoMatrix vm)
        {
            if (rs.badline)
            {
                // addr = |VM13|VM12|VM11|VM10|VC9..VC0|
                ushort addr = (ushort)(rs.vc | c_addr_or);
                vm.line[vm.vmli] = (ushort)(Fetch(addr) & 0x0FFF);
            }
        }

        /// <summary>
        /// Perform a sprite-pointer (p) access, latching the pointer byte for the
        /// given sprite.
        /// </summary>
        /// <param name="p_index">Sprite index 0-7.</param>
        /// <param name="su">Sprite unit to store the pointer in.</param>
        public void p_access(uint p_index, SpriteUnit su)
        {
            ushort addr = (ushort)(p_addr_or + p_index);
            su.p_data[p_index] = (byte)Fetch(addr);
        }

        /// <summary>
        /// Perform a graphics (g) access when in display state (else an i-access).
        /// Advances VC and VMLI on a successful g-access.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011) for the BMM bit.</param>
        /// <param name="rs">Raster unit (display state, VC, RC).</param>
        /// <param name="vm">Video-matrix buffer.</param>
        /// <returns>The fetched graphics byte (or idle byte).</returns>
        public byte g_i_access(byte ctrl_1, RasterUnit rs, VideoMatrix vm)
        {
            if (rs.display_state)
            {
                ushort addr;
                if ((ctrl_1 & VicConstants.CTRL1_BMM) != 0)
                {
                    // bitmap mode: addr=|CB13|VC9..VC0|RC2|RC1|RC0|
                    addr = (ushort)(rs.vc << 3 | rs.rc);
                    addr = (ushort)((addr | (g_addr_or & (1 << 13))) & g_addr_and);
                }
                else
                {
                    // text mode: addr=|CB13|CB12|CB11|D7..D0|RC2|RC1|RC0|
                    addr = (ushort)(((vm.line[vm.vmli] & 0xFF) << 3) | rs.rc);
                    addr = (ushort)((addr | g_addr_or) & g_addr_and);
                }
                rs.vc = (ushort)((rs.vc + 1) & 0x3FF);          // VC is a 10-bit counter
                vm.next_vmli = (byte)((vm.vmli + 1) & 0x3F);    // VMLI is a 6-bit counter
                return (byte)Fetch(addr);
            }

            return i_access();
        }

        /// <summary>
        /// Recompute every fetch-address mask after a write to the memory-pointer
        /// register ($D018) or to $D011 (ECM bit).
        /// </summary>
        /// <param name="mem_ptrs">Memory-pointer register ($D018).</param>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void UpdateMemoryPointers(byte mem_ptrs, byte ctrl_1)
        {
            // c-access: addr=|VM13|VM12|VM11|VM10|VC9..VC0|
            c_addr_or = (ushort)((mem_ptrs & 0xF0) << 6);

            // g-access: addr=|CB13|CB12|CB11|D7..D0|RC2|RC1|RC0|
            g_addr_or = (ushort)((mem_ptrs & 0x0E) << 10);
            g_addr_and = 0xFFFF;

            // i-access via 0x3FFF
            i_addr = 0x3FFF;

            // p-access: addr=|VM13|VM12|VM11|VM10|1111111|2..0:sprite-num|
            p_addr_or = (ushort)(((mem_ptrs & 0xF0) << 6) | 0x3F8);

            // "...If the ECM bit is set, the address generator always holds address
            // lines 9 and 10 low without any other changes to the addressing scheme."
            if ((ctrl_1 & VicConstants.CTRL1_ECM) != 0)
            {
                ushort bits = (1 << 10) | (1 << 9);
                g_addr_and &= (ushort)~bits;
                i_addr &= (ushort)~bits;
            }
        }
    }
}
