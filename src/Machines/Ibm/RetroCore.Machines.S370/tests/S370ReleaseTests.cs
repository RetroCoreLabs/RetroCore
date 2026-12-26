//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using RetroCore.TestHelpers;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The lowest layer of the release tests: an S/360 or S/370 machine alone, started, run and
    /// disposed several times, is released with its storage, and running it allocates nothing that
    /// grows with the time it runs.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class S370ReleaseTests
    {
        /// <summary>Starts and stops per test.</summary>
        private const int Rounds = 5;

        /// <summary>Machines started, run, with a panel watching, and disposed are released.</summary>
        /// <param name="system370">True for the System/370.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void A_disposed_machine_is_released(bool system370)
        {
            int handlers = ReleaseCheck.LoggerHandlers();
            ReleaseCheck check = new ReleaseCheck();
            for (int i = 0; i < Rounds; i++) StartRunDispose(check, system370, i);
            check.AssertReleased();
            Assert.That(ReleaseCheck.LoggerHandlers(), Is.EqualTo(handlers), "logger handlers");
        }

        /// <summary>
        /// Running allocates nothing: stopped, in a loop, in a loop with the panel watched, and
        /// taking program interruptions for ever (zeroed storage) with no log part on.
        /// </summary>
        [Test]
        public void Running_does_not_allocate_per_instruction()
        {
            string[] names = { "stopped", "loop", "loop, panel watched", "program interruptions, no log" };
            for (int c = 0; c < names.Length; c++)
            {
                using System370Machine m = new System370Machine();
                if (c > 0)
                {
                    // BC 15,X'200', or an operation exception for ever (zeroed storage).
                    if (c < 3)
                    {
                        m.MainStorage[0x200] = 0x47;
                        m.MainStorage[0x201] = 0xF0;
                        m.MainStorage[0x202] = 0x02;
                        m.S370.Registers.PC = 0x200;
                    }

                    if (c == 2) m.PanelValues.AddWatcher();
                    m.PressStartKey();
                }

                m.Run(100_000);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int r = 0; r < 10; r++) m.Run(100_000);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                TestContext.Out.WriteLine(names[c] + ": " + bytes + " bytes allocated in 1,000,000 instruction slots");
                Assert.That(bytes, Is.EqualTo(0), names[c]);
            }
        }

        /// <summary>Start, run and dispose one machine, remembering it.</summary>
        /// <param name="check">Remembers the objects.</param>
        /// <param name="system370">True for the System/370.</param>
        /// <param name="round">The round, for the names.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StartRunDispose(ReleaseCheck check, bool system370, int round)
        {
            S370MachineBase m = system370 ? new System370Machine() : new System360Machine();
            m.PanelValues.AddWatcher();
            m.PressStartKey();
            m.Run(20_000);
            m.PressStopKey();
            m.Run(1_000);
            string name = "round " + round;
            check.AddMachine(name, m);
            check.Add(name + " storage", m.MainStorage);
            check.Add(name + " panel values", m.PanelValues);
            m.Dispose();
        }
    }
}
