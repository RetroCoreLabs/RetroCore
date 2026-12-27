//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 IO family - the single
    /// instruction RIOM (Read I/O Processor Memory, opcode octal 0177166 / hex 0xFE76). Part of the
    /// no-blind-spots coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md), category IO / corpus file
    /// <c>IO_riom.json</c> (1 variant, 216 cases).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in <c>IO_riom.json</c> was GENERATED from
    /// the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any
    /// bug shared by both cores. RIOM is the textbook trap for that blindness: the corpus seeds ALL
    /// status flags to 0, so a golden <c>st=0</c> cannot distinguish "flags UNAFFECTED" (the manual
    /// rule) from "flags CLEARED" (a bug). This file seeds the flags to NON-zero patterns and pins the
    /// manual-authoritative expectation - it hard-asserts the GROUND-TRUTH microword engine
    /// (<c>r.Micro</c>); the functional value is surfaced only in the failure message for triage.</para>
    ///
    /// <para><b>Manual ground truth (RIOM, ND-500 Reference Manual ND-05.009.4 section 16.23).</b>
    /// RIOM copies <c>count</c> halfwords from ND-100 (I/O processor) physical memory into an ND-500
    /// logical buffer, one halfword per microcoded loop pass (B30 microcode RIOM_2/RIOM_3, CS
    /// 012266-012272 / A30 011302-011306). Result / side-effects:
    /// <list type="bullet">
    /// <item>NO programmer-visible general register is modified by the transfer - the result lives in
    /// ND-500 buffer MEMORY, not in X/A/E. (Microcode scratch SC1/SC2/EA1/EA2/LC/DAC.DPA only.)</item>
    /// <item><b>Data status bits: Unaffected.</b> The manual states this verbatim (section 16.23),
    /// and the microcode confirms it: NO <c>ST,SAV*</c> / <c>ST,LOAD</c> / <c>K,*</c> field appears in
    /// ANY RIOM microcell (000745-011306). Every one of Z/C/S/O and K is PRESERVED, not cleared - the
    /// manual's rule 4040 ("unmentioned data-status bits are cleared") does NOT apply because 16.23
    /// explicitly declares them Unaffected. This holds on ALL paths, INCLUDING count == 0.</item>
    /// </list>
    /// Cross-checked against nd500x <c>docs/instruction-reference/IO.md</c> (microcode trace) and both
    /// C cores (<c>nd500x/src/cpu/instructions/IO/Riom.c</c> + RetroCore <c>Riom.cs</c>), which
    /// explicitly warn: "a previous implementation wrongly set Z when count == 0" - the exact bug this
    /// test guards against.</para>
    ///
    /// <para><b>Privilege (why these may hard-fail as a real gap).</b> RIOM is PRIVILEGED. The B30
    /// microcode ANDs MIC.STS with bit 1 and branches to ILLEG (octal 000200 - the IIC trap) when the
    /// privilege bit is clear (RIOM_0, CS 011271-011273). PIA lives in the macrostatus, re-derived from
    /// the Domain-Information-Table byte <c>pcb_pia</c> at PCB offset 0xC8 (nd5000-microcode skill). The
    /// oracle harness (<see cref="MacroInstructionOracle"/>) exposes NO way to seed the DIT/PCB, so the
    /// microword cannot be made privileged here and the routine takes the ILLEG path. That means the
    /// transfer + flag behaviour of RIOM is currently UN-EXERCISABLE through the oracle - a real
    /// coverage gap, recorded below as a HARD-FAIL (never a skip). The manual-derived expectations are
    /// kept so each test flips green the day PIA/DIT seeding is added to the oracle harness. (Ronny:
    /// failed tests are not to be given open/skipped.)</para>
    ///
    /// <para>Operand encoding lifted verbatim from the golden corpus (encoding only, NOT expected
    /// values): <c>H RIOM $0x100, B.100, 16</c> =
    /// <c>{0xFE,0x76, 0xCE,0x01,0x00, 0x59,0xC4, 0x00,0x00,0x00,0x10}</c> - op0 = ND-100 source word
    /// address 0x100 (immediate), op1 = ND-500 buffer B.0x100 (base-register B), op2 = halfword count.
    /// The count immediate (last 4 bytes) is varied here to drive the count == 0 vs count &gt; 0 edge.</para>
    /// </remarks>
    [TestFixture]
    public class IoManualCoverageTests
    {
        private const uint B = 0x2000;   // base register B for the B.0x100 destination buffer operand

        // Shared clear message for the recorded privilege/DIT coverage gap (see class remarks).
        private const string RiomGap =
            "RIOM (0xFE76) microword coverage gap: RIOM is PRIVILEGED (B30 CS 011271-011273 ANDs " +
            "MIC.STS bit 1 -> ILLEG on clear). The oracle harness cannot seed PIA / the DIT-PCB " +
            "(pcb_pia @0xC8), so the microword takes the IIC/ILLEG path and RIOM's transfer + " +
            "'Data status bits: Unaffected' (manual 16.23) cannot be exercised. Real gap, not a skip";

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>
        /// Run one RIOM through both engines from a seed that carries a DISTINCTIVE, NON-zero status
        /// pattern (and distinctive X/A/E) so the manual "Unaffected" rule can actually be tested.
        /// HARD-FAILS (red) - never skips - when the microword engine throws (unimplemented feature,
        /// or the StepOneMacroInstruction runaway guard on the ILLEG path). A coverage gap is a REAL
        /// defect that must stay visible as a failing test; the manual expectation is preserved so the
        /// test flips green the day the feature/privilege seeding is available.
        /// </summary>
        private static MacroInstructionOracle.Result RunRiomGuarded(byte[] code, MacroOracleState seed)
        {
            // RIOM is PRIVILEGED: the B30 microcode ANDs MIC.STS bit 1 and branches to ILLEG when clear
            // (RIOM_0, CS 011271-011273). Seed the macrostatus PIA bit on BOTH engines (the same
            // architectural precondition CONTEXT LOAD would derive from the DIT pcb_pia @0xC8 -
            // MacroOracleState.Pia / MmsUnit.PcbPiaOffset) so the routine passes its privilege gate and
            // actually runs, instead of parking at the IIC/ILLEG trap. [trap-context coverage 2026-07-30]
            seed.Pia = 1;
            try
            {
                return MacroInstructionOracle.RunBoth(code, seed, B, null, null);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{RiomGap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>
        /// Build a seed with a distinctive architectural fingerprint: all four status flags SET, and
        /// X/A/E loaded with recognisable non-zero values. RIOM must leave every one of these
        /// untouched (registers: no programmer-visible destination; flags: Unaffected).
        /// </summary>
        private static MacroOracleState DistinctiveSeed()
        {
            MacroOracleState s = new MacroOracleState
            {
                Zro = 1,
                Sgn = 1,
                Cry = 1,
                Ovfl = 1,
            };
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = 0x11111111u * (uint)(i + 1);
                s.A[i] = 0x0A0A0000u + (uint)(i + 1);
                s.E[i] = 0x0E0E0000u + (uint)(i + 1);
            }
            return s;
        }

        /// <summary>Hard-assert every architectural status flag is IDENTICAL to the seed (Unaffected).</summary>
        private static void AssertFlagsUnaffected(MacroInstructionOracle.Result r, MacroOracleState seed, string what)
        {
            Assert.That(r.Micro.Zro, Is.EqualTo(seed.Zro),
                $"{what}: Z must be UNAFFECTED per manual 16.23 (seed={seed.Zro}, func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(seed.Sgn),
                $"{what}: S must be UNAFFECTED per manual 16.23 (seed={seed.Sgn}, func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(seed.Cry),
                $"{what}: C must be UNAFFECTED per manual 16.23 (seed={seed.Cry}, func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(seed.Ovfl),
                $"{what}: O must be UNAFFECTED per manual 16.23 (seed={seed.Ovfl}, func={r.Functional.Ovfl})");
        }

        /// <summary>Hard-assert the X/A/E banks are IDENTICAL to the seed (no programmer-visible result).</summary>
        private static void AssertRegistersUnchanged(MacroInstructionOracle.Result r, MacroOracleState seed, string what)
        {
            for (int i = 0; i < 4; i++)
            {
                Assert.That(r.Micro.X[i], Is.EqualTo(seed.X[i]), $"{what}: X{i + 1} must be unchanged (RIOM writes memory, not registers)");
                Assert.That(r.Micro.A[i], Is.EqualTo(seed.A[i]), $"{what}: A{i + 1} must be unchanged");
                Assert.That(r.Micro.E[i], Is.EqualTo(seed.E[i]), $"{what}: E{i + 1} must be unchanged");
            }
        }

        // =========================================================================================
        // RIOM  {0xFE,0x76, 0xCE,0x01,0x00, 0x59,0xC4, 0x00,0x00,0x00,<count>}   section 16.23
        //   Data status bits: UNAFFECTED (all four polarities preserved). No register result.
        // =========================================================================================

        /// <summary>
        /// EDGE: count == 0 (empty transfer). The manual and BOTH C cores are explicit that RIOM must
        /// leave the status bits alone even here - "a previous implementation wrongly set Z when
        /// count == 0". Seeds Z=S=C=O=1 and asserts every one is still 1 (the functional core's
        /// documented Z bug would surface as Z != seed). Microcode basis: CS 012262 loads the count
        /// into LC and CS 012266 loops on LCDECR/COND,LCZ - a zero count simply transfers nothing and
        /// no ST,SAV* is ever issued.
        /// </summary>
        [Test]
        public void Riom_CountZero_LeavesAllStatusFlagsUnaffected()
        {
            byte[] op = { 0xFE, 0x76, 0xCE, 0x01, 0x00, 0x59, 0xC4, 0x00, 0x00, 0x00, 0x00 };
            MacroOracleState seed = DistinctiveSeed();
            MacroInstructionOracle.Result r = RunRiomGuarded(op, seed);
            AssertFlagsUnaffected(r, seed, "RIOM count=0");
            AssertRegistersUnchanged(r, seed, "RIOM count=0");
        }

        /// <summary>
        /// EDGE: count &gt; 0 (non-empty transfer, 16 halfwords - the corpus's own count). The transfer
        /// still writes NO status flag and NO programmer-visible register: the copied halfwords land in
        /// the ND-500 buffer memory only (microcode WRITE at CS 012272). Seeds Z=S=C=O=1 and asserts
        /// all preserved. (If the microword reaches the RD,POF/WRITE loop without a DIT/MMS set up it
        /// will trap/runaway - captured as the recorded RIOM gap, RED, by RunRiomGuarded.)
        /// </summary>
        [Test]
        public void Riom_NonZeroCount_LeavesAllStatusFlagsUnaffected()
        {
            byte[] op = { 0xFE, 0x76, 0xCE, 0x01, 0x00, 0x59, 0xC4, 0x00, 0x00, 0x00, 0x10 };
            MacroOracleState seed = DistinctiveSeed();
            MacroInstructionOracle.Result r = RunRiomGuarded(op, seed);
            AssertFlagsUnaffected(r, seed, "RIOM count=16");
            AssertRegistersUnchanged(r, seed, "RIOM count=16");
        }

        /// <summary>
        /// Opposite flag polarity: seed all four status bits CLEAR and assert they stay CLEAR. Together
        /// with the two SET-polarity cases above this pins BOTH polarities of every flag to the manual
        /// "Unaffected" value - closing the corpus blind spot where every golden seeds the flags to 0
        /// and therefore can never tell "preserved 0" from "cleared to 0".
        /// </summary>
        [Test]
        public void Riom_LeavesClearStatusFlagsClear()
        {
            byte[] op = { 0xFE, 0x76, 0xCE, 0x01, 0x00, 0x59, 0xC4, 0x00, 0x00, 0x00, 0x00 };
            MacroOracleState seed = new MacroOracleState { Zro = 0, Sgn = 0, Cry = 0, Ovfl = 0 };
            seed.X[0] = 0xDEADBEEFu;   // distinctive so a stray register write is still caught
            MacroInstructionOracle.Result r = RunRiomGuarded(op, seed);
            AssertFlagsUnaffected(r, seed, "RIOM clear-polarity");
            Assert.That(r.Micro.X[0], Is.EqualTo(0xDEADBEEFu), "RIOM clear-polarity: X1 must be unchanged");
        }
    }
}
