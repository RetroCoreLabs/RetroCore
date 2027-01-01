//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// "Good-enough" table-driven per-CPU instruction-cycle timing data.
//
// Authoritative design: docs/cycle-timing-good-enough.md. This is a
// table-driven cycle ESTIMATE, NOT a cycle-exact prefetch-queue model — see
// that doc for the honest accuracy statement. Cycle-EXACT (the BIU docs) is
// parked.
//
// NB: the 8088 uses the SAME timing table as the 8086; the 8088's 8-bit-bus
// penalty comes from its narrower bus (each 16-bit memory access is two byte
// transfers), modelled separately, NOT in the table.
//

using RetroCore.Common;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>TO BE WRITTEN: what this class holds.</summary>
    public static class CycleTables
    {
        // TO BE WRITTEN from Intel's manuals: the address cost of the 8086/8088/80186 and the 80286,
        // 32 entries, index mod * 8 + rm.
        public static readonly byte[] Ea8086 = new byte[32];
        public static readonly byte[] Ea286 = new byte[32];

        /// <summary>
        /// No effective-address cost, for the 80386 and 80486, whose manuals print the memory
        /// form of an instruction WHOLE, address calculation included.
        /// </summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986) 17.2.2.3: the count to the right of the
        /// slash "is used for a memory operand", with no separate address cost. i486
        /// Programmer's Reference Manual (1992) 26.2.2.3, p. 26-11, the same; its Appendix E
        /// (data sheet excerpt, assumptions 4, 5 and 8) adds one clock for an index register, for
        /// a displacement used with an immediate, and for a base register written by the
        /// previous instruction. Those three 486 clocks are not charged yet (BUGS.md "Intel x86,
        /// the run-time parts of a cycle count are not charged").
        /// </remarks>
        public static readonly byte[] EaNone = new byte[32];

        /// <summary>
        /// Resolve the effective-address cost table for a CPU level. 8086 /
        /// 8088 / 80186 use the classic <see cref="Ea8086"/> table; the 80286
        /// uses the near-free <see cref="Ea286"/> model; the 80386 and 80486 use
        /// <see cref="EaNone"/>, because their manuals count the memory form whole.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The EA cost table, indexed <c>[mod * 8 + rm]</c>.</returns>
        public static byte[] EaFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80286: return Ea286;
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return EaNone;
                default: return Ea8086;   // 8086 / 8088 / 80186
            }
        }

        /// <summary>
        /// The cost of a segment-override prefix for a CPU level.
        /// </summary>
        /// <remarks>
        /// 8086 to 80286: the Override slot of the per-level table, as before. 80386: 0; its
        /// manual's counts assume the instruction "has been prefetched and decoded and is ready
        /// for execution" (17.2.2.3) and give a prefix no clocks of its own. 80486: 0 here; its
        /// manual (Appendix G.8 and G.10) gives a prefix one decode clock that overlaps with an
        /// instruction before it taking more than one clock. <see cref="ExtraClocks486"/> charges
        /// that clock.
        /// </remarks>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The prefix cost in clocks.</returns>
        public static int OverrideCostFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;
                default: throw new System.NotImplementedException("to be written from Intel's manuals: clocks of a segment prefix, per processor");
            }
        }

        // ── Prefetch / instruction-fetch correction (the "floor") ────────
        //
        // The per-slot tables above are EU EXECUTION clocks, which assume the
        // instruction's bytes are already in the prefetch queue. Real silicon
        // also spends bus cycles FETCHING those bytes. We approximate that as a
        // cheap, pre-calculated cost added ONCE per instruction in
        // Cpu8086.ExecuteOne:  cost += PrefetchBase + codeBytes * PrefetchPerByte
        // (codeBytes = the instruction's length, taken from the IP delta — no
        // per-byte hot-path work). This is an APPROXIMATION, not a BIU: it does
        // not model the emergent queue overlap (a real running queue amortizes
        // most of this away), so the constants are tuned for a believable
        // average rather than the empty-queue single-step worst case. They are
        // INITIAL ESTIMATES — refine against the MooCycleAccuracy fixture.

        /// <summary>
        /// Per-CPU fixed instruction-fetch cost (cycles) added once per
        /// instruction — approximates the bus time to fetch / refill the queue
        /// independent of length. INITIAL ESTIMATE; tune against the corpus.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The fixed fetch-cost component in cycles.</returns>
        public static int PrefetchBaseFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel8088: return 4;    // 8-bit bus, 4-byte queue
                case CpuLevel.Intel80186: return 6;
                // 80286, 80386 and 80486: none. The 80286 manual (80286 and 80287 Programmer's
                // Reference Manual, 1987, 210498-005, chapter 8 "Clocks", p. 8-5/8-6) gives each
                // count whole; its only additions are one clock for base + index + displacement
                // (Ea286), two for a word at an odd address and one per wait state on a memory
                // read, and it says running code averages 5-10% above the counts "due to
                // instruction sequences that execute faster than they can be fetched". The 7
                // used before was tuned against SingleStepTests data (empty queue each time) and
                // made MINIX's floppy driver run at 16.4 clocks an instruction (2026-11-09).
                case CpuLevel.Intel80286:
                // The 80386 and 80486 manuals also count an instruction as already fetched
                // (80386 PRM 17.2.2.3: "prefetched and decoded and is ready for execution";
                // i486 PRM 26.2.2.3: instruction accesses hit in the cache). The 15 used before
                // was tuned against the SingleStepTests data, where every instruction starts
                // with an empty prefetch queue, and charged running code about 20 clocks an
                // instruction too many (measured 2026-11-09 in MINIX's floppy driver).
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;
                default: return 8;                    // 8086 (16-bit bus, 6-byte queue)
            }
        }

        /// <summary>
        /// Per-CPU per-instruction-byte fetch cost (cycles) — the bus time to
        /// fetch each byte of the instruction. The 8088's 8-bit bus pays the
        /// most per byte; the 80286+ 2-clock bus the least. INITIAL ESTIMATE;
        /// tune against the corpus.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The per-byte fetch-cost component in cycles.</returns>
        public static int PrefetchPerByteFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel8088: return 4;    // one byte per ~4-clock bus cycle
                case CpuLevel.Intel80286:
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;   // none: see PrefetchBaseFor
                default: return 2;                    // 8086 / 80186 (16-bit)
            }
        }

        // ── 0x0F two-byte opcode EU table (80386+) ───────────────────────
        //
        // Direct per-(second-byte) EU cycle values for the 0x0F escape opcodes,
        // DERIVED from the SingleStepTests/80386 corpus (mean captured total
        // minus the model's fetch floor — see the MooCycleAccuracy386 report's
        // "derived EU" column). These bypass the slot enum (the 386-only 0F
        // operations — IMUL/BSF/BSR/SHLD/SHRD/BT-group/MOVZX/MOVSX/SETcc/
        // Jcc-near/LSS-LFS-LGS — don't map onto the 8086 slots). The
        // per-instruction fetch floor (and EA cost for memory forms) is added on
        // top in ExecuteOne. 0 = not wired (falls back to DefaultEuCycles).
        // VALUES ARE CORPUS-DERIVED ESTIMATES (some 0F ops are data-dependent —
        // IMUL/BSF/BSR — so a fixed figure is a mid-estimate); refine against
        // the report.

        /// <summary>
        /// Resolve the 0x0F two-byte EU table for a CPU level — populated for
        /// the 80386 / 80486 (which add the arithmetic 0F instructions),
        /// all-zero otherwise.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>A 256-entry second-byte → EU-cycles table (0 = unwired).</returns>
        public static byte[] SecondaryEuFor(CpuLevel level)
        {
            byte[] t = new byte[256];
            if (level < CpuLevel.Intel80386)
            {
                return t;   // pre-386 0F opcodes are system instructions, unwired here
            }

            // Jcc near (0F80-0F8F) — branch; ~not-taken base (taken adds later).
            for (int op = 0x80; op <= 0x8F; op++) t[op] = 2;
            // SETcc (0F90-0F9F).
            for (int op = 0x90; op <= 0x9F; op++) t[op] = 3;

            t[0xA0] = 3; t[0xA8] = 3;     // PUSH FS / PUSH GS
            t[0xA1] = 5; t[0xA9] = 5;     // POP FS / POP GS
            t[0xA3] = 6;                  // BT
            t[0xAB] = 6;                  // BTS
            t[0xB3] = 6;                  // BTR
            t[0xBB] = 6;                  // BTC
            t[0xBA] = 6;                  // Group 8 — BT/BTS/BTR/BTC r/m,imm8
            t[0xA4] = 8; t[0xA5] = 8;     // SHLD imm8 / SHLD CL
            t[0xAC] = 8; t[0xAD] = 8;     // SHRD imm8 / SHRD CL
            t[0xAF] = 22;                 // IMUL r,r/m (data-dependent — mid-estimate)
            t[0xB2] = 7; t[0xB4] = 7; t[0xB5] = 7;   // LSS / LFS / LGS
            t[0xB6] = 4; t[0xB7] = 4;     // MOVZX r,r/m8 / r/m16
            t[0xBE] = 4; t[0xBF] = 4;     // MOVSX r,r/m8 / r/m16
            t[0xBC] = 14; t[0xBD] = 14;   // BSF / BSR (data-dependent — mid-estimate)
            return t;
        }

    }
}
