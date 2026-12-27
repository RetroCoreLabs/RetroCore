//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND500InterfaceLink.cs
// PURPOSE: The ND-100 <-> ND-500 interface CABLE (design doc section 2,
//          locked decision 1): couples one PCB 3022 (NDBusND500IF, ND-100
//          side) and one PCB 5015 CONTROL II (ND500ControlII, ND-500 side).
//          The cards never call each other directly - only through this
//          link - mirroring the physical cable and keeping each card
//          testable in isolation (inject a fake/loopback link).
//
// The physical cable carries (carve section 2, ND500-BUS-INTERFACE-
// REFERENCE.md): DBU 0-15 data pairs, TAG-IN code lines 0-4, and the
// discrete control lines UNLOCK / PWR.FAIL / MSTR.CLR.
// ============================================================================

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The interface cable between a 3022 (ND-100 side) and a 5015 CONTROL II
    /// (ND-500 side). Carries TAG-IN strobes with the DBU data value toward
    /// the 5015, TAG-OUT values toward the 3022, and the discrete lines.
    /// </summary>
    public sealed class ND500InterfaceLink
    {
        /// <summary>The ND-100 side card (PCB 3022).</summary>
        public NDBusND500IF? Nd3022;

        /// <summary>The ND-500 side card (PCB 5015 CONTROL II).</summary>
        public ND500ControlII? ControlII;

        /// <summary>
        /// TAG-IN strobe: ND-100 -> 5015 (carve 10.1). The 4-bit code selects
        /// which 5015 register the strobe clocks/enables; the DBU lines carry
        /// the 3022's DATAX value the register clocks in.
        /// </summary>
        public void TagInStrobe(int code, ushort dbuValue)
        {
            ControlII?.OnTagIn(code, dbuValue);
        }

        /// <summary>
        /// TAG-OUT: 5015 -> 3022 (carve 10.2), driven by the ND-500 microcode.
        /// The 3-bit code operates on the 3022's own registers (MAR / STATUS /
        /// CONTROL / DATA incl. the DMA codes 6/7).
        /// </summary>
        public void TagOut(ushort tagValue)
        {
            Nd3022?.OnND500WritesTag(tagValue);
        }

        /// <summary>
        /// MSTR.CLR discrete: ND-100 MCLR5 strobe -> 5015/CPU side (restarts
        /// the microprogram at control store address 0 on the real machine).
        /// </summary>
        public void MasterClear()
        {
            ControlII?.OnMasterClear();
        }
    }
}
