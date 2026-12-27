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
    /// Packed-decimal block (ND-05.009.4 chapter 17, entries 001022B-001040B) and
    /// PSUM (§11.20, entries 000261B-000263B) - the families the 2026-09-04
    /// opcode-map fill added and the golden sweep then reported as diverging.
    /// Adjudicated in <c>docs\opcode-map-fill\ADJ-A3-PACKED-2026-09-04.md</c>;
    /// all eleven files came out VERDICT 3, the functional golden is wrong.
    /// </summary>
    /// <remarks>
    /// <para><b>The packed families never execute on this corpus, and they should
    /// not.</b> ND-05.009.4 p.339 puts the BCD/ASCII descriptor's FIELD WIDTH in
    /// bits 15-0 (range 0..31) and the scaling factor in bits 23-16.
    /// <c>StringDescriptor.cs:80-85</c> reads FW from bits 17-13 and SC from
    /// bits 23-18, and the corpus generator seeds to match
    /// (<c>TestND500_GenerateComprehensiveTests.cs:1922</c>, <c>fieldWidth &lt;&lt; 13</c>).
    /// Under the REAL layout every packed vector carries FW = 0, and p.340 EMPTY
    /// OPERANDS makes that a descriptor-range condition: "The address is not
    /// checked; no addressing traps will occur from the address part of the
    /// descriptor."</para>
    /// <para>The microcode tests it in the entry word itself - 001022B
    /// <c>ALU,AND A,XD,SARG SARG=000037 B,DATA ... SET COND,MZRO</c>, i.e. the low
    /// five bits of the descriptor word the DATA latch holds - and 007170B branches
    /// on it into the operand-count-matched prefetch flush 007442B/007443B/007444B,
    /// the plain <c>ST,SAVA</c> over <c>BM#0 + 1</c> at 007445B, and the K:=1 exit
    /// at 007454B. Z=C=S=O=0, nothing written, no address resolved.</para>
    /// <para><b>What the sweep numbers do and do not say.</b> For all eleven files
    /// <c>match</c> equals exactly the number of vectors whose golden <c>st</c> is
    /// 0, and <c>unsupported</c> is 0 - so the engine sets no flag and throws
    /// nothing. That proves only that it never reached <c>ST,SAVB</c> (007437B, and
    /// 007212B for PCOMP - STSAVA=1 with STCTL=3, the only words in this block that
    /// throw today). It does NOT prove it stayed out of the body: decoding the raw
    /// words shows every <c>BCD? EX,*</c> word is a silent no-op (EXACT=1,
    /// EXUNIT=2, XRES=0, so no macro destination consumes the unmodeled result),
    /// and the field writers' <c>B,XRESM</c> + <c>MEM,WR4</c> at 007421B has
    /// ORMEM=0, which slips past the XRES macro-destination guard and writes zeros
    /// silently. There are three no-throw exits (007445B and 007452B, both plain
    /// ST,SAVA over <c>ALU,A+1 A,BM#0</c>, both funnelling to 007454B -&gt; 000266B
    /// PRF,EOP) and every one of them leaves Z=C=S=O=0. See ADJ-A3 §1.2.</para>
    /// <para><b>Engine gap A.</b> The entry word takes FW from <c>B,DATA</c> =
    /// <c>Regs.MemData</c> (CpuND500UC.cs:116 and :4061), but 001022B has ORMEM=0,
    /// MEMRQ=0 and no OR bus at all, and <c>OperandShape.GeneralOperand</c> only
    /// decodes the operand specifier - nothing loads the descriptor word into that
    /// latch. So the engine's FW extract reads a stale value.
    /// <see cref="Padd_DataLatchDiscriminator_DescriptorNeverReachesTheEntryWord"/>
    /// measures it.</para>
    /// <para>PSUB/PSUBR "matching" 360 of 360 is the same non-execution: their
    /// goldens all record st=0. It is not evidence that the packed path works.</para>
    /// </remarks>
    [TestFixture]
    public sealed class PackedDecimalAdjudicationTests
    {
        // ---- the corpus's own geometry (ARITHMETIC_padd.json, every vector) ----

        /// <summary>Local base B, as the packed vectors seed it.</summary>
        private const uint BaseB = 0x2000;              // 8192

        private const uint DescA = BaseB + 100;         // 8292 - operand 1 descriptor
        private const uint DescB = BaseB + 200;         // 8392 - operand 2 descriptor
        private const uint DescC = BaseB + 300;         // 8492 - destination descriptor
        private const uint DataA = BaseB + 400;         // 8592 - operand 1 digits
        private const uint DataB = BaseB + 500;         // 8692 - operand 2 digits
        private const uint DataC = BaseB + 600;         // 8792 - destination digits

        /// <summary>
        /// <c>PADD B.100, B.200, B.300</c> - the exact seven bytes every
        /// <c>ARITHMETIC_padd.json</c> vector carries. 0FEB0H = 177260B (§17.2;
        /// the manual's hex column prints "0FE80H", an OCR slip - the octal is the
        /// authority). Operands: 059H and 072H are the short B-relative form,
        /// displacement in the low six bits scaled by 4 (25*4 = 100, 50*4 = 200);
        /// 0C2H + 2 bytes is the B-relative word displacement (012CH = 300).
        /// </summary>
        private static readonly byte[] PaddProgram = { 0xFE, 0xB0, 0x59, 0x72, 0xC2, 0x01, 0x2C };

        /// <summary>
        /// <c>PCOMP I1, I2</c> = 0FEB3H (177263B, §17.5) with two register
        /// operands - the exact four bytes of every <c>COMPARE_pcomp.json</c>
        /// vector. Those vectors seed NO memory and leave B=0, so both descriptor
        /// words are zero: FW = 0 under any layout.
        /// </summary>
        private static readonly byte[] PcompProgram = { 0xFE, 0xB3, 0xD0, 0xD1 };

        /// <summary>
        /// The three descriptor pairs the CORPUS builds: word 0 = FieldWidth &lt;&lt; 13
        /// (the functional CPU's wrong bit positions), word 1 = the digit address.
        /// Digits: operand 1 = +1 (001CH), operand 2 = -1 (001DH), destination
        /// pre-set to 0000000CH (+0) so a write is visible.
        /// </summary>
        private static OracleRunner.MemCell[] CorpusDescriptors()
        {
            return new[]
            {
                new OracleRunner.MemCell(DescA,     4, 3u << 13),    // 00006000H
                new OracleRunner.MemCell(DescA + 4, 4, DataA),
                new OracleRunner.MemCell(DescB,     4, 3u << 13),
                new OracleRunner.MemCell(DescB + 4, 4, DataB),
                new OracleRunner.MemCell(DescC,     4, 6u << 13),    // 0000C000H
                new OracleRunner.MemCell(DescC + 4, 4, DataC),
                new OracleRunner.MemCell(DataA,     2, 0x001C),      // +1
                new OracleRunner.MemCell(DataB,     2, 0x001D),      // -1
                new OracleRunner.MemCell(DataC,     4, 0x0000000C),  // +0
            };
        }

        /// <summary>
        /// The same three operands with the descriptor built the way ND-05.009.4
        /// p.339 draws it: SGN bits 26-24, SC bits 23-16, FW bits 15-0.
        /// </summary>
        private static OracleRunner.MemCell[] ManualDescriptors()
        {
            return new[]
            {
                new OracleRunner.MemCell(DescA,     4, 3u),          // FW = 3 digits
                new OracleRunner.MemCell(DescA + 4, 4, DataA),
                new OracleRunner.MemCell(DescB,     4, 3u),
                new OracleRunner.MemCell(DescB + 4, 4, DataB),
                new OracleRunner.MemCell(DescC,     4, 6u),          // FW = 6 digits
                new OracleRunner.MemCell(DescC + 4, 4, DataC),
                new OracleRunner.MemCell(DataA,     2, 0x001C),
                new OracleRunner.MemCell(DataB,     2, 0x001D),
                new OracleRunner.MemCell(DataC,     4, 0x0000000C),
            };
        }

        // ---------------------------------------------------------------------
        // 1. The packed families: the corpus descriptors are empty operands
        // ---------------------------------------------------------------------

        /// <summary>
        /// The discriminator for all 2,160 PADD/PADDR/PSUB/PSUBR/PMPY/PMPYR
        /// vectors. Their descriptors say FW=3 in bits 17-13, which is FW=0 in the
        /// real layout, so the manual's EMPTY OPERANDS rule applies: descriptor
        /// range, address not checked, nothing stored. The golden for this exact
        /// vector records st=32 (Z=1) from a BCD sum of +1 and -1 that the machine
        /// never performs.
        /// </summary>
        [Test]
        public void Padd_CorpusDescriptor_FieldWidthZero_AbortsWithoutFlagsOrWrite()
        {
            OracleState seed = new OracleState { B = BaseB };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(DataC, 4, 0),      // destination digits
            };

            OracleState final = OracleRunner.RunMicroOnly(
                PaddProgram, seed, CorpusDescriptors(), check, out uint[] vals);

            Assert.Multiple(() =>
            {
                Assert.That(vals[0], Is.EqualTo(0x0000000Cu),
                    "descriptor range (p.340 EMPTY OPERANDS): the destination field is NOT written");
                Assert.That(final.Zro, Is.EqualTo(0),
                    "the 007445B ST,SAVA is over BM#0+1, so Z=0 - the golden's Z=1 is a sum that never ran");
                Assert.That(final.Sgn, Is.EqualTo(0), "S=0 on the abort arm");
                Assert.That(final.Cry, Is.EqualTo(0), "C=0 on the abort arm");
                Assert.That(final.Ovfl, Is.EqualTo(0), "O=0 on the abort arm");
                Assert.That(final.P, Is.EqualTo(OracleRunner.Program + 7),
                    "007442B-007444B flush the remaining operand prefetches; P still lands after 7 bytes");
            });
        }

        /// <summary>
        /// PCOMP's 10 vectors seed no memory at all, so both descriptor words are
        /// zero - FW=0 under ANY reading. The golden records st = 2080 = Z (bit 5)
        /// + IVO (bit 11). p.341 makes IVO "a code representing anything other
        /// than a digit encountered in a digit position"; a zero-width field has
        /// no digit positions, and p.340 checks the width first. Entry 001030B ->
        /// 007201B takes the same abort, to 007443B (2 operands).
        /// </summary>
        [Test]
        public void Pcomp_EmptyDescriptors_DoesNotSetZeroOrCompare()
        {
            OracleState seed = new OracleState();       // B = 0, no memory, as the corpus

            OracleState final = OracleRunner.RunMicroOnly(
                PcompProgram, seed, null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.Zro, Is.EqualTo(0),
                    "zero-width descriptor: the comparison never happens, so Z is not set");
                Assert.That(final.Sgn, Is.EqualTo(0), "S=0");
                Assert.That(final.P, Is.EqualTo(OracleRunner.Program + 4), "P after 4 bytes");
            });
        }

        // ---- CS-ring capture: a measurement, not a prediction ----------------
        //
        // Run 1 of this file (2026-09-04) carried a test that PREDICTED a throw on a
        // manual-layout descriptor and got none. Decoding the raw words afterwards
        // showed why: 001022B reads FW from B,DATA = Regs.MemData, and nothing in
        // the packed rows ever loads the descriptor word into that latch (ADJ-A3
        // 1.2, engine gap A). The prediction was untested, not refuted. These two
        // replace it with the path itself, through CpuND500UC.CsRing()
        // (CpuND500UC.cs:485), which records unconditionally.

        /// <summary>Microword address from its octal spelling, the way the listing
        /// prints it - so the constants below can be read against the CFG dump.</summary>
        private static ushort Oct(string octal) => Convert.ToUInt16(octal, 8);

        /// <summary>
        /// Runs PADD and returns the microword addresses it visited.
        /// </summary>
        private static ushort[] PaddRing(OracleRunner.MemCell[] memSeed)
        {
            ushort[] ring = Array.Empty<ushort>();
            OracleState seed = new OracleState { B = BaseB };
            // A real field width sends this into the digit loop at 007354B/007355B
            // and, with the OTHER two descriptors still at width 0, that loop does
            // not terminate - so the run throws on the budget and microInspect,
            // which only runs after the loop, never fires. OracleRunner's message
            // carries the CS path, so take it from there: what this test needs is
            // WHICH ARM was taken, and the path answers that either way.
            try
            {
                OracleRunner.RunMicroOnly(PaddProgram, seed, memSeed, null, out _,
                    budgetOverride: 8192, microInspect: cpu => ring = cpu.CsRing());
            }
            catch (System.InvalidOperationException ex)
            {
                ring = ParseCsPath(ex.Message);
            }
            return ring;
        }

        /// <summary>
        /// Pulls the CS path out of OracleRunner's "did not retire" message, so a
        /// run that never terminates still tells us which arm it took.
        /// </summary>
        private static ushort[] ParseCsPath(string message)
        {
            const string Marker = "CS path: ";
            int at = message.IndexOf(Marker, System.StringComparison.Ordinal);
            if (at < 0)
            {
                return System.Array.Empty<ushort>();
            }
            string[] parts = message.Substring(at + Marker.Length)
                .Split(new char[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            System.Collections.Generic.List<ushort> path = new System.Collections.Generic.List<ushort>();
            for (int i = 0; i < parts.Length; i++)
            {
                try
                {
                    path.Add((ushort)System.Convert.ToInt32(parts[i], 8));
                }
                catch (System.Exception)
                {
                    break;                      // the path is the tail of the message
                }
            }
            return path.ToArray();
        }

        private static string FormatPath(ushort[] ring)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ring.Length; i++)
            {
                sb.Append(Convert.ToString(ring[i], 8)).Append(' ');
            }
            return sb.ToString();
        }

        /// <summary>
        /// THE DISCRIMINATOR, now asserting the FIX. Two runs of the same PADD
        /// differing only in descriptor word 0: field width 0 versus field width 31.
        /// They must take DIFFERENT arms.
        /// </summary>
        /// <remarks>
        /// <para>001022B extracts <c>DATA AND 37B</c> and 007170B branches on it: a
        /// zero field width jumps to the 3-operand abort flush 007442B (p.340,
        /// "A field width of zero will cause a descriptor-range trap condition"),
        /// a non-zero one falls through to the body at 007171B.</para>
        /// <para>This test used to assert the OPPOSITE - that both runs aborted -
        /// because the packed rows never loaded the descriptor and <c>B,DATA</c>
        /// read a stale <c>Regs.MemData</c>. It was written to fail the moment that
        /// changed, and on 2026-09-05 it did:
        /// <c>RowFlags.DescriptorToData</c> now performs the implicit descriptor
        /// fetch ND-05.009.4 p.340 describes. Keeping the old assertion would have
        /// pinned the bug back in.</para>
        /// </remarks>
        [Test]
        public void Padd_FieldWidth_SelectsTheBodyOrTheDescriptorRangeAbort()
        {
            OracleRunner.MemCell[] widthZero = CorpusDescriptors();
            widthZero[0] = new OracleRunner.MemCell(DescA, 4, 0u);          // FW = 0
            OracleRunner.MemCell[] widthMax = CorpusDescriptors();
            widthMax[0] = new OracleRunner.MemCell(DescA, 4, 0x1Fu);        // FW = 31

            ushort[] zeroRing = PaddRing(widthZero);
            ushort[] maxRing = PaddRing(widthMax);

            TestContext.Out.WriteLine("FW=0  CS path: " + FormatPath(zeroRing));
            TestContext.Out.WriteLine("FW=31 CS path: " + FormatPath(maxRing));

            Assert.Multiple(() =>
            {
                Assert.That(zeroRing, Does.Contain(Oct("1022")), "PADD must dispatch to entry 001022B");
                Assert.That(zeroRing, Does.Contain(Oct("7442")),
                    "field width 0 takes the descriptor-range abort 007442B (p.340 EMPTY OPERANDS)");
                Assert.That(maxRing, Does.Not.Contain(Oct("7442")),
                    "field width 31 must NOT abort - the descriptor now reaches the entry word, so "
                    + "001022B's AND 37B sees 31 and 007170B falls through to the body. If this fails, "
                    + "the implicit descriptor fetch (RowFlags.DescriptorToData) has stopped working.");
            });
        }

        /// <summary>
        /// Records which tail the corpus descriptors actually reach, so it stops
        /// being an inference. 007437B is the writer tail's <c>ST,SAVB</c>
        /// (STSAVA=1, STCTL=3) and is the only word in the block that throws today -
        /// its absence is exactly what the sweep's <c>unsupported = 0</c> proves,
        /// and no more. The path is printed either way.
        /// </summary>
        [Test]
        public void Padd_CorpusDescriptor_CsPathEndsOnAnErrorTail()
        {
            ushort[] ring = PaddRing(CorpusDescriptors());
            TestContext.Out.WriteLine("corpus-descriptor CS path: " + FormatPath(ring));

            Assert.Multiple(() =>
            {
                Assert.That(ring, Does.Contain(Oct("1022")), "PADD dispatches to entry 001022B");
                Assert.That(ring, Does.Not.Contain(Oct("7437")),
                    "007437B is ST,SAVB and would throw; the sweep's unsupported=0 says it is never reached");
                Assert.That(ring, Does.Contain(Oct("266")),
                    "every error tail funnels through 007454B to 000266B, which carries PRF,EOP");
            });
        }

        // ---------------------------------------------------------------------
        // 2. PSUM - carry comes from the DATA TYPE's most significant bit
        // ---------------------------------------------------------------------
        //
        // §11.20 data status: "carry from most significant bit -> C (integer)".
        // Microcode: 000261B -> 002143B `SINGLE XRES EX,MUL` (product), then
        // 002145B `ALU,A+B A,A#0 B,AM#20 ORA ORD ORT JMPMAP PRF,EOP ST,SAVA` - a
        // plain ST,SAVA over a TYPE-WIDTH add, so C is the carry out of bit 7 (BY),
        // 15 (H) or 31 (W). Psum.cs instead computes `intCarry = temp > 0xFF`
        // (0xFFFF / 0xFFFFFFFF) from an UNTRUNCATED signed intermediate, which
        // differs on exactly the 9 corpus vectors below.

        /// <summary><c>BY1 PSUM R1, R2</c> = 0FCF8H (176370B).</summary>
        private static readonly byte[] PsumBy1 = { 0xFC, 0xF8, 0xD0, 0xD1 };

        /// <summary><c>W1 PSUM R1, R2</c> = 0FD00H (176400B).</summary>
        private static readonly byte[] PsumW1 = { 0xFD, 0x00, 0xD0, 0xD1 };

        private static OracleState PsumSeed(uint r1, uint r2)
        {
            OracleState s = new OracleState();
            s.X[0] = r1;
            s.X[1] = r2;
            return s;
        }

        /// <summary>
        /// The control: a vector the sweep MATCHED. 10 + 10*1 = 20, no carry
        /// anywhere, so the two readings of C cannot be told apart here. If this
        /// fails, the divergence is not about carry at all.
        /// </summary>
        [Test]
        public void Psum_By_NoCarry_Control()
        {
            OracleState final = OracleRunner.RunMicroOnly(PsumBy1, PsumSeed(10, 1), null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.X[0], Is.EqualTo(20u), "R1 := R1 + R1*R2 = 10 + 10 = 20");
                Assert.That(final.Cry, Is.EqualTo(0), "0x0A + 0x0A carries nothing out of bit 7");
                Assert.That(final.Zro, Is.EqualTo(0));
                Assert.That(final.Sgn, Is.EqualTo(0));
            });
        }

        /// <summary>
        /// 10 + 10*(-1): the product's low byte is 0F6H and 0AH + 0F6H = 100H, so
        /// the carry out of bit 7 is 1. The golden records st=32 (Z only, C=0)
        /// because Psum.cs's wide intermediate is plain 0. Sweep line:
        /// <c>[ARITHMETIC_psum] BY1 psum r1, r2: C=0!=1</c>.
        /// </summary>
        [Test]
        public void Psum_By_WrapToZero_SetsCarryFromBit7()
        {
            OracleState final = OracleRunner.RunMicroOnly(PsumBy1, PsumSeed(10, 0xFF), null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.X[0], Is.EqualTo(0u), "10 + 10*(-1) = 0");
                Assert.That(final.Zro, Is.EqualTo(1), "result is zero");
                Assert.That(final.Cry, Is.EqualTo(1), "§11.20: carry from the most significant bit (bit 7)");
                Assert.That(final.Sgn, Is.EqualTo(0));
                Assert.That(final.Ovfl, Is.EqualTo(0));
            });
        }

        /// <summary>
        /// 10 + 10*85: the true sum 860 overflows a byte, but the byte-width add
        /// (0AH + 052H = 05CH) carries nothing. The golden records st=576 = O + C
        /// because <c>temp &gt; 0xFF</c>. Sweep line:
        /// <c>[ARITHMETIC_psum] BY1 psum r1, r2: C=1!=0</c>.
        /// </summary>
        [Test]
        public void Psum_By_ProductOverflow_DoesNotSetCarry()
        {
            OracleState final = OracleRunner.RunMicroOnly(PsumBy1, PsumSeed(10, 0x55555555), null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.X[0], Is.EqualTo(92u), "(10*85 + 10) mod 256 = 92");
                Assert.That(final.Cry, Is.EqualTo(0), "0x0A + 0x52 does not carry out of bit 7");
                Assert.That(final.Ovfl, Is.EqualTo(1), "the signed byte result does overflow");
                Assert.That(final.Zro, Is.EqualTo(0));
                Assert.That(final.Sgn, Is.EqualTo(0));
            });
        }

        /// <summary>
        /// The same shape one type up: 10 + 10*120, product low byte 0B0H,
        /// 0AH + 0B0H = 0BAH - negative as a byte, still no carry. Golden st=704 =
        /// O + S + C. Sweep line: <c>[ARITHMETIC_psum] BY1 psum r1, r2: C=1!=0</c>.
        /// </summary>
        [Test]
        public void Psum_By_ProductOverflowNegativeResult_DoesNotSetCarry()
        {
            OracleState final = OracleRunner.RunMicroOnly(PsumBy1, PsumSeed(10, 0x12345678), null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.X[0], Is.EqualTo(186u), "(10*120 + 10) mod 256 = 186");
                Assert.That(final.Cry, Is.EqualTo(0), "0x0A + 0xB0 does not carry out of bit 7");
                Assert.That(final.Sgn, Is.EqualTo(1), "0BAH is negative as a byte");
                Assert.That(final.Ovfl, Is.EqualTo(1));
            });
        }

        /// <summary>
        /// The W-type twin of <see cref="Psum_By_WrapToZero_SetsCarryFromBit7"/>:
        /// 100000 + 100000*(-1) = 0, and 0FFFE7960H + 000186A0H carries out of bit
        /// 31. Golden st=32 (C=0). NOTE: the W1 divergences were not among the four
        /// samples the sweep printed - the count (3 BY + 3 H + 3 W = the 9 reported)
        /// and the arithmetic say they are these, and this assertion follows the
        /// manual either way.
        /// </summary>
        [Test]
        public void Psum_W_WrapToZero_SetsCarryFromBit31()
        {
            OracleState final = OracleRunner.RunMicroOnly(PsumW1, PsumSeed(100000, 0xFFFFFFFF), null, null, out _);

            Assert.Multiple(() =>
            {
                Assert.That(final.X[0], Is.EqualTo(0u), "100000 + 100000*(-1) = 0");
                Assert.That(final.Zro, Is.EqualTo(1));
                Assert.That(final.Cry, Is.EqualTo(1), "§11.20: carry from bit 31");
                Assert.That(final.Sgn, Is.EqualTo(0));
            });
        }

        /// <summary>
        /// WHERE THE FIELD WIDTH LIVES - decoded from the corpus's own bytes, and it
        /// is not where ND-05.009.4 puts it. This is the root of all 864 packed
        /// divergences, so it is pinned as arithmetic rather than left as prose.
        /// </summary>
        /// <remarks>
        /// <para>ND-05.009.4 p.339 gives the descriptor as two words: word 0 is
        /// SGN (bits 31-24), SC (23-16) and <b>FW (15-0)</b>, and word 1 is the
        /// address. p.340 bounds FW to "range 0 through 31" and says a field width
        /// of zero causes a descriptor-range trap. The microcode agrees with the
        /// manual: 001022B is <c>ALU,AND A,XD,SARG SARG=000037 B,DATA</c> - it takes
        /// the LOW FIVE BITS of the descriptor word.</para>
        /// <para>The corpus's word 0 is <c>0x00006000</c>. Under the manual that is
        /// FW = 0x6000, which is not a legal width at all, and masking it to five
        /// bits gives 0 - the trap. But <c>3 &lt;&lt; 13 == 0x6000</c>, so the
        /// generator wrote FW = 3 at BITS 17-13.</para>
        /// <para>Three independent checks say 3 is what it meant, and they are what
        /// make this a measurement rather than a coincidence:</para>
        /// <list type="number">
        /// <item>word 1 is <c>0x00002190</c> = 8592, and the corpus seeds exactly
        /// that address;</item>
        /// <item>FW = 3 nibbles occupies (3+1)/2 = 2 bytes, and exactly 2 bytes are
        /// seeded there;</item>
        /// <item>those bytes are <c>0x00 0x1C</c> - nibbles 0,0,1,C, and with the
        /// leftmost nibble insignificant for odd FW that reads as digits "01" with
        /// sign nibble C (positive) = +1. A coherent operand.</item>
        /// </list>
        /// <para>So the corpus was built to the functional CpuND500's layout, which
        /// puts FW at bits 17-13, and the manual and microcode put it at 15-0. Until
        /// the engine actually LOADS the descriptor word (it does not - see
        /// <see cref="Padd_FieldWidthNonZero_StillTakesTheEmptyOperandArm"/>) our
        /// abort is the right answer for the WRONG reason, so it is not yet evidence
        /// either way.</para>
        /// </remarks>
        [Test]
        public void CorpusDescriptor_PutsFieldWidthAtBits17To13_NotTheManualsBits15To0()
        {
            const uint Word0 = 0x00006000;      // the corpus's descriptor word 0
            const uint Word1 = 0x00002190;      // its address word

            Assert.Multiple(() =>
            {
                Assert.That(Word0 & 0x1Fu, Is.EqualTo(0u),
                    "the manual's FW (bits 15-0) masked to five bits is 0 - which p.340 makes a "
                    + "descriptor-range trap, and which is exactly what 001022B's AND 37B computes");
                Assert.That((Word0 >> 13) & 0x1Fu, Is.EqualTo(3u),
                    "the corpus meant FW = 3, written at bits 17-13");
                Assert.That(Word0, Is.EqualTo(3u << 13),
                    "3 at bits 17-13 reproduces the corpus word EXACTLY - nothing else in word 0 is set, "
                    + "so the width is the only thing it encodes");
                Assert.That(Word1, Is.EqualTo(8592u),
                    "word 1 is the field address, the corpus seeds 8592, and FW=3 nibbles occupies "
                    + "(3+1)/2 = 2 bytes - exactly the 2 the corpus puts there (0x00, 0x1C = +1)");
            });
        }
    }
}
