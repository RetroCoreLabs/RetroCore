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
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 CONTROL family
    /// (bp / clte / init / noop / set1 / sete / setk / solo / tset). Part of the no-blind-spots
    /// coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from
    /// the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any
    /// bug shared by both cores (or to a functional-core error). Per
    /// <c>feedback_manual_validated_instruction_tests</c>, the cases below pin the expected result and
    /// status bits to values derived BY HAND from the ND-500 Reference Manual (Ch.10, 13, 15, 16), the
    /// real B30/A30 microcode trace (nd500x <c>docs/instruction-reference/CONTROL.md</c>) and the
    /// nd500x C reference - NOT by running either core. They hard-assert the GROUND-TRUTH microword
    /// engine (<c>r.Micro</c>); the functional value is surfaced only in the failure message.</para>
    ///
    /// <para><b>Status-bit polarity.</b> ST1 bit layout (nd5000-microcode skill / NDIX trap.h):
    /// Z=bit5, C=bit6, S=bit7, K=bit8, O=bit9. <see cref="MacroOracleState"/> normalises the four
    /// DATA-status bits Z/S/C/O to 0/1. NOTE: <see cref="MacroOracleState"/> does NOT carry the K flag,
    /// the PSD (process-switch-disable) bit, the OTE (Own-Trap-Enable) register, or the trap-record
    /// bits - so setk's K, solo's PSD, sete/clte's OTE change and bp's trap are NOT directly
    /// observable through the oracle. For those instructions the manual-authoritative, observable
    /// claim we CAN hard-assert is "the four DATA-status bits and the X/A/E register banks are
    /// UNAFFECTED" (Reference Manual: "Data status bits: Unaffected"), which is exactly what these
    /// tests pin. Where an instruction DOES write an architectural result the oracle can see
    /// (set1 -> operand:=1, tset -> operand:=0FFH + Z/S from old value) we assert the full result.</para>
    ///
    /// <para><b>Manual-cited CONTROL flag conventions</b> (nd500x CONTROL.md, traced cell-by-cell):
    /// BP (§16.4) raises BPT/IIC, data status UNAFFECTED. CLTE (§16.6) clears one OTE bit, data status
    /// UNAFFECTED. INIT (§13.9) sets B/TOS/L + stack header, data status UNAFFECTED. NOOP (§15.10) does
    /// nothing. SET1 (§10.18) writes the constant 1 into the operand and (ST,SAVA on +1) CLEARS Z/C/O/S.
    /// SETE (§16.5) sets one OTE bit, data status UNAFFECTED. SETK (§15.11) sets the K flag ONLY, data
    /// status UNAFFECTED. SOLO (§16.1) sets PSD, data status UNAFFECTED. TSET (§16.3) atomically reads
    /// the byte operand, sets Z if old==0 and S if old&lt;0 (sign bit of the byte), CLEARS C and O
    /// (unmentioned-bits-cleared rule, RM page 4040), then writes 0FFH to the operand.</para>
    ///
    /// <para><b>Coverage-audit note (matrix vs prompt).</b> The COVERAGE-AUDIT-MATRIX.json CONTROL rows
    /// are the 9 files bp/clte/init/noop/set1(x3 variants)/sete/setk/solo/tset = 11 opcode-variants.
    /// The audit-plan prose listed a "tutti" instruction, but there is NO CONTROL_tutti corpus file;
    /// tutti (§16.2, 177001B - the SOLO pair that re-enables process switching) is simply absent from
    /// the corpus. The 9th CONTROL file is <c>tset</c>. Both facts are recorded in CONTROL.json.</para>
    /// </remarks>
    [TestFixture]
    public class ControlManualCoverageTests
    {
        // TSET drives a locked byte read-modify-write against a b.0 memory operand; the base register B
        // resolves the effective address (matches the corpus, which seeds b=0x10000 for every tset case).
        private const uint TsetAddr = 0x10000;

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>
        /// Build the "canary" seed: every X/A/E architectural register loaded with a distinct nonzero
        /// pattern and all four data-status bits SET. Used by the "changes nothing" / "data status
        /// unaffected" cases so that ANY unwanted write (register clobber OR a spurious ST,SAVA that
        /// clears a flag) shows up as a mismatch. B/L/R are left 0 and are NOT asserted, so an
        /// instruction that legitimately writes B/L (INIT) is not falsely failed.
        /// </summary>
        private static MacroOracleState Canary()
        {
            MacroOracleState s = new MacroOracleState();
            s.X[0] = 0x11111111; s.X[1] = 0x22222222; s.X[2] = 0x33333333; s.X[3] = 0x44444444;
            s.A[0] = 0x55555555; s.A[1] = 0x66666666; s.A[2] = 0x77777777; s.A[3] = 0x0AAAAAAA;
            s.E[0] = 0x0BBBBBBB; s.E[1] = 0x0CCCCCCC; s.E[2] = 0x0DDDDDDD; s.E[3] = 0x0EEEEEEE;
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            return s;
        }

        /// <summary>Run a register-only CONTROL instruction from the canary seed.</summary>
        private static MacroInstructionOracle.Result RunCanary(byte[] code)
        {
            return MacroInstructionOracle.RunBoth(code, Canary());
        }

        /// <summary>
        /// Canary run that HARD-FAILS (red) when the microword engine throws (unsupported/undecoded
        /// opcode, or a trap that parks the microprogram until StepOneMacroInstruction's 4096-microword
        /// budget runs out). A coverage gap or a park is a REAL defect that must stay visible as a
        /// failing test - never a skip. The manual-derived expectation is preserved and the test flips
        /// green the day the feature is decoded/fixed. (Ronny: failed tests are not given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunCanaryGuarded(byte[] code, string gap)
        {
            try
            {
                return RunCanary(code);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
            catch (System.NotImplementedException ex)
            {
                // Engine feature gap (e.g. CED_TO_DIT's data-type-7 domain-table read) surfaces here.
                Assert.Fail($"{gap}: {ex.Message}");
                throw;
            }
            catch (System.IndexOutOfRangeException ex)
            {
                // A microword that computes an out-of-range effective address (e.g. INIT's stack build
                // writing outside the bare harness address space) - keep it a documented RED, not a crash.
                Assert.Fail($"{gap}: microword wrote/read outside the harness address space ({ex.Message})");
                throw;
            }
        }

        /// <summary>
        /// Hard-assert the manual "Data status bits: Unaffected" contract AND the X/A/E banks are
        /// untouched: every register still equals the canary pattern and Z/S/C/O are all still SET
        /// (as seeded). B/L/R are intentionally NOT checked (see <see cref="Canary"/>).
        /// </summary>
        private static void AssertCanaryPreserved(MacroInstructionOracle.Result r, string what)
        {
            MacroOracleState s = Canary();
            for (int i = 0; i < 4; i++)
            {
                Assert.That(r.Micro.X[i], Is.EqualTo(s.X[i]), $"{what}: X{i + 1} changed (func={r.Functional.X[i]:X8})");
                Assert.That(r.Micro.A[i], Is.EqualTo(s.A[i]), $"{what}: A{i + 1} changed (func={r.Functional.A[i]:X8})");
                Assert.That(r.Micro.E[i], Is.EqualTo(s.E[i]), $"{what}: E{i + 1} changed (func={r.Functional.E[i]:X8})");
            }
            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{what}: Z changed (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{what}: S changed (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{what}: C changed (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{what}: O changed (func={r.Functional.Ovfl})");
        }

        // =========================================================================================
        // NOOP  ({0x03})  §15.10 - single terminal microcell, does NOTHING.
        //   The strongest "changes nothing" anchor: seed every bank + all 4 flags, assert all survive.
        // =========================================================================================

        [Test]
        public void Noop_ChangesNothing()
        {
            // Manual §15.10 / microcode 000202 (ALU,FZRO, no destination, no ST,SAVA): PC advances,
            // NOTHING else changes. Seed a full canary and require it comes back byte-identical.
            byte[] op = { 0x03 };
            AssertCanaryPreserved(RunCanary(op), "NOOP");
        }

        // =========================================================================================
        // SET1  (BY {0xFC,0x87,0xD0}; W {0x4D,0xD0}; H {0xFC,0x88,0xD0})  §10.18
        //   Operand 0xD0 = X1. Writes the constant 1 -> operand; ST,SAVA on +1 => Z=C=O=S all CLEARED.
        //   This is a FULLY observable result: X1==1, other banks untouched, all four flags CLEARED.
        // =========================================================================================

        /// <summary>X1==1, X2..X4/A/E still canary, and Z/S/C/O all CLEARED (manual "all cleared").</summary>
        private static void AssertSet1IntoX1(MacroInstructionOracle.Result r, string what)
        {
            MacroOracleState s = Canary();
            Assert.That(r.Micro.X[0], Is.EqualTo(1u), $"{what}: X1 must be 1 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Micro.X[1], Is.EqualTo(s.X[1]), $"{what}: X2 changed");
            Assert.That(r.Micro.X[2], Is.EqualTo(s.X[2]), $"{what}: X3 changed");
            Assert.That(r.Micro.X[3], Is.EqualTo(s.X[3]), $"{what}: X4 changed");
            for (int i = 0; i < 4; i++)
            {
                Assert.That(r.Micro.A[i], Is.EqualTo(s.A[i]), $"{what}: A{i + 1} changed");
                Assert.That(r.Micro.E[i], Is.EqualTo(s.E[i]), $"{what}: E{i + 1} changed");
            }
            // Seeded SET; SET1's ST,SAVA on a +1 result must CLEAR every one (both-polarity anchor).
            Assert.That(r.Micro.Zro, Is.EqualTo(0), $"{what}: Z must clear (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), $"{what}: S must clear (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), $"{what}: C must clear (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), $"{what}: O must clear (func={r.Functional.Ovfl})");
        }

        [Test]
        public void Set1Word_WritesOneClearsAllFlags()
        {
            // W SET1 (opcode 04DH, single-byte) into X1: X1:=1, all data status cleared. §10.18.
            byte[] op = { 0x4D, 0xD0 };
            AssertSet1IntoX1(RunCanary(op), "W SET1 X1");
        }

        // COVERAGE GAP (recorded, not a value bug): the BYTE / HALFWORD SET1 with a register operand
        // are the two-byte opcodes 0FC87H (BY, octal 176207) and 0FC88H (H, octal 176210). If the
        // reconstructed dispatch map has no entry for them the microword engine throws / parks - a
        // REAL gap kept red by the guard. The manual-derived expectations (X1:=1, flags cleared) start
        // VALIDATING the moment 0FC87/0FC88 are decoded.
        [Test]
        public void Set1Byte_WritesOneClearsAllFlags()
        {
            byte[] op = { 0xFC, 0x87, 0xD0 };
            const string gap = "BY SET1 X1 (0FC87H) two-byte opcode - coverage gap if undecoded";
            AssertSet1IntoX1(RunCanaryGuarded(op, gap), "BY SET1 X1");
        }

        [Test]
        public void Set1Half_WritesOneClearsAllFlags()
        {
            byte[] op = { 0xFC, 0x88, 0xD0 };
            const string gap = "H SET1 X1 (0FC88H) two-byte opcode - coverage gap if undecoded";
            AssertSet1IntoX1(RunCanaryGuarded(op, gap), "H SET1 X1");
        }

        // =========================================================================================
        // SETK  ({0xFE02})  §15.11 - sets the K flag ONLY; data status UNAFFECTED.
        //   K is NOT carried by MacroOracleState, so we pin the observable half: Z/S/C/O + banks survive.
        // =========================================================================================

        [Test]
        public void Setk_DataStatusUnaffected()
        {
            // Microcode 000774 SETK (K,ONE): K:=1, nothing else. Manual "Data status bits: Unaffected".
            // The K set itself is not oracle-visible (MacroOracleState has no K); assert the rest holds.
            byte[] op = { 0xFE, 0x02 };
            const string gap = "SETK (0FE02H) parked/undecoded in microword engine";
            AssertCanaryPreserved(RunCanaryGuarded(op, gap), "SETK");
        }

        // =========================================================================================
        // SOLO  ({0xFE00})  §16.1 - sets PSD (process-switch-disable); data status UNAFFECTED.
        //   PSD is not oracle-visible; pin the observable data-status/banks-unaffected contract.
        // =========================================================================================

        [Test]
        public void Solo_DataStatusUnaffected()
        {
            // Microcode 000711 SOLO -> 004524 SOLO_0 (D,MIC,MISTS sets PSD) -> DUMMY RETURN. No ST,SAVA.
            byte[] op = { 0xFE, 0x00 };
            const string gap = "SOLO (0FE00H) parked/undecoded in microword engine";
            AssertCanaryPreserved(RunCanaryGuarded(op, gap), "SOLO");
        }

        // =========================================================================================
        // SETE / CLTE  ({0xFD,0x39,bit} / {0xFD,0x3A,bit})  §16.5 / §16.6
        //   Set / clear one OTE (Own-Trap-Enable) bit for the current domain; data status UNAFFECTED.
        //   The OTE change is not oracle-visible; the manual-authoritative observable claim is that the
        //   four data-status bits + the X/A/E banks are untouched. These routines run the TEMM gate +
        //   CED_TO_DIT domain-table code, so without a seeded domain they may raise IOV / park - which
        //   the guard turns into a RED finding (not a skip).
        // =========================================================================================

        [Test]
        public void Sete_DataStatusUnaffected()
        {
            // bit 0 operand (byte immediate). Microcode 000713 SETE -> SETE1 (OTE bit:=1) -> CED_TO_DIT.
            byte[] op = { 0xFD, 0x39, 0x00 };
            const string gap = "SETE (0FD39H) TEMM/domain not seeded -> IOV trap or park";
            AssertCanaryPreserved(RunCanaryGuarded(op, gap), "SETE bit0");
        }

        [Test]
        public void Clte_DataStatusUnaffected()
        {
            // bit 0 operand (byte immediate). Microcode 000715 CLTE -> CLTE1 (OTE bit:=0) -> CED_TO_DIT.
            byte[] op = { 0xFD, 0x3A, 0x00 };
            const string gap = "CLTE (0FD3AH) TEMM/domain not seeded -> IOV trap or park";
            AssertCanaryPreserved(RunCanaryGuarded(op, gap), "CLTE bit0");
        }

        // =========================================================================================
        // BP  ({0x02})  §16.4 - raises BPT, or IIC when BPT is not enabled; data status UNAFFECTED,
        //   no register/memory write. Manual p.2086: "BreakPoint instruction Trap condition occurs when
        //   a breakpoint instruction (BP) is executed. If BPT is not enabled, a BP instruction will
        //   cause an IIC trap condition." Nothing enables BPT in this bare harness, so the functional
        //   CpuND500 raises IIC and the instruction aborts - which is itself the "data status
        //   unaffected" contract. Re-adjudicated 2026-09-21: the old test ran BP through
        //   RunCanaryGuarded, whose catch list has no CPUException, so the IIC escaped as a test error
        //   the day CpuND500 got the manual's rule.
        // =========================================================================================

        [Test]
        public void Bp_DataStatusUnaffected()
        {
            // Microcode 000201 BP -> 011540.. (AND with MIC,TE, BPT test, D,MIC,STS). No ST,SAVA, no
            // architectural register/memory write on either path.
            byte[] op = { 0x02 };
            try
            {
                const string gap = "BP (002H) trap dispatch parks the bare harness (no BPT handler)";
                AssertCanaryPreserved(RunCanaryGuarded(op, gap), "BP");
            }
            catch (RetroCore.CPU.ND500.CPUException ex)
            {
                // BPT is not enabled here, so the manual's IIC is the CORRECT outcome. The abort
                // writes no register, no memory and no data-status bit, which is the contract.
                Assert.That(ex.TrapCondition, Is.EqualTo(RetroCore.CPU.ND500.CpuND500.TrapCondition.IIC),
                    "BP with BPT disabled must raise IIC (manual p.2086), not another trap");
            }
        }

        // =========================================================================================
        // INIT  ({0xDC, C2, 03 E8, C4 00 00 10 00, C4 00 00 40 00})  §13.9
        //   Three WORD operands; sets B/TOS/L + writes a stack-frame header; data status UNAFFECTED.
        //   B/L ARE legitimately written, so they are NOT asserted here (Canary leaves them out of the
        //   compare). What we CAN pin manually is the "Data status bits: Unaffected" contract plus the
        //   X/A/E banks being untouched.
        // =========================================================================================

        [Test]
        public void Init_DataStatusUnaffected()
        {
            // ENCODING CORRECTION (2026-08-04, adjudicated mis-encoded test - same class as the P1/P2
            // fixes). INIT's operand 0 is a BARE 4-byte inline address with NO address-code specifier
            // (O_DIR / AddressingModes.NONE); operands 1/2 are CF const:W and CE const:H. Proven by the
            // real swapper machine code (swapper-k01-pseg.asm 1000000004: init $1000441124,$44,$17504)
            // and the sibling Init_ConsumesInlineAddressOperand_NoDesync test, which uses exactly this
            // 13-byte shape. The OLD bytes here prefixed operand 0 with a C2 const-specifier, so the
            // decoder correctly read the 4 bare bytes C2 03 E8 C4 as the bottom-of-stack address
            // 0xC203E8C4 and INIT's header write landed 3 GB out of range (IndexOutOfRange) - a
            // WRONG-INPUT artefact, not an engine defect. Re-encoded to the proven bare-inline form with
            // in-range values (bottom 0x1000, main-demand 0x40, total 0x0800) so the stack header write
            // lands inside the 256 KB harness. Microcode 000654 INIT sets B/TOS/L (not asserted here);
            // no ST,SAVA in the traced cells, so the X/A/E banks and Z/S/C/O must survive.
            byte[] op =
            {
                0xDC,                         // INIT opcode
                0x00, 0x00, 0x10, 0x00,       // operand 0: bare 4-byte inline address 0x00001000
                0xCF, 0x00, 0x00, 0x00, 0x40, // operand 1: const:W 0x00000040 (main demand)
                0xCE, 0x08, 0x00,             // operand 2: const:H 0x0800 (total demand)
            };
            const string gap = "INIT (0DCH) parked/threw in the microword engine";
            AssertCanaryPreserved(RunCanaryGuarded(op, gap), "INIT");
        }

        // =========================================================================================
        // TSET  ({0xFD,0x40,0x40})  §16.3 - test-and-set. b.0 BYTE operand (base register B).
        //   Atomic RMW: old := mem[B]; Z := (old==0); S := (old bit7); C,O CLEARED; mem[B] := 0FFH.
        //   FULLY observable (memory + flags). Drives Z in BOTH polarities and S in BOTH polarities.
        // =========================================================================================

        /// <summary>
        /// Run BY TSET against a b.0 byte seeded to <paramref name="oldByte"/>, with all four data-status
        /// bits pre-SET so that C and O being CLEARED is a real both-polarity assertion. Reads mem back.
        /// </summary>
        private static MacroInstructionOracle.Result RunTset(byte oldByte)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = 1; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;   // seed SET -> prove C/O clear
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(TsetAddr, 1, oldByte) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(TsetAddr, 1, 0) };
            byte[] op = { 0xFD, 0x40, 0x40 };
            return MacroInstructionOracle.RunBoth(op, seed, TsetAddr, memSeed, memCheck);
        }

        private static void AssertTset(byte oldByte, int expZ, int expS, string what)
        {
            MacroInstructionOracle.Result r = RunTset(oldByte);
            // Result byte is ALWAYS overwritten with all-ones (0FFH) regardless of the old value.
            Assert.That(r.MicroMem.Length, Is.EqualTo(1), $"{what}: expected one checked mem cell");
            Assert.That(r.MicroMem[0], Is.EqualTo(0xFFu), $"{what}: mem must become 0FFH (func={r.FunctionalMem[0]:X2})");
            // Z from old==0, S from the byte's sign bit; C and O are CLEARED (unmentioned-bits rule).
            Assert.That(r.Micro.Zro, Is.EqualTo(expZ), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expS), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), $"{what}: C must clear (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), $"{what}: O must clear (func={r.Functional.Ovfl})");
        }

        [Test]
        public void TsetByte_ZeroOld_SetsZeroClearsSign()
        {
            // old = 0x00 -> Z SET, S CLEAR; write 0FFH. (Corpus BY_tset_*_init00 -> st=0x20 = Z.)
            AssertTset(0x00, 1, 0, "TSET old=00");
        }

        [Test]
        public void TsetByte_PositiveOld_ClearsBoth()
        {
            // old = 0x01 (positive, nonzero) -> Z CLEAR, S CLEAR. (Corpus init01 -> st=0.)
            AssertTset(0x01, 0, 0, "TSET old=01");
            // old = 0x7F (largest positive byte) -> Z CLEAR, S CLEAR. (Corpus init7F -> st=0.)
            AssertTset(0x7F, 0, 0, "TSET old=7F");
        }

        [Test]
        public void TsetByte_NegativeOld_SetsSign()
        {
            // old = 0x80 (byte sign bit set) -> Z CLEAR, S SET. (Corpus init80 -> st=0x80 = S.)
            AssertTset(0x80, 0, 1, "TSET old=80");
            // old = 0xFE -> S SET. (Corpus initFE -> st=0x80.)
            AssertTset(0xFE, 0, 1, "TSET old=FE");
            // old = 0xFF -> S SET (and NOT zero -> Z clear). (Corpus initFF -> st=0x80.)
            AssertTset(0xFF, 0, 1, "TSET old=FF");
        }
    }
}
