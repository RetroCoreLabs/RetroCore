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
    /// Boots the SPARCclassic on its own PROM (<c>classic.bin</c>) to its <c>ok</c> prompt.
    /// </summary>
    /// <remarks>
    /// Red until a dump of that PROM is found. It used to run the SPARCstation 5's PROM, which is for
    /// another board and halted after 92 instructions.
    /// </remarks>
    [TestFixture]
    public class Sun4mClassicPromBootTests
    {
        private const long InstructionBudget = 3_000_000_000;

        /// <summary>
        /// Runs the PROM until the <c>ok</c> prompt on ttya, a halt, or the budget.
        /// </summary>
        /// <param name="configId">The model: <c>classic</c>.</param>
        [TestCase("classic")]
        public void SunProm_ReachesOkPrompt(string configId)
        {
            Sun4mClassicMachine machine = new Sun4mClassicMachine();
            string folder = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(), "Machines", "Sun4m");
            bool loaded = machine.TryLoadRomFromDirectory(folder);
            Assert.That(loaded, Is.True, loaded ? null : machine.RomReport[0].Message);

            // No screen is built: the PROM uses ttya, where the ok prompt is read.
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

            string report = $"{configId} on classic.bin: {executed:N0} instructions, halted={machine.Sparc.State.HaltedFlag != 0}, "
                + $"final PC 0x{machine.Sparc.State.PC:X8}, ttya ({ttya.Length} chars): {ttya}";
            TestContext.Out.WriteLine(report);

            Assert.That(atOk, Is.True, "classic.bin did not reach its ok prompt. " + report);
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
