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
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 integer ARITHMETIC family
    /// (add / sub / mul / div / neg / abs / mulad / psum). Part of the no-blind-spots coverage audit
    /// (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from
    /// the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any
    /// bug shared by both cores (or to a functional-core error). Per
    /// <c>feedback_manual_validated_instruction_tests</c>, these tests pin the expected result and
    /// status bits to values derived by hand from the ND-500 Reference Manual (Ch.10-11) and the real
    /// B30 microcode - NOT by running either core. They hard-assert the GROUND-TRUTH microword engine
    /// (<c>r.Micro</c>); the functional value is only surfaced in the failure message for triage.</para>
    ///
    /// <para><b>Status-bit polarity.</b> ST1 bit layout (nd5000-microcode skill / NDIX trap.h):
    /// Z=bit5, C=bit6, S=bit7, O=bit9. <see cref="MacroOracleState"/> normalises each to 0/1. The
    /// cases below drive every manual-affected bit in BOTH polarities (Z set/clear, S set/clear,
    /// C set/clear, O set/clear).</para>
    ///
    /// <para><b>ND-500 flag conventions used (manual-cited):</b>
    /// ADD (§11.1) / SUB (§11.4) set Z,S,C,O; SUB carry is C=1 iff NO borrow (regValue&gt;=operand
    /// unsigned, Subtract.cs:160-162, matches the IF&gt;= GO jump table). MUL (§11.7) sets Z,S,O and
    /// leaves C=0 (carry ABSENT from MUL). DIV sets Z,S,O,DZ and does NOT define C. NEG (§10.12): C=1
    /// ONLY when negating zero, O when the greatest-negative integer is negated. ABS (§10.15): S is 0
    /// UNCONDITIONALLY (even on the INT_MIN overflow), O when INT_MIN negated, C unaffected. MULAD
    /// (§11.19): C is the carry-out of the width-wide ADD, O is sticky over multiply OR add overflow.
    /// PSUM (§11.20): x*y+Rn, C=carry-out, O=overflow.</para>
    ///
    /// <para>Operand encodings lifted (encoding only, NOT expected values) from the golden corpus:
    /// single-operand word/byte/half forms use a <c>b.0</c> MEMORY operand <c>{opcode.., 0x40}</c>
    /// with the base register B seeded to 8192; the two-operand MULAD/PSUM use register operands
    /// <c>{opcode.., 0xD0 (=X1), 0xD1 (=X2)}</c>.</para>
    /// </remarks>
    [TestFixture]
    public class ArithmeticManualCoverageTests
    {
        private const uint B = 8192;   // base register / b.0 memory-operand address

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>Run a single-operand word/byte/half instruction with a b.0 memory operand.</summary>
        private static MacroInstructionOracle.Result RunMem(byte[] code, uint reg, byte width, uint operand)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = reg;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, operand) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        /// <summary>Run a register-only instruction (NEG/ABS - target X1) with X1 seeded.</summary>
        private static MacroInstructionOracle.Result RunReg1(byte[] code, uint x1)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        /// <summary>Run a two-register-operand instruction (MULAD/PSUM: X1,X2) with both seeded.</summary>
        private static MacroInstructionOracle.Result RunReg12(byte[] code, uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        /// <summary>
        /// b.0 memory-operand run that HARD-FAILS (red) when the microword engine reports an
        /// UNSUPPORTED opcode / operand-select. A coverage gap (undecoded two-byte opcode, or
        /// unimplemented operand route) is a REAL defect that must stay visible as a failing test -
        /// never a skip. The manual-derived expectation is preserved and the test flips green the day
        /// the feature is decoded. (Ronny: failed tests are not to be given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunMemGuarded(byte[] code, uint reg, byte width,
            uint operand, string gap)
        {
            try
            {
                return RunMem(code, reg, width, operand);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>Two-register-operand run that HARD-FAILS (red) on an unsupported microword feature.</summary>
        private static MacroInstructionOracle.Result RunReg12Guarded(byte[] code, uint x1, uint x2, string gap)
        {
            try
            {
                return RunReg12(code, x1, x2);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>Hard-assert X1 and the four main status bits against manual-derived values.</summary>
        private static void AssertX1ZSCO(MacroInstructionOracle.Result r, uint x1,
            int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.X[0], Is.EqualTo(x1), $"{what}: X1 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        /// <summary>Hard-assert X1, Z, S and O (used where the manual does NOT define C - DIV/ABS).</summary>
        private static void AssertX1ZSO(MacroInstructionOracle.Result r, uint x1,
            int z, int s, int o, string what)
        {
            Assert.That(r.Micro.X[0], Is.EqualTo(x1), $"{what}: X1 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // =========================================================================================
        // ADD  (W = {0x54,0x40}; BY = {0xFC,0x34,0x40}; H = {0xFC,0x38,0x40})  §11.1
        //   result=0->Z, sign->S, carry-out-of-MSB->C, signed-overflow->O
        // =========================================================================================

        [Test]
        public void AddWord_ManualFlags()
        {
            byte[] op = { 0x54, 0x40 };
            // 5+3=8: all clear.
            AssertX1ZSCO(RunMem(op, 5, 4, 3), 8, 0, 0, 0, 0, "W ADD 5+3");
            // 0xFFFFFFFF + 1 = 0 : carry OUT (>2^32) AND zero. C=1,Z=1 (both-polarity anchors).
            AssertX1ZSCO(RunMem(op, 0xFFFFFFFF, 4, 1), 0, 1, 0, 1, 0, "W ADD -1+1 (carry+zero)");
            // 0x7FFFFFFF + 1 = 0x80000000 : signed overflow, sign set, no carry.
            AssertX1ZSCO(RunMem(op, 0x7FFFFFFF, 4, 1), 0x80000000, 0, 1, 0, 1, "W ADD INTMAX+1 (ovfl)");
            // INT_MIN + (-1) = 0x7FFFFFFF : carry out AND signed overflow, sign clear.
            AssertX1ZSCO(RunMem(op, 0x80000000, 4, 0xFFFFFFFF), 0x7FFFFFFF, 0, 0, 1, 1, "W ADD INTMIN+-1");
        }

        [Test]
        public void AddByteHalf_BoundaryFlags()
        {
            byte[] by = { 0xFC, 0x34, 0x40 };
            // 0x7F + 1 = 0x80 : BY signed overflow + sign, no carry.
            AssertX1ZSCO(RunMem(by, 0x7F, 1, 1), 0x80, 0, 1, 0, 1, "BY ADD 127+1 (ovfl)");
            // 0xFF + 1 = 0x00 : BY carry out + zero.
            AssertX1ZSCO(RunMem(by, 0xFF, 1, 1), 0x00, 1, 0, 1, 0, "BY ADD 255+1 (carry+zero)");

            byte[] h = { 0xFC, 0x38, 0x40 };
            // 0x7FFF + 1 = 0x8000 : H signed overflow + sign.
            AssertX1ZSCO(RunMem(h, 0x7FFF, 2, 1), 0x8000, 0, 1, 0, 1, "H ADD 32767+1 (ovfl)");
            // 0xFFFF + 1 = 0x0000 : H carry out + zero.
            AssertX1ZSCO(RunMem(h, 0xFFFF, 2, 1), 0x0000, 1, 0, 1, 0, "H ADD 65535+1 (carry+zero)");
        }

        // =========================================================================================
        // SUB  (W = {0x60,0x40})  §11.4 ;  C=1 iff NO borrow (regValue>=operand unsigned)
        // =========================================================================================

        [Test]
        public void SubWord_ManualFlags()
        {
            byte[] op = { 0x60, 0x40 };
            // 10-3=7 : no borrow -> C=1.
            AssertX1ZSCO(RunMem(op, 10, 4, 3), 7, 0, 0, 1, 0, "W SUB 10-3 (noborrow)");
            // 3-10=-7 : borrow -> C=0, sign set.
            AssertX1ZSCO(RunMem(op, 3, 4, 10), 0xFFFFFFF9, 0, 1, 0, 0, "W SUB 3-10 (borrow)");
            // 5-5=0 : no borrow, zero.
            AssertX1ZSCO(RunMem(op, 5, 4, 5), 0, 1, 0, 1, 0, "W SUB 5-5 (zero)");
            // INT_MIN - 1 = 0x7FFFFFFF : signed overflow, no borrow (0x80000000>=1).
            AssertX1ZSCO(RunMem(op, 0x80000000, 4, 1), 0x7FFFFFFF, 0, 0, 1, 1, "W SUB INTMIN-1 (ovfl)");
            // INT_MAX - (-1) = 0x80000000 : signed overflow + sign, borrow (0x7FFFFFFF<0xFFFFFFFF).
            AssertX1ZSCO(RunMem(op, 0x7FFFFFFF, 4, 0xFFFFFFFF), 0x80000000, 0, 1, 0, 1, "W SUB INTMAX--1 (ovfl)");
        }

        // =========================================================================================
        // MUL  (W = {0x6C,0x40}; BY = {0xFC,0x44,0x40})  §11.7 ; C ALWAYS 0 (carry absent from MUL)
        // =========================================================================================

        [Test]
        public void MulWord_ManualFlags()
        {
            byte[] op = { 0x6C, 0x40 };
            // 7*6=42.
            AssertX1ZSCO(RunMem(op, 7, 4, 6), 42, 0, 0, 0, 0, "W MUL 7*6");
            // -4*3=-12 : sign set, no overflow.
            AssertX1ZSCO(RunMem(op, 0xFFFFFFFC, 4, 3), 0xFFFFFFF4, 0, 1, 0, 0, "W MUL -4*3");
            // 2^16*2^16 = 2^32 -> low word 0 : ZERO and OVERFLOW simultaneously, C stays 0.
            AssertX1ZSCO(RunMem(op, 0x10000, 4, 0x10000), 0, 1, 0, 0, 1, "W MUL 2^16*2^16 (zero+ovfl)");
            // INT_MAX*2 = 0xFFFFFFFE : sign set, overflow, C=0.
            AssertX1ZSCO(RunMem(op, 0x7FFFFFFF, 4, 2), 0xFFFFFFFE, 0, 1, 0, 1, "W MUL INTMAX*2 (ovfl)");
        }

        // COVERAGE GAP (recorded, not a value bug): the byte multiply with a b.0 MEMORY operand is
        // the two-byte opcode 0xFC44 (octal 176104), which currently has NO entry in the reconstructed
        // dispatch map - the microword engine throws. Same class as the byte/half SUB/ADD mem forms
        // that SubCarryProbeTests decoded by adding share-entries. The manual-derived expectations are
        // kept here so this test starts VALIDATING the moment 0xFC44 is decoded.
        [Test]
        public void MulByte_OverflowKeepsCarryClear()
        {
            byte[] op = { 0xFC, 0x44, 0x40 };
            const string gap = "BY MUL b.0 (0xFC44) undecoded two-byte opcode - coverage gap";
            // 100*100=10000 -> byte 0x10 : overflow, C stays 0 (MUL never sets C).
            AssertX1ZSCO(RunMemGuarded(op, 100, 1, 100, gap), 0x10, 0, 0, 0, 1, "BY MUL 100*100 (ovfl,C=0)");
            // -128*2=-256 -> byte 0x00 : zero AND overflow.
            AssertX1ZSCO(RunMem(op, 0x80, 1, 2), 0x00, 1, 0, 0, 1, "BY MUL -128*2 (zero+ovfl)");
        }

        // HALFWORD multiply with a b.0 MEMORY operand = two-byte opcode 0xFC48 (Hn*, +n for X1..X4).
        // The BYTE form 0xFC44 was decoded 2026-07-30 but the HALF form was MISSED - a real blind spot
        // (engine threw "no dispatch entry"). Dispatch added 2026-08-02 -> MULHW @002301 (entry 1217),
        // dataType 2 (H). Overflow = product outside signed 16-bit range; C stays 0 (MUL never sets C).
        [Test]
        public void MulHalf_OverflowKeepsCarryClear()
        {
            byte[] op = { 0xFC, 0x48, 0x40 };
            const string gap = "H MUL b.0 (0xFC48) undecoded two-byte opcode - coverage gap";
            // 100*100=10000 -> 0x2710 : fits signed 16-bit, no overflow, S=0, C=0.
            AssertX1ZSCO(RunMemGuarded(op, 100, 2, 100, gap), 0x2710, 0, 0, 0, 0, "H MUL 100*100 (fits)");
            // 200*200=40000 -> 0x9C40 : exceeds signed 16-bit -> overflow, bit15 set -> S=1, C=0.
            AssertX1ZSCO(RunMem(op, 200, 2, 200), 0x9C40, 0, 1, 0, 1, "H MUL 200*200 (ovfl,S)");
            // -32768*2=-65536 -> 0x0000 : zero AND overflow.
            AssertX1ZSCO(RunMem(op, 0x8000, 2, 2), 0x0000, 1, 0, 0, 1, "H MUL -32768*2 (zero+ovfl)");
        }

        // =========================================================================================
        // DIV  (W = {0x78,0x40}; BY = {0xFC,0x4C,0x40})
        //   Manual defines Z,S,O,DZ (NOT C). C is left unasserted. Edge cases already ADJUDICATED
        //   against B30 microcode @024133 (COND,MSGN branch): INT_MIN/-1 -> O=1,S=1 result unchanged;
        //   div-by-zero SATURATES to the largest-magnitude value OF THE DIVIDEND'S SIGN (positive ->
        //   0x7F.. S=0, negative -> 0x80.. S=1) - Divide.cs:167-215. Quotient truncates toward zero.
        // =========================================================================================

        [Test]
        public void DivWord_SignMatrix()
        {
            byte[] op = { 0x78, 0x40 };
            AssertX1ZSO(RunMem(op, 20, 4, 3), 6, 0, 0, 0, "W DIV 20/3");
            AssertX1ZSO(RunMem(op, 0xFFFFFFEC, 4, 3), 0xFFFFFFFA, 0, 1, 0, "W DIV -20/3=-6");
            AssertX1ZSO(RunMem(op, 20, 4, 0xFFFFFFFD), 0xFFFFFFFA, 0, 1, 0, "W DIV 20/-3=-6");
            AssertX1ZSO(RunMem(op, 0xFFFFFFEC, 4, 0xFFFFFFFD), 6, 0, 0, 0, "W DIV -20/-3=6");
            AssertX1ZSO(RunMem(op, 0, 4, 5), 0, 1, 0, 0, "W DIV 0/5 (zero)");
            // -3/7 truncates toward zero -> 0 (Z=1).
            AssertX1ZSO(RunMem(op, 0xFFFFFFFD, 4, 7), 0, 1, 0, 0, "W DIV -3/7=0 (trunc)");
        }

        [Test]
        public void DivWord_IntMinOverAminusOne_Overflow()
        {
            // 0x80000000 / -1 : quotient stays INT_MIN, O=1, S=1 (B30: COND,MSGN overflow path).
            byte[] op = { 0x78, 0x40 };
            AssertX1ZSO(RunMem(op, 0x80000000, 4, 0xFFFFFFFF), 0x80000000, 0, 1, 1, "W DIV INTMIN/-1 (ovfl)");
        }

        [Test]
        public void DivWord_DivideByZero_SaturatesWithDividendSign()
        {
            byte[] op = { 0x78, 0x40 };
            // POSITIVE dividend -> saturate 0x7FFFFFFF, S=0 (B30 @024134 OR A,BM14 ST,LOAD).
            AssertX1ZSO(RunMem(op, 1000000, 4, 0), 0x7FFFFFFF, 0, 0, 0, "W DIV 1e6/0 (+sat)");
            // NEGATIVE dividend -> saturate 0x80000000, S=1 (B30 INTDN @024136 OR A,SARG=010200).
            AssertX1ZSO(RunMem(op, 0xFFF0BDC0, 4, 0), 0x80000000, 0, 1, 0, "W DIV neg/0 (-sat,S=1)");
        }

        // COVERAGE GAP (recorded): byte divide with a b.0 memory operand is the two-byte opcode
        // 0xFC4C (octal 176114), which has NO dispatch-map entry today - the microword engine throws.
        // Expectations kept so this validates once 0xFC4C is decoded. (The WORD div-by-zero sign
        // saturation adjudication is already fully LOCKED by DivWord_DivideByZero_SaturatesWithDividendSign.)
        [Test]
        public void DivByte_DivideByZero_And_IntMin()
        {
            byte[] op = { 0xFC, 0x4C, 0x40 };
            const string gap = "BY DIV b.0 (0xFC4C) undecoded two-byte opcode - coverage gap";
            // BY positive dividend / 0 -> 0x7F, S=0.
            AssertX1ZSO(RunMemGuarded(op, 100, 1, 0, gap), 0x7F, 0, 0, 0, "BY DIV 100/0 (+sat)");
            // BY negative dividend (-128) / 0 -> 0x80, S=1.
            AssertX1ZSO(RunMem(op, 0x80, 1, 0), 0x80, 0, 1, 0, "BY DIV -128/0 (-sat)");
            // BY INT_MIN(-128) / -1 -> 0x80, O=1, S=1.
            AssertX1ZSO(RunMem(op, 0x80, 1, 0xFF), 0x80, 0, 1, 1, "BY DIV -128/-1 (ovfl)");
        }

        // HALFWORD divide with a b.0 MEMORY operand = two-byte opcode 0xFC50 (Hn/, +n for X1..X4).
        // The BYTE form 0xFC4C was decoded 2026-07-30 but the HALF form was MISSED - a real blind spot
        // (engine threw "no dispatch entry"). Dispatch added 2026-08-02 -> DIVHW @002423 (entry 1299),
        // dataType 2 (H). Manual defines Z,S,O (NOT C). Same div-by-zero sign-saturation + INT_MIN/-1
        // overflow adjudication as the word/byte forms, scaled to 16 bits.
        [Test]
        public void DivHalf_SignMatrix_ZeroAndIntMin()
        {
            byte[] op = { 0xFC, 0x50, 0x40 };
            const string gap = "H DIV b.0 (0xFC50) undecoded two-byte opcode - coverage gap";
            // 20000/3 = 6666 (0x1A0A), truncates toward zero.
            AssertX1ZSO(RunMemGuarded(op, 20000, 2, 3, gap), 0x1A0A, 0, 0, 0, "H DIV 20000/3");
            // -20000/3 = -6666 (0xE5F6), S=1.
            AssertX1ZSO(RunMem(op, 0xB1E0, 2, 3), 0xE5F6, 0, 1, 0, "H DIV -20000/3=-6666");
            // POSITIVE dividend / 0 -> saturate 0x7FFF, S=0.
            AssertX1ZSO(RunMem(op, 10000, 2, 0), 0x7FFF, 0, 0, 0, "H DIV +/0 (+sat)");
            // NEGATIVE dividend (-32768) / 0 -> saturate 0x8000, S=1.
            AssertX1ZSO(RunMem(op, 0x8000, 2, 0), 0x8000, 0, 1, 0, "H DIV -/0 (-sat)");
            // INT_MIN(-32768) / -1 -> 0x8000, O=1, S=1.
            AssertX1ZSO(RunMem(op, 0x8000, 2, 0xFFFF), 0x8000, 0, 1, 1, "H DIV INTMIN/-1 (ovfl)");
        }

        // =========================================================================================
        // NEG  (W = {0x90})  §10.12 ; C=1 ONLY negating zero, O when INT_MIN negated
        // =========================================================================================

        [Test]
        public void NegWord_ManualFlags()
        {
            byte[] op = { 0x90 };
            // -(0) = 0 : the ONLY case that sets C ; also Z=1.
            AssertX1ZSCO(RunReg1(op, 0), 0, 1, 0, 1, 0, "W NEG 0 (carry+zero)");
            // -(5) = -5 : sign set, C=0.
            AssertX1ZSCO(RunReg1(op, 5), 0xFFFFFFFB, 0, 1, 0, 0, "W NEG 5");
            // -(INT_MIN) = INT_MIN : overflow, sign stays set, C=0.
            AssertX1ZSCO(RunReg1(op, 0x80000000), 0x80000000, 0, 1, 0, 1, "W NEG INTMIN (ovfl)");
            // -(-1) = 1 : all clear.
            AssertX1ZSCO(RunReg1(op, 0xFFFFFFFF), 1, 0, 0, 0, 0, "W NEG -1");
        }

        // =========================================================================================
        // ABS  (W = {0xFF,0x08})  §10.15 ; S is 0 UNCONDITIONALLY, O when INT_MIN negated, C unaffected
        // =========================================================================================

        [Test]
        public void AbsWord_ManualFlags()
        {
            byte[] op = { 0xFF, 0x08 };
            AssertX1ZSO(RunReg1(op, 0xFFFFFFFB), 5, 0, 0, 0, "W ABS -5=5");
            AssertX1ZSO(RunReg1(op, 5), 5, 0, 0, 0, "W ABS 5=5");
            AssertX1ZSO(RunReg1(op, 0), 0, 1, 0, 0, "W ABS 0 (zero)");

            // |INT_MIN| overflows: result stays 0x80000000, O=1. Result/Z/O are locked here.
            MacroInstructionOracle.Result rMin = RunReg1(op, 0x80000000);
            Assert.That(rMin.Micro.X[0], Is.EqualTo(0x80000000u), "W ABS INTMIN: X1");
            Assert.That(rMin.Micro.Zro, Is.EqualTo(0), "W ABS INTMIN: Z");
            Assert.That(rMin.Micro.Ovfl, Is.EqualTo(1), "W ABS INTMIN: O");

            // ADJUDICATED 2026-07-30 (B30 microcode is authority): ABS(INT_MIN) leaves S=1 - the
            // 0x80000000 result's sign bit. The ABS completion word @000264
            //   "C,ALU ALU,A-B ... A,SC14 B,SC5 D,ALU,REG37 ST,SAVA ... G,OOPS"
            // (and float ABSF @000265 "ALU,ANDCA ... ST,SAVA") latches ALL FOUR data-status bits from
            // the result via ST,SAVA, so S = result.signbit. The ND-500 Reference Manual §10.15
            // ("0 -> S" unconditional) is WRONG (same class as getbf/comp2/SMOVE-Z). The functional
            // CpuND500 (Abs.cs) + nd500x (Abs.c) were corrected to set S = isMinNegative to match.
            Assert.That(rMin.Micro.Sgn, Is.EqualTo(1),
                $"W ABS INTMIN: S=1 per B30 ST,SAVA @000264 on the result sign (microword returned " +
                $"{rMin.Micro.Sgn}, functional {rMin.Functional.Sgn})");
        }

        // =========================================================================================
        // MULAD  (BY = {0xFC,0xE8,0xD0,0xD1}; W = {0xA8,0xD0,0xD1})  §11.19
        //   Rn = Rn*x + y ; here x=r1=X1, y=r2=X2, Rn=X1  => X1 := X1*X1 + X2.
        //   C = carry OUT of the width-wide ADD (product-trunc + addend), O sticky over mul/add ovfl.
        // =========================================================================================

        [Test]
        public void MuladByte_AddCarryAndOverflow()
        {
            byte[] op = { 0xFC, 0xE8, 0xD0, 0xD1 };
            // 10*10=100, +200 = 300 -> byte 0x2C : the byte ADD carries out (300>255) -> C=1, O=0.
            AssertX1ZSCO(RunReg12(op, 10, 200), 0x2C, 0, 0, 1, 0, "BY MULAD 10*10+200 (add carry)");
            // 10*10=100, +127 = 227 -> byte 0xE3 : no byte carry (227<256) but 227 as signed byte is
            // -29 from two positive addends -> ADD signed overflow -> O=1, S=1, C=0.
            AssertX1ZSCO(RunReg12(op, 10, 127), 0xE3, 0, 1, 0, 1, "BY MULAD 10*10+127 (add ovfl)");
        }

        [Test]
        public void MuladWord_NoCarryNoOverflow()
        {
            byte[] op = { 0xA8, 0xD0, 0xD1 };
            // 10*10=100, +200 = 300 : fits a word, no carry, no overflow.
            AssertX1ZSCO(RunReg12(op, 10, 200), 300, 0, 0, 0, 0, "W MULAD 10*10+200");
        }

        // =========================================================================================
        // PSUM  (W = {0xFD,0x00,0xD0,0xD1})  §11.20
        //   x*y + Rn -> Rn ; here x=r1=X1, y=r2=X2, Rn=X1  => X1 := X1*X2 + X1.
        // =========================================================================================

        // FINDING (recorded): PSUM is NOT IMPLEMENTED in the microword engine - the operand route
        // "A,ALU,REG37" throws "not implemented yet" in OperandRouter.ReadA. So every PSUM golden
        // vector is un-exercised by the microword core (the sweep cannot cover PSUM at all today).
        // The manual-derived expectations below start validating the moment PSUM is implemented.
        [Test]
        public void PsumWord_ManualFlags()
        {
            byte[] op = { 0xFD, 0x00, 0xD0, 0xD1 };
            const string gap = "PSUM W (0xFD00) unimplemented microword operand route A,ALU,REG37";
            // 7*6 + 7 = 49 : all clear.
            AssertX1ZSCO(RunReg12Guarded(op, 7, 6, gap), 49, 0, 0, 0, 0, "W PSUM 7*6+7");
            // 2^30 * 4 = 2^32, + 2^30. The full-precision temp is 5368709120 (> 2^32), so the
            //   NAIVE manual reading (x*y+Rn as if 33-bit) would give carry-out C=1. That is NOT what
            //   the real B30 microcode computes, and this test hard-asserts the GROUND-TRUTH microword.
            //   The W-form PSUM multiply @002651 delivers a 32-bit product into SC7 (a 32-bit WRF cell):
            //   2^30 * 4 = 2^32 TRUNCATES to 0 in SC7. The multiply overflow IS caught (ST,SAVM @002652
            //   latches O from the AAP multiply-overflow -> O=1). The following add @002653
            //   "ALU,A+B A,ALU,REG37(=Rn) B,SC7 ... ST,ACCA" is then 0x40000000 + 0x00000000 = 0x40000000
            //   with NO carry, so the microcode-faithful carry is C=0 (ST,ACCA copies the add's carry;
            //   ST,ACCA only makes O sticky, never C). The functional CpuND500 keeps full precision and
            //   reports C=1 (surfaced as func=1) - a functional/golden blind spot, exactly what a
            //   manual-derived microword test is here to catch. Verified C=0 is faithful by raw-decoding
            //   @002651 (D,SC7, 32-bit) + @002653 (OR_ENABLE off, add of Rn + truncated SC7).
            //   [PSUM carry adjudication 2026-07-30: microword-authoritative C=0, was mis-derived as 1.]
            AssertX1ZSCO(RunReg12(op, 0x40000000, 4), 0x40000000, 0, 0, 0, 1, "W PSUM 2^30*4+2^30 (mul ovfl, product truncates -> C=0, O=1)");
        }
    }
}
