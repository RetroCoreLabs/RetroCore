//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Silicon variant selector for the 6502 family. The concrete <c>CpuMOS6502</c>
    /// reads this once at construction time and routes dispatch to the variant-specific
    /// 256-entry table — so the execute loop itself pays zero per-instruction cost for
    /// variant differentiation.
    ///
    /// <para>The legacy <c>Emulated.HW\MOS\CPU\MOS6502</c> implementation only ever shipped
    /// the NMOS variant (with the full illegal-opcode set gated behind
    /// <c>#if _implement_undocumented_instructions_</c>). The new NuGet port brings CMOS
    /// 65C02 support alongside it and reserves a slot for the WDC 65C816, which is left
    /// unimplemented for now per the port plan.</para>
    /// </summary>
    public enum CpuLevel6502
    {
        /// <summary>
        /// MOS Technology 6502 — the original NMOS part (1975). Runs the documented 151
        /// legal opcodes plus the 81 undocumented / illegal opcodes preserved from the
        /// legacy implementation (SLO, RLA, SRE, RRA, SAX, LAX, DCP, ISC, ANC, ALR, ARR,
        /// ANE, LXA, LAS, SHA, SHX, SHY, TAS, SBX, JAM, and the multi-byte NOPs).
        /// </summary>
        NMOS = 0,

        /// <summary>
        /// WDC / Rockwell / GTE 65C02 — CMOS redesign (1983). Adds STZ, PHX / PHY / PLX /
        /// PLY, BRA, TRB / TSB, the bit-manipulation block (RMBx / SMBx / BBRx / BBSx),
        /// WAI and STP, plus a handful of new indirect addressing modes. All NMOS
        /// undocumented opcodes execute as NOPs on this variant.
        /// </summary>
        CMOS_65C02 = 1,

        // WDC 65C816 (native 16-bit accumulator/index registers, 24-bit addressing,
        // bank registers, emulation vs native mode, block-move instructions) is reserved
        // for a later package revision and is NOT implemented in this drop. Deferred at
        // the user's request ("todo for later when we have need").
    }
}
