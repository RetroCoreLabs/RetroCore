//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks the WORD memory-operand SUB (W1 - b.0, opcode 0x60 0x40) flag semantics against the
    /// functional CpuND500 answer key: X1 result, Z, C (=1 iff regValue &gt;= operand, i.e. NO
    /// borrow - ND-500 convention, Subtract.cs), S and O all agree across borrow / no-borrow /
    /// equal inputs. Established 2026-07-23 while attributing the sweep's "sub/subc C-flag" diverge
    /// family: the WORD memory SUB is NOT a divergence (it matches exactly here). The remaining sub
    /// diverges are the register-IN-PLACE forms (functional answer-key GAP - it leaves the
    /// destination unchanged, see MacroOracleIntArithCorpusTests) and the SUBC variant, not this.
    ///
    /// <para><b>Coverage note (not asserted):</b> the BYTE / HALF memory SUB (BY1 - = 0xFC3C,
    /// H1 - = 0xFC40) currently throw "no entry in the reconstructed dispatch map" - they are an
    /// UNSUPPORTED coverage gap (the two-byte 0xFC3C/0xFC40 opcodes are undecoded), NOT a
    /// divergence. Teaching the dispatch map those entries needs the real IMAP reconstruction
    /// (entry/rin/dataType), tracked as a coverage item.</para>
    /// </summary>
    [TestFixture]
    public class SubCarryProbeTests
    {
        private sealed class Case
        {
            public string Label = "";
            public uint X1;      // minuend seeded into X[0]
            public uint MemWord; // subtrahend word placed at address B (the b.0 operand)
            public uint ExpX1;   // expected result
            public int ExpC;     // expected C (1 = no borrow)
            public int ExpZ;
            public int ExpS;
        }

        [Test]
        public void WordSubMemOperand_FlagsMatchFunctional()
        {
            const uint B = 8192;
            List<Case> corpus = new List<Case>
            {
                new Case { Label = "10 - 3", X1 = 10, MemWord = 3,  ExpX1 = 7,          ExpC = 1, ExpZ = 0, ExpS = 0 },
                new Case { Label = "3 - 10", X1 = 3,  MemWord = 10, ExpX1 = 0xFFFFFFF9, ExpC = 0, ExpZ = 0, ExpS = 1 },
                new Case { Label = "5 - 5",  X1 = 5,  MemWord = 5,  ExpX1 = 0,          ExpC = 1, ExpZ = 1, ExpS = 0 },
                new Case { Label = "0 - 1",  X1 = 0,  MemWord = 1,  ExpX1 = 0xFFFFFFFF, ExpC = 0, ExpZ = 0, ExpS = 1 },
                new Case { Label = "MAXU-1", X1 = 0xFFFFFFFF, MemWord = 1, ExpX1 = 0xFFFFFFFE, ExpC = 1, ExpZ = 0, ExpS = 1 },
            };

            foreach (Case cs in corpus)
            {
                MacroOracleState seed = new MacroOracleState();
                seed.X[0] = cs.X1;
                MacroInstructionOracle.MemCell[] memSeed =
                {
                    new MacroInstructionOracle.MemCell(B, 4, cs.MemWord),
                };
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                    new byte[] { 0x60, 0x40 }, seed, B, memSeed, null);

                // Both engines must agree (the whole point - functional is the answer key here).
                Assert.That(r.Diff, Is.Empty, $"'{cs.Label}' micro must agree with functional; got {r.Diff}");

                // And both must equal the hand-derived ND-500 result/flags.
                Assert.That(r.Micro.X[0], Is.EqualTo(cs.ExpX1), $"'{cs.Label}' X1");
                Assert.That(r.Micro.Cry, Is.EqualTo(cs.ExpC), $"'{cs.Label}' C (1 = no borrow)");
                Assert.That(r.Micro.Zro, Is.EqualTo(cs.ExpZ), $"'{cs.Label}' Z");
                Assert.That(r.Micro.Sgn, Is.EqualTo(cs.ExpS), $"'{cs.Label}' S");
            }
        }

        // BYTE (0xFC3C) / HALF (0xFC40) memory SUB - newly DECODED via dispatch entries added to
        // entry 184 (the TYP,DR SUB routine) with dataType 3/2 (they previously threw "no dispatch
        // entry"). Validated: micro agrees with the functional CpuND500 on X1 and every flag
        // (Z/C/S/O) across borrow / no-borrow / equal. Locks the coverage fix as a regression guard.
        [TestCase(1, (byte)0xFC, (byte)0x3C, TestName = "SubMem_Byte")]
        [TestCase(2, (byte)0xFC, (byte)0x40, TestName = "SubMem_Half")]
        public void ByteHalfSubMemOperand_MatchesFunctional(int width, byte op0, byte op1)
        {
            const uint B = 8192;
            (string label, uint x1, uint mem)[] cases =
            {
                ("10 - 3", 10, 3),
                ("3 - 10", 3, 10),
                ("5 - 5", 5, 5),
                ("0 - 1", 0, 1),
            };
            foreach ((string label, uint x1, uint mem) in cases)
            {
                MacroOracleState seed = new MacroOracleState();
                seed.X[0] = x1;
                MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, (byte)width, mem) };
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                    new byte[] { op0, op1, 0x40 }, seed, B, memSeed, null);
                Assert.That(r.Diff, Is.Empty,
                    $"width={width} '{label}' byte/half SUB must decode and agree with functional; got {r.Diff}");
            }
        }

        // BYTE (0xFC34) / HALF (0xFC38) memory ADD - newly DECODED via dispatch entries added to
        // entry 183 (the TYP,DR ADD routine) with dataType 3/2 (same share-entry pattern as SUB).
        // Validated: micro agrees with functional CpuND500 on X1 and every flag across the range.
        [TestCase(1, (byte)0xFC, (byte)0x34, TestName = "AddMem_Byte")]
        [TestCase(2, (byte)0xFC, (byte)0x38, TestName = "AddMem_Half")]
        public void ByteHalfAddMemOperand_MatchesFunctional(int width, byte op0, byte op1)
        {
            const uint B = 8192;
            (string label, uint x1, uint mem)[] cases =
            {
                ("3 + 4", 3, 4),
                ("10 + 0", 10, 0),
                ("5 + 5", 5, 5),
                ("1 + 2", 1, 2),
            };
            foreach ((string label, uint x1, uint mem) in cases)
            {
                MacroOracleState seed = new MacroOracleState();
                seed.X[0] = x1;
                MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, (byte)width, mem) };
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                    new byte[] { op0, op1, 0x40 }, seed, B, memSeed, null);
                Assert.That(r.Diff, Is.Empty,
                    $"width={width} '{label}' byte/half ADD must decode and agree with functional; got {r.Diff}");
            }
        }

        // WORD SUBC (subtract-with-carry, 0xFE44) - validates the CARRY-IN behaviour against the
        // functional CpuND500. Microcode SUBC @000306 = ALU,B-A CRY,C: result = reg + C - sub - 1
        // (C=1 -> reg-sub, C=0 -> reg-sub-1), the multi-word-subtract borrow chain. The seed C flag
        // is applied to both engines (ST1 bit 6), so this exercises the carry-in path, not just B-A.
        [TestCase(1u, 10u, 3u, TestName = "Subc_C1_10_3")]     // 10 - 3       = 7,  no borrow
        [TestCase(0u, 10u, 3u, TestName = "Subc_C0_10_3")]     // 10 - 3 - 1   = 6,  no borrow
        [TestCase(1u, 3u, 10u, TestName = "Subc_C1_3_10")]     // 3 - 10       = -7, borrow
        [TestCase(0u, 0u, 0u, TestName = "Subc_C0_0_0")]       // 0 - 0 - 1    = -1, borrow
        [TestCase(1u, 5u, 5u, TestName = "Subc_C1_5_5")]       // 5 - 5        = 0,  no borrow
        public void WordSubc_CarryIn_MatchesFunctional(uint cIn, uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            seed.Cry = (int)cIn;   // carry-in seeded into ST1 bit 6 on both engines
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xFE, 0x44, 0xD1 }, seed);   // W1 SUBC R2
            Assert.That(r.Diff, Is.Empty,
                $"SUBC C={cIn} {x1}-{x2} must agree with functional (result + Z/S/C/O); got {r.Diff}");
        }

        // WORD ADDC (add-with-carry, 0xFE40) - the symmetric carry-in add: result = reg + addend + C.
        // Validates the carry-in path and the carry-OUT (result64 > 0xFFFFFFFF) against functional.
        [TestCase(0u, 3u, 4u, TestName = "Addc_C0_3_4")]                    // 3 + 4        = 7,  no carry
        [TestCase(1u, 3u, 4u, TestName = "Addc_C1_3_4")]                    // 3 + 4 + 1    = 8,  no carry
        [TestCase(1u, 0xFFFFFFFFu, 0u, TestName = "Addc_C1_MAX_0")]         // MAX + 0 + 1  = 0,  carry out
        [TestCase(0u, 0xFFFFFFFFu, 1u, TestName = "Addc_C0_MAX_1")]         // MAX + 1      = 0,  carry out
        [TestCase(1u, 0xFFFFFFFEu, 1u, TestName = "Addc_C1_MAXm1_1")]       // (MAX-1)+1+1  = 0,  carry out
        public void WordAddc_CarryIn_MatchesFunctional(uint cIn, uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            seed.Cry = (int)cIn;   // carry-in seeded into ST1 bit 6 on both engines
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xFE, 0x40, 0xD1 }, seed);   // W1 ADDC R2
            Assert.That(r.Diff, Is.Empty,
                $"ADDC C={cIn} {x1}+{x2} must agree with functional (result + Z/S/C/O); got {r.Diff}");
        }

        // TEST (operand tested against zero -> Z/S; opcode 0x42 BY, 0x43 H, 0x44 W; entry 168, no
        // register written). Uses a b.0 memory operand so the tested value is seeded in memory, and
        // validates Z (value==0) and S (sign bit at the DATATYPE width) against the functional CpuND500
        // across zero / positive / most-negative inputs.
        [TestCase(4, (byte)0x44, 0x80000000u, TestName = "Test_Word")]
        [TestCase(1, (byte)0x42, 0x80u, TestName = "Test_Byte")]
        [TestCase(2, (byte)0x43, 0x8000u, TestName = "Test_Half")]
        public void Test_ZeroSign_MatchesFunctional(int width, byte op, uint negValue)
        {
            const uint B = 8192;
            uint[] values = { 0u, 5u, negValue };   // zero, positive, most-negative (sign set)
            foreach (uint v in values)
            {
                MacroOracleState seed = new MacroOracleState();
                MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, (byte)width, v) };
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                    new byte[] { op, 0x40 }, seed, B, memSeed, null);
                Assert.That(r.Diff, Is.Empty,
                    $"width={width} TEST 0x{v:X} must agree with functional (Z/S); got {r.Diff}");
            }
        }

        // WORD logical AND/OR/XOR with a MEMORY operand (b.0): X1 := X1 <op> mem[B]. Sets Z/S from
        // the result (C/O unaffected). Memory operand (not register) so the functional CpuND500's
        // in-place register/immediate gap does not apply. Opcodes: 0xE4 AND, 0xA0 OR, 0xA4 XOR.
        [TestCase((byte)0xE4, 0x0Fu, 0x3Cu, 0x0Cu, TestName = "And_Word")]   // 0x0F & 0x3C = 0x0C
        [TestCase((byte)0xA0, 0x0Fu, 0x30u, 0x3Fu, TestName = "Or_Word")]    // 0x0F | 0x30 = 0x3F
        [TestCase((byte)0xA4, 0x0Fu, 0x3Cu, 0x33u, TestName = "Xor_Word")]   // 0x0F ^ 0x3C = 0x33
        public void WordLogical_MemOperand_MatchesFunctional(byte op, uint x1, uint mem, uint expect)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, mem) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { op, 0x40 }, seed, B, memSeed, null);
            Assert.That(r.Diff, Is.Empty,
                $"logical op 0x{op:X2} 0x{x1:X}?0x{mem:X} must agree with functional; got {r.Diff}");
            Assert.That(r.Micro.X[0], Is.EqualTo(expect), $"logical result 0x{op:X2}");
        }

        // WORD INCR (0x4F) / DECR (0x51): operand +/- 1 -> operand, IN-PLACE, sets Z/S/C/O. Uses a
        // b.0 MEMORY operand so both the written-back value (memCheck) AND the flags are compared to
        // the functional CpuND500. Covers normal, carry/borrow-boundary and signed-overflow inputs.
        [TestCase((byte)0x4F, 5u, TestName = "Incr_5")]
        [TestCase((byte)0x4F, 0xFFFFFFFFu, TestName = "Incr_MAX_wrap")]     // FFFFFFFF+1 = 0, carry
        [TestCase((byte)0x4F, 0x7FFFFFFFu, TestName = "Incr_INTMAX_ovfl")]  // 7FFFFFFF+1 = 80000000, overflow
        [TestCase((byte)0x51, 5u, TestName = "Decr_5")]
        [TestCase((byte)0x51, 0u, TestName = "Decr_0_borrow")]              // 0-1 = FFFFFFFF, borrow
        [TestCase((byte)0x51, 0x80000000u, TestName = "Decr_INTMIN_ovfl")]  // 80000000-1 = 7FFFFFFF, overflow
        public void WordIncrDecr_MemOperand_MatchesFunctional(byte op, uint value)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, value) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { op, 0x40 }, seed, B, memSeed, memCheck);
            Assert.That(r.Diff, Is.Empty,
                $"{(op == 0x4F ? "INCR" : "DECR")} 0x{value:X} must agree with functional (mem result + Z/S/C/O); got {r.Diff}");
        }

        // WORD STZ (0x4A, entry 206): 0 -> operand. Writes zero to the b.0 memory operand and sets
        // flags; both the written-back word (memCheck) and the flags must match the functional CpuND500,
        // regardless of the prior memory contents.
        [TestCase(0u, TestName = "Stz_from_0")]
        [TestCase(0x12345678u, TestName = "Stz_from_nonzero")]
        [TestCase(0xFFFFFFFFu, TestName = "Stz_from_allones")]
        public void WordStz_MemOperand_MatchesFunctional(uint prior)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, prior) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0x4A, 0x40 }, seed, B, memSeed, memCheck);
            Assert.That(r.Diff, Is.Empty,
                $"STZ over 0x{prior:X} must agree with functional (mem=0 + flags); got {r.Diff}");
        }

        // WORD SHL (0xFCAA, entry 240): logical shift left of a b.0 memory operand by a short-immediate
        // count. Encoding lifted from the golden SHIFT_shl.json ("BY SHL B.0,$1" = FC A8 40 01): a
        // shift is {opcode_hi, opcode_lo, 0x40 (b.0 value/dest), count-byte}. Validates the shifted
        // value (memCheck) + Z/S against the functional CpuND500 across positive left shifts.
        [TestCase(3u, (byte)2, TestName = "Shl_3_by2")]              // 3 << 2 = 12
        [TestCase(0x40000000u, (byte)1, TestName = "Shl_bit30_by1")]// 0x40000000 << 1 = 0x80000000 (S)
        [TestCase(0u, (byte)5, TestName = "Shl_0_by5")]             // 0 << 5 = 0 (Z)
        [TestCase(1u, (byte)31, TestName = "Shl_1_by31")]          // 1 << 31 = 0x80000000 (S)
        public void WordShl_MemOperand_MatchesFunctional(uint value, byte count)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, value) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0xFC, 0xAA, 0x40, count }, seed, B, memSeed, memCheck);
            Assert.That(r.Diff, Is.Empty,
                $"SHL 0x{value:X}<<{count} must agree with functional (mem result + Z/S); got {r.Diff}");
        }

        // WORD SHR (0xFCB0) and SHA (0xFCAD) right shifts of a b.0 memory operand by a short-immediate
        // count (encoding per the golden SHIFT_shr/sha.json: FC B0/AD 40 count). Validates via oracle
        // AGREEMENT (micro must equal functional on the shifted value + flags) - a negative value
        // exercises SHA's sign-extension vs SHR's zero-fill without hard-coding either semantics.
        [TestCase((byte)0xB0, 0x80000000u, (byte)4, TestName = "Shr_neg_by4")]   // logical right
        [TestCase((byte)0xB0, 0x000000F0u, (byte)4, TestName = "Shr_pos_by4")]
        [TestCase((byte)0xAD, 0x80000000u, (byte)4, TestName = "Sha_neg_by4")]   // arithmetic right (sign)
        [TestCase((byte)0xAD, 0x000000F0u, (byte)4, TestName = "Sha_pos_by4")]
        public void WordShrSha_MemOperand_MatchesFunctional(byte opLo, uint value, byte count)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, value) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0xFC, opLo, 0x40, count }, seed, B, memSeed, memCheck);
            Assert.That(r.Diff, Is.Empty,
                $"shift 0xFC{opLo:X2} 0x{value:X}>>{count} must agree with functional (mem result + flags); got {r.Diff}");
        }

        // WORD MOVE (0x1A, entry 153): source -> dest (2 operands). Moves a b.0 memory word into
        // register R2 ({0x1A, 0x40 src, 0xD1 dest}) and validates via oracle agreement (the moved
        // value in X2 + any flags must match the functional CpuND500) across zero/positive/negative.
        [TestCase(0u, TestName = "Move_0")]
        [TestCase(0x12345678u, TestName = "Move_pos")]
        [TestCase(0xFFFFFFFFu, TestName = "Move_neg")]
        public void WordMove_MemToReg_MatchesFunctional(uint value)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, value) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0x1A, 0x40, 0xD1 }, seed, B, memSeed, null);
            Assert.That(r.Diff, Is.Empty,
                $"MOVE b.0(0x{value:X}) -> R2 must agree with functional (moved value + flags); got {r.Diff}");
        }

        // WORD MUL (0x6C) with a b.0 MEMORY operand: X1 := X1 * mem[B] (MULW, AAP2 IMUL). Memory
        // operand, so the functional in-place register/immediate gap does not apply. Validates the
        // 32-bit product + flags against the functional CpuND500 (signed).
        [TestCase(7u, 6u, 42u, TestName = "Mul_7_6")]
        [TestCase(0xFFFFFFFCu, 3u, 0xFFFFFFF4u, TestName = "Mul_neg4_3")]     // -4 * 3 = -12
        [TestCase(42u, 0u, 0u, TestName = "Mul_x_0")]
        [TestCase(0x10000u, 0x10000u, 0u, TestName = "Mul_ovfl_trunc")]        // 2^16 * 2^16 = 2^32 -> 0 (low word)
        public void WordMul_MemOperand_MatchesFunctional(uint x1, uint mem, uint expect)
        {
            const uint B = 8192;
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, mem) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0x6C, 0x40 }, seed, B, memSeed, null);
            Assert.That(r.Diff, Is.Empty,
                $"MUL 0x{x1:X}*0x{mem:X} must agree with functional (product + flags); got {r.Diff}");
            Assert.That(r.Micro.X[0], Is.EqualTo(expect), $"MUL product 0x{x1:X}*0x{mem:X}");
        }
    }
}
