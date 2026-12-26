//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// <c>Run(n)</c> runs n whole instructions, also when a REP string instruction is done
    /// over several CPU calls.
    /// </summary>
    /// <remarks>
    /// Since 2026-11-20 the x86 core stops a REP string instruction after each repetition so
    /// the chips move on and an interrupt can be taken between two repetitions (80386 PRM,
    /// REP). The run loop must count the finished instruction once, not every call; the first
    /// version of the change counted every call, and boot tests with fixed instruction budgets
    /// ran out during the BIOS memory tests.
    /// </remarks>
    [TestFixture]
    public class XtRunCountsRetiredInstructionsTests
    {
        [Test]
        public void Bios_post_run_retires_exactly_the_instructions_asked_for()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--bios=glabios", "--video=mda" });
            machine.Reset();
            const int chunk = 250_000;
            const int chunks = 40;
            int checkedChunks = 0;
            for (int i = 0; i < chunks; i++)
            {
                long start = machine.Intel8086.TotalInstructionsExecuted;
                long ran = machine.Run(chunk);
                long end = machine.Intel8086.TotalInstructionsExecuted;
                Assert.That(ran, Is.EqualTo((long)chunk), "Run returns the instructions asked for, chunk " + i);
                // A CPU reset sets the CPU's count back to 0; such a chunk is not compared.
                if (end < start)
                {
                    continue;
                }
                Assert.That(end - start, Is.EqualTo((long)chunk), "the CPU retired as many as Run says, chunk " + i);
                checkedChunks++;
            }
            Assert.That(checkedChunks, Is.GreaterThan(chunks / 2), "most chunks had no CPU reset in them");
        }
    }
}
