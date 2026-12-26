//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// A machine that advertises a CPU clock on its <c>[Machine]</c> attribute must REPORT that
    /// clock through <see cref="MachineBase.CpuClockHz"/>, without a DeviceScheduler and without
    /// assigning the property itself.
    /// </summary>
    /// <remarks>
    /// This is the regression for the "cpuville Z80 is very slow and ignores the keyboard for
    /// many seconds" report (2026-09-04).
    ///
    /// The host paces a machine from its clock. <c>EmulationEngine</c> used to read ONLY
    /// <c>DeviceScheduler.CpuClockSpeed</c>, so any machine without a scheduler reported nothing
    /// and was paced by a fixed fallback of 17_000 instructions per frame — about 1.0M
    /// instructions/second whatever the machine's real speed. Twelve machines were in that state.
    /// Sun4c was the worst: a 20 MHz machine that DID declare its clock on the attribute, but
    /// nothing ever copied it into the property, so it ran at roughly a twentieth speed.
    ///
    /// The symptom does not look like "slow". The guest simply reaches everything later, which
    /// reads as a long blank start and a keyboard that ignores you.
    /// </remarks>
    [TestFixture]
    public class MachineClockDeclarationTests
    {
        [Test]
        public void AttributeDeclaredClock_IsReportedByTheMachine()
        {
            ClockDeclaringMachine machine = new ClockDeclaringMachine();

            Assert.That(machine.CpuClockHz, Is.EqualTo(4_000_000.0),
                "a machine declaring [Machine(CpuClockHz = ...)] must report it, so the host can pace it");
        }

        [Test]
        public void NoDeclaredClock_ReportsZeroSoTheHostKnowsItIsUnknown()
        {
            // Zero must stay distinguishable from a real clock: it is what tells the host to use
            // its fallback. Defaulting it to some arbitrary number would hide the gap.
            SilentMachine machine = new SilentMachine();

            Assert.That(machine.CpuClockHz, Is.EqualTo(0.0),
                "a machine declaring no clock must report 0, not a guess");
        }

        [Test]
        public void EnableDeviceScheduler_SetsTheClockToo()
        {
            // The scheduler's base rate IS the CPU clock, so enabling it must keep the two in
            // step — otherwise the machine could advertise one clock and be paced at another.
            SchedulerMachine machine = new SchedulerMachine();
            machine.TurnSchedulerOn(1_234_567.0);

            Assert.That(machine.CpuClockHz, Is.EqualTo(1_234_567.0));
            Assert.That(machine.DeviceScheduler, Is.Not.Null);
            Assert.That(machine.DeviceScheduler!.CpuClockSpeed, Is.EqualTo(1_234_567.0));
        }

        /// <summary>Declares a clock on the attribute and nothing in code.</summary>
        [Machine(Id = "clock-declaring", CpuClockHz = 4_000_000)]
        private sealed class ClockDeclaringMachine : MachineBaseTests.LoaderMarkerMachine
        {
        }

        /// <summary>Declares no clock at all.</summary>
        [Machine(Id = "silent")]
        private sealed class SilentMachine : MachineBaseTests.LoaderMarkerMachine
        {
        }

        /// <summary>Exposes the protected scheduler switch for the test.</summary>
        [Machine(Id = "scheduler-machine")]
        private sealed class SchedulerMachine : MachineBaseTests.LoaderMarkerMachine
        {
            /// <summary>Enable the device scheduler at the given rate.</summary>
            /// <param name="hz">Base rate in Hz.</param>
            public void TurnSchedulerOn(double hz) => EnableDeviceScheduler(hz);
        }
    }
}
