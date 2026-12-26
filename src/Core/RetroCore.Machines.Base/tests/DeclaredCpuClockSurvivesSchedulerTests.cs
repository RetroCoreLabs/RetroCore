//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Enabling the device scheduler must not overwrite a clock the machine has declared.
    /// </summary>
    /// <remarks>
    /// <para><b>The fault this pins</b></para>
    /// A machine's CPU clock is a HARDWARE fact — a Mac IIci is a 25 MHz machine. The scheduler's
    /// base is an EMULATOR fact: the rate at which the CPU core hands out ticks, which is lower
    /// when a core reports one tick per instruction rather than per cycle.
    ///
    /// <para>They used to be assumed identical, so enabling the scheduler set the CPU clock from
    /// its base. The moment a machine needed them to differ, the emulator's internal timebase
    /// silently replaced the hardware clock and the host displayed a 25 MHz Macintosh as a
    /// 6.25 MHz one.</para>
    /// </remarks>
    [TestFixture]
    public class DeclaredCpuClockSurvivesSchedulerTests
    {
        /// <summary>
        /// A machine that declares its clock keeps it when the scheduler runs at another rate.
        /// </summary>
        [Test]
        public void ADeclaredClock_IsNotReplacedByTheSchedulerBase()
        {
            DeclaringMachine machine = new DeclaringMachine();

            Assert.That(machine.CpuClockHz, Is.EqualTo(25_000_000.0),
                "the machine declared 25 MHz; the scheduler's 6.25 MHz timebase is how often the "
                + "CPU hands out ticks, not what the hardware runs at.");
            Assert.That(machine.DeviceScheduler!.CpuClockSpeed, Is.EqualTo(6_250_000.0),
                "the scheduler must still run at the base it was given.");
        }

        /// <summary>
        /// A machine that declares nothing still gets its clock from the scheduler.
        /// </summary>
        /// <remarks>
        /// Most machines pass their hardware clock straight to the scheduler and never set the
        /// property, so that convenience has to keep working.
        /// </remarks>
        [Test]
        public void AMachineThatDeclaresNothing_StillTakesTheSchedulerBase()
        {
            SilentMachine machine = new SilentMachine();

            Assert.That(machine.CpuClockHz, Is.EqualTo(2_000_000.0),
                "a machine that sets no clock of its own must still end up with one.");
        }

        /// <summary>A machine whose scheduler base differs from its hardware clock.</summary>
        private sealed class DeclaringMachine : MachineBase
        {
            /// <summary>Declares 25 MHz, then schedules at a quarter of it.</summary>
            public DeclaringMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                CpuClockHz = 25_000_000.0;
                EnableDeviceScheduler(6_250_000.0);
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions) => 0;

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A machine that lets the scheduler supply its clock.</summary>
        private sealed class SilentMachine : MachineBase
        {
            /// <summary>Schedules at 2 MHz and declares nothing.</summary>
            public SilentMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                EnableDeviceScheduler(2_000_000.0);
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions) => 0;

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }
    }
}
