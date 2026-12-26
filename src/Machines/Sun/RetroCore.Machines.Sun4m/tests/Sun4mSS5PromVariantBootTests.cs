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
    /// Boots the SPARCclassic on the SS5 PROM (<c>ss5.bin</c>) to its <c>ok</c> prompt.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The SPARCclassic has no PROM image of its own on hand, so it boots <c>ss5.bin</c>
    /// (Sun4mVariants.cs: the ROM slot lists ss5.bin first). The SPARCstation 4 has its own PROM
    /// (<c>ss4.bin</c>) and is built on <see cref="Sun4mSs5Machine"/> since 2026-11-03
    /// (<c>Sun4mSs5MachineTests.Ss4_*</c>).
    /// </para>
    /// <para>
    /// Red until the SS5 PROM runs: on the SS5 itself <c>ss5.bin</c> halts early (BUGS.md, "Sun-4m SS5 on the real
    /// Sun PROM"). These cases fail with the instruction count and final PC so the gap stays visible.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4mSS5PromVariantBootTests
    {
        private const long InstructionBudget = 3_000_000_000;

        /// <summary>
        /// Runs <c>ss5.bin</c> on one model until the <c>ok</c> prompt on ttya, a halt, or the budget.
        /// </summary>
        /// <param name="configId">The Sun4mMachine configuration: <c>classic</c>.</param>
        [TestCase("classic")]
        public void SunProm_ReachesOkPrompt(string configId)
        {
            string promPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m", "Roms", "ss5.bin");
            if (!File.Exists(promPath))
            {
                Assert.Ignore($"Sun PROM not at {promPath}. This boot needs the real OBP.");
                return;
            }

            // No FCode ROM: without a display the PROM uses ttya, where the ok prompt is read.
            Sun4mMachine machine = new Sun4mMachine(configId, File.ReadAllBytes(promPath));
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

            string report = $"{configId} on ss5.bin: {executed:N0} instructions, halted={machine.Sparc.State.HaltedFlag != 0}, "
                + $"final PC 0x{machine.Sparc.State.PC:X8}, ttya ({ttya.Length} chars): {ttya}";
            TestContext.Out.WriteLine(report);

            Assert.That(atOk, Is.True, "ss5.bin did not reach its ok prompt. " + report);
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
