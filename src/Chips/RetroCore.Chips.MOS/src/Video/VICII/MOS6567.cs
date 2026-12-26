//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The NTSC-M VIC-II (MOS 6567R8 / 8562 / 8564): 65 cycles per line, 263
    /// raster lines, ≈59.83 Hz. Used by the NTSC Commodore 64 and the 40-column
    /// path of the NTSC Commodore 128.
    /// </summary>
    /// <remarks>
    /// Shares the cycle-accurate engine in <see cref="Vic2Base"/> with the PAL
    /// <see cref="MOS6569"/>; only the timing differs. The two extra cycles per
    /// line (65 vs 63) are right-border idle cycles inserted after the 40-column
    /// display window, exactly as the "g g g i i i i 0" idle tail in the MOS
    /// 6567/6569 application note §3.6.3 timing diagrams. The chip is clocked at
    /// the NTSC 6567R8 φ0 dot-clock of 1022727 Hz.
    ///
    /// The NTSC parameterisation (65 cycles, 263 lines) is taken directly from the
    /// application-note dimension table; the per-cycle sprite/graphics accesses
    /// reuse the validated PAL sequence with the documented idle insertion.
    /// </remarks>
    [Chip(1022727,
        Name = "MOS 6567 VIC-II",
        Description = "Video Interface Chip II (VIC-II) — NTSC-M, 320x200, 8 sprites, raster IRQ",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6567R8",
        Year = 1982)]
    [ChipRegisterMap(typeof(VReg))]
    public sealed class MOS6567 : Vic2Base
    {
        /// <summary>
        /// Construct an NTSC VIC-II mapped at <paramref name="startAddress"/>
        /// (typically <c>$D000</c> on the C64).
        /// </summary>
        /// <param name="startAddress">Base address of the register block.</param>
        /// <param name="name">Diagnostic name.</param>
        public MOS6567(uint startAddress = 0xD000, string name = "MOS6567")
            : base(startAddress, VicTiming.Ntsc(), name)
        {
        }
    }
}
