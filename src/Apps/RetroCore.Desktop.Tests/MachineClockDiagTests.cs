//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Reports the clock the engine would pace each machine to.
    ///
    /// <para>Diagnostic for the blank Mac / Sun window: the engine's per-frame instruction budget is
    /// <c>DeviceScheduler.CpuClockSpeed / 60</c>, and falls back to 17 000 (about 1 MHz) when the
    /// machine exposes no scheduler clock. A 25 MHz machine paced at 1 MHz still boots — just
    /// twenty-five times too slowly to have drawn anything by the time a user looks at it.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineClockDiagTests
    {
        /// <summary>Mirrors the engine's own fallback so the report can flag when it is in play.</summary>
        private const int FallbackInstructionsPerFrame = 17_000;

        /// <summary>Print the scheduler clock and the budget the engine derives from it.</summary>
        /// <param name="name">Machine label.</param>
        /// <param name="machine">The machine to inspect.</param>
        private static void Report(string name, MachineBase machine)
        {
            RetroCore.Machines.Base.Scheduler.DeviceScheduler? scheduler = machine.DeviceScheduler;
            double clock = scheduler == null ? 0.0 : scheduler.CpuClockSpeed;

            bool fallback = scheduler == null || clock <= 0.0;
            int perFrame = fallback ? FallbackInstructionsPerFrame : (int)(clock / 60.0);
            if (!fallback && perFrame > 2_000_000) perFrame = 2_000_000;

            TestContext.Out.WriteLine(name
                + "  scheduler=" + (scheduler == null ? "NULL" : "present")
                + "  CpuClockSpeed=" + clock.ToString("N0")
                + "  instr/frame=" + perFrame.ToString("N0")
                + "  effective=" + ((long)perFrame * 60).ToString("N0") + " instr/s"
                + (fallback ? "   <-- FALLBACK (no scheduler clock)" : string.Empty));
        }

        [Test]
        public void ReportTheClockEachMachineGivesTheEngine()
        {
            Report("MacIIci   ", new RetroCore.Machines.MacIIci.MacIIciMachine());
            Report("MacClassic", new RetroCore.Machines.MacClassic.MacClassicMachine());
            // The Sun-2 holds no PROM bytes of its own: say plainly which file is missing before the
            // machine is built with an empty PROM.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun2.Sun2Machine));
            Report("Sun2      ", new RetroCore.Machines.Sun2.Sun2Machine());

            // A machine that boots and is known good, for comparison.
            Report("Dragon64  ", new RetroCore.Machines.Dragon.Dragon64Machine());

            Assert.Pass("Diagnostic report written to the test output.");
        }
    }
}
