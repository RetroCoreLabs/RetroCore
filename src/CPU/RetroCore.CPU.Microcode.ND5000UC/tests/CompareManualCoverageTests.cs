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
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 COMPARE family
    /// (COMP / COMP2 / TEST / SCOMP; PCOMP is packed-BCD and owned by another agent - audited
    /// only, no test written here). Part of the no-blind-spots coverage audit
    /// (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED
    /// from the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction
    /// to any bug shared by both cores (or to a functional-core error). Per
    /// <c>feedback_manual_validated_instruction_tests</c>, every expected value below is derived by
    /// hand from the ND-500 Reference Manual (Ch.10.9-10.11, 14.10) and the real B30 microcode via
    /// the nd500x microcode-traced reference (<c>~/repos/nd500x/docs/instruction-reference/COMPARE.md</c>)
    /// - NOT by running either core. Assertions are on the GROUND-TRUTH microword engine
    /// (<c>r.Micro</c>); the functional value is only surfaced in the failure message for triage.</para>
    ///
    /// <para><b>Status-bit polarity + layout.</b> ST1 bit layout (nd5000-microcode skill / NDIX
    /// trap.h): Z=bit5, C=bit6, S=bit7, O=bit9. <see cref="MacroOracleState"/> normalises each to
    /// 0/1 (<c>Zro/Cry/Sgn/Ovfl</c>). The cases drive every manual-affected bit in BOTH polarities.</para>
    ///
    /// <para><b>ND-500 COMPARE flag conventions (manual + microcode cited):</b> COMP (§10.9),
    /// COMP2 (§10.10) and TEST (§10.11) all latch status via <c>ST,SAVC</c> (CpuND5000UC.cs case 5,
    /// verified against COMP microcode @000241 / TEST @000250 and nd500x COMPARE.md):
    /// <list type="bullet">
    ///   <item><c>Z</c> = (diff == 0).</item>
    ///   <item><c>C</c> = carry-out of the two's-complement subtract = 1 iff NO borrow
    ///         (op1 &gt;= op2 UNSIGNED). For TEST the subtrahend is 0 so C = 1 ALWAYS (integer).</item>
    ///   <item><c>S</c> = "true comparison" sign = signbit(diff) XOR overflow(diff). This equals the
    ///         SIGNED relation op1 &lt; op2 (overflow is folded into the corrected sign).</item>
    ///   <item><c>O</c> = 0 ALWAYS (manual line-4040: O is not listed for compares, and the overflow
    ///         is consumed by the ST,SAVC sign correction).</item>
    /// </list>
    /// Compares write NEITHER a register NOR memory - only the four data-status bits change.</para>
    ///
    /// <para><b>KNOWN-OPEN width-masking defect (deliberately RED here, never skipped).</b> The
    /// microword does NOT mask a byte/half operand to its datatype width before the B-A subtract
    /// (CpuND5000UC.cs:1719-1725: "The 28 BY/H comp-carry diverges have a DIFFERENT root cause -
    /// operands not byte-masked before the B-A"). Per the manual, byte/half compares MUST mask both
    /// inputs to the datatype width, so dirty high bits must not affect the result. The
    /// <c>WidthMasking_*</c> tests assert the MANUAL-correct value and therefore HARD-FAIL until the
    /// masking is fixed (Ronny's rule: known-broken behaviour stays RED, it is not given a skip).</para>
    ///
    /// <para>Operand encodings lifted (encoding only, NOT expected values) from the golden corpus:
    /// COMP/TEST single-operand word/byte/half use a <c>b.0</c> MEMORY operand <c>{opcode.., 0x40}</c>
    /// with base register B = 8192; COMP2 uses two register operands <c>0xD0 (=i1), 0xD1 (=i2)</c>;
    /// SCOMP uses two 8-byte string descriptors (len@+0, addr@+4, big-endian) at B+0 and B+8.</para>
    /// </remarks>
    [TestFixture]
    public class CompareManualCoverageTests
    {
        private const uint B = 8192;   // base register / b.0 memory-operand address

        // Register-operand descriptor bytes (verified vs the COMPARE_comp2 corpus: i1=0xD0, i2=0xD1).
        private const byte I1 = 0xD0;
        private const byte I2 = 0xD1;

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>
        /// COMP form: Rn - operand, where Rn = i1 (seeded) and the operand is a b.0 MEMORY cell of
        /// the given width seeded at B. No register/memory is written; only flags change.
        /// </summary>
        private static MacroInstructionOracle.Result RunCmpMem(byte[] code, uint rn, byte width, uint operand)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = rn;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, operand) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        /// <summary>
        /// TEST form: operand - 0, where the operand is a b.0 MEMORY cell of the given width at B.
        /// TEST has NO implicit register - the compare is against the constant zero.
        /// </summary>
        private static MacroInstructionOracle.Result RunTestMem(byte[] code, byte width, uint operand)
        {
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, operand) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        /// <summary>COMP2 form: op1 - op2 with op1 = i1, op2 = i2 (both register operands).</summary>
        private static MacroInstructionOracle.Result RunCmp2Reg(byte[] code, uint op1, uint op2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = op1;
            seed.X[1] = op2;
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        /// <summary>Hard-assert the four main status bits against manual-derived values.</summary>
        private static void AssertZSCO(MacroInstructionOracle.Result r, int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        /// <summary>Hard-assert only Z and S (used where the manual C/O is uncertain - e.g. SCOMP).</summary>
        private static void AssertZS(MacroInstructionOracle.Result r, int z, int s, string what)
        {
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
        }

        // =========================================================================================
        // COMP - register compare (Rn - operand).  §10.9
        //   BY1 = 0x30 ; W1 = 0x34 ; H1 = 0xFC1C.  Operand read at datatype width from b.0.
        //   Z=(diff==0); C=1 iff Rn>=op unsigned; S=signbit(diff)XOR ovf (== Rn<op SIGNED); O=0.
        //   Microcode COMP @000241 "ALU,B-A CRY,ONE TYP,DR ... ST,SAVC" (CpuND5000UC.cs case 5).
        // =========================================================================================

        [Test]
        public void CompWord_SignBorrowMatrix_ManualFlags()
        {
            byte[] op = { 0x34, 0x40 };   // W1 comp b.0

            // op1 > op2 : no borrow -> C=1 ; positive diff -> S=0 ; not equal -> Z=0.
            AssertZSCO(RunCmpMem(op, 10, 4, 3), 0, 0, 1, 0, "W COMP 10 vs 3 (>)");
            // op1 == op2 : Z=1, no borrow -> C=1, S=0.
            AssertZSCO(RunCmpMem(op, 5, 4, 5), 1, 0, 1, 0, "W COMP 5 vs 5 (==)");
            // op1 < op2 : borrow -> C=0 ; negative diff -> S=1.
            AssertZSCO(RunCmpMem(op, 3, 4, 10), 0, 1, 0, 0, "W COMP 3 vs 10 (<)");
            // zero vs zero : Z=1, C=1 (0>=0), S=0.
            AssertZSCO(RunCmpMem(op, 0, 4, 0), 1, 0, 1, 0, "W COMP 0 vs 0 (zero)");

            // -1 vs 0 : signed -1<0 -> S=1 ; unsigned 0xFFFFFFFF>=0 -> C=1 (S and C DISAGREE).
            AssertZSCO(RunCmpMem(op, 0xFFFFFFFF, 4, 0), 0, 1, 1, 0, "W COMP -1 vs 0 (S!=C)");
            // 0 vs -1 : signed 0>-1 -> S=0 ; unsigned 0<0xFFFFFFFF -> C=0.
            AssertZSCO(RunCmpMem(op, 0, 4, 0xFFFFFFFF), 0, 0, 0, 0, "W COMP 0 vs -1");

            // INT_MAX vs INT_MIN : signed max>min -> S=0 (overflow FOLDED into corrected sign) ;
            //   unsigned 0x7FFFFFFF<0x80000000 -> C=0 ; O stays 0 (consumed into S).
            AssertZSCO(RunCmpMem(op, 0x7FFFFFFF, 4, 0x80000000), 0, 0, 0, 0, "W COMP INTMAX vs INTMIN (ovfl->S)");
            // INT_MIN vs INT_MAX : signed min<max -> S=1 ; unsigned 0x80000000>=0x7FFFFFFF -> C=1.
            AssertZSCO(RunCmpMem(op, 0x80000000, 4, 0x7FFFFFFF), 0, 1, 1, 0, "W COMP INTMIN vs INTMAX (ovfl->S)");
        }

        [Test]
        public void CompWord_LeavesRegisterUnchanged_ManualBehaviour()
        {
            // COMP discards the difference - Rn (i1) is NOT written (Manual §10.9 "no register written").
            byte[] op = { 0x34, 0x40 };
            MacroInstructionOracle.Result r = RunCmpMem(op, 0x12345678, 4, 0x00000001);
            Assert.That(r.Micro.X[0], Is.EqualTo(0x12345678u), "W COMP must not write the compared register");
        }

        [Test]
        public void CompByte_CleanOperands_SignBorrowMatrix_ManualFlags()
        {
            // BYTE compare with CLEAN operands (high bits zero) - the width defect below does NOT bite
            // here, so these are the GREEN byte anchors. All values chosen positive so sign follows
            // from the true 32-bit diff regardless of extension.
            byte[] op = { 0x30, 0x40 };   // BY1 comp b.0

            AssertZSCO(RunCmpMem(op, 0x05, 1, 0x05), 1, 0, 1, 0, "BY COMP 5 vs 5 (==)");
            AssertZSCO(RunCmpMem(op, 0x10, 1, 0x05), 0, 0, 1, 0, "BY COMP 16 vs 5 (>)");
            AssertZSCO(RunCmpMem(op, 0x05, 1, 0x10), 0, 1, 0, 0, "BY COMP 5 vs 16 (<)");
        }

        [Test]
        public void CompHalf_CleanOperands_SignBorrowMatrix_ManualFlags()
        {
            byte[] op = { 0xFC, 0x1C, 0x40 };   // H1 comp b.0 (two-byte opcode 0xFC1C)

            AssertZSCO(RunCmpMem(op, 0x0005, 2, 0x0005), 1, 0, 1, 0, "H COMP 5 vs 5 (==)");
            AssertZSCO(RunCmpMem(op, 0x1000, 2, 0x0005), 0, 0, 1, 0, "H COMP 0x1000 vs 5 (>)");
            AssertZSCO(RunCmpMem(op, 0x0005, 2, 0x0010), 0, 1, 0, 0, "H COMP 5 vs 16 (<)");
        }

        // =========================================================================================
        // COMP2 - compare two operands (op1 - op2), both register operands i1,i2.  §10.10
        //   BY = 0x2D ; W = 0x2E ; H = 0xFC16. Same ST,SAVC flag model as COMP.
        // =========================================================================================

        [Test]
        public void Comp2Word_SignBorrowMatrix_ManualFlags()
        {
            byte[] op = { 0x2E, I1, I2 };   // W comp2 i1,i2

            AssertZSCO(RunCmp2Reg(op, 10, 3), 0, 0, 1, 0, "W COMP2 10 vs 3 (>)");
            AssertZSCO(RunCmp2Reg(op, 5, 5), 1, 0, 1, 0, "W COMP2 5 vs 5 (==)");
            AssertZSCO(RunCmp2Reg(op, 3, 10), 0, 1, 0, 0, "W COMP2 3 vs 10 (<)");
            AssertZSCO(RunCmp2Reg(op, 0xFFFFFFFF, 0), 0, 1, 1, 0, "W COMP2 -1 vs 0 (S!=C)");
            AssertZSCO(RunCmp2Reg(op, 0x7FFFFFFF, 0x80000000), 0, 0, 0, 0, "W COMP2 INTMAX vs INTMIN (ovfl->S)");
            AssertZSCO(RunCmp2Reg(op, 0x80000000, 0x7FFFFFFF), 0, 1, 1, 0, "W COMP2 INTMIN vs INTMAX (ovfl->S)");
        }

        [Test]
        public void Comp2Word_LeavesBothRegistersUnchanged_ManualBehaviour()
        {
            byte[] op = { 0x2E, I1, I2 };
            MacroInstructionOracle.Result r = RunCmp2Reg(op, 0xAAAAAAAA, 0x55555555);
            Assert.That(r.Micro.X[0], Is.EqualTo(0xAAAAAAAAu), "W COMP2 must not write op1 (i1)");
            Assert.That(r.Micro.X[1], Is.EqualTo(0x55555555u), "W COMP2 must not write op2 (i2)");
        }

        // =========================================================================================
        // TEST - test against zero (operand - 0).  §10.11
        //   BY = 0x42 ; W = 0x44 ; F = 0x45. Z=(op==0); C=1 ALWAYS (integer, subtracting 0 never
        //   borrows); S=signbit(op); O=0. The C=1-always property is the polarity the corpus locks
        //   in one direction (matrix test 0x44: cClr=false) - here it is pinned to the MANUAL.
        // =========================================================================================

        [Test]
        public void TestWord_ZeroSignMatrix_CarryAlwaysSet_ManualFlags()
        {
            byte[] op = { 0x44, 0x40 };   // W test b.0

            AssertZSCO(RunTestMem(op, 4, 0), 1, 0, 1, 0, "W TEST 0 (zero)");
            AssertZSCO(RunTestMem(op, 4, 5), 0, 0, 1, 0, "W TEST +5");
            AssertZSCO(RunTestMem(op, 4, 0x80000000), 0, 1, 1, 0, "W TEST INTMIN (neg)");
            AssertZSCO(RunTestMem(op, 4, 0xFFFFFFFF), 0, 1, 1, 0, "W TEST -1 (neg)");
            AssertZSCO(RunTestMem(op, 4, 0x7FFFFFFF), 0, 0, 1, 0, "W TEST INTMAX (pos)");
        }

        [Test]
        public void TestByte_CleanOperands_ManualFlags()
        {
            // Unambiguous byte TEST cases (zero + positive) - sign is 0 regardless of byte extension.
            byte[] op = { 0x42, 0x40 };   // BY test b.0
            AssertZSCO(RunTestMem(op, 1, 0x00), 1, 0, 1, 0, "BY TEST 0 (zero)");
            AssertZSCO(RunTestMem(op, 1, 0x7F), 0, 0, 1, 0, "BY TEST 0x7F (pos)");
        }

        // =========================================================================================
        // TEST - single-precision FLOAT (F TEST, 0x45).  §10.11
        //   Float flag model DIFFERS from integer: Z=(value==0.0), S=signbit, and C is CLEARED
        //   (NOT forced to 1 like integer TEST) - nd500x COMPARE.md TEST float. This anchors the
        //   float-vs-integer C distinction (float C=0) in BOTH Z polarities.
        // =========================================================================================

        [Test]
        public void TestFloat_ZeroAndNonZero_CarryClear_ManualFlags()
        {
            byte[] op = { 0x45, 0x40 };   // F test b.0 (single float, 4 bytes)
            // 0.0 is all-zero in the ND-500 float format -> Z=1, S=0, C=0 (float clears carry), O=0.
            AssertZSCO(RunTestMem(op, 4, 0x00000000), 1, 0, 0, 0, "F TEST 0.0 (zero, C=0)");
            // A non-zero positive pattern -> Z=0, C still 0 (float never sets carry). S left unasserted
            // (ND-500 float sign is bit31 but the magnitude field is not validated here).
            MacroInstructionOracle.Result r = RunTestMem(op, 4, 0x40000000);
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "F TEST non-zero: Z=0 (func=" + r.Functional.Zro + ")");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "F TEST non-zero: C=0 (float clears carry)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "F TEST non-zero: O=0");
        }

        // =========================================================================================
        // WIDTH-MASKING defect (KNOWN-OPEN, deliberately RED - never skipped).
        //   Manual: byte/half compares mask BOTH inputs to the datatype width, so dirty high bits
        //   must not change the result. CpuND5000UC.cs:1719-1725 records that the microword does NOT
        //   mask the register operand before the B-A subtract. These tests assert the MANUAL-correct
        //   value and stay RED until the masking is added, then flip GREEN automatically.
        // =========================================================================================

        [Test]
        public void WidthMasking_ByteComp_DirtyHighBits_MustNotAffectResult_ManualFlags()
        {
            // BY COMP: register i1 = 0x00000105 (dirty high bits, low byte 0x05) vs byte operand 0x05.
            // Byte-masked: 0x05 - 0x05 = 0 -> Z=1, C=1, S=0. Microword (unmasked) computes
            // 0x105 - 0x05 = 0x100 -> Z=0, so this HARD-FAILS until the width mask is added.
            byte[] op = { 0x30, 0x40 };   // BY1 comp b.0
            AssertZSCO(RunCmpMem(op, 0x00000105, 1, 0x05), 1, 0, 1, 0,
                "BY COMP dirty-high 0x105 vs 5 -> byte 5==5 (KNOWN-OPEN width mask, expected RED)");
        }

        [Test]
        public void WidthMasking_HalfComp_DirtyHighBits_MustNotAffectResult_ManualFlags()
        {
            // H COMP: i1 = 0x00010005 (dirty high half, low half 0x0005) vs half operand 0x0005.
            // Half-masked: 0x0005 - 0x0005 = 0 -> Z=1, C=1, S=0. Unmasked microword: 0x10005 - 5 =
            // 0x10000 -> Z=0. HARD-FAILS until masking is fixed.
            byte[] op = { 0xFC, 0x1C, 0x40 };   // H1 comp b.0
            AssertZSCO(RunCmpMem(op, 0x00010005, 2, 0x0005), 1, 0, 1, 0,
                "H COMP dirty-high 0x10005 vs 5 -> half 5==5 (KNOWN-OPEN width mask, expected RED)");
        }

        [Test]
        public void WidthMasking_ByteComp2_DirtyHighBits_MustNotAffectResult_ManualFlags()
        {
            // BY COMP2: i1 = 0x00000105, i2 = 0x00000005. Byte-masked both -> 0x05 vs 0x05 equal ->
            // Z=1,C=1,S=0. Unmasked microword: 0x105 - 0x05 = 0x100 -> Z=0. HARD-FAILS until fixed.
            byte[] op = { 0x2D, I1, I2 };   // BY comp2 i1,i2
            AssertZSCO(RunCmp2Reg(op, 0x00000105, 0x00000005), 1, 0, 1, 0,
                "BY COMP2 dirty-high 0x105 vs 5 -> byte 5==5 (KNOWN-OPEN width mask, expected RED)");
        }

        [Test]
        public void WidthMasking_ByteTest_NegativeByteSign_ManualFlags()
        {
            // BY TEST of a byte whose bit7 (the byte sign) is set. Manual byte TEST: S = signbit of
            // the BYTE = 1; Z=0; C=1 (integer TEST always). If the microword takes the sign from
            // bit31 of a zero-extended byte (0x00000080), S would read 0 -> this HARD-FAILS and
            // pins the byte-sign requirement. If it sign-extends (0xFFFFFF80) it is already correct.
            byte[] op = { 0x42, 0x40 };   // BY test b.0
            AssertZSCO(RunTestMem(op, 1, 0x80), 0, 1, 1, 0,
                "BY TEST 0x80 -> byte sign bit7 set -> S=1 (width/sign requirement)");
        }

        // =========================================================================================
        // SCOMP - byte string compare (manual §14.10; filed under COMPARE by category).
        //   Opcode 0xFDAC. Two 8-byte string descriptors (len@+0, addr@+4, big-endian) at B+0 and
        //   B+8; running indices in i1 (source-1) and i2 (source-2). Bytes are UNSIGNED.
        //   Canonical flag table (nd500x COMPARE.md, cross-checked vs the un-garbled SCOTR §14.11):
        //     exact match      -> Z=1 S=0, i1/i2 -> next element
        //     src1 < src2      -> Z=0 S=1, i1/i2 -> differing (byte) or next (length) element
        //     src1 > src2      -> Z=0 S=0
        //   C/O are documented as CLEARED for string ops but the trace does NOT fully resolve
        //   whether the hardware forces C=0, so only Z, S and the index results are hard-asserted.
        // =========================================================================================

        // Descriptor / string placement mirrors the COMPARE_scomp corpus exactly:
        //   desc1 @ B(+0)  : len@8192, addr@8196 = 0x2100 (8448)  -> source-1 bytes @ 8448
        //   desc2 @ B(+8)  : len@8200, addr@8204 = 0x2200 (8704)  -> source-2 bytes @ 8704
        private const uint Str1Addr = 0x2100;   // 8448
        private const uint Str2Addr = 0x2200;   // 8704

        private static MacroInstructionOracle.Result RunScomp(byte[] s1, byte[] s2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0;   // i1 running index (source-1)
            seed.X[1] = 0;   // i2 running index (source-2)

            // Two descriptors + the two string bodies. MemCell width 4 writes the big-endian
            // length/address fields; width-1 cells write each string byte.
            int total = 4 + s1.Length + s2.Length;
            MacroInstructionOracle.MemCell[] memSeed = new MacroInstructionOracle.MemCell[total];
            int k = 0;
            memSeed[k++] = new MacroInstructionOracle.MemCell(B + 0, 4, (uint)s1.Length);     // desc1 length
            memSeed[k++] = new MacroInstructionOracle.MemCell(B + 4, 4, Str1Addr);            // desc1 address
            memSeed[k++] = new MacroInstructionOracle.MemCell(B + 8, 4, (uint)s2.Length);     // desc2 length
            memSeed[k++] = new MacroInstructionOracle.MemCell(B + 12, 4, Str2Addr);           // desc2 address
            for (int i = 0; i < s1.Length; i++)
            {
                memSeed[k++] = new MacroInstructionOracle.MemCell(Str1Addr + (uint)i, 1, s1[i]);
            }
            for (int i = 0; i < s2.Length; i++)
            {
                memSeed[k++] = new MacroInstructionOracle.MemCell(Str2Addr + (uint)i, 1, s2[i]);
            }

            byte[] code = { 0xFD, 0xAC, 0x40, 0x42 };   // BY SCOMP (desc1 @ B+0, desc2 @ B+8)
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        [Test]
        public void Scomp_EqualStrings_SetsZ_Microword()
        {
            // "ABC" vs "ABC" : exact match -> Z=1, S=0, indices advance to the next element (3).
            MacroInstructionOracle.Result r = RunScomp(
                new byte[] { 65, 66, 67 }, new byte[] { 65, 66, 67 });
            AssertZS(r, 1, 0, "SCOMP ABC==ABC");
            Assert.That(r.Micro.X[0], Is.EqualTo(3u), "SCOMP equal: i1 -> next element (3)");
            Assert.That(r.Micro.X[1], Is.EqualTo(3u), "SCOMP equal: i2 -> next element (3)");
        }

        [Test]
        public void Scomp_Source1Less_SetsSign_Microword()
        {
            // "ABC" vs "DEF" : first byte differs, src1 < src2 -> Z=0, S=1, indices at the differing
            // element (0).
            MacroInstructionOracle.Result r = RunScomp(
                new byte[] { 65, 66, 67 }, new byte[] { 68, 69, 70 });
            AssertZS(r, 0, 1, "SCOMP ABC<DEF");
            Assert.That(r.Micro.X[0], Is.EqualTo(0u), "SCOMP byte-diff: i1 -> differing element (0)");
            Assert.That(r.Micro.X[1], Is.EqualTo(0u), "SCOMP byte-diff: i2 -> differing element (0)");
        }

        [Test]
        public void Scomp_Source1Greater_ClearsSign_Microword()
        {
            // "DEF" vs "ABC" : src1 > src2 -> Z=0, S=0.
            MacroInstructionOracle.Result r = RunScomp(
                new byte[] { 68, 69, 70 }, new byte[] { 65, 66, 67 });
            AssertZS(r, 0, 0, "SCOMP DEF>ABC");
            Assert.That(r.Micro.X[0], Is.EqualTo(0u), "SCOMP byte-diff: i1 -> differing element (0)");
        }

        [Test]
        public void Scomp_ShorterIsLess_SetsSign_Microword()
        {
            // "AB" (len 2) vs "ABC" (len 3) : common prefix matches, source-1 ends first ->
            // src1 < src2 -> Z=0, S=1, indices at the length-end element (2).
            MacroInstructionOracle.Result r = RunScomp(
                new byte[] { 65, 66 }, new byte[] { 65, 66, 67 });
            AssertZS(r, 0, 1, "SCOMP AB<ABC (shorter is less)");
            Assert.That(r.Micro.X[0], Is.EqualTo(2u), "SCOMP length-end: i1 -> next element (2)");
            Assert.That(r.Micro.X[1], Is.EqualTo(2u), "SCOMP length-end: i2 -> next element (2)");
        }

        [Test]
        public void Scomp_LongerIsGreater_ClearsSign_Microword()
        {
            // "ABC" (len 3) vs "AB" (len 2) : source-1 longer -> src1 > src2 -> Z=0, S=0.
            MacroInstructionOracle.Result r = RunScomp(
                new byte[] { 65, 66, 67 }, new byte[] { 65, 66 });
            AssertZS(r, 0, 0, "SCOMP ABC>AB (longer is greater)");
            Assert.That(r.Micro.X[0], Is.EqualTo(2u), "SCOMP length-end: i1 -> next element (2)");
            Assert.That(r.Micro.X[1], Is.EqualTo(2u), "SCOMP length-end: i2 -> next element (2)");
        }

        // =========================================================================================
        // PCOMP - packed-decimal (BCD) compare (0xFEB3).  §17.5
        //   OUT OF SCOPE FOR THIS AGENT: packed-BCD is owned by another agent's lane
        //   (project_nd5000_bcd_owned_by_other_agent). Audited only - adjudication BCD-OTHER-AGENT
        //   in docs\coverage-patches\COMPARE.json. Intentionally NO test is written here.
        // =========================================================================================
    }
}
