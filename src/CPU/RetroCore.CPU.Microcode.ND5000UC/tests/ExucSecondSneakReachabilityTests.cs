//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Measures whether the unimplemented second sneak cycle (ND-05.022.1 section 7.3.5
    /// rule 2) is ever REACHED, as opposed to merely present in the image.
    /// </summary>
    /// <remarks>
    /// <para><b>What this answers</b></para>
    /// <c>ExucSneakRuleSweepTests</c> found 47 sites in each of the B30 and A30 images where
    /// a conditional-sequence parent has a sneak word that itself sets EXUC. The guide says a
    /// second sneak (EXCYC2) runs there; this CPU executes one. A static count says those
    /// sites COULD demand the missing rule - it cannot say any is executed.
    /// <para>
    /// This test runs the real cold-boot microcode and reports the counters. A zero
    /// opportunity count over a workload that does reach real sneak cycles is evidence the
    /// gap is unreachable on that path; a non-zero count makes it a live defect.
    /// </para>
    /// <para><b>Why not the hardware single-step recipe</b></para>
    /// Manual 5.3.25 achieves single-stepping "by setting the STOP-bit in every
    /// microinstruction", which modifies the microword under test. For a question about
    /// whether an extra cycle is RELEASED, that is not a neutral instrument. Counting inside
    /// the emulator modifies nothing.
    /// <para><b>What this test does NOT prove</b></para>
    /// Boot is one workload. A zero here means "not reached during cold boot", never "not
    /// reachable". The counter is public so any other workload can ask the same question.
    /// </remarks>
    [TestFixture]
    public class ExucSecondSneakReachabilityTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 24670) - the boot end state.</summary>
        private const int IdleAddress = 0x29B8;

        /// <summary>
        /// Boots the real B30 microcode and reports how many sneak cycles fired and how many
        /// of them were second-sneak opportunities.
        /// </summary>
        [Test]
        public void ColdBoot_ReportsWhetherTheSecondSneakRuleIsEverReached()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);

            // Same scripted ACCP handshake the boot test uses - CPU_READ interrogates the
            // controller before it can reach IDLE.
            for (int i = 0; i < 8; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }

            cpu.State.Mpc = 0;

            bool reachedIdle = false;
            int ticks = 0;
            string end = "none";
            try
            {
                for (int tick = 0; tick < 200000; tick++)
                {
                    cpu.Tick();
                    ticks++;
                    if (cpu.State.Mpc == IdleAddress)
                    {
                        reachedIdle = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                end = ex.GetType().Name + ": " + ex.Message;
            }

            TestContext.Out.WriteLine("=== EXUC second-sneak reachability: cold boot, B30 ===");
            TestContext.Out.WriteLine("ticks executed                : " + ticks);
            TestContext.Out.WriteLine("reached IDLE                  : " + reachedIdle + " (" + end + ")");
            TestContext.Out.WriteLine("sneak cycles fired            : " + cpu.SneakFiredCount);
            TestContext.Out.WriteLine("second-sneak opportunities    : " + cpu.SneakSecondCycleOpportunityCount
                + "   (7.3.5 rule 2 - NOT implemented)");

            // Anti-vacuous control. If no sneak fired at all, a zero opportunity count would
            // be meaningless - it would say nothing about rule 2, only that the workload
            // never exercised EXUC. This is the "could not be seen" trap, so guard it.
            Assert.That(cpu.SneakFiredCount, Is.GreaterThan(0),
                "the workload must actually execute sneak cycles or the opportunity count proves nothing");

            // Deliberately NOT asserting the opportunity count is zero. This test reports a
            // measurement; the number is the finding, whichever way it lands.
            TestContext.Out.WriteLine(cpu.SneakSecondCycleOpportunityCount == 0
                ? "RESULT: rule 2 not reached during cold boot [V for this workload]"
                : "RESULT: rule 2 IS reached - the missing second sneak is a live defect [V]");
        }
    }
}
