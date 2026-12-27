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
    /// <c>F1 SFILL</c> - DOES THE FILL VALUE COME FROM THE FLOAT BANK OR THE INTEGER ONE?
    ///
    /// <para><b>The standing note is a guess and says so.</b> The sweep's entry for
    /// <c>STRING_sfill</c> reads: "36 diverge ... golden fills 3F 80 00 00 (float 1.0 from the
    /// seeded F1), microword fills 00 - the float/double register fill value differs between
    /// lanes, same class as the MOVE_a1:= accumulator diverges above. <i>Inferred from the printed
    /// sample; not traced per vector.</i>"</para>
    ///
    /// <para><b>Why it is worth tracing now.</b> That "same class as MOVE_a1:=" pointed at what
    /// turned out to be a TYPE-DECLARATION bug: <c>An:=</c>/<c>En:=</c> declared <c>TypF</c> where
    /// ND-05.009.4 §16.9 gives <c>/W</c>, so the engine converted (RetroCore <c>a178c08c3</c>).
    /// SFILL has the mirror-image smell. ND-05.009.4 lists <c>Fn SFILL</c> as "float string fill"
    /// at its OWN opcodes <c>176614B+(n-1)</c>, separate from <c>Wn SFILL</c> at
    /// <c>176610B+(n-1)</c>, and says "the contents of the specified register are put into every
    /// element". But <c>DispatchMap500</c> maps <c>0x188</c>-<c>0x18F</c> - W1-W4 AND F1-F4 - with
    /// ONE row at <c>TypW</c>, commented "(W/F share)". The body's data is
    /// <c>AM#21 := ORA</c>, the Rn read. If that read picks its bank from the row's type, an
    /// F-typed fill reads the INTEGER register and fills zeros.</para>
    ///
    /// <para><b>This fixture measures it rather than assuming the mechanism.</b> The entry being
    /// shared in the MICROCODE is not in doubt; what is in doubt is whether the ENGINE can tell
    /// the two apart, and the only way to know is to run one.</para>
    /// </summary>
    [TestFixture]
    public sealed class FloatSfillBankProbeTests
    {
        private const uint Base = 0x2000;
        private const uint Desc = Base + 100;       // B.100 - the string descriptor
        private const uint Data = 0x4000;           // where the descriptor points
        private const uint FillValue = 0x3F800000;  // 1.0f, the corpus vector's seeded A1

        /// <summary><c>F1 SFILL B.100</c> = <c>FD 8C 59</c>, the corpus vector's own bytes
        /// (<c>0xFD8C</c> is exactly the manual's <c>Fn SFILL</c> code).</summary>
        private static readonly byte[] F1Sfill = { 0xFD, 0x8C, 0x59 };

        /// <summary><c>W1 SFILL B.100</c> = <c>FD 88 59</c> - the same instruction one type down,
        /// as the CONTROL. If W fills correctly and F does not, the split is the type and not the
        /// descriptor, the loop, or the seeding.</summary>
        private static readonly byte[] W1Sfill = { 0xFD, 0x88, 0x59 };

        private static OracleRunner.MemCell[] Seed()
        {
            return new[]
            {
                new OracleRunner.MemCell(Desc, 4, 0x0000000Cu),   // element count
                new OracleRunner.MemCell(Desc + 4, 4, Data),      // base address
            };
        }

        private static OracleRunner.MemCell[] Check()
        {
            return new[]
            {
                new OracleRunner.MemCell(Data, 1, 0),
                new OracleRunner.MemCell(Data + 1, 1, 0),
                new OracleRunner.MemCell(Data + 2, 1, 0),
                new OracleRunner.MemCell(Data + 3, 1, 0),
            };
        }

        /// <summary><c>D1 SFILL B.100</c> = <c>FD 90 59</c> - the double one type up from F.</summary>
        private static readonly byte[] D1Sfill = { 0xFD, 0x90, 0x59 };

        /// <summary>
        /// <c>D1 SFILL</c> - WHAT DOES THE ENGINE ACTUALLY PUT IN EACH ELEMENT?
        ///
        /// <para>After the F fix, <c>STRING_sfill</c> is down from 36 diverge to 12 and every
        /// remaining one is <c>D1 SFILL</c>, all on the SAME byte of each element:
        /// <c>m[4003]=01!=00 m[400B]=01!=00 m[4013]=01!=00 ...</c> - golden <c>01</c>, ours
        /// <c>00</c>, at <b>stride 8</b>, offset <b>+3</b>. Stride 8 says the element is the
        /// 64-bit A/E pair; offset +3 is the low byte of the MOST half.</para>
        ///
        /// <para>This dumps the first two elements byte by byte with A1 and E1 seeded to two
        /// DIFFERENT sentinels, so the answer says which half went where rather than leaving it
        /// to be inferred from one byte. Changing the row's type was already tried and reverted
        /// (see DispatchMap500) - it moved nothing, which is why this measures the bytes.</para>
        /// </summary>
        [Test]
        public void Double_sfill_dumps_the_first_two_elements()
        {
            const uint Most = 0x11223301;   // A1 - low byte 01 is the byte the sweep names
            const uint Least = 0x44556677;  // E1 - a different sentinel, so the halves are telling apart

            // 16 bytes of the fill, plus a CONTROL byte far outside it (the string is 12 elements
            // of 8 = 96 bytes, so +0x100 is clear). The control must read back AA. If it reads 00
            // the pre-fill never happened, and "the engine wrote zeros" would be the same mistake
            // one level up - reading an untouched cell as a measurement.
            var cells = new OracleRunner.MemCell[17];
            for (int i = 0; i < 16; i++)
            {
                cells[i] = new OracleRunner.MemCell(Data + (uint)i, 1, 0);
            }
            cells[16] = new OracleRunner.MemCell(Data + 0x100, 1, 0);

            // PRE-FILL THE DESTINATION WITH 0xAA. Memory starts at zero, so "the engine filled
            // it with 00" and "the engine never wrote it at all" look exactly the same - which
            // is the mistake the F SWAP hunt made with a zero-seeded register. Any byte still
            // reading AA afterwards was NOT written.
            var pre = new OracleRunner.MemCell[2 + 17];
            OracleRunner.MemCell[] descriptor = Seed();
            pre[0] = descriptor[0];
            pre[1] = descriptor[1];
            for (int i = 0; i < 16; i++)
            {
                pre[2 + i] = new OracleRunner.MemCell(Data + (uint)i, 1, 0xAA);
            }
            pre[18] = new OracleRunner.MemCell(Data + 0x100, 1, 0xAA);   // the control

            var seed = new OracleState { B = Base };
            seed.A[0] = Most;
            seed.E[0] = Least;
            seed.X[0] = 0xEE;              // sentinel: if the integer bank is read, EE shows up
            // The fill value lives in the AM#21/AL#21 pair (the loop at 005211/005212 writes
            // those two and nothing else). 004266 is supposed to load them from the macro
            // register pair via a JMPREL table. Watch the writes rather than guess.
            var writes = new System.Text.StringBuilder();
            Prefetch500.RegisterWriteTrace = m =>
            {
                // THE LISTING NUMBERS THESE REGISTERS IN OCTAL, THE ENGINE INDEXES IN DECIMAL.
                // AM#21 octal = index 17; AM#20 octal = index 16. Filtering on "[21]" watches
                // AM#25 and shows nothing, which reads exactly like "the load never happened".
                if (m.Contains("[17]") || m.Contains("[16]"))
                {
                    writes.Append("      ").Append(m).Append('\n');
                }
            };
            OracleRunner.RunMicroOnly(D1Sfill, seed, pre, cells, out uint[] got,
                microCompletions: 1, budgetOverride: 8192);
            Prefetch500.RegisterWriteTrace = null;

            TestContext.Out.WriteLine(
                $"D1 SFILL  A1(most)=0x{Most:X8}  E1(least)=0x{Least:X8}  I1=0xEE");
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 16; i++)
            {
                if (i == 8)
                {
                    sb.Append("| ");
                }
                sb.Append(got[i].ToString("X2")).Append(' ');
            }
            TestContext.Out.WriteLine("  filled: " + sb.ToString());
            TestContext.Out.WriteLine(
                "  golden puts 01 at +3 of each 8-byte element, i.e. the most half at bytes 0-3.");
            TestContext.Out.WriteLine(
                $"  control byte outside the string (pre-set AA) = {got[16]:X2}"
                + (got[16] == 0xAA
                    ? "   [pre-fill took, so 00 above is a WRITE of zero]"
                    : "   [PRE-FILL DID NOT TAKE - the 00s above prove nothing]"));
            TestContext.Out.WriteLine("  writes to the AM#21 + AL#21 pair (octal; indexes 16-17):");
            TestContext.Out.Write(writes.Length == 0
                ? "      (none - so 004266's JMPREL table never loaded the fill value)\n"
                : writes.ToString());

            // A measurement. The verdict goes in the plan once read.
            Assert.Pass();
        }

        [Test]
        public void Float_sfill_fill_value_against_the_word_control()
        {
            TestContext.Out.WriteLine(
                $"the corpus golden fills 3F 80 00 00 (A1 = 0x{FillValue:X8}) and the sweep says "
                + "the microword fills 00");

            // F1 SFILL - the float accumulator holds the value, the integer register does not.
            var fSeed = new OracleState { B = Base };
            fSeed.A[0] = FillValue;          // A1 = 1.0f
            fSeed.X[0] = 0;                  // I1 = 0, so an integer-bank read yields zeros
            OracleRunner.RunMicroOnly(F1Sfill, fSeed, Seed(), Check(), out uint[] fVals,
                microCompletions: 1, budgetOverride: 8192);

            // W1 SFILL - the CONTROL, with the value in the integer register instead.
            var wSeed = new OracleState { B = Base };
            wSeed.X[0] = FillValue;          // I1 carries it this time
            OracleRunner.RunMicroOnly(W1Sfill, wSeed, Seed(), Check(), out uint[] wVals,
                microCompletions: 1, budgetOverride: 8192);

            TestContext.Out.WriteLine(
                $"  F1 SFILL (A1=0x{FillValue:X8}, I1=0) -> filled "
                + $"{fVals[0]:X2} {fVals[1]:X2} {fVals[2]:X2} {fVals[3]:X2}");
            TestContext.Out.WriteLine(
                $"  W1 SFILL (I1=0x{FillValue:X8})       -> filled "
                + $"{wVals[0]:X2} {wVals[1]:X2} {wVals[2]:X2} {wVals[3]:X2}   [control]");

            bool fFilled = fVals[0] == 0x3F && fVals[1] == 0x80;
            bool wFilled = wVals[0] == 0x3F && wVals[1] == 0x80;
            TestContext.Out.WriteLine(
                !fFilled && wFilled
                    ? "  => W fills and F does not: the fill value is taken from the INTEGER bank "
                      + "for both, which is the shared TypW row."
                    : "  => that pattern does NOT hold - read the numbers before concluding.");

            // A measurement. The verdict goes in the plan once read - the same discipline the
            // CALL, OTE1, PMON and fork questions got.
            Assert.Pass();
        }
    }
}
