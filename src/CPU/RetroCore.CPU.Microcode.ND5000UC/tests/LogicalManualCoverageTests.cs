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
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 LOGICAL family
    /// (AND / OR / XOR / INV / INVC). Part of the no-blind-spots coverage audit
    /// (COVERAGE-AUDIT-PLAN-2026-07-29.md, category LOGICAL, 53 variants).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from
    /// the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to a
    /// bug shared by both cores (or a functional-core error). Per
    /// <c>feedback_manual_validated_instruction_tests</c>, the expected result and status bits below
    /// are derived BY HAND from the ND-500 Reference Manual and the real A30/B30 microcode - NOT by
    /// running either core. They hard-assert the GROUND-TRUTH microword engine (<c>r.Micro</c>); the
    /// functional value is only surfaced in the failure message for triage.</para>
    ///
    /// <para><b>Status-bit polarity (the blind spot this file closes).</b> ST1 bit layout
    /// (nd5000-microcode skill / NDIX trap.h): Z=bit5, C=bit6, S=bit7, O=bit9;
    /// <see cref="MacroOracleState"/> normalises each to 0/1. The coverage matrix shows every LOGICAL
    /// golden variant leaves C and O CLEAR only (cSet/oSet all false), and many exercise Z or S in a
    /// single polarity. These cases drive Z BOTH ways, S BOTH ways (from the datatype-width sign
    /// bit), and assert C and O are CLEAR on every AND/OR/XOR/INV case - the polarity the golden
    /// never records.</para>
    ///
    /// <para><b>ND-500 flag rules (manual + microcode cited, from nd500x
    /// docs/instruction-reference/LOGICAL.md tracing MICRO-5800-A30.md):</b>
    /// AND (10.21 @000341) / OR (10.22 @000344) / XOR (10.23 @000347): a logical ALU function
    /// produces carry-out 0 and overflow 0, and ST,SAVA saves those zeros, so <b>C=0, O=0
    /// UNCONDITIONALLY</b> (also reinforced by Reference-Manual rule 4040 "all data status bits not
    /// mentioned are reset"); Z = (result==0); S = result sign bit at the datatype width (BY bit7 /
    /// H bit15 / W bit31); BY/H/BI zero-fill the upper part of Rn. INV (10.13 @000260, ALU,ADIRC
    /// one's-complement): same - C=0, O=0, Z/S conditional, no operand, no traps. INVC (10.14
    /// @000261, Rn := ~Rn + C via an ARITHMETIC A-B+carry): C and O are GENUINE - C = carry-out,
    /// O = signed overflow, plus the integer-overflow trap.</para>
    ///
    /// <para><b>Operand encoding (lifted from the golden corpus, encoding only - values are
    /// manual-derived):</b> the BY/H/W forms take a <c>b.0</c> MEMORY operand (byte <c>0x40</c>) at
    /// the base register B (seeded to <see cref="B"/>); INV/INVC are register-only (no operand byte);
    /// the BI forms take a B-relative bit operand (<c>0xC1</c> + 1-byte displacement).</para>
    ///
    /// <para><b>Recorded coverage gaps (undecoded, HARD-FAIL - never skipped).</b> The dispatch map
    /// (DispatchMapB30.g.cs) has NO entry for AND-BI (0xFDCC-0xFDCF) or XOR-BI (0xFDFC-0xFDFF), so
    /// the microword engine throws on them today; the guarded tests below keep the manual-derived
    /// expectation and stay RED until those two-byte opcodes are decoded. OR-BI (0xFDF8-0xFDFB) and
    /// INV-BI (0xFE10) ARE mapped and are covered live.</para>
    /// </remarks>
    [TestFixture]
    public class LogicalManualCoverageTests
    {
        private const uint B = 8192;   // base register / b.0 memory-operand address
        private const byte MemB0 = 0x40;   // "b.0" memory operand descriptor (B-relative, disp 0)

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>
        /// Run a BY/H/W logical instruction whose operand is the b.0 MEMORY operand. The target
        /// register Rn is X[<paramref name="idx"/>] (n-1); it is seeded with <paramref name="reg"/>,
        /// and the memory operand (datatype width) is seeded at B.
        /// </summary>
        private static MacroInstructionOracle.Result RunMem(byte[] code, int idx, uint reg,
            byte width, uint operand)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[idx] = reg;
            MacroInstructionOracle.MemCell[] memSeed =
                { new MacroInstructionOracle.MemCell(B, width, operand) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        /// <summary>
        /// Memory-operand run that HARD-FAILS (red) when the microword engine reports an UNSUPPORTED
        /// opcode / operand-select. A coverage gap (undecoded two-byte opcode) is a REAL defect that
        /// must stay visible as a failing test - never a skip. The manual-derived expectation is
        /// preserved and the test flips green the day the opcode is decoded.
        /// (Ronny: failed tests are not to be given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunMemGuarded(byte[] code, int idx, uint reg,
            byte width, uint operand, string gap)
        {
            try
            {
                return RunMem(code, idx, reg, width, operand);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>Run a register-only instruction (INV / INV-BI) with target X[idx] seeded.</summary>
        private static MacroInstructionOracle.Result RunReg(byte[] code, int idx, uint val)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[idx] = val;
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        /// <summary>
        /// Run INVC (W, register-only) with X1 = <paramref name="reg"/> and the carry flag seeded to
        /// <paramref name="carryIn"/>. INVC computes Rn := ~Rn + C, so the incoming Carry is a real
        /// input. Guarded: a microword throw is a HARD-FAIL, not a skip.
        /// </summary>
        private static MacroInstructionOracle.Result RunInvcGuarded(uint reg, int carryIn, string gap)
        {
            byte[] code = { 0xFF, 0x10 };   // W1 INVC
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = reg;
            seed.Cry = carryIn;
            try
            {
                return MacroInstructionOracle.RunBoth(code, seed);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable
            }
        }

        /// <summary>Hard-assert X[idx] and the four main status bits against manual-derived values.</summary>
        private static void AssertX(MacroInstructionOracle.Result r, int idx, uint x,
            int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.X[idx], Is.EqualTo(x), $"{what}: X{idx + 1} (func={r.Functional.X[idx]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // =========================================================================================
        // AND  (W = {0xE4,0x40}; BY = {0xFC,0x90,0x40}; H = {0xFC,0x94,0x40})   §10.21 @000341
        //   result=0 -> Z ; sign(datatype MSB) -> S ; C=0 and O=0 UNCONDITIONALLY (logical ALU).
        // =========================================================================================

        [Test]
        public void AndWord_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xE4, MemB0 };
            // Truth-table anchor: bitwise AND, nonzero, bit31 clear -> Z=0,S=0, C/O clear.
            AssertX(RunMem(op, 0, 0xFF00FF00, 4, 0x0FF00FF0), 0, 0x0F000F00, 0, 0, 0, 0, "W AND truth");
            // Annihilator x AND 0 = 0 -> Z=1 polarity, S=0, C=0, O=0.
            AssertX(RunMem(op, 0, 0x12345678, 4, 0x00000000), 0, 0x00000000, 1, 0, 0, 0, "W AND x&0=0");
            // All-ones AND all-ones = all-ones -> S=1 polarity (bit31 set), Z=0.
            AssertX(RunMem(op, 0, 0xFFFFFFFF, 4, 0xFFFFFFFF), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W AND -1&-1");
            // Isolate the sign bit: S=1, C=0, O=0.
            AssertX(RunMem(op, 0, 0xFFFFFFFF, 4, 0x80000000), 0, 0x80000000, 0, 1, 0, 0, "W AND sign");
            // High value with bit31 clear: S=0 polarity, Z=0.
            AssertX(RunMem(op, 0, 0xFFFFFFFF, 4, 0x7FFFFFFF), 0, 0x7FFFFFFF, 0, 0, 0, 0, "W AND +max");
        }

        [Test]
        public void AndByte_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0x90, MemB0 };
            AssertX(RunMem(op, 0, 0xF0, 1, 0x3C), 0, 0x30, 0, 0, 0, 0, "BY AND truth");
            AssertX(RunMem(op, 0, 0xAB, 1, 0x00), 0, 0x00, 1, 0, 0, 0, "BY AND x&0=0");
            AssertX(RunMem(op, 0, 0xFF, 1, 0xFF), 0, 0xFF, 0, 1, 0, 0, "BY AND all-ones (S,bit7)");
            AssertX(RunMem(op, 0, 0xFF, 1, 0x80), 0, 0x80, 0, 1, 0, 0, "BY AND sign (bit7)");
            AssertX(RunMem(op, 0, 0xFF, 1, 0x7F), 0, 0x7F, 0, 0, 0, 0, "BY AND +max (S=0)");
        }

        [Test]
        public void AndHalf_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0x94, MemB0 };
            AssertX(RunMem(op, 0, 0xFF00, 2, 0x0FF0), 0, 0x0F00, 0, 0, 0, 0, "H AND truth");
            AssertX(RunMem(op, 0, 0x1234, 2, 0x0000), 0, 0x0000, 1, 0, 0, 0, "H AND x&0=0");
            AssertX(RunMem(op, 0, 0xFFFF, 2, 0xFFFF), 0, 0xFFFF, 0, 1, 0, 0, "H AND all-ones (S,bit15)");
            AssertX(RunMem(op, 0, 0xFFFF, 2, 0x8000), 0, 0x8000, 0, 1, 0, 0, "H AND sign (bit15)");
            AssertX(RunMem(op, 0, 0xFFFF, 2, 0x7FFF), 0, 0x7FFF, 0, 0, 0, 0, "H AND +max (S=0)");
        }

        // =========================================================================================
        // OR  (W = {0xA0,0x40}; BY = {0xFC,0x98,0x40}; H = {0xFC,0x9C,0x40})   §10.22 @000344
        //   NB: the OR-word golden never records Z=1 (matrix zSet=false) - the 0|0=0 case closes it.
        // =========================================================================================

        [Test]
        public void OrWord_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xA0, MemB0 };
            // Complementary halves OR to all-ones -> S=1, Z=0.
            AssertX(RunMem(op, 0, 0xF0F0F0F0, 4, 0x0F0F0F0F), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W OR halves");
            // 0|0=0 -> the Z=1 polarity the OR-word golden misses. C=0, O=0.
            AssertX(RunMem(op, 0, 0x00000000, 4, 0x00000000), 0, 0x00000000, 1, 0, 0, 0, "W OR 0|0=0 (Z gap)");
            // Identity x OR -1 = -1 -> S=1.
            AssertX(RunMem(op, 0, 0x12345678, 4, 0xFFFFFFFF), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W OR x|-1=-1");
            // Small positive -> S=0, Z=0.
            AssertX(RunMem(op, 0, 0x00000001, 4, 0x00000002), 0, 0x00000003, 0, 0, 0, 0, "W OR 1|2");
            // Isolate the sign bit -> S=1.
            AssertX(RunMem(op, 0, 0x00000000, 4, 0x80000000), 0, 0x80000000, 0, 1, 0, 0, "W OR sign");
        }

        [Test]
        public void OrByte_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0x98, MemB0 };
            AssertX(RunMem(op, 0, 0x0F, 1, 0xF0), 0, 0xFF, 0, 1, 0, 0, "BY OR 0x0F|0xF0 (S,bit7)");
            AssertX(RunMem(op, 0, 0x00, 1, 0x00), 0, 0x00, 1, 0, 0, 0, "BY OR 0|0=0 (Z)");
            AssertX(RunMem(op, 0, 0x12, 1, 0x80), 0, 0x92, 0, 1, 0, 0, "BY OR sign (bit7)");
            AssertX(RunMem(op, 0, 0x01, 1, 0x02), 0, 0x03, 0, 0, 0, 0, "BY OR 1|2 (S=0)");
        }

        [Test]
        public void OrHalf_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0x9C, MemB0 };
            AssertX(RunMem(op, 0, 0xFF00, 2, 0x00FF), 0, 0xFFFF, 0, 1, 0, 0, "H OR (S,bit15)");
            AssertX(RunMem(op, 0, 0x0000, 2, 0x0000), 0, 0x0000, 1, 0, 0, 0, "H OR 0|0=0 (Z)");
            AssertX(RunMem(op, 0, 0x0100, 2, 0x8000), 0, 0x8100, 0, 1, 0, 0, "H OR sign (bit15)");
            AssertX(RunMem(op, 0, 0x0001, 2, 0x0002), 0, 0x0003, 0, 0, 0, 0, "H OR 1|2 (S=0)");
        }

        // =========================================================================================
        // XOR  (W = {0xA4,0x40}; BY = {0xFC,0xA0,0x40}; H = {0xFC,0xA4,0x40})   §10.23 @000347
        //   Identity x XOR x = 0 (operand seeded equal to the register).
        // =========================================================================================

        [Test]
        public void XorWord_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xA4, MemB0 };
            // x XOR x = 0 -> Z=1, S=0, C=0, O=0.
            AssertX(RunMem(op, 0, 0x12345678, 4, 0x12345678), 0, 0x00000000, 1, 0, 0, 0, "W XOR x^x=0");
            // Complementary halves XOR to all-ones -> S=1.
            AssertX(RunMem(op, 0, 0xF0F0F0F0, 4, 0x0F0F0F0F), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W XOR halves");
            // Flip only the sign bit -> S=1.
            AssertX(RunMem(op, 0, 0x00000000, 4, 0x80000000), 0, 0x80000000, 0, 1, 0, 0, "W XOR sign");
            // Small result -> S=0, Z=0.
            AssertX(RunMem(op, 0, 0x00000001, 4, 0x00000003), 0, 0x00000002, 0, 0, 0, 0, "W XOR 1^3");
            // x XOR x with all-ones -> 0, Z=1 (second Z polarity anchor).
            AssertX(RunMem(op, 0, 0xFFFFFFFF, 4, 0xFFFFFFFF), 0, 0x00000000, 1, 0, 0, 0, "W XOR -1^-1=0");
        }

        [Test]
        public void XorByte_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0xA0, MemB0 };
            AssertX(RunMem(op, 0, 0xAB, 1, 0xAB), 0, 0x00, 1, 0, 0, 0, "BY XOR x^x=0");
            AssertX(RunMem(op, 0, 0x0F, 1, 0xF0), 0, 0xFF, 0, 1, 0, 0, "BY XOR (S,bit7)");
            AssertX(RunMem(op, 0, 0x01, 1, 0x03), 0, 0x02, 0, 0, 0, 0, "BY XOR 1^3 (S=0)");
            AssertX(RunMem(op, 0, 0x00, 1, 0x80), 0, 0x80, 0, 1, 0, 0, "BY XOR sign (bit7)");
        }

        [Test]
        public void XorHalf_TruthTable_And_FlagPolarities()
        {
            byte[] op = { 0xFC, 0xA4, MemB0 };
            AssertX(RunMem(op, 0, 0xABCD, 2, 0xABCD), 0, 0x0000, 1, 0, 0, 0, "H XOR x^x=0");
            AssertX(RunMem(op, 0, 0xFF00, 2, 0x00FF), 0, 0xFFFF, 0, 1, 0, 0, "H XOR (S,bit15)");
            AssertX(RunMem(op, 0, 0x0001, 2, 0x0003), 0, 0x0002, 0, 0, 0, 0, "H XOR 1^3 (S=0)");
            AssertX(RunMem(op, 0, 0x0000, 2, 0x8000), 0, 0x8000, 0, 1, 0, 0, "H XOR sign (bit15)");
        }

        // =========================================================================================
        // Target-register routing across n = 1..4 (touches EVERY W/BY/H opcode variant).
        //   The ALU/flag logic is shared across n (same microcode cell, only the Rn select differs);
        //   this proves each opcode 0xE4..0xE7 / 0xFC90..93 / 0xFC94..97 (and OR/XOR analogues)
        //   decodes and writes the correct target register with the manual flags.
        // =========================================================================================

        [Test]
        public void And_AllTargetsAllWidths_Routing()
        {
            for (int n = 0; n < 4; n++)
            {
                byte[] w = { (byte)(0xE4 + n), MemB0 };
                AssertX(RunMem(w, n, 0x0F0F0F0F, 4, 0xFF00FF00), n, 0x0F000F00, 0, 0, 0, 0, $"W{n + 1} AND");
                byte[] by = { 0xFC, (byte)(0x90 + n), MemB0 };
                AssertX(RunMem(by, n, 0xF0, 1, 0x3C), n, 0x30, 0, 0, 0, 0, $"BY{n + 1} AND");
                byte[] h = { 0xFC, (byte)(0x94 + n), MemB0 };
                AssertX(RunMem(h, n, 0xFF00, 2, 0x0FF0), n, 0x0F00, 0, 0, 0, 0, $"H{n + 1} AND");
            }
        }

        [Test]
        public void Or_AllTargetsAllWidths_Routing()
        {
            for (int n = 0; n < 4; n++)
            {
                byte[] w = { (byte)(0xA0 + n), MemB0 };
                AssertX(RunMem(w, n, 0xF0F0F0F0, 4, 0x0F0F0F0F), n, 0xFFFFFFFF, 0, 1, 0, 0, $"W{n + 1} OR");
                byte[] by = { 0xFC, (byte)(0x98 + n), MemB0 };
                AssertX(RunMem(by, n, 0x0F, 1, 0xF0), n, 0xFF, 0, 1, 0, 0, $"BY{n + 1} OR");
                byte[] h = { 0xFC, (byte)(0x9C + n), MemB0 };
                AssertX(RunMem(h, n, 0xFF00, 2, 0x00FF), n, 0xFFFF, 0, 1, 0, 0, $"H{n + 1} OR");
            }
        }

        [Test]
        public void Xor_AllTargetsAllWidths_Routing()
        {
            for (int n = 0; n < 4; n++)
            {
                byte[] w = { (byte)(0xA4 + n), MemB0 };
                AssertX(RunMem(w, n, 0xFF00FF00, 4, 0x00FF00FF), n, 0xFFFFFFFF, 0, 1, 0, 0, $"W{n + 1} XOR");
                byte[] by = { 0xFC, (byte)(0xA0 + n), MemB0 };
                AssertX(RunMem(by, n, 0x0F, 1, 0xF0), n, 0xFF, 0, 1, 0, 0, $"BY{n + 1} XOR");
                byte[] h = { 0xFC, (byte)(0xA4 + n), MemB0 };
                AssertX(RunMem(h, n, 0xFF00, 2, 0x00FF), n, 0xFFFF, 0, 1, 0, 0, $"H{n + 1} XOR");
            }
        }

        // =========================================================================================
        // INV  (W = {0x98}; BY = {0xFE,0x14}; H = {0xFE,0x18})   §10.13 @000260 (ALU,ADIRC)
        //   Rn := ~Rn (register-only, no operand). C=0, O=0 unconditionally; Z/S conditional.
        // =========================================================================================

        [Test]
        public void InvWord_ManualFlags()
        {
            byte[] op = { 0x98 };
            AssertX(RunReg(op, 0, 0x00000000), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W INV ~0 (S)");
            AssertX(RunReg(op, 0, 0xFFFFFFFF), 0, 0x00000000, 1, 0, 0, 0, "W INV ~-1=0 (Z)");
            AssertX(RunReg(op, 0, 0x0F0F0F0F), 0, 0xF0F0F0F0, 0, 1, 0, 0, "W INV mixed (S)");
        }

        [Test]
        public void InvByte_ManualFlags()
        {
            byte[] op = { 0xFE, 0x14 };
            AssertX(RunReg(op, 0, 0x00), 0, 0xFF, 0, 1, 0, 0, "BY INV ~0=0xFF (S,bit7)");
            AssertX(RunReg(op, 0, 0xFF), 0, 0x00, 1, 0, 0, 0, "BY INV ~0xFF=0 (Z)");
            AssertX(RunReg(op, 0, 0x55), 0, 0xAA, 0, 1, 0, 0, "BY INV ~0x55=0xAA (S)");
        }

        [Test]
        public void InvHalf_ManualFlags()
        {
            byte[] op = { 0xFE, 0x18 };
            AssertX(RunReg(op, 0, 0x0000), 0, 0xFFFF, 0, 1, 0, 0, "H INV ~0=0xFFFF (S,bit15)");
            AssertX(RunReg(op, 0, 0xFFFF), 0, 0x0000, 1, 0, 0, 0, "H INV ~0xFFFF=0 (Z)");
            AssertX(RunReg(op, 0, 0x00FF), 0, 0xFF00, 0, 1, 0, 0, "H INV ~0x00FF=0xFF00 (S)");
        }

        // INV-BI (0xFE10) - single-bit complement of Rn.0, upper 31 bits cleared (INVBI @000257 ->
        // INV_BI @003247). Mapped in the dispatch table, so covered live. Only bit 0 matters.
        [Test]
        public void InvBit_ManualFlags()
        {
            byte[] op = { 0xFE, 0x10 };
            AssertX(RunReg(op, 0, 0x00000000), 0, 0x00000001, 0, 0, 0, 0, "BI INV ~0.0=1 (Z=0)");
            AssertX(RunReg(op, 0, 0x00000001), 0, 0x00000000, 1, 0, 0, 0, "BI INV ~1.0=0 (Z=1)");
            AssertX(RunReg(op, 0, 0xFFFFFFFF), 0, 0x00000000, 1, 0, 0, 0, "BI INV ~-1.0=0 upper cleared");
        }

        // =========================================================================================
        // OR-BI  (0xFDF8, mapped)  §10.22 BI tail OR_BI @003252 -> CLEAR_SIGN
        //   Rn.0 := Rn.0 OR memoryBit; upper 31 bits cleared; Z=(result bit==0), S=0, C=0, O=0.
        //   Robust to the exact bit index: the whole source byte is seeded uniform (0x00 / 0xFF) so
        //   whichever bit the descriptor addresses reads the same value.
        // =========================================================================================

        [Test]
        public void OrBit_ManualFlags()
        {
            byte[] op = { 0xFD, 0xF8, 0xC1, 0x00 };   // BI1 OR <B-relative bit, disp 0>
            // Rn.0 = 0, memory bit = 0 -> 0 OR 0 = 0 -> Rn=0, Z=1.
            AssertX(RunMem(op, 0, 0x00000000, 1, 0x00), 0, 0x00000000, 1, 0, 0, 0, "BI OR 0|0=0 (Z)");
            // Rn.0 = 0, memory byte all-ones (bit = 1) -> 0 OR 1 = 1 -> Rn=1, Z=0.
            AssertX(RunMem(op, 0, 0x00000000, 1, 0xFF), 0, 0x00000001, 0, 0, 0, 0, "BI OR 0|1=1 (Z=0)");
            // Rn.0 = 1, memory bit = 0 -> 1 OR 0 = 1 -> Rn=1 (upper cleared), Z=0.
            AssertX(RunMem(op, 0, 0x00000001, 1, 0x00), 0, 0x00000001, 0, 0, 0, 0, "BI OR 1|0=1 (upper clr)");
        }

        // =========================================================================================
        // AND-BI (0xFDCC) and XOR-BI (0xFDFC) - RECORDED COVERAGE GAPS.
        //   Neither two-byte opcode has a DispatchMapB30 entry, so the microword engine throws.
        //   These guarded tests keep the manual-derived expectation and stay RED (HARD-FAIL, never
        //   skipped) until AND_BI @003250 / XOR_BI @003255 are decoded. The BI operand is a
        //   B-relative bit (0xC1 + 1-byte displacement); the source byte is seeded uniform so the
        //   expectation is independent of the addressed bit index.
        // =========================================================================================

        [Test]
        public void AndBit_ManualFlags_CoverageGap()
        {
            byte[] op = { 0xFD, 0xCC, 0xC1, 0x00 };   // BI1 AND <bit, disp 0>
            const string gap = "AND-BI b.0 (0xFDCC) undecoded two-byte opcode - coverage gap";
            // Rn.0 = 1, memory bit = 1 -> 1 AND 1 = 1 -> Rn=1, Z=0.
            AssertX(RunMemGuarded(op, 0, 0x00000001, 1, 0xFF, gap), 0, 0x00000001, 0, 0, 0, 0, "BI AND 1&1=1");
            // Rn.0 = 1, memory bit = 0 -> 1 AND 0 = 0 -> Rn=0, Z=1.
            AssertX(RunMem(op, 0, 0x00000001, 1, 0x00), 0, 0x00000000, 1, 0, 0, 0, "BI AND 1&0=0 (Z)");
        }

        [Test]
        public void XorBit_ManualFlags_CoverageGap()
        {
            byte[] op = { 0xFD, 0xFC, 0xC1, 0x00 };   // BI1 XOR <bit, disp 0>
            const string gap = "XOR-BI b.0 (0xFDFC) undecoded two-byte opcode - coverage gap";
            // Rn.0 = 1, memory bit = 1 -> 1 XOR 1 = 0 -> Rn=0, Z=1.
            AssertX(RunMemGuarded(op, 0, 0x00000001, 1, 0xFF, gap), 0, 0x00000000, 1, 0, 0, 0, "BI XOR 1^1=0 (Z)");
            // Rn.0 = 0, memory bit = 1 -> 0 XOR 1 = 1 -> Rn=1, Z=0.
            AssertX(RunMem(op, 0, 0x00000000, 1, 0xFF), 0, 0x00000001, 0, 0, 0, 0, "BI XOR 0^1=1 (Z=0)");
        }

        // =========================================================================================
        // INVC  (W = {0xFF,0x10})   §10.14 @000261 : Rn := ~Rn + C  (ARITHMETIC A-B+carry)
        //   Unlike AND/OR/XOR/INV, INVC's C and O are GENUINE (carry-out and signed overflow). This
        //   is the exact blind spot: the single INVC golden records C and O CLEAR only. The cases
        //   below drive C in BOTH polarities and O in BOTH polarities from manual-derived arithmetic.
        //
        //   FINDING (expected divergence, HARD-FAIL until adjudicated - NOT skipped): the microcode
        //   forms ~Rn as (SC14 - Rn), i.e. A,SC14 must hold the all-ones constant 0xFFFFFFFF. In this
        //   bare oracle harness SC14 (Wrf[23]) is NOT preloaded (the cold-boot INIT_REG seeds only
        //   the SRF cells, not SC14), so the microword A-input is 0 and the result diverges from the
        //   manual ~Rn + C. We assert the MANUAL-authoritative values (per COVERAGE-AUDIT-PLAN: the
        //   independent manual value wins) so this stays RED and visible until either SC14 is seeded
        //   in the harness or the divergence is adjudicated. (nd500x Invc.c is ALSO known wrong here:
        //   it sets C but NOT O and omits the overflow trap.)
        // =========================================================================================

        [Test]
        public void InvcWord_CarryAndOverflow_ManualFlags()
        {
            const string gap = "INVC W (0xFF10) microword operand route";
            // ~0 + 0 = 0xFFFFFFFF : no carry-out (C=0), no overflow (O=0), S=1, Z=0.
            AssertX(RunInvcGuarded(0x00000000, 0, gap), 0, 0xFFFFFFFF, 0, 1, 0, 0, "W INVC ~0+0 (S)");
            // ~0 + 1 = 0x1_0000_0000 -> 0 : carry-out C=1, Z=1, S=0. -1+1=0 -> no signed overflow O=0.
            AssertX(RunInvcGuarded(0x00000000, 1, gap), 0, 0x00000000, 1, 0, 1, 0, "W INVC ~0+1 (carry+zero)");
            // ~(-1) + 0 = 0 : Z=1, C=0, O=0, S=0.
            AssertX(RunInvcGuarded(0xFFFFFFFF, 0, gap), 0, 0x00000000, 1, 0, 0, 0, "W INVC ~-1+0=0 (Z)");
            // ~INT_MIN + 1 = 0x7FFFFFFF + 1 = 0x80000000 : signed overflow O=1, S=1, no carry C=0.
            AssertX(RunInvcGuarded(0x80000000, 1, gap), 0, 0x80000000, 0, 1, 0, 1, "W INVC ~INTMIN+1 (ovfl)");
        }
    }
}
