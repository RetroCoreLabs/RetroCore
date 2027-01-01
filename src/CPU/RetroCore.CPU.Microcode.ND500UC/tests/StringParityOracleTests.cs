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
    /// SSPAR (0xFDB4 -> 000727B, body 004627B) and SCHPAR (0xFDB5 -> 000730B,
    /// body 004674B) - set / check parity in a string, ND-05.009.4 14.19 - on
    /// the real microcode against the functional CpuND500. The linkage loader's
    /// first instruction on the microword lane after the convert grid went in
    /// (2026-09-02).
    /// </summary>
    /// <remarks>
    /// The string is the six bytes "SYSTEM" behind a {count, base} descriptor
    /// (the SMOVE oracle's layout); the mode is a constant operand. Every mode
    /// (0 clear, 1 set, 2 even, 3 odd) is run for SSPAR and the six bytes read
    /// back; SCHPAR is run over a string with correct and with wrong parity and
    /// the Z flag compared. A sentinel past the string guards the length.
    /// </remarks>
    [TestFixture]
    public class StringParityOracleTests
    {
        private const uint Desc = 0x5800;           // {count, base}
        private const uint Data = 0x6000;
        private const uint SystWord = 0x53595354;   // "SYST"
        private const uint EmHalf = 0x454D;         // "EM"

        /// <summary>The instruction bytes: opcode, an absolute string descriptor
        /// operand, and the mode as a SHORT CONSTANT operand (address codes
        /// 0x00-0x3F are the constant itself, sign-extended - the first fetch code's
        /// operand decode; modes 0-3 fit).</summary>
        private static byte[] CodeConst(byte opcode, byte mode)
        {
            return new byte[]
            {
                0xFD, opcode,
                0xC4, 0x00, 0x00, 0x58, 0x00,       // absolute descriptor
                mode,                               // short constant 0..3
            };
        }

        private static OracleRunner.MemCell[] Seed(uint word, uint half)
        {
            return new[]
            {
                new OracleRunner.MemCell(Desc, 4, 6),
                new OracleRunner.MemCell(Desc + 4, 4, Data),
                new OracleRunner.MemCell(Data, 4, word),
                new OracleRunner.MemCell(Data + 4, 2, half),
                new OracleRunner.MemCell(Data + 6, 2, 0xBEEF),        // sentinel
            };
        }

        private static OracleRunner.MemCell[] Check()
        {
            return new[]
            {
                new OracleRunner.MemCell(Data, 4, 0),
                new OracleRunner.MemCell(Data + 4, 2, 0),
                new OracleRunner.MemCell(Data + 6, 2, 0),
            };
        }

        /// <summary>SSPAR, all four modes over "SYSTEM": the six bytes after,
        /// the sentinel, I1 and the flags, both engines.</summary>
        [Test]
        public void Oracle_Sspar_AllModes()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("sspar");
            for (byte mode = 0; mode <= 3; mode++)
            {
                OracleState s = new OracleState();
                s.X[0] = 0;                                     // I1 = start of string
                OracleRunner.Result r = OracleRunner.RunBoth(CodeConst(0xB4, mode), s, Seed(SystWord, EmHalf), Check(),
                    budgetOverride: 4000);
                if (r.Micro != null)
                {
                    TestContext.Out.WriteLine($"sspar mode {mode}: I1={r.Micro.X[0]} {r.Outcome} {r.Diff}");
                }
                tally.Count($"sspar mode {mode}", r);
            }
            tally.AssertAndPrint();
        }

        /// <summary>SCHPAR: even parity checked on a string that has it (Z stays
        /// 0) and on one byte that does not (Z := 1); mode 1 (all set) on the
        /// plain string. Flags and I1 compared, memory untouched.</summary>
        [Test]
        public void Oracle_Schpar()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("schpar");
            // "SYSTEM" with even parity applied: S=0x53 (4 bits) -> 0x53, Y=0x59 (4) -> 0x59,
            // T=0x54 (3) -> 0xD4, E=0x45 (3) -> 0xC5, M=0x4D (4) -> 0x4D.
            uint evenWord = 0x5359D453;
            uint evenHalf = 0xC54D;
            {
                OracleState s = new OracleState();
                OracleRunner.Result r = OracleRunner.RunBoth(CodeConst(0xB5, 2), s, Seed(evenWord, evenHalf), Check(),
                    budgetOverride: 4000);
                if (r.Micro != null) TestContext.Out.WriteLine($"schpar even/ok: Z={r.Micro.Zro} I1={r.Micro.X[0]} {r.Outcome} {r.Diff}");
                tally.Count("schpar even, all correct", r);
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY (micro-pinned, not fixed here): on a
        /// byte with the wrong parity the microcode STOPS - Z := 1 and I1 is left
        /// on the failing byte (body 004674B: the failing arm leaves the loop
        /// through 004716B into the 5226B exit with I1 not advanced past it).
        /// The functional Schpar scans to the end of the string (I1 = count),
        /// reading the manual's "continues until the end" - measured 2026-09-02
        /// as W1=6 (functional) against 3 and 0 (microcode). Z agrees.
        /// </summary>
        [Test]
        public void Schpar_StopsAtFirstWrongByte_KnownFunctionalCpuDiscrepancy()
        {
            uint evenHalf = 0xC54D;
            {
                OracleState s = new OracleState();
                OracleState r = OracleRunner.RunMicroOnly(CodeConst(0xB5, 2), s, Seed(0x5359D4D3, evenHalf), Check(), out _,
                    budgetOverride: 4000);          // fourth byte 0xD3 has odd parity
                TestContext.Out.WriteLine($"schpar even/one wrong: Z={r.Zro} I1={r.X[0]}");
                Assert.That(r.Zro, Is.EqualTo(1), "Z set on a wrong byte");
                Assert.That(r.X[0], Is.EqualTo(3u), "I1 stops on the failing byte (index 3)");
            }
            {
                OracleState s = new OracleState();
                OracleState r = OracleRunner.RunMicroOnly(CodeConst(0xB5, 1), s, Seed(SystWord, EmHalf), Check(), out _,
                    budgetOverride: 4000);          // "set" mode over plain ASCII: the first byte is wrong
                TestContext.Out.WriteLine($"schpar set/plain: Z={r.Zro} I1={r.X[0]}");
                Assert.That(r.Zro, Is.EqualTo(1), "Z set on a wrong byte");
                Assert.That(r.X[0], Is.EqualTo(0u), "I1 stops on the failing byte (index 0)");
            }
        }
    }
}
