//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// <c>Run(n)</c> runs n whole instructions, also when a REP string instruction is done
    /// over several CPU calls.
    /// </summary>
    /// <remarks>
    /// Since 2026-11-20 the x86 core stops a REP string instruction after each repetition so
    /// the chips move on and an interrupt can be taken between two repetitions (80386 PRM,
    /// REP). The first version of that change counted every one of those calls as an
    /// instruction in the run loop: the DTK 386 BIOS's 4096 KB extended RAM test, a few long
    /// REP strings, then used up about a million of a test's instruction budget, and boot
    /// tests with fixed budgets stopped right after "EXTENDED RAM TEST". The CPU's own count
    /// of retired instructions (<c>TotalInstructionsExecuted</c>) counted every call too.
    /// </remarks>
    [TestFixture]
    public class PcAtRunCountsRetiredInstructionsTests
    {
        [Test]
        public void Dtk386_post_run_retires_exactly_the_instructions_asked_for_through_the_extended_ram_test()
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            machine.Reset();
            const int chunk = 100_000;
            const int chunks = 400;
            int checkedChunks = 0;
            for (int i = 0; i < chunks; i++)
            {
                long start = machine.Cpu80x86.TotalInstructionsExecuted;
                long ran = machine.Run(chunk);
                long end = machine.Cpu80x86.TotalInstructionsExecuted;
                Assert.That(ran, Is.EqualTo((long)chunk), "Run returns the instructions asked for, chunk " + i);
                // The BIOS leaves protected mode through a CPU reset, which sets the CPU's count
                // back to 0; a chunk with a reset in it is not compared.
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
