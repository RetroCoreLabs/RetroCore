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
    /// Locks the GETBF (get bit field) EXTRACTION VALUE on the microword CpuND5000UC against the
    /// MANUAL formula result = (operand &gt;&gt; bitNo) &amp; ((1 &lt;&lt; fieldSize) - 1)
    /// (ND-500 Reference Manual 10.31 / nd500x BITFIELD.md GETBF pseudocode / functional
    /// CpuND500 Getbf.cs).
    ///
    /// <para>This is the regression lock for the F-bus LC-load PIPELINE fix (ND-05.020.01 §9.14
    /// line 8555): the GET_BIT_F loop builds its field mask at @003437 (A,BMLC = 1&lt;&lt;LC) from the
    /// LC value @000477 loaded as bitNo+fieldSize, but @003355 clobbers LC with bitNo two words
    /// earlier. Because an F-bus D,LC load is "clocked in at the END of the F-cycle", @003355's
    /// write is NOT visible until three microwords later - so @003437 still sees bitNo+fieldSize and
    /// the mask is (1&lt;&lt;(bitNo+fieldSize))-1, while the @003450-003452 shift loop (which runs after
    /// the load is visible) shifts the masked bits right by bitNo. Before the pipeline the microword
    /// extracted 0 for every getbf; this test would have failed on every case below.</para>
    ///
    /// <para>NOTE: getbf's STATUS FLAGS at the full byte width (BY $0,$8 sign) and the word Z-flag
    /// are a separate OPEN item (status-save width in the GET_BIT_F path) and are intentionally NOT
    /// asserted here - this fixture pins the extracted VALUE only.</para>
    /// </summary>
    [TestFixture]
    public class GetbfExtractionTests
    {
        // Manual field-extract reference: right-shift then mask to the field width.
        private static uint Extract(uint value, int bitNo, int fieldSize)
        {
            uint mask = fieldSize >= 32 ? 0xFFFFFFFFu : ((1u << fieldSize) - 1u);
            return (value >> bitNo) & mask;
        }

        // opcodePrefix: BY1 = {0xFD,0xE0}, H1 = {0xFD,0xE4}, W1 = {0xFD,0xE8}; operand 0xD0 = source
        // register i1; then the bitNo and fieldSize immediate bytes. Result lands in i1 (X[0]).
        // Columns: op0, op1, source value, bitNo, fieldSize.
        [TestCase(0xFD, 0xE0, 0xFFu, 0, 1, TestName = "BY_getbf_0xFF_off0_w1")]   // bit 0 of 0xFF = 1
        [TestCase(0xFD, 0xE0, 0xFFu, 0, 8, TestName = "BY_getbf_0xFF_off0_w8")]   // full byte = 0xFF
        [TestCase(0xFD, 0xE0, 0xF0u, 4, 4, TestName = "BY_getbf_0xF0_off4_w4")]   // high nibble = 0xF
        [TestCase(0xFD, 0xE0, 0xAAu, 0, 8, TestName = "BY_getbf_0xAA_off0_w8")]   // full byte = 0xAA
        [TestCase(0xFD, 0xE0, 0x55u, 4, 4, TestName = "BY_getbf_0x55_off4_w4")]   // high nibble = 0x5
        [TestCase(0xFD, 0xE4, 0x1234u, 8, 8, TestName = "H_getbf_0x1234_off8_w8")]  // 0x12
        [TestCase(0xFD, 0xE4, 0x8000u, 12, 4, TestName = "H_getbf_0x8000_off12_w4")] // 0x8
        [TestCase(0xFD, 0xE8, 0x12345678u, 0, 8, TestName = "W_getbf_off0_w8")]   // 0x78
        [TestCase(0xFD, 0xE8, 0x12345678u, 24, 8, TestName = "W_getbf_off24_w8")] // 0x12
        [TestCase(0xFD, 0xE8, 0x12345678u, 16, 8, TestName = "W_getbf_off16_w8")] // 0x34
        [TestCase(0xFD, 0xE8, 0xAAAAAAAAu, 0, 1, TestName = "W_getbf_evenbit_off0_w1")] // bit0 = 0
        [TestCase(0xFD, 0xE8, 0x55555555u, 0, 1, TestName = "W_getbf_oddbit_off0_w1")]  // bit0 = 1
        public void Getbf_ExtractsField_MatchesManual(int op0, int op1, uint value, int bitNo, int fieldSize)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = value;   // i1 = source operand (also the destination register)

            byte[] code = { (byte)op0, (byte)op1, 0xD0, (byte)bitNo, (byte)fieldSize };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            uint expected = Extract(value, bitNo, fieldSize);

            // Hard-assert the MANUAL-derived extraction on the MICROWORD (not just cross-engine parity).
            Assert.That(r.Micro.X[0], Is.EqualTo(expected),
                $"microword getbf must extract (0x{value:X8} >> {bitNo}) & ((1<<{fieldSize})-1) = 0x{expected:X8}");
            // And the functional answer key agrees on the value.
            Assert.That(r.Functional.X[0], Is.EqualTo(expected),
                "functional CpuND500 getbf extraction must equal the manual formula");
        }

        // GETBF STATUS FLAGS, hard-asserted against the REAL B30 microcode. REWRITTEN with the
        // status-register unification (ledger item 81): ST,LOAD is the macro status write, so the
        // two GETBF status commits that this fixture previously called dead are live, and BOTH
        // widths now end on the MANUAL rule - Z = (field == 0), S = the field's LEFTMOST bit (bit
        // fieldSize-1), C and O cleared. nd500x docs/instructions/asm/getbf.md: "Sets Z flag if
        // extracted field = 0 / Sets S flag to leftmost bit of extracted field".
        //  * BYTE / HALF (GETBFBY1/GETBFHW1 -> GET_BIT_F): @003444 "ALU,A A,Q B,X1 D,SC6 ST,SAVA"
        //    latches Z=(field==0) and clears S/C/O at 32 bits, then @003445 "ALU,AND A,BMLC B,SC6"
        //    tests the field's TOP bit and @003446 "C,ALU ALU,ANDCB ALUF,OR A,ALU,STS B,SC3 D,SC5
        //    ST,LOAD COND,MZRO" ORs SC3 (= BM07, the S bit, loaded at @003354) in on the nonzero
        //    arm and masks it out on the zero arm. That is S = leftmost field bit.
        //  * WORD (GETBFW1 -> BFW_END): @003430 "ALU,AND A,BMLC B,Q" tests the same top bit and
        //    @003431 "C,ALU ALU,FZRO ALUF,A A,BM07 B,X1 D,SC6" builds SC6 = BM07 or 0 from it;
        //    @003435 "ALU,AND A,SC7 B,Q" tests the whole field and @003436 "C,ALU ALU,OR ALUF,ANDCA
        //    A,BM05 B,SC6 ST,LOAD COND,MZRO" commits Z with it. Same rule, different words.
        // The earlier reading of this fixture ("byte/half S = bit31 = 0", "word leaves the flags")
        // was an artefact of ST,LOAD writing only the then-separate AluSts, which nothing read.
        //
        // SETTLED 2026-09-26 (was open for the W path). @003370 BFW_TAB "ALU,AND A,BMLC B,Q" was
        // reading one bit too high because Registers.LcDecrPrevWord added @003367's LCDECR back,
        // giving 1<<1 for a one-bit field whose only bit is bit 0. The compensation models a
        // ONE-CYCLE delay and @003367 leaves by JMPREL, which costs the sequencer an extra cycle,
        // so the decrement has already landed. Suppressing the compensation across a JMPREL (and
        // ONLY a JMPREL - see the measurements at the CpuND5000UC.Tick LCDECR site) fixes the W sign
        // and leaves the nd500x corpus byte-identical. Both widths now follow the manual.
        // Columns: op0, op1, source value, bitNo, fieldSize, isWord, expected micro Z, expected micro S.
        [TestCase(0xFD, 0xE0, 0xFFu, 0, 8, false, 0, 1, TestName = "flags_BY_0xFF_off0_w8_S1_Z0")]   // field 0xFF, top bit 7 = 1
        [TestCase(0xFD, 0xE0, 0x00u, 0, 8, false, 1, 0, TestName = "flags_BY_0x00_off0_w8_Z1")]       // byte zero field -> Z=1
        [TestCase(0xFD, 0xE0, 0xF0u, 4, 4, false, 0, 1, TestName = "flags_BY_0xF0_off4_w4_S1")]        // field 0xF, top bit 3 = 1
        [TestCase(0xFD, 0xE4, 0x8000u, 12, 4, false, 0, 1, TestName = "flags_H_0x8000_off12_w4_S1")]   // field 0x8, top bit 3 = 1
        [TestCase(0xFD, 0xE8, 0x12345678u, 0, 1, true, 1, 0, TestName = "flags_W_zeroresult_setsZ")]   // WORD: bit0=0 -> field 0 -> Z=1, S=0
        [TestCase(0xFD, 0xE8, 0x55555555u, 0, 1, true, 0, 1, TestName = "flags_W_onebit_setsS")]       // WORD: field 1, top bit 0 = 1
        [TestCase(0xFD, 0xE8, 0xFFu, 0, 8, true, 0, 1, TestName = "flags_W_0xFF_setsS")]               // WORD: field 0xFF, top bit 7 = 1
        public void Getbf_StatusFlags_MatchB30Microcode(int op0, int op1, uint value, int bitNo,
            int fieldSize, bool isWord, int expZ, int expS)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = value;
            // Flags start cleared - so a word getbf that latches nothing leaves Z=0/S=0.
            seed.Zro = 0;
            seed.Sgn = 0;

            byte[] code = { (byte)op0, (byte)op1, 0xD0, (byte)bitNo, (byte)fieldSize };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

            // NOT cross-engine: the functional CpuND500 does not set the GETBF flags at all, which
            // is the defect this adjudication records (retrocore-mon-fixes.md item 82). The VALUE
            // parity is asserted by Getbf_ExtractsField_MatchesManual above.
            Assert.That(r.Micro.Zro, Is.EqualTo(expZ), isWord
                ? "WORD getbf Z = (field == 0), committed at @003436 ST,LOAD"
                : "byte/half getbf Z = (field == 0) at @003444 ST,SAVA");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expS), isWord
                ? "WORD getbf S = the field's leftmost bit, built at @003431 and committed at @003436"
                : "byte/half getbf S = the field's leftmost bit, ORed in at @003446 ST,LOAD");
        }

        // EXHAUSTIVE edge-case sweep: every VALID (width x bitNo x fieldSize) combination across a
        // spread of bit patterns, hard-asserting on BOTH engines: (a) the extracted VALUE = manual
        // formula, (b) the B30 flag rules - byte/half Z=(field==0)/S=0, word leaves the seeded flags.
        // Covers the boundaries the TestCase lists don't: bitNo+fieldSize == data_type_bits (widest
        // valid field at the top of the operand), fieldSize == 1 at every offset, and MSB-set fields
        // (which is exactly where the OLD datatype-MSB S rule diverged from B30). No blind spots.
        [Test]
        public void Getbf_AllValidFields_ValueAndFlags_MatchB30()
        {
            // (opcode prefix byte1, data_type_bits) for BY1 / H1 / W1; source register i1 = operand 0xD0.
            (byte op1, int bits, bool isWord)[] widths =
            {
                (0xE0, 8, false),   // BY1
                (0xE4, 16, false),  // H1
                (0xE8, 32, true),   // W1
            };
            uint[] patterns = { 0x00000000u, 0xFFFFFFFFu, 0x12345678u, 0xAAAAAAAAu, 0x55555555u, 0x80000001u, 0x7FFFFFFFu };

            int checks = 0;
            for (int w = 0; w < widths.Length; w++)
            {
                (byte op1, int bits, bool isWord) = widths[w];
                for (int bitNo = 0; bitNo < bits; bitNo++)
                {
                    for (int fieldSize = 1; bitNo + fieldSize <= bits; fieldSize++)
                    {
                        for (int p = 0; p < patterns.Length; p++)
                        {
                            uint value = patterns[p];

                            MacroOracleState seed = new MacroOracleState();
                            seed.X[0] = value;
                            seed.Zro = 0;   // known flag seed so "word leaves flags" is observable
                            seed.Sgn = 0;

                            byte[] code = { 0xFD, op1, 0xD0, (byte)bitNo, (byte)fieldSize };
                            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);

                            string ctx = $"op1=0x{op1:X2} value=0x{value:X8} bitNo={bitNo} fieldSize={fieldSize}";
                            // Cross-engine parity is asserted on the VALUE only - the functional
                            // CpuND500 leaves the GETBF flags alone (item 82).

                            // fieldSize > 31 is IOV (5-bit field size): the B30 GETBF_IOV path forces
                            // the destination to 0 and ST,SAVA's that zero (Z=1, S=0), then retires.
                            if (fieldSize > 31)
                            {
                                Assert.That(r.Micro.X[0], Is.EqualTo(0u), $"micro getbf IOV forces dest=0; {ctx}");
                                Assert.That(r.Micro.Zro, Is.EqualTo(1), $"micro getbf IOV sets Z=1 (SAVA of 0); {ctx}");
                                Assert.That(r.Micro.Sgn, Is.EqualTo(0), $"micro getbf IOV S=0; {ctx}");
                                checks++;
                                continue;
                            }

                            uint expected = Extract(value, bitNo, fieldSize);
                            Assert.That(r.Micro.X[0], Is.EqualTo(expected), $"micro extraction; {ctx}");
                            Assert.That(r.Functional.X[0], Is.EqualTo(expected), $"functional extraction; {ctx}");

                            // BOTH widths: Z = (field == 0), S = the field's leftmost bit (bit
                            // fieldSize-1). BY/H commit it at @003444 + @003446, W at @003431 +
                            // @003436 - different words, one rule.
                            int topBit = (int)((expected >> (fieldSize - 1)) & 1u);
                            Assert.That(r.Micro.Zro, Is.EqualTo(expected == 0 ? 1 : 0), $"Z=(field==0); {ctx}");
                            Assert.That(r.Micro.Sgn, Is.EqualTo(topBit), $"S=field bit {fieldSize - 1}; {ctx}");
                            checks++;
                        }
                    }
                }
            }
            // Sanity: we actually exercised the full space (7 patterns * sum of valid fields per width).
            Assert.That(checks, Is.GreaterThan(2000), "edge-case sweep must cover the full valid field space");
        }
    }
}
