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
    /// Tells whether the VIC-II sees the character ROM at an address of its bank. Supplied by the
    /// owning machine, which knows the bank.
    /// </summary>
    /// <param name="address">14-bit VIC address within the selected bank.</param>
    /// <returns>True for the character ROM, false for RAM.</returns>
    public delegate bool VicCharacterRomTest(ushort address);

    /// <summary>
    /// The byte the CPU has on the data bus in the current cycle. Supplied by the owning machine.
    /// </summary>
    /// <returns>The byte.</returns>
    public delegate byte VicCpuDataBus();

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

        // Address of an idle access. ECM pulls lines 9 and 10 low only for the ones in the display
        // window (i_addr); the phi1timing program reads both on a real 6569.
        private const ushort IdleAddress = 0x3FFF;

        // ECM pulls address lines 9 and 10 low ("vic-ii.txt" 3.7.3.5).
        private const ushort EcmLines = 0xF9FF;

        // Address lines 8 to 10 come from the screen code. In the one access in which an idle line
        // becomes a Bad Line they already do, and there is no screen code yet, so they are low.
        private const ushort NoScreenCodeLines = 0xF8FF;

        // The same access in the 8565 has lines 3 to 7 low as well.
        private const ushort LaterChipBadLineLines = 0xF807;

        /// <summary>Whether the chip is of the later kind, see <see cref="Vic2Base.IsLaterChip"/>.</summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>Address of the latest access.</summary>
        public ushort last_address;

        private VicMemoryFetch? _memoryFetcher;
        private VicMemoryFetch? _secondHalfFetcher;
        private VicMemoryFetch? _look;
        private VicMemoryFetch? _lookInSecondHalf;
        private VicCharacterRomTest? _characterRomTest;

        private ushort Fetch(ushort address)
        {
            last_address = address;
            if (_memoryFetcher is not null)
            {
                return _memoryFetcher(address);
            }
            return 0x00;
        }

        // A read in the second half of the cycle, which the VIC takes from the CPU.
        private ushort FetchInSecondHalf(ushort address)
        {
            last_address = address;
            return _secondHalfFetcher is null ? (ushort)0 : _secondHalfFetcher(address);
        }

        /// <summary>
        /// Reads one video-matrix byte at the address a c-access uses
        /// (|VM13..VM10|index|), for a debug read of the text screen. Changes no VIC state.
        /// </summary>
        /// <param name="index">The cell, 0 to 999 (row * 40 + column).</param>
        /// <returns>The screen code in that cell.</returns>
        public byte PeekVideoMatrix(int index)
        {
            ushort address = (ushort)((index & 0x3FF) | c_addr_or);
            return _lookInSecondHalf is null ? (byte)0 : (byte)_lookInSecondHalf(address);
        }

        /// <summary>Install the machine's memory-fetch callback.</summary>
        /// <param name="fetcher">Callback that reads the VIC's bank.</param>
        /// <param name="secondHalf">
        /// The same for reads in the second half of a cycle (c-accesses, first and third sprite bytes),
        /// when the machine shows other memory then; <see langword="null"/> when it does not.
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
            _look = look ?? fetcher;
            _lookInSecondHalf = lookInSecondHalf ?? secondHalf ?? fetcher;
            _memoryFetcher = fetcher;
            _secondHalfFetcher = secondHalf ?? fetcher;
        }

        /// <summary>Install the machine's test for the character ROM.</summary>
        /// <param name="test">Callback telling whether an address is in the character ROM.</param>
        public void SetCharacterRomTest(VicCharacterRomTest test)
        {
            _characterRomTest = test;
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
        /// The middle byte of a sprite line, read in the first half of a cycle: an s-access when
        /// the sprite's DMA is on, otherwise an i-access. Both put their byte in the sprite's data
        /// latch.
        /// </summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="su">Sprite unit holding the per-sprite state.</param>
        public void s_i_access(uint s_index, SpriteUnit su)
        {
            su.ShiftInDataByte(s_index, su.dma_enabled[s_index] ? (byte)Fetch(SpriteAddress(s_index, su)) : (byte)Fetch(IdleAddress));
        }

        /// <summary>
        /// The first or third byte of a sprite line, read in the second half of a cycle. That half
        /// belongs to the CPU until BA has been low for three cycles, and always when the sprite's
        /// DMA is off; the sprite then takes what is on the chip's data pins.
        /// </summary>
        /// <param name="s_index">Sprite index 0-7.</param>
        /// <param name="su">Sprite unit holding the per-sprite state.</param>
        /// <param name="busTaken">True when the VIC-II has the bus in the second half.</param>
        /// <param name="pins">The byte on the data pins when the CPU has the bus.</param>
        public void s_access(uint s_index, SpriteUnit su, bool busTaken, byte pins)
        {
            byte data = pins;
            if (su.dma_enabled[s_index])
            {
                if (busTaken)
                {
                    data = (byte)FetchInSecondHalf(SpriteAddress(s_index, su));
                }
                else
                {
                    su.CountDataByte(s_index);
                }
            }
            su.ShiftInDataByte(s_index, data);
        }

        // Address layout: |MP7..MP0|MC5..MC0|. Counts the byte.
        private static ushort SpriteAddress(uint s_index, SpriteUnit su)
        {
            ushort addr = (ushort)((su.p_data[s_index] << 6) | su.mc[s_index]);
            su.CountDataByte(s_index);
            return addr;
        }

        /// <summary>
        /// Perform a character-pointer (c) access on a Bad Line, storing the
        /// 12-bit result into the video-matrix line buffer at VMLI.
        /// </summary>
        /// <param name="rs">Raster unit (for the badline flag + VC).</param>
        /// <param name="vm">Video-matrix buffer.</param>
        /// <param name="busTaken">
        /// True when the VIC-II has the bus in the second half. In the first three cycles after BA
        /// went low the CPU still has it, and the access reads $FF ("vic-ii.txt" 3.14.6).
        /// </param>
        /// <param name="colourPins">Colour bits on D8-D11 when the CPU has the bus.</param>
        public void c_access(RasterUnit rs, VideoMatrix vm, bool busTaken, byte colourPins)
        {
            if (!rs.badline)
            {
                return;
            }
            if (!busTaken)
            {
                vm.line[vm.vmli] = (ushort)(((colourPins & 0x0F) << 8) | 0xFF);
                return;
            }
            // addr = |VM13|VM12|VM11|VM10|VC9..VC0|
            ushort addr = (ushort)(rs.vc | c_addr_or);
            vm.line[vm.vmli] = (ushort)(FetchInSecondHalf(addr) & 0x0FFF);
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
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        /// <param name="previous">The same register one cycle ago.</param>
        /// <param name="rs">Raster unit (display state, VC, RC).</param>
        /// <param name="vm">Video-matrix buffer.</param>
        /// <returns>The fetched graphics byte (or idle byte).</returns>
        /// <remarks>
        /// A BMM bit that goes off still counts for one more access, one that goes on counts at
        /// once. When such a change takes the access from RAM to the character ROM, the ROM gets
        /// its low eight address lines from the old mode: they were latched for the RAM's row
        /// address. Not in "vic-ii.txt"; other implementations agree, and the mode change
        /// programs of the C64 test collection check it.
        ///
        /// <para>An ECM bit that goes off also counts for one more access, but not for a character
        /// in RAM. Read off the pictures of the videomode, modesplit and vicii_timing programs.
        /// Real 6569 chips differ here: photos of a 6569R1 show no late access at all, those of a
        /// 6569R5 show it for bitmaps only.</para>
        ///
        /// <para>An idle line that becomes a Bad Line reads $38FF once, in place of $3FFF. The
        /// vsp-tester program of the collection found that address on four 6569 chips. It found $3807 on
        /// most 8565 chips, and $38D7 and $38FF on one each.</para>
        /// </remarks>
        public byte g_i_access(byte ctrl_1, byte previous, RasterUnit rs, VideoMatrix vm)
        {
            if (!rs.display_state)
            {
                if (rs.BadLineBegins(ctrl_1))
                {
                    return (byte)Fetch((ushort)(i_addr & (IsLaterChip ? LaterChipBadLineLines : NoScreenCodeLines)));
                }
                return i_access();
            }

            if (IsLaterChip)
            {
                // Both mode bits reach the address one access later, whether they go on or off. Read off the
                // 8565 pictures of the modesplit and videomode programs.
                ushort address = GraphicsAddress((previous & VicConstants.CTRL1_BMM) != 0, rs, vm, ModeLines(previous));
                CountCharacter(rs, vm);
                return (byte)Fetch(address);
            }

            bool bitmap = (ctrl_1 & VicConstants.CTRL1_BMM) != 0;
            bool bitmapBefore = (previous & VicConstants.CTRL1_BMM) != 0;
            ushort addr = GraphicsAddress(bitmap || bitmapBefore, rs, vm);
            if (bitmap != bitmapBefore && _characterRomTest != null)
            {
                ushort before = GraphicsAddress(bitmapBefore, rs, vm);
                ushort now = GraphicsAddress(bitmap, rs, vm);
                if (!_characterRomTest(before) && _characterRomTest(now))
                {
                    addr = (ushort)((before & 0x00FF) | (now & 0x3F00));
                }
            }

            if ((previous & ~ctrl_1 & VicConstants.CTRL1_ECM) != 0)
            {
                ushort masked = (ushort)(addr & EcmLines);
                if (bitmap || bitmapBefore || (_characterRomTest != null && _characterRomTest(masked)))
                {
                    addr = masked;
                }
            }

            CountCharacter(rs, vm);
            return (byte)Fetch(addr);
        }

        private static void CountCharacter(RasterUnit rs, VideoMatrix vm)
        {
            rs.vc = (ushort)((rs.vc + 1) & 0x3FF);     // VC is a 10-bit counter
            vm.vmli = (byte)((vm.vmli + 1) & 0x3F);    // VMLI is a 6-bit counter
        }

        private ushort GraphicsAddress(bool bitmap, RasterUnit rs, VideoMatrix vm) => GraphicsAddress(bitmap, rs, vm, g_addr_and);

        // The address lines ECM leaves free.
        private static ushort ModeLines(byte ctrl_1) => (ctrl_1 & VicConstants.CTRL1_ECM) != 0 ? EcmLines : (ushort)0x3FFF;

        private ushort GraphicsAddress(bool bitmap, RasterUnit rs, VideoMatrix vm, ushort lines)
        {
            if (bitmap)
            {
                // bitmap mode: addr=|CB13|VC9..VC0|RC2|RC1|RC0|
                return (ushort)(((rs.vc << 3) | rs.rc | (g_addr_or & (1 << 13))) & lines);
            }
            // text mode: addr=|CB13|CB12|CB11|D7..D0|RC2|RC1|RC0|
            return (ushort)((((vm.line[vm.vmli] & 0xFF) << 3) | rs.rc | g_addr_or) & lines);
        }

        /// <summary>A refresh (r) access: |111111|REF7..REF0| ("vic-ii.txt" 3.13).</summary>
        /// <param name="counter">The refresh counter.</param>
        public void r_access(byte counter)
        {
            last_address = (ushort)(0x3F00 | counter);
        }

        /// <summary>An idle access whose byte nothing uses; only the address lines change.</summary>
        public void UnusedAccess()
        {
            last_address = IdleAddress;
        }

        /// <summary>Reads a byte of video memory without counting as an access.</summary>
        /// <param name="address">14-bit VIC address within the selected bank.</param>
        /// <returns>The byte.</returns>
        public byte Peek(ushort address)
        {
            return _look is null ? (byte)0 : (byte)_look(address);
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
            i_addr = IdleAddress;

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
