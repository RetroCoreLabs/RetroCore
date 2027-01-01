//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// What the instruction loop adds to the clock counts written on the instruction handlers
// (CyclesAttribute). It is an ESTIMATE, not a model of the prefetch queue.
//
// NB: the 8088 uses the SAME counts as the 8086; the 8088's 8-bit-bus
// penalty comes from its narrower bus (each 16-bit memory access is two byte
// transfers), modelled separately, NOT in the counts.
//

using RetroCore.Common;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// The clocks the instruction loop adds to the count on an instruction handler's
    /// <see cref="CyclesAttribute"/> label, per processor: the address of a memory operand, a
    /// segment prefix, and fetching the instruction.
    /// </summary>
    /// <remarks>
    /// The instruction counts themselves are not here; each one stands on its handler, with the
    /// manual page it was read from.
    /// </remarks>
    public static class CycleTables
    {
        /// <summary>
        /// The clocks the 8086 and 8088 take to work out the address of a memory operand, indexed
        /// <c>[mod * 8 + rm]</c>; 0 for a register (mod 3).
        /// </summary>
        /// <remarks>
        /// 8086 Family User's Manual (9800722-03, Oct 1979), Table 2-20 page 2-51, where the
        /// instruction counts are printed as "9+EA": displacement only 6; base or index only 5;
        /// displacement with base or index 9; base with index 7 (BP+DI, BX+SI) or 8 (BP+SI, BX+DI);
        /// displacement with base and index 11 (BP+DI, BX+SI) or 12 (BP+SI, BX+DI). The iAPX
        /// 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-41 prints the same table.
        /// </remarks>
        public static readonly byte[] Ea8086 =
        {
            // rm: BX+SI, BX+DI, BP+SI, BP+DI, SI, DI, BP (mod 0: displacement only), BX
            7, 8, 8, 7, 5, 5, 6, 5,           // mod 0: no displacement
            11, 12, 12, 11, 9, 9, 9, 9,       // mod 1: 8-bit displacement
            11, 12, 12, 11, 9, 9, 9, 9,       // mod 2: 16-bit displacement
            0, 0, 0, 0, 0, 0, 0, 0,           // mod 3: register
        };

        /// <summary>
        /// The clocks the 80286 adds for the address of a memory operand, indexed
        /// <c>[mod * 8 + rm]</c>: one when base, index and displacement are all used, otherwise
        /// none.
        /// </summary>
        /// <remarks>
        /// 80286 and 80287 Programmer's Reference Manual (210498-005, 1987), chapter 8 "Clocks",
        /// page 8-6.
        /// </remarks>
        public static readonly byte[] Ea286 =
        {
            0, 0, 0, 0, 0, 0, 0, 0,           // mod 0: no displacement with a base and an index
            1, 1, 1, 1, 0, 0, 0, 0,           // mod 1: rm 0-3 are base + index
            1, 1, 1, 1, 0, 0, 0, 0,           // mod 2
            0, 0, 0, 0, 0, 0, 0, 0,           // mod 3: register
        };

        /// <summary>
        /// No effective-address cost, for the 80186, 80386 and 80486, whose manuals print the memory
        /// form of an instruction WHOLE, address calculation included.
        /// </summary>
        /// <remarks>
        /// 80186: the iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) heads its address
        /// table "8086,88 ONLY" (page 3-41) and says the 80186 works the address out in hardware; the
        /// iAPX 186 data sheet (210451-002, Dec 1982, pages 48 to 52) prints memory forms as one
        /// number with no "+EA". 80386 Programmer's Reference Manual (1986) 17.2.2.3: the count to
        /// the right of the slash "is used for a memory operand", with no separate address cost. i486
        /// Programmer's Reference Manual (1992) 26.2.2.3, p. 26-11, the same; its Appendix E (data
        /// sheet excerpt, assumptions 4, 5 and 8) adds one clock for an index register, for a
        /// displacement used with an immediate, and for a base register written by the previous
        /// instruction. Those three 486 clocks are not charged yet (BUGS.md "Intel x86, the run-time
        /// parts of a cycle count are not charged").
        /// </remarks>
        public static readonly byte[] EaNone = new byte[32];

        /// <summary>
        /// Resolve the effective-address cost table for a CPU level. The 8086 and
        /// 8088 use <see cref="Ea8086"/>; the 80286 uses <see cref="Ea286"/>; the
        /// 80186, 80386 and 80486 use <see cref="EaNone"/>, because their manuals count the memory form whole.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The EA cost table, indexed <c>[mod * 8 + rm]</c>.</returns>
        public static byte[] EaFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80286: return Ea286;
                case CpuLevel.Intel80186:
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return EaNone;
                default: return Ea8086;   // 8086 / 8088
            }
        }

        /// <summary>
        /// The cost of a segment-override prefix for a CPU level.
        /// </summary>
        /// <remarks>
        /// 8086 and 8088: 2 (8086 Family User's Manual, 9800722-03, Oct 1979, page 2-51 note and
        /// page 2-65 SEGMENT). 80186: 2 (iAPX 186 data sheet, 210451-002, Dec 1982, page 48).
        /// 80286: 0 (80286 data sheet in the iAPX 286 Programmer's Reference Manual, 210498-001,
        /// 1983, page C-49, "Segment Override Prefix", 0 in both modes). 80386: 0; its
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
                case CpuLevel.Intel80286:
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;
                default: return 2;   // 8086 / 8088 / 80186
            }
        }

        // ── Prefetch / instruction-fetch correction (the "floor") ────────
        //
        // The counts on the handlers are EXECUTION clocks, which assume the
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
        // "derived EU" column), for IMUL/BSF/BSR/SHLD/SHRD/BT-group/MOVZX/
        // MOVSX/SETcc/Jcc-near/LSS-LFS-LGS. The per-instruction fetch floor (and EA cost for memory forms) is added on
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
