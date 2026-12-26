//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Boots the SPARCstation 20 on its real Sun PROM (<c>ss20_v2.25_rom</c>, OBP 2.25) to the
    /// <c>ok</c> prompt on ttya.
    /// </summary>
    /// <remarks>
    /// Since 2026-11-17 <c>ss20_v2.25_rom</c> is the first name in the SS20 ROM slot and PROM
    /// loader (before that it was third, after <c>ss20.bin</c> and <c>ss20-rom.bin</c>). Fails with the instruction count, the final PC and
    /// the ttya text, so what the PROM does is visible (BUGS.md, "Sun-4m SS20 on the real Sun PROM").
    /// </remarks>
    [TestFixture]
    public class Sun4mSS20PromBootTests
    {
        private const long InstructionBudget = 500_000_000;

        /// <summary>
        /// Runs <c>ss20_v2.25_rom</c> until the <c>ok</c> prompt on ttya, a halt, or the budget.
        /// </summary>
        [Test]
        public void SunProm_ReachesOkPrompt_OnTheSs20()
        {
            string promPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m", "Roms", "ss20_v2.25_rom");
            Assert.That(File.Exists(promPath), Is.True, $"Sun PROM not at {promPath}. This boot needs the real OBP.");

            Sun4mMachine machine = new Sun4mMachine("ss20", File.ReadAllBytes(promPath));
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if ((b >= 0x20 && b < 0x7F) || b == (byte)'\n' || b == (byte)'\r')
                {
                    ttya.Append((char)b);
                }
            };

            machine.Reset();

            long executed = 0;
            bool atOk = false;
            for (long i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0)
                {
                    break;
                }
                machine.Step();
                executed++;
                if ((executed & 0xFFFFF) == 0 && EndsWithOkPrompt(ttya))
                {
                    atOk = true;
                    break;
                }
            }

            string report = $"ss20 on ss20_v2.25_rom: {executed:N0} instructions, halted={machine.Sparc.State.HaltedFlag != 0}, "
                + $"final PC 0x{machine.Sparc.State.PC:X8}, ttya ({ttya.Length} chars): {ttya}";
            TestContext.Out.WriteLine(report);

            Assert.That(atOk, Is.True, "ss20_v2.25_rom did not reach its ok prompt. " + report);
        }

        // Same check as Sun4mNoFaultBitUseTests: the text ends in "ok", trailing spaces ignored.
        private static bool EndsWithOkPrompt(StringBuilder text)
        {
            int n = text.Length;
            while (n > 0 && text[n - 1] == ' ')
            {
                n--;
            }
            return n >= 2 && text[n - 2] == 'o' && text[n - 1] == 'k';
        }
    }
}
