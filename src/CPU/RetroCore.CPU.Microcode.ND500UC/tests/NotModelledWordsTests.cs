//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The microwords the engine stops at because a part of the hardware is not there yet. Each of the 8192 words is executed once by itself, in the
    /// middle of an instruction with a word in memory as operand.
    /// </summary>
    [TestFixture]
    public sealed class NotModelledWordsTests
    {
        private sealed class WordDone : Exception
        {
        }

        /// <summary>
        /// The decimal arithmetic is not built. A word that starts it may run, for an empty field nothing takes a result. The word that takes
        /// the result has to stop, and not go on with what another function left there.
        /// </summary>
        /// <param name="take">007426B takes it on the B bus, 001104B with XRES.</param>
        [TestCase(0x0F16)]
        [TestCase(0x0244)]
        public void ResultOfTheMissingDecimalUnit_Stops(int take)
        {
            Assert.Throws<WordDone>(() => OracleRunner.RunMicroOnly([0x54, 0x42], new OracleState { B = 0x2000 }, null, null, out _, microPerTick: cpu =>
            {
                cpu.State.Mpc = 0x0E79;                     // 007171B, BCD EX
                cpu.Tick();
                cpu.State.Mpc = (ushort)take;
                NotImplementedException? e = Assert.Throws<NotImplementedException>(cpu.Tick);
                Assert.That(e!.Message, Does.Contain("no result"));
                throw new WordDone();
            }));
        }

        // The words that stop, in octal, by the hardware they need.
        private static readonly string[] Expected =
        [
            // The status of the decimal arithmetic (ST,SAVB).
            "7212 7242 7251 7261 7437",

            // EX,CTIR, convert to integer with rounding, single and double (guide, chapter 5).
            "433 434 2763 2764 2765",

            // The least half of a result that was one word (B,XRESL). Here nothing has started a function before them.
            "557 562 1107 2773",

            // Memory to memory, two and four words (MEM,MV2 and MEM,MV4). Only 000660B leads to them, an entry no documented instruction has.
            "5312 5332",

            // The array instructions, 177505B to 177507B, 177516B and 177517B: a result or data on the B bus in a word that also selects an index
            // register, CAR on the A bus, a result with C,ALU, and EX,CTIR.
            "12751 12763 12771 13002 13013 13030 13114 13142 13173 13666 14017 14027 14057 14105 14412 14417 14471 14641 15001 15237 15257 15517 "
                + "15521 15545 15654 15660 16124 16216",

            // The channel to the ND-100, which this test does not connect.
            "7564",
        ];

        /// <summary>Executes 1024 words, and finds those that stop. No other word may join them, and one that no longer stops leaves the list.</summary>
        /// <param name="part">The first digit of the address.</param>
        /// <remarks>The parts run side by side. Each has its own engine and memory.</remarks>
        [Parallelizable(ParallelScope.Children)]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void WordsThatStop(int part)
        {
            HashSet<int> expected = new HashSet<int>();
            for (int i = 0; i < Expected.Length; i++)
            {
                string[] words = Expected[i].Split(' ');
                for (int j = 0; j < words.Length; j++)
                {
                    expected.Add(Convert.ToInt32(words[j], 8));
                }
            }

            StringBuilder wrong = new StringBuilder();
            for (int address = part * 1024; address < (part + 1) * 1024; address++)
            {
                string? reason = Execute(address);
                bool stops = reason != null && reason.StartsWith(nameof(NotImplementedException), StringComparison.Ordinal);
                if (stops != expected.Contains(address))
                {
                    wrong.Append(Convert.ToString(address, 8)).Append("B: ").AppendLine(reason ?? "does not stop any more");
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        // A word asks for what its own instruction has: a register, one or three operands, an address in the code, a jump on a condition.
        private static readonly byte[][] Instructions =
        [
            [0x54, 0x42], [0xFC, 0x69, 0x42, 0x43, 0x44], [0xFC, 0x6B, 0x42, 0x44, 0x46], [0xC3, 0x00, 0x00, 0x60, 0x00, 0x02, 0x42, 0x43], [0xDA, 0x08], [0xFE, 0x30, 0x42],
        ];

        private static string? Execute(int address)
        {
            string? reason = null;
            for (int i = 0; i < Instructions.Length; i++)
            {
                reason = Execute(address, Instructions[i]);
                if (reason == null || reason.StartsWith(nameof(NotImplementedException), StringComparison.Ordinal))
                {
                    return reason;
                }
            }

            return reason;
        }

        private static string? Execute(int address, byte[] instruction)
        {
            string? reason = null;
            try
            {
                OracleRunner.RunMicroOnly(instruction, new OracleState { B = 0x2000 }, null, null, out _, microPerTick: cpu =>
                {
                    cpu.State.Mpc = (ushort)address;
                    try
                    {
                        cpu.Tick();
                    }
                    catch (Exception e) when (e is not WordDone)
                    {
                        reason = e.GetType().Name + " " + e.Message;
                    }

                    throw new WordDone();
                });
            }
            catch (WordDone)
            {
            }

            return reason;
        }
    }
}
