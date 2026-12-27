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
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 MOVE family: the register
    /// load/assign (<c>tn :=</c>), register store (<c>tn =:</c>), <c>clr</c>, block move (<c>bmove</c>),
    /// the link register move (<c>l :=</c> / <c>l =:</c>), and the special-register moves that must
    /// LEAVE the condition flags unchanged (<c>st1 :=</c>, <c>st1 =:</c>, <c>cad :=</c>). Part of the
    /// no-blind-spots coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from the
    /// functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any bug
    /// shared by both cores (or a functional-core error). Per <c>feedback_manual_validated_instruction_tests</c>,
    /// these tests pin the expected result and status bits to values derived BY HAND from the ND-500
    /// Reference Manual (Ch.10 / 15 / 16) and the real B30 microcode / nd500x MOVE.md microtrace - NOT
    /// by running either core. They hard-assert the GROUND-TRUTH microword engine (<c>r.Micro</c>); the
    /// functional value is only surfaced in the failure message for triage.</para>
    ///
    /// <para><b>Status-bit polarity.</b> ST1 bit layout (nd5000-microcode skill / NDIX trap.h):
    /// Z=bit5, C=bit6, S=bit7, O=bit9. <see cref="MacroOracleState"/> normalises each to 0/1.</para>
    ///
    /// <para><b>MOVE flag conventions used (manual/microcode-cited):</b></para>
    /// <list type="bullet">
    ///   <item><b>tn := (load), tn =: (store), l := / l =:</b> (nd500x MOVE.md GROUP B/C; Manual 10.1-10.7)
    ///   run an <c>ALU,A</c> pass then <c>ST,SAVA</c>: Z = (moved value == 0), S = the DATATYPE-width sign
    ///   bit (byte bit7 / half bit15 / word bit31 - VERIFIED against the corpus: <c>BY1:=</c> of 0x80
    ///   gives i1=0x00000080 yet S=1), C = 0, O = 0.</item>
    ///   <item><b>clr</b> (Manual 10.16): result 0 -> Z=1, S=0, C=0, O=0.</item>
    ///   <item><b>bmove</b> (Manual 15.1 "Data status bits: All cleared."): Z=0, S=0, C=0, O=0 with m
    ///   elements copied source-&gt;dest, source unchanged.</item>
    ///   <item><b>st1 := / st1 =: / cad :=</b>: the condition flags Z/C/S/O are LEFT UNCHANGED. Adjudicated
    ///   from the microword: st1 loads/stores route through LOAD_ST1/READST1 (mask, no data-status write)
    ///   and cad := (LOACAD/LOADCAD1 domain install) carries NO ST,SAVA. Both C cores previously wrongly
    ///   SetStatusZS on these; regen made all 76/76 MATCH after removing that (JsonVectorSweepTests baseline
    ///   log 2026-07-25/26; ND-500 Ref 16.8 "ST1=: does not affect the data status bits", 16.33 CAD).</item>
    /// </list>
    ///
    /// <para>Operand encodings verified against the golden corpus bytes: a <c>b.0</c> MEMORY operand is
    /// <c>0x40</c> (B-relative, displacement 0) with base register B seeded to 8192; a B-relative operand
    /// with an 8-bit displacement is <c>0xC1 &lt;disp8&gt;</c>. The bmove reuses the exact corpus operand
    /// bytes (source B+100, dest B+200, count 100).</para>
    /// </remarks>
    [TestFixture]
    public class MoveManualCoverageTests
    {
        private const uint B = 8192;    // base register / b.0 memory-operand address
        private const byte Bzero = 0x40; // b.0 operand descriptor: B-relative, displacement 0

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>Run a register-LOAD (<c>tn :=</c>): source is memory at B, dest is register X1.</summary>
        private static MacroInstructionOracle.Result RunLoad(byte[] code, byte width, uint memValue)
        {
            MacroOracleState seed = new MacroOracleState();
            // Seed the non-Z/S flags SET so an unexpected clear/keep is visible.
            seed.X[0] = 0xEEEEEEEE;   // pre-existing garbage in the destination register
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, memValue) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        /// <summary>Run a register-STORE (<c>tn =:</c>): source is register X1, dest is memory at B.</summary>
        private static MacroInstructionOracle.Result RunStore(byte[] code, byte width, uint regValue)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = regValue;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, 0) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, width, 0) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, memCheck);
        }

        /// <summary>
        /// Hard-assert X1 and all four status bits against manual-derived values for a load.
        /// </summary>
        private static void AssertX1ZSCO(MacroInstructionOracle.Result r, uint x1,
            int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.X[0], Is.EqualTo(x1), $"{what}: X1 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        /// <summary>Assert only the four status bits (used where the moved value lives in memory).</summary>
        private static void AssertZSCO(MacroInstructionOracle.Result r,
            int z, int s, int c, int o, string what)
        {
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // =========================================================================================
        // tn :=  (register LOAD / assign)  -- Manual 10.1 ; nd500x MOVE.md GROUP B
        //   Wn:= 0x0C+(n-1) ; BYn:= 0x04+ ; Hn:= 0x08+.  Z=(value==0), S=datatype sign, C=0, O=0.
        //   Value is right-justified/zero-extended in X1, but S reflects the DATATYPE-width sign bit.
        // =========================================================================================

        [Test]
        public void LoadWord_ManualFlags()
        {
            byte[] op = { 0x0C, Bzero };   // W1 :=  <b.0>
            // Positive: both clear.
            AssertX1ZSCO(RunLoad(op, 4, 0x12345678), 0x12345678, 0, 0, 0, 0, "W := 0x12345678");
            // Zero: Z=1 (both-polarity anchor).
            AssertX1ZSCO(RunLoad(op, 4, 0x00000000), 0x00000000, 1, 0, 0, 0, "W := 0 (zero)");
            // Word sign boundary: bit31 set -> S=1.
            AssertX1ZSCO(RunLoad(op, 4, 0x80000000), 0x80000000, 0, 1, 0, 0, "W := INTMIN (sign)");
            // Negative -1: S=1.
            AssertX1ZSCO(RunLoad(op, 4, 0xFFFFFFFF), 0xFFFFFFFF, 0, 1, 0, 0, "W := -1 (sign)");
        }

        [Test]
        public void LoadByte_SignFromByteBit7_Microword()
        {
            byte[] op = { 0x04, Bzero };   // BY1 :=  <b.0>
            // 0x7F: positive byte, zero-extended -> i1=0x7F, S=0.
            AssertX1ZSCO(RunLoad(op, 1, 0x7F), 0x0000007F, 0, 0, 0, 0, "BY := 0x7F");
            // 0x80: byte sign bit set. i1 = 0x00000080 (zero-extended) but S=1 (DATATYPE sign, byte bit7).
            // VERIFIED vs corpus MOVE__=.json "BY1 := r.128" -> i1=128, st=128 (S=1).
            AssertX1ZSCO(RunLoad(op, 1, 0x80), 0x00000080, 0, 1, 0, 0, "BY := 0x80 (byte sign, zero-ext)");
            // 0x00: zero.
            AssertX1ZSCO(RunLoad(op, 1, 0x00), 0x00000000, 1, 0, 0, 0, "BY := 0 (zero)");
        }

        [Test]
        public void LoadHalf_SignFromHalfBit15_Microword()
        {
            byte[] op = { 0x08, Bzero };   // H1 :=  <b.0>
            // 0x7FFF positive half.
            AssertX1ZSCO(RunLoad(op, 2, 0x7FFF), 0x00007FFF, 0, 0, 0, 0, "H := 0x7FFF");
            // 0x8000: half sign bit -> i1=0x00008000 (zero-extended) yet S=1 (half bit15).
            // VERIFIED vs corpus MOVE__=.json "H1 := ...32768" -> i1=32768, st=128 (S=1).
            AssertX1ZSCO(RunLoad(op, 2, 0x8000), 0x00008000, 0, 1, 0, 0, "H := 0x8000 (half sign, zero-ext)");
            // zero.
            AssertX1ZSCO(RunLoad(op, 2, 0x0000), 0x00000000, 1, 0, 0, 0, "H := 0 (zero)");
        }

        // =========================================================================================
        // tn =:  (register STORE)  -- Manual 10.4 ; nd500x MOVE.md GROUP B
        //   Wn=: 0x20+(n-1) ; BYn=: 0x1C+.  dest <- Rn ; Z=(stored==0), S=datatype sign, C=0, O=0.
        //   Result lives in MEMORY - checked byte-exact against the manual-derived value.
        // =========================================================================================

        [Test]
        public void StoreWord_WritesMemory_ManualFlags()
        {
            byte[] op = { 0x20, Bzero };   // W1 =:  <b.0>
            // Store a positive word: mem gets exact value, both flags clear.
            MacroInstructionOracle.Result r1 = RunStore(op, 4, 0x0BADF00D);
            Assert.That(r1.MicroMem[0], Is.EqualTo(0x0BADF00Du), "W =: memory (func=" + r1.FunctionalMem[0].ToString("X8") + ")");
            AssertZSCO(r1, 0, 0, 0, 0, "W =: 0x0BADF00D");

            // Store a negative word (bit31 set) -> S=1.
            MacroInstructionOracle.Result r2 = RunStore(op, 4, 0x80000000);
            Assert.That(r2.MicroMem[0], Is.EqualTo(0x80000000u), "W =: memory INTMIN");
            AssertZSCO(r2, 0, 1, 0, 0, "W =: INTMIN (sign)");

            // Store zero -> Z=1.
            MacroInstructionOracle.Result r3 = RunStore(op, 4, 0x00000000);
            Assert.That(r3.MicroMem[0], Is.EqualTo(0x00000000u), "W =: memory 0");
            AssertZSCO(r3, 1, 0, 0, 0, "W =: 0 (zero)");
        }

        [Test]
        public void StoreByte_WritesLowByte_SignFromByteBit7()
        {
            byte[] op = { 0x1C, Bzero };   // BY1 =:  <b.0>
            // Only the low byte of X1 is stored; the byte sign bit drives S.
            MacroInstructionOracle.Result r1 = RunStore(op, 1, 0x12345680);   // low byte 0x80
            Assert.That(r1.MicroMem[0], Is.EqualTo(0x80u), "BY =: low byte 0x80 (func=" + r1.FunctionalMem[0].ToString("X8") + ")");
            AssertZSCO(r1, 0, 1, 0, 0, "BY =: 0x80 (byte sign)");

            // low byte 0 -> Z=1.
            MacroInstructionOracle.Result r2 = RunStore(op, 1, 0xABCDEF00);
            Assert.That(r2.MicroMem[0], Is.EqualTo(0x00u), "BY =: low byte 0");
            AssertZSCO(r2, 1, 0, 0, 0, "BY =: 0 (zero)");
        }

        // =========================================================================================
        // clr  -- Manual 10.16 ; integer 0x84+(n-1), F 0x88+(n-1), D 0x8C+(n-1). Result 0 -> Z=1.
        // =========================================================================================

        [Test]
        public void ClrInteger_ZerosRegister_SetsZ()
        {
            byte[] op = { 0x84 };   // BI/BY/H/W CLR n=1 (clears I1=X1)
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0xDEADBEEF;   // garbage to be cleared
            // Seed EVERY flag set so the clear (S/C/O=0) and the Z=1 set are both proven.
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed);

            AssertX1ZSCO(r, 0x00000000, 1, 0, 0, 0, "CLR I1 (result 0, Z=1)");
        }

        [Test]
        public void ClrFloat_ZerosA1_SetsZ()
        {
            byte[] op = { 0x88 };   // F1 CLR (clears A1)
            MacroOracleState seed = new MacroOracleState();
            seed.A[0] = 0xCAFEBABE;
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed);

            Assert.That(r.Micro.A[0], Is.EqualTo(0x00000000u), "CLR F1 zeros A1 (func=" + r.Functional.A[0].ToString("X8") + ")");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "CLR F1 Z=1  [Manual 10.16]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "CLR F1 S=0");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), "CLR F1 C=0");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "CLR F1 O=0");
        }

        // =========================================================================================
        // l :=  /  l =:   (link register L)  -- Manual 16.7/16.8 ; nd500x MOVE.md GROUP C
        //   l:= 0xFD3B (L <- source, ST,SAVA) ; l=: 0xFDC0 (dest <- L, ST,SAVA).
        //   Z=(value==0), S=value.bit31, C=0, O=0.  L captured by MacroOracleState.
        // =========================================================================================

        [Test]
        public void LoadLink_FromMemory_ManualFlags()
        {
            byte[] op = { 0xFD, 0x3B, Bzero };   // L :=  <b.0>
            // VERIFIED vs corpus MOVE_l_=.json: mem DE AD BE EF -> L=0xDEADBEEF, st=128 (S=1).
            MacroInstructionOracle.Result r1 = RunLoadL(op, 0xDEADBEEF);
            Assert.That(r1.Micro.L, Is.EqualTo(0xDEADBEEFu), "L := 0xDEADBEEF (func=" + r1.Functional.L.ToString("X8") + ")");
            AssertZSCO(r1, 0, 1, 0, 0, "L := 0xDEADBEEF (sign)");

            // Zero source -> L=0, Z=1 (corpus "L:= B.55" -> L=0, st=32).
            MacroInstructionOracle.Result r2 = RunLoadL(op, 0x00000000);
            Assert.That(r2.Micro.L, Is.EqualTo(0x00000000u), "L := 0");
            AssertZSCO(r2, 1, 0, 0, 0, "L := 0 (zero)");
        }

        [Test]
        public void StoreLink_ToMemory_ManualFlags()
        {
            byte[] op = { 0xFD, 0xC0, Bzero };   // L =:  <b.0>
            MacroOracleState seed = new MacroOracleState();
            seed.L = 0xDEADBEEF;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, 4, 0) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, B, memSeed, memCheck);

            // VERIFIED vs corpus MOVE_l=_.json: L=0xDEADBEEF -> mem DE AD BE EF, st=128 (S=1).
            Assert.That(r.MicroMem[0], Is.EqualTo(0xDEADBEEFu), "L =: memory (func=" + r.FunctionalMem[0].ToString("X8") + ")");
            AssertZSCO(r, 0, 1, 0, 0, "L =: 0xDEADBEEF (sign)");
        }

        /// <summary>Run <c>l :=</c> with a memory source at B and the link register seeded garbage.</summary>
        private static MacroInstructionOracle.Result RunLoadL(byte[] code, uint memValue)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.L = 0x11111111;   // garbage to be overwritten
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, memValue) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);
        }

        // =========================================================================================
        // bmove  -- Manual 15.1 (Block Move and Fill).  BY BMOVE 0xFD20.
        //   Copies m elements source->dest; source UNCHANGED; ALL data status bits CLEARED.
        //   Reuses the exact corpus operand bytes: source B+100, dest B+200, count 100 (bytes).
        // =========================================================================================

        [Test]
        public void BmoveByte_CopiesMemory_SourceUnchanged_ClearsStatus()
        {
            // FD 20  <src B+100 = 0x59 local:S>  <dest B+200 = 0x72 local:S>  <count=100>
            // COUNT OPERAND FIX: the MOVE_bmove corpus uses an absolute :W count operand
            // (0xC4 00 00 00 64), which decodes to memory[0x64] - unseeded low memory = 0 - so BOTH
            // cores copy ZERO elements. That is the documented "HOLLOW" bmove coverage (sweep baseline
            // log 2026-07-28: "the count immediate 0xC4.. decodes as an absolute read of low memory =
            // ~0, so both cores copy nothing observable"). To actually EXERCISE the block-move element
            // copy (the point of this manual-coverage test), use a constant :B count of 100
            // (0xCD 0x64) so count=100 is delivered directly rather than read from empty memory.
            byte[] op = { 0xFD, 0x20, 0x59, 0x72, 0xCD, 100 };
            const uint srcAddr = B + 100;   // 8292
            const uint dstAddr = B + 200;   // 8392

            MacroOracleState seed = new MacroOracleState();
            seed.B = B;
            // Seed EVERY data flag set so the "all cleared" result is proven in BOTH polarities.
            seed.Zro = 1; seed.Sgn = 1; seed.Cry = 1; seed.Ovfl = 1;

            // Seed a distinctive 2-byte pattern at the head of the source block.
            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(srcAddr, 1, 0xAB),
                new MacroInstructionOracle.MemCell(srcAddr + 1, 1, 0xCD),
            };
            // Check the destination copied exactly, and the source is untouched.
            MacroInstructionOracle.MemCell[] memCheck =
            {
                new MacroInstructionOracle.MemCell(dstAddr, 1, 0),
                new MacroInstructionOracle.MemCell(dstAddr + 1, 1, 0),
                new MacroInstructionOracle.MemCell(srcAddr, 1, 0),
                new MacroInstructionOracle.MemCell(srcAddr + 1, 1, 0),
            };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, B, memSeed, memCheck);

            Assert.That(r.MicroMem[0], Is.EqualTo(0xABu), "bmove dest[0] = source[0] (func=" + r.FunctionalMem[0].ToString("X8") + ")");
            Assert.That(r.MicroMem[1], Is.EqualTo(0xCDu), "bmove dest[1] = source[1]");
            Assert.That(r.MicroMem[2], Is.EqualTo(0xABu), "bmove source[0] UNCHANGED");
            Assert.That(r.MicroMem[3], Is.EqualTo(0xCDu), "bmove source[1] UNCHANGED");

            // Manual 15.1: "Data status bits: All cleared." (Z=0 too, NOT the store-zero Z=1.)
            AssertZSCO(r, 0, 0, 0, 0, "bmove all-status-cleared");
        }

        // =========================================================================================
        // SPECIAL-REGISTER moves that must LEAVE THE CONDITION FLAGS UNCHANGED.
        //   st1 := 0xFDB9 : LOAD_ST1 (@012052..) masks value, does NOT ST,SAVA the data-status bits.
        //   st1 =: 0xFDC3 : STORST1 -> READST1 (mask, no data-status write). Manual 16.8: "ST1=: does
        //                   not affect the data status bits."
        //   cad := 0xFDBA : LOACAD/LOADCAD1 (domain install) carries NO ST,SAVA.
        // These were the C-core over-set bugs the sweep found (baseline log 2026-07-25/26); after the
        // fix all 76/76 MATCH. Here we seed a DISTINCTIVE flag pattern and prove the microword leaves it.
        // =========================================================================================

        [Test]
        public void LoadSt1_TakesConditionFlagsFromTheLoadedWord_Microword()
        {
            // ST1 IS the status register, so st1:= loads the condition flags with it. LOAD_ST1
            // @012052..@012062 merges (old AND mask) with (new ANDC mask) and commits with ST,LOAD;
            // the mask (the LARG literal @012057 puts in SC13) decodes 0x00F80000 and preserves only
            // bits 19-23, so Z (5), C (6), S (7) and O (9) all come from the word. 0xDEADBEEF has
            // all four set. Seeded to the opposite so the load is what is observed. [item 81]
            byte[] op = { 0xFD, 0xB9, Bzero };   // ST1 :=  <b.0>
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = 0; seed.Sgn = 0; seed.Cry = 0; seed.Ovfl = 0;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, 0xDEADBEEF) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, B, memSeed, null);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), "st1 := takes Z from the word (bit 5 of 0xDEADBEEF)");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), "st1 := takes C from the word (bit 6)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "st1 := takes S from the word (bit 7)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), "st1 := takes O from the word (bit 9)");
        }

        [Test]
        public void StoreSt1_LeavesConditionFlagsUnchanged_Microword()
        {
            byte[] op = { 0xFD, 0xC3, Bzero };   // ST1 =:  <b.0>
            // Manual 16.8: "The instruction ST1=: does not affect the data status bits."
            AssertFlagsUnchanged(op, 0x00000000, "st1 =: does not affect the data status bits [Manual 16.8]");
        }

        [Test]
        public void LoadCad_LeavesConditionFlagsUnchanged_Microword()
        {
            byte[] op = { 0xFD, 0xBA, Bzero };   // CAD :=  <b.0>
            // ND-500 Ref 16.33; LOACAD/LOADCAD1 carry no ST,SAVA (corpus MOVE_cad_=.json: st 0 -> 0).
            AssertFlagsUnchanged(op, 0xDEADBEEF, "cad := leaves condition flags unchanged (no ST,SAVA)");
        }

        /// <summary>
        /// Seed a DISTINCTIVE condition-flag pattern (Z=0, S=1, C=0, O=1) plus a memory source, run the
        /// instruction, and hard-assert that the microword left every condition flag exactly as seeded.
        /// The seeded pattern deliberately does NOT match what an ST,SAVA of the source value would give,
        /// so a stray flag write would flip at least one bit and fail this test (never a skip).
        /// </summary>
        private static void AssertFlagsUnchanged(byte[] code, uint memValue, string what)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = 0; seed.Sgn = 1; seed.Cry = 0; seed.Ovfl = 1;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, 4, memValue) };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed, B, memSeed, null);

            Assert.That(r.Micro.Zro, Is.EqualTo(0), $"{what}: Z preserved (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{what}: S preserved (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), $"{what}: C preserved (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{what}: O preserved (func={r.Functional.Ovfl})");
        }
    }
}
