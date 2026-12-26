//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Calls <see cref="MachineBase.Run"/> the way the engine's run loop does, but WITHOUT the
    /// engine's bare <c>catch</c>, and reports what comes out.
    ///
    /// <para>The engine swallows every exception from <c>Run</c> to keep the host thread alive. That
    /// is defensible, but it means a machine that throws on every tick produces a black window, no
    /// message, and no clue — which is exactly what MacClassic and Sun2 do (zero frames in ninety
    /// seconds). This shows whatever the loop is hiding.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [NonParallelizable]
    public class MachineRunThrowDiagTests
    {
        /// <summary>Run a machine for a few ticks with nothing swallowed.</summary>
        /// <param name="name">Machine label.</param>
        /// <param name="machine">The machine to drive.</param>
        /// <param name="budget">Instructions per tick, as the engine would compute.</param>
        private static void Probe(string name, MachineBase machine, int budget)
        {
            machine.Reset();

            for (int tick = 0; tick < 5; tick++)
            {
                try
                {
                    long executed = machine.Run(budget);
                    TestContext.Out.WriteLine(name + "  tick " + tick + ": ran " + executed
                        + " of " + budget + "   state=" + machine.RunState);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(name + "  tick " + tick + ": THREW "
                        + ex.GetType().Name + ": " + ex.Message);
                    TestContext.Out.WriteLine("      state=" + machine.RunState);

                    string trace = ex.StackTrace ?? string.Empty;
                    string[] lines = trace.Split('\n');
                    for (int i = 0; i < lines.Length && i < 6; i++)
                    {
                        TestContext.Out.WriteLine("      " + lines[i].Trim());
                    }
                    return;
                }
            }
        }

        [Test]
        public void ShowWhatTheRunLoopIsSwallowing()
        {
            Probe("MacClassic", new RetroCore.Machines.MacClassic.MacClassicMachine(), 130_560);
            // The Sun-2 holds no PROM bytes of its own: say plainly which file is missing before the
            // machine is built with an empty PROM.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun2.Sun2Machine));
            Probe("Sun2      ", new RetroCore.Machines.Sun2.Sun2Machine(), 17_000);
            Probe("MacIIci   ", new RetroCore.Machines.MacIIci.MacIIciMachine(), 416_666);

            Assert.Pass("Report written to the test output.");
        }
    }
}
