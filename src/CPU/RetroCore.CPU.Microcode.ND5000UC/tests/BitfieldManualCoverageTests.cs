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
    /// MANUAL-DERIVED hard-assert coverage for the ND-5000 BITFIELD category
    /// (GETBI / PUTBI / SETBI / CLEBI / GETBF / PUTBF), filling the blind spots the
    /// functional-generated golden corpus cannot catch (a bug that lives in BOTH the
    /// functional CpuND500 and the microword core moves the golden with it).
    ///
    /// <para>Every expected value here comes from an INDEPENDENT authority, NOT from
    /// running a core:</para>
    /// <list type="bullet">
    ///   <item>ND-500 Reference Manual 10.27-10.32 (Get/Put/Set/Clear bit + bit field).</item>
    ///   <item>nd500x <c>docs/instruction-reference/BITFIELD.md</c> microcode traces.</item>
    ///   <item>Real B30 microcode addresses cited per case (GET_BIT_1 @003340,
    ///         PUT_BIT_1 @003343, SET_BIT_1 @003344, CLE_BIT_1 @003346,
    ///         GET_BIT_F @003437-003452, PUTBF_TAB @003503).</item>
    /// </list>
    ///
    /// <para>Assertions are made against the MICROWORD CpuND5000UC (<c>r.Micro</c>) - the
    /// project's ground-truth ND-5000 - so a shared functional/golden error cannot hide.
    /// Where the functional answer key is known to AGREE it is asserted too; where the
    /// functional core is known to diverge (rule-4040 flag clearing on GETBI/PUTBI, see
    /// <see cref="Getbi_ClearsSCO_PerRule4040_Microword"/>) only the microword is pinned.</para>
    ///
    /// <para>Blind spots specifically closed: the C/O/S=CLEAR polarity that every bitfield
    /// golden misses (matrix cSet/oSet/sSet all false), the CLEBI Z=1 unconditional-set
    /// polarity, memory-operand forms (matrix usesMemory=false for the whole category), the
    /// field-straddles-sign-bit case, 1-bit and full-width field extremes, and PUTBF/GETBF
    /// insert/extract round-trips.</para>
    /// </summary>
    [TestFixture]
    public class BitfieldManualCoverageTests
    {
        // ---- Opcode table (octal->hex from nd500x BITFIELD.md summary; verified vs corpus bytes) ----
        // GETBI  BYn 176264B / Hn 176270B / Wn 176720B (+n-1)  -> BY1 0xFCB4  H1 0xFCB8  W1 0xFDD0
        // PUTBI  BYn 176724B / Hn 176730B / Wn 176734B (+n-1)  -> BY1 0xFDD4  H1 0xFDD8  W1 0xFDDC
        // SETBI  BY  176200B / H  176201B / W  176202B         -> BY  0xFE80  H  0xFE81  W  0xFE82
        // CLEBI  BY  177175B / H  177176B / W  177177B         -> BY  0xFE7D  H  0xFE7E  W  0xFE7F
        // GETBF  BYn 176740B / Hn 176744B / Wn 176750B (+n-1)  -> BY1 0xFDE0  H1 0xFDE4  W1 0xFDE8
        // PUTBF  BYn 176754B / Hn 176760B / Wn 176764B (+n-1)  -> BY1 0xFDEC  H1 0xFDF0  W1 0xFDF4

        // Operand descriptor bytes: 0x00-0x3F = literal constant 0..63 (used for bit-No / field-size
        // immediates), 0xD0=i1 0xD1=i2 0xD2=i3 (register), 0xC2 = B-relative + 16-bit displacement
        // (memory; disp is 2 bytes big-endian - verified vs DoubleAddMemOperandTests "5C C2 55 55").
        private const byte I1 = 0xD0;
        private const byte I2 = 0xD1;
        private const byte MemB = 0xC2;   // B-relative, 16-bit displacement follows

        // ======================================================================================
        //  GETBI - Rn.0 = operand[bitNo]; Z = (extracted bit == 0), S/C/O cleared (rule 4040).
        //  Microcode: GETBIBY/H/W 000414/000420/000424 -> GET_BIT 003335 -> GET_BIT_1 003340
        //  (nd500x BITFIELD.md GETBI; Manual 10.27 "transferred bit = 0 -> Z").
        // ======================================================================================

        // Columns: op0, op1, dataTypeBits, source value, bitNo, expected extracted bit (0/1).
        [TestCase(0xFC, 0xB4, 8, 0xFFu, 0, 1, TestName = "getbi_BY_0xFF_bit0_is1_Zclear")]
        [TestCase(0xFC, 0xB4, 8, 0xFEu, 0, 0, TestName = "getbi_BY_0xFE_bit0_is0_Zset")]
        [TestCase(0xFC, 0xB4, 8, 0x80u, 7, 1, TestName = "getbi_BY_0x80_bit7_msb_is1")]     // byte sign bit
        [TestCase(0xFC, 0xB8, 16, 0x8000u, 15, 1, TestName = "getbi_H_0x8000_bit15_msb_is1")] // half sign bit
        [TestCase(0xFD, 0xD0, 32, 0x80000000u, 31, 1, TestName = "getbi_W_bit31_msb_is1")]    // word sign bit
        [TestCase(0xFD, 0xD0, 32, 0x7FFFFFFFu, 31, 0, TestName = "getbi_W_bit31_is0_Zset")]
        [TestCase(0xFD, 0xD0, 32, 0x00010000u, 16, 1, TestName = "getbi_W_bit16_mid_is1")]
        public void Getbi_ExtractsBit_SetsZ_MatchesManual(int op0, int op1, int bits, uint value,
            int bitNo, int expectedBit)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = value;         // i2 = source operand (register form)
            // Seed the non-Z data flags SET so the rule-4040 clear is observable on the microword.
            seed.Zro = 0;
            seed.Sgn = 1;
            seed.Cry = 1;
            seed.Ovfl = 1;

            byte[] code = { (byte)op0, (byte)op1, I2, (byte)bitNo };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            // Result: bit 0 of target i1 = selected bit, all higher bits zero (Manual 10.27).
            Assert.That(r.Micro.X[0], Is.EqualTo((uint)expectedBit),
                $"microword GETBI must place operand bit {bitNo} into i1.0 (={expectedBit})");
            Assert.That(r.Functional.X[0], Is.EqualTo((uint)expectedBit),
                "functional GETBI must agree on the extracted bit");

            // Z = (extracted bit == 0). GET_BIT_1 @003340 ST,SAVA on the 0/1 result.
            Assert.That(r.Micro.Zro, Is.EqualTo(expectedBit == 0 ? 1 : 0),
                "microword GETBI Z = (transferred bit == 0)  [@003340 ST,SAVA]");
            Assert.That(r.Functional.Zro, Is.EqualTo(expectedBit == 0 ? 1 : 0),
                "functional GETBI Z must agree");

            // S is ALWAYS 0: the 0/1 result has bit-31 clear (Manual rule 4040; @003340 ST,SAVA).
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "microword GETBI clears S (result 0/1, bit31=0)");
        }

        /// <summary>
        /// Rule 4040 ("all data status bits not mentioned are cleared") on the MICROWORD:
        /// GETBI mentions only Z, so C and O must be CLEARED even when set on entry.
        /// GET_BIT_1 @003340 ST,SAVA saves Z,C,O,S from the 0/1 result. This is a documented
        /// FUNCTIONAL blind spot: CpuND500.Getbi uses SetStatusZ() which touches Z ONLY and
        /// leaves C/O/S stale - so this pins the ground-truth microword, NOT cross-engine parity.
        /// </summary>
        [Test]
        public void Getbi_ClearsSCO_PerRule4040_Microword()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0x00000002u;   // i2, bit0 = 0 -> extracted bit 0 (result 0)
            seed.Zro = 0;
            seed.Sgn = 1;
            seed.Cry = 1;
            seed.Ovfl = 1;

            byte[] code = { 0xFD, 0xD0, I2, 0 };   // W1 getbi i2,$0
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0u), "extracted bit 0 -> i1 = 0");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "bit==0 -> Z=1  [@003340]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "rule 4040: S cleared  [@003340 ST,SAVA]");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "rule 4040: C cleared  [@003340 ST,SAVA]");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "rule 4040: O cleared  [@003340 ST,SAVA]");
        }

        // ======================================================================================
        //  PUTBI - operand[bitNo] = Rn.0; Z = (Rn.0 == 0), S/C/O cleared. Other operand bits kept.
        //  Microcode: PUTBIBY/H/W 000460/.. -> PUT_BIT 003341 -> PUT_BIT_1 003343 (BITFIELD.md).
        // ======================================================================================

        // Columns: op0, op1, dataTypeBits, container init, Rn source bit0, bitNo, expected container.
        [TestCase(0xFD, 0xD4, 8, 0x00u, 1u, 3, 0x08u, TestName = "putbi_BY_set_bit3")]
        [TestCase(0xFD, 0xD4, 8, 0xFFu, 0u, 3, 0xF7u, TestName = "putbi_BY_clear_bit3")]
        [TestCase(0xFD, 0xD4, 8, 0x00u, 1u, 7, 0x80u, TestName = "putbi_BY_set_bit7_sign")]
        [TestCase(0xFD, 0xDC, 32, 0x00000000u, 1u, 31, 0x80000000u, TestName = "putbi_W_set_bit31_sign")]
        [TestCase(0xFD, 0xDC, 32, 0xFFFFFFFFu, 0u, 31, 0x7FFFFFFFu, TestName = "putbi_W_clear_bit31")]
        public void Putbi_InsertsBit_PreservesOthers_MatchesManual(int op0, int op1, int bits,
            uint containerInit, uint sourceBit, int bitNo, uint expectedContainer)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = sourceBit;     // i1 = source register (only bit 0 used) - TargetRegister of BYn
            seed.X[1] = containerInit; // i2 = operand container (r/w)
            seed.Zro = 0;
            seed.Sgn = 1;
            seed.Cry = 1;
            seed.Ovfl = 1;

            byte[] code = { (byte)op0, (byte)op1, I2, (byte)bitNo };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            // Only bit <bitNo> changes; every other container bit preserved (Manual 10.28).
            Assert.That(r.Micro.X[1], Is.EqualTo(expectedContainer),
                $"microword PUTBI must set/clear only bit {bitNo}; expected 0x{expectedContainer:X8}");
            Assert.That(r.Functional.X[1], Is.EqualTo(expectedContainer),
                "functional PUTBI must agree on the modified container");

            // Z = (transferred bit == 0).
            int expZ = (sourceBit & 1) == 0 ? 1 : 0;
            Assert.That(r.Micro.Zro, Is.EqualTo(expZ), "microword PUTBI Z = (Rn.0 == 0)  [@003341]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "microword PUTBI clears S (rule 4040)");
        }

        // ======================================================================================
        //  SETBI - operand[bitNo] = 1 unconditionally; ALL data status cleared (Z=0,S=0,C=0,O=0).
        //  Microcode: SET_BIT_1 003344 forces result 1 -> ST,SAVA -> PUT_BIT_1 003343 OR-branch.
        //  Manual 10.30 "Data status bits: All cleared."
        // ======================================================================================

        [TestCase(0xFE, 0x80, 8, 0x00u, 3, 0x08u, TestName = "setbi_BY_bit3")]
        [TestCase(0xFE, 0x80, 8, 0x08u, 3, 0x08u, TestName = "setbi_BY_bit3_already_set_idempotent")]
        [TestCase(0xFE, 0x80, 8, 0x7Fu, 7, 0xFFu, TestName = "setbi_BY_bit7_sign")]
        [TestCase(0xFE, 0x82, 32, 0x00000000u, 31, 0x80000000u, TestName = "setbi_W_bit31_sign")]
        [TestCase(0xFE, 0x82, 32, 0x00000000u, 0, 0x00000001u, TestName = "setbi_W_bit0")]
        public void Setbi_ForcesBitOne_ClearsAllStatus_MatchesManual(int op0, int op1, int bits,
            uint init, int bitNo, uint expected)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = init;          // i2 operand (r/w)
            // Seed EVERY data flag set; SETBI must clear all four (Manual 10.30).
            seed.Zro = 1;
            seed.Sgn = 1;
            seed.Cry = 1;
            seed.Ovfl = 1;

            byte[] code = { (byte)op0, (byte)op1, I2, (byte)bitNo };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[1], Is.EqualTo(expected),
                $"microword SETBI must force bit {bitNo} to 1; expected 0x{expected:X8}");
            Assert.That(r.Functional.X[1], Is.EqualTo(expected), "functional SETBI must agree");

            // "All cleared" - forced result 1 -> ST,SAVA -> Z=0, and S/C/O=0.
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "microword SETBI Z=0 (forced-1 result)  [@003344]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "microword SETBI S=0 (rule 4040)");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "microword SETBI C=0 (rule 4040)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "microword SETBI O=0 (rule 4040)");
        }

        // ======================================================================================
        //  CLEBI - operand[bitNo] = 0 unconditionally; Z=1 ALWAYS, S=0,C=0,O=0.
        //  Microcode: CLE_BIT_1 003346 forces result 0 -> ST,SAVA (Z=1) -> CLE_BIT_2 003350.
        //  Manual 10.29 "1 -> Z". This is the Z=1 UNCONDITIONAL-SET polarity the golden hides
        //  (the bitfield_clebi golden even recorded st=0, i.e. Z=0 - a STALE functional artifact
        //  since fixed in CpuND500.Clebi; the microword has always set Z=1 here).
        // ======================================================================================

        [TestCase(0xFE, 0x7D, 8, 0xFFu, 3, 0xF7u, TestName = "clebi_BY_bit3")]
        [TestCase(0xFE, 0x7D, 8, 0x00u, 3, 0x00u, TestName = "clebi_BY_bit3_already_clear_idempotent")]
        [TestCase(0xFE, 0x7D, 8, 0xFFu, 7, 0x7Fu, TestName = "clebi_BY_bit7_sign")]
        [TestCase(0xFE, 0x7F, 32, 0xFFFFFFFFu, 31, 0x7FFFFFFFu, TestName = "clebi_W_bit31_sign")]
        [TestCase(0xFE, 0x7F, 32, 0xFFFFFFFFu, 0, 0xFFFFFFFEu, TestName = "clebi_W_bit0")]
        public void Clebi_ForcesBitZero_SetsZ_MatchesManual(int op0, int op1, int bits,
            uint init, int bitNo, uint expected)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = init;          // i2 operand (r/w)
            // Seed Z=0 (and S/C/O=1) so the UNCONDITIONAL Z=1 set and the S/C/O clear are both proven.
            seed.Zro = 0;
            seed.Sgn = 1;
            seed.Cry = 1;
            seed.Ovfl = 1;

            byte[] code = { (byte)op0, (byte)op1, I2, (byte)bitNo };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[1], Is.EqualTo(expected),
                $"microword CLEBI must force bit {bitNo} to 0; expected 0x{expected:X8}");
            Assert.That(r.Functional.X[1], Is.EqualTo(expected), "functional CLEBI must agree");

            Assert.That(r.Micro.Zro, Is.EqualTo(1), "microword CLEBI Z=1 UNCONDITIONAL  [@003346 FZRO+SAVA]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "microword CLEBI S=0 (rule 4040)");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "microword CLEBI C=0 (rule 4040)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "microword CLEBI O=0 (rule 4040)");
        }

        // ======================================================================================
        //  MEMORY-OPERAND forms (matrix usesMemory=false for the WHOLE bitfield category).
        //  B-relative operand 0xC2 + 16-bit displacement; result lives in memory, checked back
        //  byte-exact against the MANUAL-derived expected value.
        // ======================================================================================

        [Test]
        public void Setbi_MemoryOperand_SetsBitInMemory_MatchesManual()
        {
            const uint bReg = 0x2000;
            const ushort disp = 0x0100;
            uint addr = bReg + disp;   // 0x2100

            MacroOracleState seed = new MacroOracleState();
            seed.B = bReg;
            seed.Zro = 1; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            // BY setbi <B+0x0100>,$3 : FE 80 C2 01 00 03
            byte[] code = { 0xFE, 0x80, MemB, (byte)(disp >> 8), (byte)(disp & 0xFF), 3 };
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(addr, 1, 0x00) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(addr, 1, 0x00) };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, bReg, memSeed, memCheck);

            Assert.That(r.MicroMem[0], Is.EqualTo(0x08u),
                "microword SETBI memory: 0x00 with bit3 set -> 0x08");
            Assert.That(r.FunctionalMem[0], Is.EqualTo(0x08u), "functional SETBI memory must agree");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "microword SETBI Z=0 even for a memory operand");
        }

        [Test]
        public void Clebi_MemoryOperand_ClearsBitInMemory_MatchesManual()
        {
            const uint bReg = 0x2000;
            const ushort disp = 0x0100;
            uint addr = bReg + disp;

            MacroOracleState seed = new MacroOracleState();
            seed.B = bReg;
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            // BY clebi <B+0x0100>,$3 : FE 7D C2 01 00 03
            byte[] code = { 0xFE, 0x7D, MemB, (byte)(disp >> 8), (byte)(disp & 0xFF), 3 };
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(addr, 1, 0xFF) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(addr, 1, 0x00) };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, bReg, memSeed, memCheck);

            Assert.That(r.MicroMem[0], Is.EqualTo(0xF7u),
                "microword CLEBI memory: 0xFF with bit3 cleared -> 0xF7");
            Assert.That(r.FunctionalMem[0], Is.EqualTo(0xF7u), "functional CLEBI memory must agree");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "microword CLEBI Z=1 even for a memory operand");
        }

        [Test]
        public void Getbi_MemoryOperand_ExtractsBitFromMemory_MatchesManual()
        {
            const uint bReg = 0x2000;
            const ushort disp = 0x0100;
            uint addr = bReg + disp;

            MacroOracleState seed = new MacroOracleState();
            seed.B = bReg;
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            // BY1 getbi <B+0x0100>,$7 : FC B4 C2 01 00 07  (target i1)
            byte[] code = { 0xFC, 0xB4, MemB, (byte)(disp >> 8), (byte)(disp & 0xFF), 7 };
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(addr, 1, 0x80) };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, bReg, memSeed, null);

            Assert.That(r.Micro.X[0], Is.EqualTo(1u),
                "microword GETBI memory: bit7 of 0x80 = 1 -> i1 = 1");
            Assert.That(r.Functional.X[0], Is.EqualTo(1u), "functional GETBI memory must agree");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "extracted bit 1 -> Z=0");
        }

        // ======================================================================================
        //  GETBF status per width. Both widths commit Z = (field == 0) and S = the field's
        //  LEFTMOST bit: BY/H at @003444 ST,SAVA plus @003446 ST,LOAD, W at @003431 plus @003436
        //  ST,LOAD. Complements GetbfExtractionTests which pins the value.
        //  Microcode: GET_BIT_F @003437-003452; BY/H finish @003444 ST,SAVA at 32-bit width.
        // ======================================================================================

        [Test]
        public void Getbf_ByteWidth_FieldStraddlesByteSignBit_SIsLeftmostBit_Microword()
        {
            // BY1 getbf i2,$4,$4 of 0xF0 -> field = (0xF0>>4)&0xF = 0xF. @003444 ST,SAVA latches
            // Z=(field==0) and clears S at 32-bit width, and then @003446 ST,LOAD ORs SC3 (= BM07,
            // the S bit) back in on the nonzero arm of @003445's "AND A,BMLC B,SC6" - the field's
            // LEFTMOST bit, here bit 3 of 0xF = 1. Before the status-register unification (item 81)
            // that ST,LOAD wrote a register nothing read, which is why this asserted S = 0.
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0xF0u;
            seed.Zro = 1; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            byte[] code = { 0xFD, 0xE0, I2, 4, 4 };   // BY1 getbf i2,$4,$4
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0xFu), "field = high nibble of 0xF0 = 0xF");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "byte/half GETBF Z=(field==0)=0  [@003444]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1),
                "byte/half GETBF S = the field's leftmost bit, ORed in at @003446 ST,LOAD");
        }

        [Test]
        public void Getbf_ByteWidth_ZeroField_SetsZ_Microword()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0x0Fu;         // low nibble only
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            byte[] code = { 0xFD, 0xE0, I2, 4, 4 };   // BY1 getbf i2,$4,$4 -> field = 0
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0u), "high nibble of 0x0F = 0");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "byte/half GETBF Z=1 for a zero field  [@003444]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "S=0");
        }

        [Test]
        public void Getbf_WordWidth_FieldStraddlesWordSignBit_CommitsFlags_Microword()
        {
            // W1 getbf i2,$28,$4 of 0x80000000 -> field bits 28..31 = 0x8. The WORD path (BFW,
            // @003431-003436) carries no ST,SAVA but it DOES carry a status commit: @003436
            // "C,ALU ALU,OR ALUF,ANDCA A,BM05 B,SC6 ST,LOAD COND,MZRO" ASSIGNS the whole status
            // word built in SC6, so Z and S come from the field and C and O are CLEARED. Before the
            // status-register unification (item 81) that word wrote only the separate AluSts, which
            // is why this used to assert the seeded flags survived.
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0x80000000u;
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 0;

            byte[] code = { 0xFD, 0xE8, I2, 28, 4 };   // W1 getbf i2,$28,$4
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0x8u), "field bits 28..31 of 0x80000000 = 0x8");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "WORD GETBF Z = (field == 0) = 0  [@003436 ST,LOAD]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "WORD GETBF S = the field's leftmost bit = 1  [@003431/@003436]");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "WORD GETBF clears C - @003436 assigns the whole status word");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "WORD GETBF clears O - same word");
        }

        [Test]
        public void Getbf_WordWidth_FullWidthField_ExtractsWholeWord_Microword()
        {
            // fieldSize 31 is the widest VALID field (field size is a 5-bit value, max 31; 32 is IOV).
            // W1 getbf i2,$0,$31 of 0xFFFFFFFF -> low 31 bits = 0x7FFFFFFF.
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0xFFFFFFFFu;

            byte[] code = { 0xFD, 0xE8, I2, 0, 31 };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0x7FFFFFFFu),
                "31-bit field from 0xFFFFFFFF = 0x7FFFFFFF");
            Assert.That(r.Functional.X[0], Is.EqualTo(0x7FFFFFFFu), "functional must agree");
        }

        // ======================================================================================
        //  PUTBF - insert a register's low field_size bits into operand[bitNo..]; other bits kept.
        //  Z = (positioned field == 0), S = bit31 of the POSITIONED field (real B30 PUTBF_TAB
        //  @003503 latches from Q AND SC3 = field masked AND shifted into place, saved at 32-bit
        //  register sign - NOT the datatype width). PUTBF/GETBF insert/extract round-trip.
        // ======================================================================================

        [Test]
        public void Putbf_WordField_StraddlesSignBit_SetsS_Microword()
        {
            // W1 putbf I1->i2,$28,$4 with source i1=0xF -> positioned field 0xF0000000 (bit31 set).
            // container i2 starts 0 -> becomes 0xF0000000; S = 1 (positioned bit31), Z = 0.
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0xFu;          // i1 = source field (TargetRegister of W1)
            seed.X[1] = 0u;            // i2 = container
            seed.Zro = 1; seed.Sgn = 0; seed.Cry = 1; seed.Ovfl = 1;

            byte[] code = { 0xFD, 0xF4, I2, 28, 4 };   // W1 putbf i2,$28,$4
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[1], Is.EqualTo(0xF0000000u),
                "microword PUTBF: field 0xF inserted at bit 28 -> 0xF0000000");
            Assert.That(r.Functional.X[1], Is.EqualTo(0xF0000000u), "functional PUTBF must agree");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "positioned field non-zero -> Z=0  [@003503]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1),
                "positioned field 0xF0000000 bit31=1 -> S=1 (positioned, not datatype MSB)  [@003503]");
        }

        [Test]
        public void Putbf_ZeroField_SetsZ_ClearsS_Microword()
        {
            // W1 putbf I1->i2,$4,$4 with source i1=0 -> positioned field 0 -> Z=1, S=0. Container
            // keeps its other bits (0xFF00FF00 with bits 4..7 cleared = 0xFF00FF00).
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0u;
            seed.X[1] = 0xFF00FF00u;
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            byte[] code = { 0xFD, 0xF4, I2, 4, 4 };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            Assert.That(r.Micro.X[1], Is.EqualTo(0xFF00FF00u),
                "inserting a zero field into bits 4..7 (already 0) leaves the container unchanged");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "positioned field == 0 -> Z=1  [@003503]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "positioned field == 0 -> S=0  [@003503]");
        }

        // Insert then extract must round-trip: putbf a field in, getbf the same field out = original.
        // Columns: putbfOp1, getbfOp1, dataTypeBits, source field, bitNo, fieldSize.
        [TestCase(0xF4, 0xE8, 32, 0x5u, 28, 4, TestName = "roundtrip_W_field0x5_at_28")]   // straddles bit31
        [TestCase(0xF4, 0xE8, 32, 0xAu, 0, 4, TestName = "roundtrip_W_field0xA_at_0")]
        [TestCase(0xF0, 0xE4, 16, 0x7u, 8, 4, TestName = "roundtrip_H_field0x7_at_8")]
        [TestCase(0xEC, 0xE0, 8, 0x3u, 2, 3, TestName = "roundtrip_BY_field0x3_at_2")]
        [TestCase(0xF4, 0xE8, 32, 0x1u, 15, 1, TestName = "roundtrip_W_1bit_at_15")]        // 1-bit extreme
        public void PutbfThenGetbf_RoundTrips_MatchesManual(int putbfOp1, int getbfOp1, int bits,
            uint sourceField, int bitNo, int fieldSize)
        {
            uint mask = fieldSize >= 32 ? 0xFFFFFFFFu : ((1u << fieldSize) - 1u);
            uint expectedField = sourceField & mask;

            // Step 1: PUTBF source field (i1) into container i2 at [bitNo, fieldSize].
            MacroOracleState seed1 = new MacroOracleState();
            seed1.X[0] = sourceField;   // i1 source
            seed1.X[1] = 0u;            // i2 container (start clean)
            byte[] put = { 0xFD, (byte)putbfOp1, I2, (byte)bitNo, (byte)fieldSize };
            MacroInstructionOracle.Result rPut = MacroInstructionOracle.RunBoth(put, seed1);

            uint container = rPut.Micro.X[1];
            Assert.That(container, Is.EqualTo(expectedField << bitNo),
                $"PUTBF must place field 0x{expectedField:X} at bit {bitNo}");

            // Step 2: GETBF the same field back out of the container (i2) into i1.
            MacroOracleState seed2 = new MacroOracleState();
            seed2.X[1] = container;     // i2 = the container PUTBF produced
            byte[] get = { 0xFD, (byte)getbfOp1, I2, (byte)bitNo, (byte)fieldSize };
            MacroInstructionOracle.Result rGet = MacroInstructionOracle.RunBoth(get, seed2);

            Assert.That(rGet.Micro.X[0], Is.EqualTo(expectedField),
                $"GETBF must recover the inserted field 0x{expectedField:X} (round-trip)");
            Assert.That(rGet.Functional.X[0], Is.EqualTo(expectedField),
                "functional round-trip must agree");
        }
    }
}
