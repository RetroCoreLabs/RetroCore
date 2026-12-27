//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using Cell = RetroCore.CPU.Microcode.ND5000UC.Tests.MacroInstructionOracle.MemCell;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 BRANCH family
    /// (GO / JUMPG / JUMPS, the twelve IF &lt;rel&gt; GO conditional jumps, IF K GO, IF -ST GO,
    /// and the LOOPI / LOOPD / LOOP loop-control instructions). Part of the no-blind-spots
    /// coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED
    /// from the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by
    /// construction to any bug shared by both cores. Worse for BRANCH: the corpus NEVER seeds the
    /// status flags (every case starts with Z=S=C=O=0), so each conditional jump is exercised in
    /// exactly ONE polarity. These tests SEED the flags and drive BOTH polarities of every tested
    /// condition.</para>
    ///
    /// <para><b>ENCODING (corrected 2026-07-30 - verified against the corpus + the proven
    /// <see cref="MacroOracleBranchTests"/>).</b> A relative jump's displacement is a
    /// <b>SIGN-EXTENDED INLINE displacement whose WIDTH is chosen by the opcode</b> (BY = 1 byte,
    /// H = 2 bytes, W = 4 bytes) - it is NOT a general operand. e.g. <c>GO:B +5</c> = <c>0xC0 05</c>
    /// and <c>IF = GO:B +5</c> = <c>0xC4 05</c>. Proof: the corpus "go +4" case has bytes
    /// <c>C0 C4 00 00 00 04</c> and its recorded final PC is <c>4096-60</c> - i.e. both engines read
    /// the single inline byte <c>0xC4</c> (= -60) as the displacement and ignored the trailing
    /// <c>00 00 00 04</c>. The earlier revision of this file wrongly inserted a <c>0xC4</c> 4-byte
    /// operand selector after each opcode, which the engine read as displacement <c>-60</c> and
    /// branched to <c>0x4FC4</c> (undefined memory) - the "no dispatch entry" failures. FIXED here.
    /// JUMPG/JUMPS are ABSOLUTE and DO take a real operand (the target address) - kept as a 0xC4
    /// 4-byte immediate (corpus JUMPG bytes <c>B4 C4 00 00 10 00</c>).</para>
    ///
    /// <para><b>How a branch outcome is asserted.</b> <see cref="MacroInstructionOracle"/> forces
    /// the start P to <c>Program</c> on both engines and the microword step boundary leaves the
    /// microword P exactly one instruction-fetch (a seeded 1-byte NOOP) AHEAD of the functional PC.
    /// So <c>micro.P == functional.P + 1</c> and the TAKEN target lands at <c>Program+disp</c>
    /// (micro.P = Program+disp+1) while a NOT-taken jump falls through past the 2-byte branch
    /// (micro.P = Program+2+1). We seed a NOOP at the taken target so the boundary fetch reads a
    /// defined byte. The tests hard-assert the GROUND-TRUTH microword P per the MANUAL condition;
    /// the functional value is surfaced in the failure message for triage.</para>
    ///
    /// <para><b>ST1 status-flag layout (nd5000-microcode skill / NDIX trap.h):</b> Z=bit5,
    /// C=bit6, S=bit7, O=bit9. <see cref="MacroOracleState"/> normalises each to 0/1.</para>
    /// </remarks>
    [TestFixture]
    public class BranchManualCoverageTests
    {
        private const uint Program = MacroInstructionOracle.Program;   // 0x5000

        // A small positive byte displacement for the BY-form relative jumps. Target = Program+Disp.
        private const byte Disp = 6;

        // Expected microword P for the two branch outcomes (one prefetched-NOOP byte ahead of the
        // functional PC). A 2-byte BY branch: TAKEN -> Program+Disp ; NOT taken -> Program+2.
        private const uint TakenP = Program + Disp + 1;
        private const uint FallThroughP = Program + 2 + 1;

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>A fresh architectural seed with the four main-status flags preset (0/1).</summary>
        private static MacroOracleState Flags(int z, int s, int c, int o)
        {
            return new MacroOracleState { Zro = z, Sgn = s, Cry = c, Ovfl = o };
        }

        /// <summary>NOOP (0x03) seeded at the taken target so the boundary fetch reads a defined byte.</summary>
        private static Cell[] NoopAtTarget(byte disp) => new[] { new Cell(Program + disp, 1, 0x03) };

        /// <summary>Run a BY-form relative jump: <c>{opcode, disp}</c> with a 1-byte inline signed
        /// displacement, NOOP seeded at the taken target.</summary>
        private static MacroInstructionOracle.Result RunBy(byte opcode, MacroOracleState seed, byte disp)
        {
            return MacroInstructionOracle.RunBoth(new byte[] { opcode, disp }, seed, 0, NoopAtTarget(disp), null);
        }

        /// <summary>Assert the four main-status flags are UNCHANGED vs the seed (manual 13.3:
        /// "Data status bits: Unaffected" for every jump).</summary>
        private static void AssertFlagsUnaffected(MacroInstructionOracle.Result r, MacroOracleState seed, string what)
        {
            Assert.That(r.Micro.Zro, Is.EqualTo(seed.Zro), $"{what}: Z must be unaffected (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(seed.Sgn), $"{what}: S must be unaffected (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(seed.Cry), $"{what}: C must be unaffected (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(seed.Ovfl), $"{what}: O must be unaffected (func={r.Functional.Ovfl})");
        }

        /// <summary>
        /// The shared conditional-jump assertion: prove the jump is TAKEN under
        /// <paramref name="takenSeed"/> (micro.P reaches the target) and NOT taken under
        /// <paramref name="notSeed"/> (micro.P falls through), and that neither run touches the
        /// flags. This exercises BOTH polarities of the tested condition against the microword
        /// ground truth per the MANUAL condition.
        /// </summary>
        private static void AssertConditional(byte opcode, MacroOracleState takenSeed,
            MacroOracleState notSeed, string what)
        {
            MacroInstructionOracle.Result rt = RunBy(opcode, takenSeed, Disp);
            Assert.That(rt.Micro.P, Is.EqualTo(TakenP),
                $"{what}: must be TAKEN (target Program+{Disp}) under the taken seed (func.P={rt.Functional.P:X})");
            AssertFlagsUnaffected(rt, takenSeed, what + " [taken]");

            MacroInstructionOracle.Result rn = RunBy(opcode, notSeed, Disp);
            Assert.That(rn.Micro.P, Is.EqualTo(FallThroughP),
                $"{what}: must FALL THROUGH under the not-taken seed (func.P={rn.Functional.P:X})");
            AssertFlagsUnaffected(rn, notSeed, what + " [not-taken]");
        }

        // =========================================================================================
        // GO - unconditional relative jump (0xC0 BY). P <- addr(instr) + signextend(disp). Flags UNCHANGED.
        // =========================================================================================

        [Test]
        public void Go_UnconditionalTarget_TracksDisplacement()
        {
            MacroOracleState seed = Flags(1, 1, 1, 1);   // arbitrary non-zero flags to prove "unaffected"
            MacroInstructionOracle.Result r = RunBy(0xC0, seed, Disp);
            Assert.That(r.Micro.P, Is.EqualTo(TakenP), $"GO: target = addr + displacement (func.P={r.Functional.P:X})");
            AssertFlagsUnaffected(r, seed, "GO flags");
        }

        // =========================================================================================
        // JUMPG - unconditional ABSOLUTE jump (0xB4). P <- operand value (absolute). Flags UNCHANGED.
        //   The absolute target IS a real operand (0xC4 4-byte immediate), unlike the relative jumps.
        // =========================================================================================

        // JUMPG jumps to memory[EA] - the WORD stored at the operand's effective address - NOT to the
        // EA itself. It is a computed/INDIRECT jump through a jump table. PROVEN 2026-08-21 by the real
        // SWAPPER-K01: at P=0x08008366 it runs `JUMPG 0x08026198(I1)` (mode 0xE0, absolute post-indexed)
        // where 0x08026198 is a DSEG jump TABLE of code pointers; EA=0x080261AC and memory[0x080261AC]
        // =0x0800836C (a valid swapper code address). Confirmed by the functional CpuND500
        // Instructions/BRANCH/Jumpg.cs (`P := ReadOperandValue = MEM[EA]`), the Reference Manual Ch 13.2,
        // and the real microcode `000542 JUMPG: ... READ ADACT` (it reads memory). The prior revision of
        // this test asserted jump-to-EA (seeded a NOOP AT the EA) - that matched a 2026-07-30 microword
        // special-case (ResolveOrOperand returned OcaEa for JUMPG/JUMPS) which was WRONG and broke the
        // swapper's jump-table dispatch (it jumped to the table SLOT, data, -> P=0). Removed; JUMPG now
        // delivers the read value like every other ORA,OP operand. This test seeds the table slot -> the
        // target and the NOOP at the target, and asserts the indirect landing.
        [Test]
        public void Jumpg_AbsoluteTarget_TracksOperand()
        {
            MacroOracleState seed = Flags(0, 1, 0, 1);
            uint slot = Program + 0x40;     // a data slot holding the jump-table entry (the code target)
            uint target = Program + Disp;   // where we seed the NOOP the boundary fetch lands on
            byte[] code =
            {
                0xB4, 0xC4,                 // JUMPG absolute:W <slot>
                (byte)(slot >> 24), (byte)(slot >> 16), (byte)(slot >> 8), (byte)slot,
            };
            Cell[] mem =
            {
                new Cell(slot, 4, target),  // jump-table entry: memory[slot] = the code target
                new Cell(target, 1, 0x03),  // NOOP at the target so the boundary fetch reads a defined byte
            };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, 0, mem, null);
            Assert.That(r.Micro.P, Is.EqualTo(target + 1),
                $"JUMPG: P = memory[EA] = the jump-table code target (func.P={r.Functional.P:X})");
            AssertFlagsUnaffected(r, seed, "JUMPG flags");
        }

        // =========================================================================================
        // JUMPS - "call supervisor" ('87 extension, 0xB9). Manual 16.34: save P/B to context,
        //   P <- operand, W1 <- cpuno, enter SOLO mode. Only the ABSOLUTE-TARGET part (P <- operand)
        //   is observable through the bare-harness oracle; the context save / W1 / SOLO effects are
        //   NOT checked here (no valid PCB). RECORDED DISCREPANCY: nd500x's committed Jumps.c models
        //   JUMPS as a plain JUMPG (omits W1/context/SOLO) - see docs BRANCH.md.
        // =========================================================================================

        // JUMPS shares the JUMPG operand delivery (both go through ResolveOrOperand ORA,OP), so it is
        // likewise an INDIRECT jump to memory[EA], not the EA. Same fix + jump-table setup as JUMPG.
        [Test]
        public void Jumps_AbsoluteTarget_TracksOperand()
        {
            MacroOracleState seed = Flags(0, 0, 0, 0);
            uint slot = Program + 0x40;     // jump-table entry
            uint target = Program + Disp;
            byte[] code =
            {
                0xB9, 0xC4,                 // JUMPS absolute:W <slot>
                (byte)(slot >> 24), (byte)(slot >> 16), (byte)(slot >> 8), (byte)slot,
            };
            Cell[] mem =
            {
                new Cell(slot, 4, target),  // memory[slot] = the code target
                new Cell(target, 1, 0x03),  // NOOP at the target
            };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, 0, mem, null);
            Assert.That(r.Micro.P, Is.EqualTo(target + 1),
                $"JUMPS: P = memory[EA] = the jump-table code target (manual 16.34 step 3) (func.P={r.Functional.P:X})");
        }

        // =========================================================================================
        // Signed conditional relative jumps (BY form). Both polarities driven.
        //   IF =  GO 0xC4 : taken Z=1
        //   IF <> GO 0xC6 : taken Z=0
        //   IF >  GO 0xC8 : taken S=0 AND Z=0
        //   IF <  GO 0xCA : taken S=1
        //   IF >= GO 0xCC : taken S=0
        //   IF <= GO 0xCE : taken S=1 OR Z=1
        // =========================================================================================

        [Test]
        public void IfEqualGo_BothPolarities()   // 0xC4
        {
            AssertConditional(0xC4, takenSeed: Flags(1, 0, 1, 1), notSeed: Flags(0, 1, 0, 0), what: "IF = GO (Z)");
        }

        [Test]
        public void IfNotEqualGo_BothPolarities()   // 0xC6
        {
            AssertConditional(0xC6, takenSeed: Flags(0, 1, 0, 0), notSeed: Flags(1, 0, 1, 1), what: "IF <> GO (Z=0)");
        }

        [Test]
        public void IfGreaterGo_BothPolarities()   // 0xC8  (S=0 AND Z=0)
        {
            // Signed > concerns only S and Z; C/O are outside the instruction's domain (left 0).
            AssertConditional(0xC8, takenSeed: Flags(0, 0, 0, 0), notSeed: Flags(0, 1, 0, 0), what: "IF > GO (S=0&Z=0)");
            // Extra not-taken polarity: Z=1 alone must also block IF > GO.
            MacroInstructionOracle.Result rz = RunBy(0xC8, Flags(1, 0, 0, 0), Disp);
            Assert.That(rz.Micro.P, Is.EqualTo(FallThroughP), "IF > GO: Z=1 must block the jump (S OR Z, false polarity)");
        }

        [Test]
        public void IfLessGo_BothPolarities()   // 0xCA
        {
            AssertConditional(0xCA, takenSeed: Flags(0, 1, 0, 0), notSeed: Flags(0, 0, 1, 1), what: "IF < GO (S=1)");
        }

        [Test]
        public void IfGreaterEqualGo_BothPolarities()   // 0xCC
        {
            AssertConditional(0xCC, takenSeed: Flags(0, 0, 0, 0), notSeed: Flags(0, 1, 0, 0), what: "IF >= GO (S=0)");
        }

        [Test]
        public void IfLessEqualGo_BothPolarities()   // 0xCE  (S=1 OR Z=1)
        {
            // Signed <= concerns only S and Z; C/O are outside the instruction's domain (left 0).
            AssertConditional(0xCE, takenSeed: Flags(0, 1, 0, 0), notSeed: Flags(0, 0, 0, 0), what: "IF <= GO (S=1|Z=1)");
            // Extra taken polarity: Z=1 alone must also TAKE IF <= GO.
            MacroInstructionOracle.Result rz = RunBy(0xCE, Flags(1, 0, 0, 0), Disp);
            Assert.That(rz.Micro.P, Is.EqualTo(TakenP), "IF <= GO: Z=1 must take the jump (S OR Z, true polarity)");
        }

        // =========================================================================================
        // Unsigned (carry-based) conditional relative jumps (BY form).
        //   IF >> GO  0xD4 : taken C=1 AND Z=0
        //   IF C  GO  0xD6 : taken C=1
        //   IF << GO  0xD8 : taken C=0
        //   IF <=uGO  0xDA : taken C=0 OR Z=1
        // =========================================================================================

        [Test]
        public void IfUnsignedGreaterGo_BothPolarities()   // 0xD4  (C=1 AND Z=0)
        {
            AssertConditional(0xD4, takenSeed: Flags(0, 0, 1, 0), notSeed: Flags(0, 0, 0, 0), what: "IF >> GO (C=1&Z=0)");
            // Z=1 must block even with C=1 (C AND NOT Z).
            MacroInstructionOracle.Result rz = RunBy(0xD4, Flags(1, 0, 1, 0), Disp);
            Assert.That(rz.Micro.P, Is.EqualTo(FallThroughP), "IF >> GO: Z=1 must block the jump (C AND NOT Z)");
        }

        [Test]
        public void IfUnsignedGreaterEqualGo_BothPolarities()   // 0xD6  (C=1)
        {
            AssertConditional(0xD6, takenSeed: Flags(0, 0, 1, 0), notSeed: Flags(0, 0, 0, 0), what: "IF C GO / >=u (C=1)");
        }

        [Test]
        public void IfUnsignedLessGo_BothPolarities()   // 0xD8  (C=0)
        {
            AssertConditional(0xD8, takenSeed: Flags(0, 0, 0, 0), notSeed: Flags(0, 0, 1, 0), what: "IF << GO (C=0)");
        }

        [Test]
        public void IfUnsignedLessEqualGo_BothPolarities()   // 0xDA  (C=0 OR Z=1)
        {
            AssertConditional(0xDA, takenSeed: Flags(0, 0, 0, 0), notSeed: Flags(0, 0, 1, 0), what: "IF <=u GO (C=0|Z=1)");
            // Z=1 must TAKE even with C=1 (NOT(C AND NOT Z)).
            MacroInstructionOracle.Result rz = RunBy(0xDA, Flags(1, 0, 1, 0), Disp);
            Assert.That(rz.Micro.P, Is.EqualTo(TakenP), "IF <=u GO: Z=1 must take the jump");
        }

        // =========================================================================================
        // IF K GO (0xD0) - branch on the K flag. Both polarities driven via the oracle's K field
        //   (K = ST1 bit8, added to MacroOracleState by the coverage-audit harness extension).
        // =========================================================================================

        [Test]
        public void IfKGo_BothPolarities()   // 0xD0
        {
            // K=1 -> TAKEN.
            MacroOracleState kSet = Flags(0, 0, 0, 0);
            kSet.K = 1;
            MacroInstructionOracle.Result rt = RunBy(0xD0, kSet, Disp);
            Assert.That(rt.Micro.P, Is.EqualTo(TakenP), $"IF K GO: K=1 must TAKE (func.P={rt.Functional.P:X})");
            // K=0 -> NOT taken.
            MacroOracleState kClear = Flags(1, 1, 0, 1);   // other flags set, K left 0
            MacroInstructionOracle.Result rn = RunBy(0xD0, kClear, Disp);
            Assert.That(rn.Micro.P, Is.EqualTo(FallThroughP), $"IF K GO: K=0 must NOT take (func.P={rn.Functional.P:X})");
            AssertFlagsUnaffected(rn, kClear, "IF K GO flags");
        }

        // =========================================================================================
        // IF -ST GO (0xFD65) - jump if a specified status-register bit is NOT set. Operands:
        //   <bitNo> then <<displacement>>. We test bit 5 = the Z flag (ST layout Z=bit5), so the
        //   seedable Z drives both polarities: Z=0 -> bit clear -> TAKEN; Z=1 -> bit set -> NOT taken.
        //   bitNo is a 0xC4 4-byte immediate operand; the displacement is a 1-byte inline byte.
        //   RECORDED DISCREPANCY: nd500x's committed Ifstgo.c inverts this. The microword runs the
        //   real microcode and is the authority.
        // =========================================================================================

        [Test]
        public void IfNotStGo_BitClear_TakesBranch()   // 0xFD65
        {
            // {0xFD,0x65, 0xC4 bitNo(=5), inline disp byte}. instruction length = 8 bytes.
            byte[] Build(byte disp) => new byte[]
            {
                0xFD, 0x65,
                0xC4, 0x00, 0x00, 0x00, 0x05,   // bitNo = 5
                disp,
            };
            uint takenP = Program + Disp + 1;

            // With the architectural ST register bit CLEAR (its default in the bare harness), IF -ST GO
            // TAKES the branch (branch-if-NOT-set, manual 13.3), and both engines must agree.
            MacroInstructionOracle.Result rt =
                MacroInstructionOracle.RunBoth(Build(Disp), Flags(0, 0, 0, 0), 0, NoopAtTarget(Disp), null);
            // The microword runs the real microcode and is authoritative. RECORDED DIVERGENCE: the
            // functional CpuND500 is inverted here (it falls through when the bit is clear - func.P
            // ends past the instruction), matching the "nd500x Ifstgo inverts" note. We assert ONLY
            // the authoritative microword per manual 13.3 (branch-if-NOT-set).
            Assert.That(rt.Micro.P, Is.EqualTo(takenP),
                $"IF -ST GO: bit CLEAR must TAKE on the microword (branch-if-NOT-set) (func.P={rt.Functional.P:X} - functional core is inverted, a recorded divergence)");

            // HARNESS GAP (documented, not verified): the SET polarity cannot be driven here. IF -ST GO
            // reads the ARCHITECTURAL ST REGISTER bit, but MacroOracleState seeds only the fast flag
            // fields (r.Zro/r.Sgn/...), which the COND-based branches read directly - those fast fields
            // are NOT reflected into the ST register the IF -ST GO microcode reads. Seeding an arbitrary
            // ST-register bit would require exposing the microword ST register in the oracle state; that
            // is out of scope for this file and is recorded as an OPEN coverage item.
        }

        // =========================================================================================
        // LOOP-family shared helpers. All write the modified index back (full width) and set data
        // status from the modified index (microcode ST,SAVA): Z = (new==0), S = signbit(new), C=0,
        // O=0 (manual 13.4/13.5/13.6). The register + flags ARE in the oracle semantic set, so they
        // are asserted directly (no P skew involved). Index in X1 (register operand 0xD0).
        // =========================================================================================

        private static MacroInstructionOracle.Result RunLoop(byte[] code, uint x1)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        private static void AssertLoop(MacroInstructionOracle.Result r, uint x1, int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.X[0], Is.EqualTo(x1), $"{what}: modified index X1 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // Pad a LOOP instruction out with 0x03 NOOPs so the taken displacement lands on a defined byte.
        private static byte[] Pad(byte[] instr, int total)
        {
            byte[] c = new byte[total];
            for (int i = 0; i < instr.Length; i++) c[i] = instr[i];
            for (int i = instr.Length; i < total; i++) c[i] = 0x03;
            return c;
        }

        // ---- LOOPI (index + 1); loop if new <= limit ; index=X1(0xD0), limit+disp inline bytes ----

        [Test]
        public void LoopiByte_IncrementLoopAndTerminalAndFlags()   // 0xFCDE
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDE, 0xD0, 5, 8 }, 20), 0), 1, 0, 0, 0, 0, "LOOPI BY 0->1 (taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDE, 0xD0, 5, 8 }, 20), 6), 7, 0, 0, 0, 0, "LOOPI BY 6->7 (terminal)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDE, 0xD0, 5, 8 }, 20), 0xFF), 0, 1, 0, 0, 0, "LOOPI BY -1->0 (Z=1)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDE, 0xD0, 0x7F, 8 }, 20), 0x7F), 0x80, 0, 1, 0, 0, "LOOPI BY 127->128 (S=1)");
        }

        [Test]
        public void LoopiHalf_IncrementLoopAndFlags()   // 0xFCDF
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDF, 0xD0, 5, 0x00, 0x08 }, 20), 0), 1, 0, 0, 0, 0, "LOOPI H 0->1 (taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDF, 0xD0, 5, 0x00, 0x08 }, 20), 0xFFFF), 0, 1, 0, 0, 0, "LOOPI H -1->0 (Z=1)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFC, 0xDF, 0xD0, 0x7F, 0x00, 0x08 }, 20), 0x7FFF), 0x8000, 0, 1, 0, 0, "LOOPI H 32767->32768 (S=1)");
        }

        [Test]
        public void LoopiWord_IncrementLoopAndFlags()   // 0xBF
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xBF, 0xD0, 5, 8 }, 20), 0), 1, 0, 0, 0, 0, "LOOPI W 0->1 (taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xBF, 0xD0, 5, 8 }, 20), 6), 7, 0, 0, 0, 0, "LOOPI W 6->7 (terminal)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xBF, 0xD0, 5, 8 }, 20), 0xFFFFFFFF), 0, 1, 0, 0, 0, "LOOPI W -1->0 (Z=1)");
        }

        // ---- LOOPD (index - 1); loop if new >= limit --------------------------------------------

        [Test]
        public void LoopdByte_DecrementLoopAndTerminalAndFlags()   // 0xFD23
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x23, 0xD0, 0, 8 }, 20), 5), 4, 0, 0, 0, 0, "LOOPD BY 5->4 (taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x23, 0xD0, 0, 8 }, 20), 1), 0, 1, 0, 0, 0, "LOOPD BY 1->0 (Z=1,taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x23, 0xD0, 0, 8 }, 20), 0), 0xFF, 0, 1, 0, 0, "LOOPD BY 0->255 (S=1,terminal)");
        }

        [Test]
        public void LoopdHalf_DecrementAndFlags()   // 0xFD24
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x24, 0xD0, 0, 0x00, 0x08 }, 20), 1), 0, 1, 0, 0, 0, "LOOPD H 1->0 (Z=1)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x24, 0xD0, 0, 0x00, 0x08 }, 20), 0), 0xFFFF, 0, 1, 0, 0, "LOOPD H 0->65535 (S=1,terminal)");
        }

        [Test]
        public void LoopdWord_DecrementAndFlags()   // 0xFD25
        {
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x25, 0xD0, 0, 8 }, 20), 5), 4, 0, 0, 0, 0, "LOOPD W 5->4 (taken)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x25, 0xD0, 0, 8 }, 20), 1), 0, 1, 0, 0, 0, "LOOPD W 1->0 (Z=1)");
            AssertLoop(RunLoop(Pad(new byte[] { 0xFD, 0x25, 0xD0, 0, 8 }, 20), 0), 0xFFFFFFFF, 0, 1, 0, 0, "LOOPD W 0->-1 (S=1,terminal)");
        }

        // ---- LOOP general (index + step); step>=0 loop if new<=limit, step<0 loop if new>=limit --
        // Encoding (verified against BRANCH_loop.json): {0xFD, opLo, index-operand, 0xC4 step4,
        // 0xC4 limit4, INLINE disp byte}. step/limit are 0xC4 4-byte immediates; the displacement is a
        // single inline signed byte (NOT a 0xC4 operand - the corpus generator wrongly emitted a
        // 4-byte disp, but the instruction consumes 1 byte: recorded final PC = start+15 =
        // opcode2 + index2 + step5 + limit5 + disp1).
        //
        // ENCODING FIX (2026-08-03): the general LOOP (0xFD2D/2E/2F etc.) DOES write the modified index
        // back - the earlier "no observable writeback, stays RED" finding was a TEST-ENCODING BUG, not a
        // CPU gap. LoopGen used to emit the step/limit operands as 0xC4 (absolute-address :W, whose VALUE
        // is memory[literal] = 0 in the bare harness), so both cores correctly computed index+0 and left
        // the index unchanged. LOOP's <step>/<limit> are IMMEDIATE CONSTANTS: encoded CONSTANT_SHORT
        // (single byte, 6-bit signed -32..31) they deliver their literal value, and the microword LOOP
        // (entry 412 LOOPB -> LOOPB_1 @3706) then increments the index and writes it back (traced:
        // 0->1 with step 1). The functional CpuND500 agrees. So these hard-assert the manual result and
        // now GO GREEN. Do NOT weaken to a skip.

        private static byte[] LoopGen(byte opLo, int step, int limit, byte disp)
        {
            // <index/rw> = X1 register (0xD0); <step> and <limit> are IMMEDIATE constants, encoded
            // CONSTANT_SHORT (one byte, low 6 bits, sign-extended) - NOT 0xC4 absolute-address (which
            // would read memory[literal]). All test step/limit values fit -32..31.
            // The :H opcodes (0xFD32/33/34/35/36) carry a HALFWORD (2-byte, big-endian) inline
            // displacement; the :B opcodes (0xFD2D..31) carry a single signed byte.
            bool hDisp = opLo >= 0x32;
            byte[] instr = new byte[2 + 1 + 1 + 1 + (hDisp ? 2 : 1)];
            int p = 0;
            instr[p++] = 0xFD;
            instr[p++] = opLo;
            instr[p++] = 0xD0;                     // index = X1 register operand (as LOOPI/LOOPD)
            instr[p++] = (byte)(step & 0x3F);      // step  = CONSTANT_SHORT immediate
            instr[p++] = (byte)(limit & 0x3F);     // limit = CONSTANT_SHORT immediate
            if (hDisp) instr[p++] = 0;             // halfword displacement, high byte (big-endian)
            instr[p++] = disp;                     // displacement low byte (or the whole :B byte)
            return Pad(instr, 48);
        }

        [Test]
        public void LoopWord_StepPositive_LoopAndTerminalAndFlags()   // 0xFD2F (W)
        {
            AssertLoop(RunLoop(LoopGen(0x2F, step: 1, limit: 5, disp: 24), 0), 1, 0, 0, 0, 0, "LOOP W +1 0->1 (taken)");
            AssertLoop(RunLoop(LoopGen(0x2F, step: 1, limit: 5, disp: 24), 5), 6, 0, 0, 0, 0, "LOOP W +1 5->6 (terminal)");
            AssertLoop(RunLoop(LoopGen(0x2F, step: 1, limit: 5, disp: 24), 0xFFFFFFFF), 0, 1, 0, 0, 0, "LOOP W +1 -1->0 (Z=1)");
        }

        [Test]
        public void LoopWord_StepNegative_UsesDecrementCompare()   // 0xFD2F (W)
        {
            AssertLoop(RunLoop(LoopGen(0x2F, step: -1, limit: 0, disp: 24), 5), 4, 0, 0, 0, 0, "LOOP W -1 5->4 (taken)");
            AssertLoop(RunLoop(LoopGen(0x2F, step: -1, limit: 0, disp: 24), 0), 0xFFFFFFFF, 0, 1, 0, 0, "LOOP W -1 0->-1 (S=1,terminal)");
        }

        [Test]
        public void LoopByte_StepPositive_Flags()   // 0xFD2D (BY)
        {
            AssertLoop(RunLoop(LoopGen(0x2D, step: 1, limit: 5, disp: 24), 0), 1, 0, 0, 0, 0, "LOOP BY +1 0->1 (taken)");
            AssertLoop(RunLoop(LoopGen(0x2D, step: 1, limit: 5, disp: 24), 0xFF), 0, 1, 0, 0, 0, "LOOP BY +1 -1->0 (Z=1)");
        }

        [Test]
        public void LoopHalf_StepPositive_Flags()   // 0xFD2E (H)
        {
            AssertLoop(RunLoop(LoopGen(0x2E, step: 1, limit: 5, disp: 24), 0), 1, 0, 0, 0, 0, "LOOP H +1 0->1 (taken)");
            AssertLoop(RunLoop(LoopGen(0x2E, step: 1, limit: 5, disp: 24), 0xFFFF), 0, 1, 0, 0, 0, "LOOP H +1 -1->0 (Z=1)");
        }

        [Test]
        public void LoopByteHdisp_StepPositive_Flags()   // 0xFD32 (BY, :H displacement)
        {
            AssertLoop(RunLoop(LoopGen(0x32, step: 1, limit: 5, disp: 24), 0), 1, 0, 0, 0, 0, "LOOP BY(:H) +1 0->1 (taken)");
        }

        [Test]
        public void LoopHalfHdisp_StepPositive_Flags()   // 0xFD33 (H, :H displacement)
        {
            AssertLoop(RunLoop(LoopGen(0x33, step: 1, limit: 5, disp: 24), 0), 1, 0, 0, 0, 0, "LOOP H(:H) +1 0->1 (taken)");
        }
    }
}
