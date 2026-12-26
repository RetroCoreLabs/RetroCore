//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A pause with a notice (<see cref="EmulationEngine.PauseWithNotice"/>, what the memory limit
    /// uses): the machine stops, the reason is on the screen, and carrying on takes it away.
    /// </summary>
    [TestFixture]
    public sealed class PauseWithNoticeTests
    {
        private static readonly List<string> s_lines = new List<string> { "In use: 4100 MB." };

        [Test]
        public void Pause_StopsTheRunLoopAndShowsWhy()
        {
            using EmulationEngine engine = new EmulationEngine();
            List<bool> changes = new List<bool>();
            engine.OnRunStateChanged += running => changes.Add(running);

            engine.PauseWithNotice("Machine paused", s_lines);

            Assert.That(engine.AutoRun, Is.False);
            Assert.That(engine.HasNotice, Is.True);
            Assert.That(engine.NoticeText, Does.Contain("Machine paused").And.Contain("4100 MB"));
            Assert.That(changes, Is.EqualTo(new[] { false }));
        }

        [Test]
        public void CarryingOn_RunsAndTakesTheNoticeAway()
        {
            using EmulationEngine engine = new EmulationEngine();
            engine.PauseWithNotice("Machine paused", s_lines);

            engine.SetAutoRun(true);

            Assert.That(engine.AutoRun, Is.True);
            Assert.That(engine.HasNotice, Is.False);

            // An ordinary pause after it is an ordinary pause: a reset does not run the machine.
            engine.SetAutoRun(false);
            Assert.That(engine.ClearFault(), Is.False);
            Assert.That(engine.AutoRun, Is.False);
        }

        [Test]
        public void PausedMachine_RunsNothingUntilTheUserCarriesOn()
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = new CountingMachine(new NullBus());
            engine.AttachMachine(machine);

            engine.TickFrame();
            engine.PauseWithNotice("Machine paused", s_lines);
            long atPause = machine.Slices;
            for (int i = 0; i < 20; i++) engine.TickFrame();
            Assert.That(machine.Slices, Is.EqualTo(atPause));

            engine.SetAutoRun(true);
            engine.FullSpeed = true;
            engine.TickFrame();
            Assert.That(machine.Slices, Is.GreaterThan(atPause));
        }

        /// <summary>Counts how often it is run.</summary>
        private sealed class CountingMachine : MachineBase
        {
            public long Slices { get; private set; }

            public CountingMachine(ISystemBus bus) : base(bus, new IdleCpu(bus))
            {
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                Slices++;
                return maxInstructions;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A CPU that does nothing.</summary>
        private sealed class IdleCpu : CpuBase
        {
            public IdleCpu(ISystemBus bus) : base(bus)
            {
            }
        }
    }
}
