//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// <see cref="SCSIBus.Run"/> must do exactly what as many <see cref="SCSIBus.Clock"/> calls do,
    /// while it skips the clocks on which every device only counts its timer down.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SCSIBusRunTests
    {
        // What a test device does when its timer steps.
        private delegate void StepHandler();

        [Test]
        public void Run_OfADeviceThatIsNotACountdown_ClocksItEveryClock()
        {
            SCSIBus bus = new();
            PlainDevice dev = new(bus, 0);

            bus.Run(5);

            Assert.That(dev.ClockCalls, Is.EqualTo(5));
            Assert.That(bus.ClocksUntilWork(), Is.EqualTo(0));
        }

        [Test]
        public void ClocksUntilWork_IsTheClocksBeforeTheSoonestStep()
        {
            SCSIBus bus = new();
            TimerDevice a = new(bus, 0, "A");
            TimerDevice b = new(bus, 1, "B");
            a.Arm(9);    // steps on the 10th clock
            b.Arm(4);    // steps on the 5th clock

            Assert.That(bus.ClocksUntilWork(), Is.EqualTo(4));
        }

        [Test]
        public void ClocksUntilWork_WithNoTimer_IsForever()
        {
            SCSIBus bus = new();
            _ = new TimerDevice(bus, 0, "A");

            Assert.That(bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue));
        }

        // Timers that start each other, in both list orders, run in uneven batches: every step must
        // land on the same clock as with one Clock per clock.
        [Test]
        public void Run_InBatches_StepsOnTheSameClocksAsClockByClock()
        {
            List<string> reference = RunChain(clockByClock: true);
            List<string> batched = RunChain(clockByClock: false);

            Assert.That(reference.Count, Is.GreaterThan(20), "the chain must keep going");
            Assert.That(batched, Is.EqualTo(reference));
        }

        private static List<string> RunChain(bool clockByClock)
        {
            List<string> log = new();
            SCSIBus bus = new();
            TimerDevice a = new(bus, 0, "A") { StepLog = log };
            TimerDevice b = new(bus, 1, "B") { StepLog = log };
            TimerDevice c = new(bus, 2, "C") { StepLog = log };
            // A starts B (after it in the list) and itself; B starts A (before it) at 0 and C;
            // C starts nothing. A timer started for a later device counts on the same clock, one
            // for an earlier device on the next.
            a.OnStep = () => { b.Arm(3); a.Arm(11); };
            b.OnStep = () => { a.Arm(0); c.Arm(6); };
            a.Arm(10);

            int[] batches = { 1, 7, 50, 3, 139, 2, 98 };
            for (int i = 0; i < batches.Length; i++)
            {
                if (clockByClock)
                {
                    for (int k = 0; k < batches[i]; k++) bus.Clock();
                }
                else
                {
                    bus.Run(batches[i]);
                }
            }
            log.Add($"A at {a.ClocksSeen} ticks {a.Ticks}, B at {b.ClocksSeen} ticks {b.Ticks}, C at {c.ClocksSeen} ticks {c.Ticks}");
            return log;
        }

        // A device whose clock is not a countdown: the bus cannot skip it.
        private sealed class PlainDevice : SCSIDevice
        {
            public int ClockCalls;

            public PlainDevice(SCSIBus bus, byte scsiId) : base(bus, scsiId) { DeviceName = "PLAIN"; }

            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void ControlLinesChanged() { }
            internal override void Clock() { ClockCalls++; }
        }

        // The timer of a full SCSI device: steps on the clock that finds it at 0 or below.
        private sealed class TimerDevice : SCSIDevice
        {
            private readonly string _name;
            private bool _enabled;

            public List<string>? StepLog;
            public StepHandler? OnStep;
            public long ClocksSeen;
            public int Ticks;

            public TimerDevice(SCSIBus bus, byte scsiId, string name) : base(bus, scsiId)
            {
                DeviceName = name;
                _name = name;
            }

            public void Arm(int ticks)
            {
                _enabled = true;
                Ticks = ticks;
            }

            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void ControlLinesChanged() { }

            internal override void Clock()
            {
                ClocksSeen++;
                if (_enabled && Ticks-- <= 0)
                {
                    _enabled = false;
                    StepLog?.Add($"{_name} steps on clock {ClocksSeen}");
                    OnStep?.Invoke();
                }
            }

            internal override long ClocksUntilStep()
            {
                if (!_enabled) return long.MaxValue;
                return Ticks <= 0 ? 1 : (long)Ticks + 1;
            }

            internal override void SkipClocks(long clocks)
            {
                ClocksSeen += clocks;
                if (_enabled) Ticks -= (int)clocks;
            }
        }
    }
}
