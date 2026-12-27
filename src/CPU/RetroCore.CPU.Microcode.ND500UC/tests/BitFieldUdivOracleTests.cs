//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 13 - the GETBF/PUTBF bit-field family (entries 000217B-000224B,
    /// continuations 001514B/001524B), UDIV (entry 000134B, body 001402B-001420B)
    /// and DIV3 (entries 000120B-000122B) - the instructions the swapper's fn-3
    /// per-page release loop and its leaf 1000023641 need. Also pins the new SHC
    /// shift-count machinery: <c>D,SHC</c> (DSEL 1520B), <c>A,XD,SHC</c> (ASEL
    /// 723B) and the <c>SHCFR</c> modifier (bit 131 - shift count from SHC).
    /// </summary>
    /// <remarks>
    /// <para><b>Flag adjudication (classic 10611 vs the functional/B30 model)</b>:
    /// the classic microcode gives GETBF/PUTBF ONE status shape for all widths -
    /// Z = field == 0 (ST,SAVA at 001522B/001533B) and S = the field's own TOP
    /// BIT via the shared sub 001550B-001552B (BMR := AM#23 - 1, one-hot AND,
    /// conditional S1-bit-7 rewrite; AM#23 = size for GETBF, position+size for
    /// PUTBF) - the ND-500 manual's rule. The functional Getbf/Putbf implement
    /// the ND-5000 B30's DIFFERENT flags (BY/H getbf S := 0 always, W getbf
    /// flags UNCHANGED, putbf S := bit 31 of the positioned field - all
    /// microword-traced there). A REAL generation difference: the oracle cases
    /// below pick shapes where the two generations AGREE; the probes pin the
    /// disagreement live-vs-live (the golden-sweep gate carries the counts).</para>
    /// </remarks>
    [TestFixture]
    public sealed class BitFieldUdivOracleTests
    {
        private const uint Field = 0x6100;              // memory field cell
        private const uint Dest = 0x6200;               // memory destination cell

        // ------------------------------------------------------------------
        // SHC machinery decode pins (the round-trip-proven listing words).
        // ------------------------------------------------------------------

        /// <summary>
        /// Decode spot checks: 001520B carries <c>D,SHC</c> (DSEL 1520B),
        /// 001530B too; 001531B is the BARE SHCFR modifier (raw ASEL 100B);
        /// 001521B/001532B/001535B carry SHCFR OR'ed onto a register select
        /// (ASEL 122B/120B/134B = SHCFR + AM#22/20/34); all three shift words
        /// issue EX,SHL (EXFUNC 12B) with EXACT.
        /// </summary>
        [Test]
        public void ShcMicroorders_DecodePins()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            // GETBF: 001520B `ALU,A-B-1 CRY,ONE A,AM#5 B,AM#21 D,SHC`.
            Assert.That(cpu.Cache.Words[0x350].DSelect, Is.EqualTo(0x350), "001520B D,SHC");
            Assert.That(cpu.Cache.Words[0x350].BSelect, Is.EqualTo(0x100 + 0x11), "001520B B,AM#21");
            // PUTBF: 001530B `ALU,ADIR A,AM#21 D,SHC`.
            Assert.That(cpu.Cache.Words[0x358].DSelect, Is.EqualTo(0x350), "001530B D,SHC");
            // 001531B `SHCFR B,AM#32 EX,SHL` - bare SHCFR = raw ASEL 100B.
            Assert.That(cpu.Cache.Words[0x359].ASelect, Is.EqualTo(0x40), "001531B bare SHCFR");
            Assert.That(cpu.Cache.Words[0x359].ExAct, Is.EqualTo(1), "001531B EXACT");
            Assert.That(cpu.Cache.Words[0x359].ExFunc, Is.EqualTo(0x0A), "001531B EX,SHL");
            // 001521B ASEL=122B = SHCFR (bit 6) + A,AM#22.
            Assert.That(cpu.Cache.Words[0x351].ASelect, Is.EqualTo(0x52), "001521B SHCFR+AM#22");
            // 001535B ASEL=134B = SHCFR + A,AM#34.
            Assert.That(cpu.Cache.Words[0x35D].ASelect, Is.EqualTo(0x5C), "001535B SHCFR+AM#34");
        }

        // ------------------------------------------------------------------
        // GETBF - differential oracle (agreement shapes; see the remarks).
        // ------------------------------------------------------------------

        /// <summary>
        /// GETBF vs the functional CpuND500 on the shapes where the classic
        /// and B30 flag rules AGREE: BY/H fields whose top bit is 0, W fields
        /// with the flags seeded to the classic outcome (the functional W
        /// getbf leaves them unchanged), a memory field, a zero field (Z) and
        /// an INVALID field (position+size &gt; width - both generations
        /// deliver 0 with Z; the classic also raises the S1 bit-20B trap
        /// condition, outside the compared set).
        /// </summary>
        [Test]
        public void Oracle_Getbf()
        {
            var tally = new OracleRunner.Tally("getbf");

            // W1 getbf W2, $4, $8: field = bits 4-11 of X#1 = 0xAB (top bit 1
            // -> classic S=1); seed S=1 so the functional's unchanged flags
            // match. 0xFDE8 = W1 GETBF; operands D1 (reg W2), constants.
            {
                OracleState seed = new OracleState { Sgn = 1 };
                seed.X[1] = 0x00000AB0;
                byte[] code = { 0xFD, 0xE8, 0xD1, 0x04, 0x08 };
                tally.Count("W getbf reg 4/8 (S pre-seeded)", OracleRunner.RunBoth(code, seed));
            }
            // W2 getbf W3, $10B, $4: field = bits 8-11 = 0x5 (top bit 0).
            {
                OracleState seed = new OracleState();
                seed.X[2] = 0x00000500;
                byte[] code = { 0xFD, 0xE9, 0xD2, 0x08, 0x04 };
                tally.Count("W getbf reg 8/4", OracleRunner.RunBoth(code, seed));
            }
            // W1 getbf mem, $0, $37B: a 31-bit field from a MEMORY operand.
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFD, 0xE8, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x00, 0x1F };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x12345678) };
                tally.Count("W getbf mem 0/31", OracleRunner.RunBoth(code, seed, memSeed));
            }
            // W3 getbf W3, $8, $8 of 0: zero field -> Z (seed Z=1 for the
            // functional's unchanged-W rule).
            {
                OracleState seed = new OracleState { Zro = 1 };
                seed.X[2] = 0;
                byte[] code = { 0xFD, 0xEA, 0xD2, 0x08, 0x08 };
                tally.Count("W getbf zero (Z)", OracleRunner.RunBoth(code, seed));
            }
            // BY1 getbf BY2, $1, $3: byte field 0b010 (top bit 0 - the B30
            // S=0 and the classic field-top-bit agree).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x25;                       // bits 1-3 = 0b010
                byte[] code = { 0xFD, 0xE0, 0xD1, 0x01, 0x03 };
                tally.Count("BY getbf 1/3", OracleRunner.RunBoth(code, seed));
            }
            // H2 getbf mem:H, $2, $6, top bit 0.
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFD, 0xE5, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x02, 0x06 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 2, 0x0648) };
                tally.Count("H getbf mem 2/6", OracleRunner.RunBoth(code, seed, memSeed));
            }
            // BY1 getbf BY2, $6, $4: INVALID (6+4 > 8) - both deliver 0 with
            // Z=1, S=0 (the classic 001516B FZRO ST,SAVA unwind; its S1
            // bit-20B trap condition is outside the compared flags).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0xFF;
                byte[] code = { 0xFD, 0xE0, 0xD1, 0x06, 0x04 };
                tally.Count("BY getbf invalid (0,Z)", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The classic-vs-B30 GETBF flag split, pinned live-vs-live: a BY
        /// field whose top bit is 1 makes the classic set S (the manual's
        /// "field's leftmost bit" via sub 001550B) while the functional/B30
        /// model forces S=0 (zero-extended-field bit 31). The VALUE matches.
        /// Functional-CPU behavior NOT changed (microcode is the authority for
        /// this engine; the functional is B30-adjudicated for ITS microcode).
        /// </summary>
        [Test]
        public void Getbf_SFlag_KnownGenerationSplit_Probe()
        {
            OracleState seed = new OracleState();
            seed.X[1] = 0xF0;                           // BY field $4,$4 = 0xF - top bit 1
            byte[] code = { 0xFD, 0xE0, 0xD1, 0x04, 0x04 };
            var r = OracleRunner.RunBoth(code, seed);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "the generations must disagree on S here - if this MATCHES, the functional model changed; re-adjudicate");
            Assert.That(r.Micro!.X[0], Is.EqualTo(0xFu), "field value (both sides)");
            Assert.That(r.Functional!.X[0], Is.EqualTo(0xFu), "field value (functional)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "classic S = the field's top bit (manual rule)");
            Assert.That(r.Functional.Sgn, Is.EqualTo(0), "functional/B30 S = 0 for BY/H");
        }

        // ------------------------------------------------------------------
        // PUTBF - differential oracle.
        // ------------------------------------------------------------------

        /// <summary>
        /// PUTBF agreement shapes: memory-field RMW (the merged value is the
        /// byte-fact), a full-top field (position+size = 32, where the classic
        /// merged-bit-31 S and the B30 positioned-bit-31 S coincide), a
        /// register-mode field, and the Z case (inserted field zero).
        /// </summary>
        [Test]
        public void Oracle_Putbf()
        {
            var tally = new OracleRunner.Tally("putbf");

            // W1 putbf mem, $30B, $10B: insert W1's low 8 bits at 24-31
            // (pos+size = 32: S = merged/positioned bit 31, both rules).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0xA5;
                byte[] code = { 0xFD, 0xF4, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x18, 0x08 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x12345678) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("W putbf mem 24/8 (S=bit31)",
                    OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // W2 putbf mem, $0, $14B: low 12 bits, positioned bit 31 = 0 and
            // merged bit 11 = 0 (value 0x123 - bit 11 clear) - S agrees at 0.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x123;
                byte[] code = { 0xFD, 0xF5, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x00, 0x0C };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0xFFFFFFFF) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 4, 0) };
                tally.Count("W putbf mem 0/12",
                    OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // BY1 putbf BY2(reg), $0, $4 of 0x5: register-mode field - the
            // 001536B write redirects to X#1; merged bit 3 = 0.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x5;
                seed.X[1] = 0xF8;
                byte[] code = { 0xFD, 0xEC, 0xD1, 0x00, 0x04 };
                tally.Count("BY putbf reg 0/4", OracleRunner.RunBoth(code, seed));
            }
            // H3 putbf mem:H, $4, $4 of 0 -> Z=1 (inserted field zero; merged
            // bit 7 = 0 keeps S agreeing).
            {
                OracleState seed = new OracleState();
                seed.X[2] = 0x10;                       // low 4 bits = 0
                byte[] code = { 0xFD, 0xF2, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x04, 0x04 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 2, 0x0F3F) };
                var memCheck = new[] { new OracleRunner.MemCell(Field, 2, 0) };
                tally.Count("H putbf zero field (Z)",
                    OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The PUTBF INVALID-field split, pinned live-vs-live: for
        /// position+size &gt; width the classic microcode leaves the field
        /// UNTOUCHED, delivers Rn's value to the status tail and sets the S1
        /// bit-20B trap condition (the 001525B/001526B unwind - no trap
        /// unless enabled); the functional raises a hard IOV trap and writes
        /// nothing. Also covers the S-flag split (classic S = merged bit
        /// position+size-1 vs B30 positioned bit 31).
        /// </summary>
        [Test]
        public void Putbf_Invalid_KnownGenerationSplit_Probe()
        {
            // BY putbf $6,$4 - invalid (6+4 > 8). Micro-only: the functional
            // side hard-traps (RunBoth's functional runner would surface the
            // trap as a diverge with no memory write - the interesting pin is
            // the CLASSIC behavior itself).
            OracleState seed = new OracleState();
            seed.X[0] = 0xFF;
            byte[] code = { 0xFD, 0xEC, 0xC4, 0x00, 0x00, 0x61, 0x00, 0x06, 0x04 };
            var memSeed = new[] { new OracleRunner.MemCell(Field, 1, 0x33) };
            var memCheck = new[] { new OracleRunner.MemCell(Field, 1, 0) };
            uint s1 = 0;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck,
                out uint[] memVals, microInspect: c => s1 = c.Regs.S1);
            Assert.That(memVals[0], Is.EqualTo(0x33u), "invalid PUTBF leaves the field untouched");
            Assert.That((s1 >> 16) & 1, Is.EqualTo(1u),
                "the classic unwind sets the S1 bit-20B (16) invalid-bit-field trap condition (005224B)");
            Assert.That(final.Zro, Is.EqualTo(0), "status tail ran on Rn's value (0xFF != 0)");
        }

        // ------------------------------------------------------------------
        // UDIV - differential oracle + the classic DZ pin.
        // ------------------------------------------------------------------

        /// <summary>
        /// UDIV vs the functional CpuND500 (Udiv.cs - ch.11.16: c := a / b
        /// UNSIGNED, remainder -&gt; Rn): register and memory destinations,
        /// quotients above 2^31 (the unsigned range the EX,UCTF DOUBLE
        /// converts exist for), dividend &lt; divisor, dividend 0.
        /// </summary>
        [Test]
        public void Oracle_Udiv()
        {
            var tally = new OracleRunner.Tally("udiv");

            // W1 udiv W2, W3, W2: 100 / 7 -> W2 = 14, W1 = remainder 2.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 100;
                seed.X[2] = 7;
                byte[] code = { 0xFE, 0x48, 0xD1, 0xD2, 0xD1 };
                tally.Count("udiv 100/7", OracleRunner.RunBoth(code, seed));
            }
            // W2 udiv W1, W3, W4: 0xFFFFFFFF / 1 - the full unsigned range
            // (a signed-saturating truncate delivered 0x7FFFFFFF here).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0xFFFFFFFF;
                seed.X[2] = 1;
                byte[] code = { 0xFE, 0x49, 0xD0, 0xD2, 0xD3 };
                tally.Count("udiv max/1", OracleRunner.RunBoth(code, seed));
            }
            // W1 udiv W2, W3, W2: 0x80000010 / 2 (unsigned - a signed divide
            // would see a negative dividend).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x80000010;
                seed.X[2] = 2;
                byte[] code = { 0xFE, 0x48, 0xD1, 0xD2, 0xD1 };
                tally.Count("udiv 0x80000010/2", OracleRunner.RunBoth(code, seed));
            }
            // W3 udiv mem, $5, mem-dest: memory dividend, constant divisor,
            // MEMORY destination (the 001416B plain write at AA,EA2).
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFE, 0x4A,
                    0xC4, 0x00, 0x00, 0x61, 0x00,       // op1: [0x6100]
                    0x05,                               // op2: constant 5
                    0xC4, 0x00, 0x00, 0x62, 0x00 };     // op3: [0x6200]
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 12345) };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("udiv mem/5->mem", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // W4 udiv W1, W2, W3: dividend < divisor -> quotient 0 (Z),
            // remainder = dividend.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 3;
                seed.X[1] = 10;
                byte[] code = { 0xFE, 0x4B, 0xD0, 0xD1, 0xD2 };
                tally.Count("udiv 3/10 (Z)", OracleRunner.RunBoth(code, seed));
            }
            // W1 udiv W2, W3, W4: dividend 0 - the 001405B/001406B fast arm.
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0;
                seed.X[2] = 9;
                byte[] code = { 0xFE, 0x48, 0xD1, 0xD2, 0xD3 };
                tally.Count("udiv 0/9", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The classic UDIV divide-by-zero arm, pinned micro-only (the
        /// functional hard-traps instead - a generation split like the DIV3
        /// clamp): quotient := ALL ONES (001407B ALU,FONE), remainder := 0
        /// (001410B FZRO), the S1 bit-14B (12) divide-by-zero trap condition
        /// via 005221B, no trap taken (TE = 0).
        /// </summary>
        [Test]
        public void Udiv_DivideByZero_ClassicClamp_Pin()
        {
            OracleState seed = new OracleState();
            seed.X[1] = 1234;
            seed.X[2] = 0;
            byte[] code = { 0xFE, 0x48, 0xD1, 0xD2, 0xD3 };    // W1 udiv W2, W3, W4
            uint s1 = 0;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, null, null,
                out _, microInspect: c => s1 = c.Regs.S1);
            Assert.That(final.X[3], Is.EqualTo(0xFFFFFFFFu), "DZ quotient = all ones (001407B FONE)");
            Assert.That(final.X[0], Is.EqualTo(0u), "DZ remainder = 0 (001410B FZRO)");
            Assert.That((s1 >> 12) & 1, Is.EqualTo(1u), "S1 bit 14B = the DZ trap condition (005221B)");
        }

        // ------------------------------------------------------------------
        // DIV3 - the 000120B-000122B three-operand SIGNED divide family
        // (the entries the milestone-12 note mislabeled UDIV).
        // ------------------------------------------------------------------

        /// <summary>
        /// DIV3 vs the functional CpuND500 (Div3.cs - ch.11.8: c := a / b
        /// SIGNED, no remainder): BY/H/W widths, negative operands, memory
        /// destination, Z.
        /// </summary>
        [Test]
        public void Oracle_Div3()
        {
            var tally = new OracleRunner.Tally("div3");

            // W div3 W1, W2, W3: 1000 / -8 = -125.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 1000;
                seed.X[1] = unchecked((uint)-8);
                byte[] code = { 0xFC, 0x78, 0xD0, 0xD1, 0xD2 };
                tally.Count("W div3 1000/-8", OracleRunner.RunBoth(code, seed));
            }
            // W div3 mem, $3, mem-dest.
            {
                OracleState seed = new OracleState();
                byte[] code = { 0xFC, 0x78,
                    0xC4, 0x00, 0x00, 0x61, 0x00,
                    0x03,
                    0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x00300021) };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("W div3 mem/3->mem", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // BY div3 BY1, BY2, BY3: -100 / 7 = -14 (byte).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x9C;                       // -100 as a byte
                seed.X[1] = 7;
                byte[] code = { 0xFC, 0x76, 0xD0, 0xD1, 0xD2 };
                tally.Count("BY div3 -100/7", OracleRunner.RunBoth(code, seed));
            }
            // H div3 H1, H2, H3: 30000 / 3.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 30000;
                seed.X[1] = 3;
                byte[] code = { 0xFC, 0x77, 0xD0, 0xD1, 0xD2 };
                tally.Count("H div3 30000/3", OracleRunner.RunBoth(code, seed));
            }
            // W div3: 5 / 9 = 0 (Z).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 5;
                seed.X[1] = 9;
                byte[] code = { 0xFC, 0x78, 0xD0, 0xD1, 0xD2 };
                tally.Count("W div3 5/9 (Z)", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        // ------------------------------------------------------------------
        // Milestone 14 - ADD3/SUB3/MUL3 (entries 000107B-000117B, the
        // {int-ORT, F, D} triples before DIV3) and MULAD (000256B/000257B) -
        // the instructions fn 5's sub 1000110007 anchors (`w sub3` = 176156B,
        // `w2 mulad` = 251B). Differential oracle vs the functional CpuND500.
        // ------------------------------------------------------------------

        /// <summary>ADD3/SUB3/MUL3 + MULAD vs the functional CpuND500.</summary>
        [Test]
        public void Oracle_Add3Sub3Mul3_Mulad()
        {
            var tally = new OracleRunner.Tally("3op-arith");

            // W add3 W1, W2, W3: 1000 + 8 (a NON-carry pair - the unsigned
            // bit-31 carry of e.g. 1000 + (-8) is a KNOWN functional-CPU
            // discrepancy, same family as the milestone-12 ADD2 carry probe;
            // pinned separately below).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 1000;
                seed.X[1] = 8;
                byte[] code = { 0xFC, 0x69, 0xD0, 0xD1, 0xD2 };
                tally.Count("W add3 1000+8", OracleRunner.RunBoth(code, seed));
            }
            // W sub3 mem, reg, mem-dest - the fn-5 shape (1000110101
            // `w sub3 r.10,r.4,b.34`).
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x1111;
                byte[] code = { 0xFC, 0x6E,
                    0xC4, 0x00, 0x00, 0x61, 0x00,
                    0xD0,
                    0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, 0x00030000) };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("W sub3 mem-reg->mem", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // H mul3 H1, H2, H3.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 123;
                seed.X[1] = 45;
                byte[] code = { 0xFC, 0x72, 0xD0, 0xD1, 0xD2 };
                tally.Count("H mul3 123*45", OracleRunner.RunBoth(code, seed));
            }
            // F sub3 A1, A2, A3: 100.0 - 8.5.
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(100.0);
                seed.A[1] = F(8.5);
                byte[] code = { 0xFC, 0x6F, 0xD0, 0xD1, 0xD2 };
                tally.Count("F sub3 100-8.5", OracleRunner.RunBoth(code, seed));
            }
            // W2 mulad $4, W1: W2 := W2*4 + W1 - the fn-5 anchor shape
            // (1000110110 `w2 mulad $4,r.0`, opcode 251B).
            {
                OracleState seed = new OracleState();
                seed.X[1] = 0x123;
                seed.X[0] = 7;
                byte[] code = { 0xA9, 0x04, 0xD0 };
                tally.Count("W2 mulad *4+W1", OracleRunner.RunBoth(code, seed));
            }
            // BY1 mulad with byte wrap.
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x21;
                seed.X[1] = 5;
                byte[] code = { 0xFC, 0xE8, 0x07, 0xD1 };
                tally.Count("BY1 mulad *7+W2", OracleRunner.RunBoth(code, seed));
            }
            // F1 mulad A2, A3: A1 := A1*A2 + A3.
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(2.5);
                seed.A[1] = F(4.0);
                seed.A[2] = F(1.25);
                byte[] code = { 0xFC, 0xF0, 0xD1, 0xD2 };
                tally.Count("F1 mulad", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The ADD3 carry edge, micro-only (the SAME functional-CPU
        /// discrepancy the milestone-12 ADD2 probe pinned): the 001151B
        /// `ALU,A+B` + the 001076B store run through the 74181's UNSIGNED
        /// bit-31 carry (1000 + 0xFFFFFFF8 carries), while the functional
        /// Add3.cs widens SIGNED and reports C = 0. Functional NOT edited -
        /// the microcode is the authority.
        /// </summary>
        [Test]
        public void Add3_CarryOut_KnownFunctionalCpuDiscrepancy()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 1000;
            seed.X[1] = unchecked((uint)-8);
            byte[] code = { 0xFC, 0x69, 0xD0, 0xD1, 0xD2 };    // W add3 W1, W2, W3
            OracleState final = OracleRunner.RunMicroOnly(code, seed, null, null, out _);
            Assert.That(final.X[2], Is.EqualTo(992u), "1000 + (-8) = 992");
            Assert.That(final.Cry, Is.EqualTo(1u), "the 74181's UNSIGNED bit-31 carry (functional says 0 - discrepancy pinned)");
        }

        /// <summary>D ADD3/SUB3/MUL3 - the host-math axis (same reason as D
        /// DIV3: the functional D drops 2 mantissa bits by design).</summary>
        [Test]
        public void Add3Sub3Mul3_Double_HostMath()
        {
            CheckD3Op(0x6B, 41.25, -2.125, 41.25 + -2.125);     // D add3
            CheckD3Op(0x70, 41.25, -2.125, 41.25 - -2.125);     // D sub3
            CheckD3Op(0x75, 12.5, -3.0, 12.5 * -3.0);           // D mul3
        }

        private static void CheckD3Op(byte op2, double a, double b, double truth)
        {
            Float500.PairFromDouble(a, out uint am, out uint al, out _, out _);
            Float500.PairFromDouble(b, out uint bm, out uint bl, out _, out _);
            byte[] code = { 0xFC, op2,
                0xC4, 0x00, 0x00, 0x61, 0x00,
                0xC4, 0x00, 0x00, 0x61, 0x10,
                0xC4, 0x00, 0x00, 0x62, 0x00 };
            var memSeed = new[]
            {
                new OracleRunner.MemCell(Field, 4, am),  new OracleRunner.MemCell(Field + 4, 4, al),
                new OracleRunner.MemCell(0x6110, 4, bm), new OracleRunner.MemCell(0x6114, 4, bl),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Dest, 4, 0), new OracleRunner.MemCell(Dest + 4, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, new OracleState(), memSeed, memCheck, out uint[] vals);
            double got = Float500.PairToDouble(vals[0], vals[1]);
            Assert.That(Math.Abs(got - truth) / Math.Abs(truth), Is.LessThan(1e-13),
                $"D 3-op 0x{op2:X2}: truth {truth}, got {got}");
        }

        // ------------------------------------------------------------------
        // Milestone 14 - the F/D halves of the DIV3 family (176171B/176172B
        // -> entries 000123B/000124B, bodies 001272B/001322B; the deferred
        // rest of the milestone-13 carve). F oracles vs the functional
        // CpuND500 (Div3.cs's host-IEEE path); D is HOST-MATH ONLY - the
        // functional CPU drops 2 mantissa bits by design on D and is not a
        // valid oracle there (survey §1.6).
        // ------------------------------------------------------------------

        private static uint F(double v) => Float500.FromDouble(v, out _, out _);

        /// <summary>
        /// F DIV3 vs the functional CpuND500: register and memory forms, the
        /// zero-dividend arm (001274B latched-MZRO -> 001275B FZRO store).
        /// </summary>
        [Test]
        public void Oracle_Div3_Float()
        {
            var tally = new OracleRunner.Tally("div3-f");

            // F div3 A1, A2, A3: 100.0 / 8.0 = 12.5.
            {
                OracleState seed = new OracleState();
                seed.A[0] = F(100.0);
                seed.A[1] = F(8.0);
                byte[] code = { 0xFC, 0x79, 0xD0, 0xD1, 0xD2 };
                tally.Count("F div3 100/8", OracleRunner.RunBoth(code, seed));
            }
            // F div3 mem, A2, mem-dest: -37.5 / 2.5 = -15.0 (the 001110B
            // collect's plain PASSAA AA,EA1 write redirected to operand 3).
            {
                OracleState seed = new OracleState();
                seed.A[1] = F(2.5);
                byte[] code = { 0xFC, 0x79,
                    0xC4, 0x00, 0x00, 0x61, 0x00,
                    0xD1,
                    0xC4, 0x00, 0x00, 0x62, 0x00 };
                var memSeed = new[] { new OracleRunner.MemCell(Field, 4, F(-37.5)) };
                var memCheck = new[] { new OracleRunner.MemCell(Dest, 4, 0) };
                tally.Count("F div3 mem/2.5->mem", OracleRunner.RunBoth(code, seed, memSeed, memCheck));
            }
            // F div3 0.0 / 9.0 = 0.0 (the zero-dividend arm).
            {
                OracleState seed = new OracleState();
                seed.A[0] = 0;
                seed.A[1] = F(9.0);
                byte[] code = { 0xFC, 0x79, 0xD0, 0xD1, 0xD2 };
                tally.Count("F div3 0/9 (Z)", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// F DIV3 divide-by-zero, pinned MICRO-ONLY (the 001276B arm - a
        /// generation split candidate like the UDIV clamp): dest := the
        /// SIGNED MAX pattern via the C,ALU F,ORCA overlay (~BM#37 | dividend
        /// = 0x7FFFFFFF for a positive dividend, 0xFFFFFFFF negative), S1
        /// bit 14B via 005221B.
        /// </summary>
        [Test]
        public void Div3_Float_DivideByZero_ClassicClamp_Pin()
        {
            OracleState seed = new OracleState();
            seed.A[0] = F(5.0);
            seed.A[1] = 0;                                      // divisor 0.0
            byte[] code = { 0xFC, 0x79, 0xD0, 0xD1, 0xD2 };
            uint s1 = 0;
            OracleState final = OracleRunner.RunMicroOnly(code, seed, null, null,
                out _, microInspect: c => s1 = c.Regs.S1);
            Assert.That(final.A[2], Is.EqualTo(0x7FFFFFFFu), "DZ dest = signed max (001276B ORCA arm)");
            Assert.That((s1 >> 12) & 1, Is.EqualTo(1u), "S1 bit 14B = the DZ trap condition (005221B)");
        }

        /// <summary>
        /// D DIV3 - the HOST-MATH axis (memory operands; entry 000124B's
        /// two-step op1 delivery, the 001323B MV,DTOXBL op2-least staging,
        /// the 001106B/001107B most/least collect through BSEL 704B).
        /// </summary>
        [Test]
        public void Div3_Double_HostMath()
        {
            CheckDDiv3(123.456, -0.875);
            CheckDDiv3(1.0, 3.0);
            CheckDDiv3(-2.5e10, 1.25e-3);
            CheckDDiv3(0.0, 9.0);                               // zero-dividend arm 001331B/001332B
        }

        private static void CheckDDiv3(double a, double b)
        {
            Float500.PairFromDouble(a, out uint am, out uint al, out _, out _);
            Float500.PairFromDouble(b, out uint bm, out uint bl, out _, out _);
            byte[] code = { 0xFC, 0x7A,
                0xC4, 0x00, 0x00, 0x61, 0x00,                   // op1 = [0x6100] (D pair)
                0xC4, 0x00, 0x00, 0x61, 0x10,                   // op2 = [0x6110] (D pair)
                0xC4, 0x00, 0x00, 0x62, 0x00 };                 // op3 = [0x6200] (D dest)
            var memSeed = new[]
            {
                new OracleRunner.MemCell(Field, 4, am),  new OracleRunner.MemCell(Field + 4, 4, al),
                new OracleRunner.MemCell(0x6110, 4, bm), new OracleRunner.MemCell(0x6114, 4, bl),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Dest, 4, 0), new OracleRunner.MemCell(Dest + 4, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, new OracleState(), memSeed, memCheck, out uint[] vals);
            double got = Float500.PairToDouble(vals[0], vals[1]);
            double truth = a / b;
            if (truth == 0.0)
            {
                Assert.That(got, Is.EqualTo(0.0), $"D div3 {a}/{b}: exact zero");
            }
            else
            {
                Assert.That(Math.Abs(got - truth) / Math.Abs(truth), Is.LessThan(1e-13),
                    $"D div3 {a}/{b}: host-math truth {truth}, got {got}");
            }
        }

        /// <summary>
        /// D DIV3 divide-by-zero, pinned micro-only: dest pair := the signed
        /// max D pattern (001333B ORCA most + 001334B FONE least), S1 bit 14B.
        /// </summary>
        [Test]
        public void Div3_Double_DivideByZero_ClassicClamp_Pin()
        {
            Float500.PairFromDouble(7.25, out uint am, out uint al, out _, out _);
            byte[] code = { 0xFC, 0x7A,
                0xC4, 0x00, 0x00, 0x61, 0x00,
                0xC4, 0x00, 0x00, 0x61, 0x10,                   // op2 pair = 0.0 (unseeded zeros)
                0xC4, 0x00, 0x00, 0x62, 0x00 };
            var memSeed = new[]
            {
                new OracleRunner.MemCell(Field, 4, am), new OracleRunner.MemCell(Field + 4, 4, al),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(Dest, 4, 0), new OracleRunner.MemCell(Dest + 4, 4, 0),
            };
            uint s1 = 0;
            OracleRunner.RunMicroOnly(code, new OracleState(), memSeed, memCheck, out uint[] vals,
                microInspect: c => s1 = c.Regs.S1);
            Assert.That(vals[0], Is.EqualTo(0x7FFFFFFFu), "DZ dest MOST = signed max (001333B ORCA)");
            Assert.That(vals[1], Is.EqualTo(0xFFFFFFFFu), "DZ dest LEAST = all ones (001334B FONE)");
            Assert.That((s1 >> 12) & 1, Is.EqualTo(1u), "S1 bit 14B = the DZ trap condition (005221B)");
        }
    }
}
