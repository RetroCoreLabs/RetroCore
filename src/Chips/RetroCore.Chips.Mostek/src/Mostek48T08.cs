//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Mostek
{
    /// <summary>
    /// Mostek MK48T08 Timekeeper — 8 KB battery-backed NVRAM + BCD time-of-day
    /// clock. Same clock-register layout as <see cref="Mostek48T02"/> but with
    /// 8192 bytes of NVRAM instead of 2048; the clock window sits at
    /// offsets <c>0x1FF8..0x1FFF</c>.
    /// </summary>
    /// <remarks>
    /// Used on Sun-4m (SS5, SS10, SS20, LX, Classic) at physical address
    /// <c>0x71200000</c>. The extra 6 KB of NVRAM hosts PROM's EEPROM
    /// partition (hostname, boot args, netmask, MAC mirror, console
    /// settings) — none of that addressing collides with the IDPROM blob
    /// at offsets 0..31.
    ///
    /// Inheritance, not parameterisation, because:
    /// <list type="bullet">
    ///   <item><description>Host UIs / device catalogues reflect over the <c>[Chip]</c> attribute, so each part number needs its own attribute decoration.</description></item>
    ///   <item><description>Future variant-specific behaviour (e.g. MK48T08 watchdog timer) can override behaviour cleanly.</description></item>
    ///   <item><description>The shared logic in <see cref="Mostek48T02"/> already accepts the 8 KB size as a constructor parameter — the subclass adds no per-byte cost.</description></item>
    /// </list>
    /// </remarks>
    [Chip(0,
        Name = "MK48T08",
        Description = "Timekeeper — 8KB battery-backed NVRAM + BCD time-of-day clock",
        Manufacturer = "Mostek",
        PartNumber = "MK48T08",
        Year = 1990)]
    // [ChipRegisterMap] is Inherited=false, so the parent's BaseOffset=0x7F8
    // does NOT carry over. Each variant pins its own clock window: 0x1FF8 on
    // the 8KB MK48T08 (NVRAM 0..0x1FF7, clock 0x1FF8..0x1FFF).
    [ChipRegisterMap(typeof(Mostek48TxxClockRegister), BaseOffset = 0x1FF8)]
    public sealed class Mostek48T08 : Mostek48T02
    {
        /// <summary>Total NVRAM size for the MK48T08 part.</summary>
        public const int NvramSize8K = 8192;

        /// <summary>
        /// Create an MK48T08 at the given physical base address.
        /// </summary>
        /// <param name="startAddress">Physical base for the <see cref="RetroCore.Abstractions.Chips.IMemoryDevice"/> bus attach (Sun-4m canonical: <c>0x71200000</c>).</param>
        public Mostek48T08(uint startAddress = 0)
            : base(nvramSize: NvramSize8K, startAddress: startAddress)
        {
            Name = "MK48T08";
        }
    }
}
