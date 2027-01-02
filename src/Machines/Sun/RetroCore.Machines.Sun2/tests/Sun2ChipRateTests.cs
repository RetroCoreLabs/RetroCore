//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.SCSI;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Chips.Amd;
using RetroCore.Chips.NationalSemi;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun2.Tests.Fixtures;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Every timed chip of the Sun-2 does what its document says in one second of the machine's
    /// own time, measured through <see cref="Sun2Machine.Run"/>.
    /// </summary>
    /// <remarks>
    /// The run loop used to give the chips one clock per instruction, while their rates were worked
    /// out for processor clocks. An instruction takes 4 clocks or more, so every chip ran several
    /// times slow. Tests that called the scheduler themselves could not see it.
    /// </remarks>
    [TestFixture]
    public class Sun2ChipRateTests
    {
        internal const uint LoopEntry = 0x00EF_0100;

        /// <summary>Channel A control port of the serial console chip, at OBIO 0x2000: A2 picks channel A, A1 clear is the control port.</summary>
        private const uint SerialControlA = 0x00_2000 + 4;

        [TestCase("120")]
        [TestCase("50")]
        public void SchedulerTicks_AreTheProcessorsClocks(string variant)
        {
            Sun2Machine machine = CreateLoop(variant);
            long cycles = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            RunOneSecond(machine);

            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - cycles));
        }

        [Test]
        public void Breakpoint_StopsTheChipsWithTheProcessor()
        {
            Sun2Machine machine = CreateLoop("120");
            machine.Run(100);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            machine.Cpu.Debugger = new OneBreakpoint(LoopEntry);

            long executed = machine.Run(1000);

            Assert.Multiple(() =>
            {
                Assert.That(executed, Is.Zero, "nothing ran");
                Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
                Assert.That(machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticks), "time stands still");
            });
        }

        [Test]
        public void SerialChip_CountsAtItsFourPointNineMegahertzClock()
        {
            // Sun-2 Architecture Manual (15 December 1983), section 6.6, page 15: the serial chips
            // run on 4.9152 MHz. A generator reaches zero every time constant + 2 clocks.
            Sun2Machine machine = CreateLoop("120");
            StartBaudRateGenerator(machine.SccSerial, SerialControlA, 49_152 - 2);

            Assert.That(CountZeroCounts(machine, machine.SccSerial, SerialControlA), Is.InRange(99, 101));
        }

        [Test]
        public void TimerChip_GivesTheFiftyHertzSunOsAsksFor()
        {
            // The mode and load SunOS 4.0.3 writes to counter 2: count F2 (F1 / 16), reload with
            // 6144. With F1 = 4.9152 MHz that is 4915200 / 16 / 6144 = 50 a second.
            Sun2Machine machine = CreateLoop("120");
            int fired = 0;
            machine.Stc.OnInterruptTimer += (bool state, byte timer) =>
            {
                if (state && timer == 2) fired++;
            };
            WriteTimerCommand(machine.Stc, 0x00EF);     // 16-bit data bus
            WriteTimerCommand(machine.Stc, 0x0002);     // point at counter 2's mode register
            WriteTimerData(machine.Stc, 0x0C22);
            WriteTimerData(machine.Stc, 6144);
            WriteTimerCommand(machine.Stc, 0x0062);     // load and arm counter 2

            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                WriteTimerCommand(machine.Stc, 0x00E2); // clear output 2, as the kernel's handler does
            }

            Assert.That(fired, Is.InRange(49, 51));
        }

        [Test]
        public void ClockChip_MovesOneSecondInAMachineSecond()
        {
            Sun2Machine machine = CreateLoop("120");
            for (int i = 0; i < 7; i++) RunOneSecond(machine);

            // Noon plus seven seconds (Sun2TestFixtureFactory.TestClock); register 2 is the seconds
            // counter, register 1 tenths and hundredths (MM58167B data sheet, "Real Time Counter").
            Assert.That(machine.Rtc.Read(2 * 2), Is.EqualTo((byte)0x07));
            Assert.That(machine.Rtc.Read(1 * 2), Is.LessThan((byte)0x02));
        }

        [Test]
        public void ClockChip_OfTheApp_StartsAtTheHostsTimeAndThenFollowsTheMachine()
        {
            // The clock is set at power-on; after that only machine time moves it.
            Sun2Machine machine = new Sun2Machine("120", LoopProm(LoopEntry));
            DateTime made = DateTime.Now;
            int first = ClockSecondOfDay(machine);
            for (int i = 0; i < 12; i++) RunOneSecond(machine);

            const int DaySeconds = 24 * 60 * 60;
            int hostSecond = (int)made.TimeOfDay.TotalSeconds;
            Assert.That((hostSecond - first + DaySeconds) % DaySeconds, Is.LessThan(10), "set from the host at power-on");
            Assert.That((ClockSecondOfDay(machine) - first + DaySeconds) % DaySeconds, Is.InRange(11, 13));
        }

        [Test]
        public void Picture_IsRefreshedSixtySixTimesASecond()
        {
            // 1152 x 900 at 66 Hz: Sun Field Engineer Handbook, Volume I, December 1990, monitor pages.
            Sun2Machine machine = CreateLoop("120");
            long before = machine.BwTwo.GetDisplayStatistics().FrameCount;

            RunOneSecond(machine);

            Assert.That(machine.BwTwo.GetDisplayStatistics().FrameCount - before, Is.InRange(65, 67));
        }

        [Test]
        public void ScsiBoard_TakesOnePointFiveMegabytesASecond()
        {
            // ASSUMPTION: no document at hand gives the Sun-2 board's own rate. 1.5 million bytes a
            // second is the asynchronous rate of the parts of its day (NCR 5380 Design Manual,
            // May 1985, "Maximum Transfer Rate").
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            DataInTimer timer = new DataInTimer(machine);
            machine.Scsi!.Bus.AttachMonitor(timer);
            string disk = Path.Combine(TestContext.CurrentContext.WorkDirectory, "sun2-rate-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(disk, new byte[1024 * 1024]);
            Assert.That(machine.MountFile("scsi", 0, disk, readOnly: true), Is.True);

            // The PROM's own start reads block 0 of the disk after its self test.
            for (int i = 0; i < 4000 && timer.BlockClocks.Count == 0; i++) machine.Run(10_000);
            machine.Unmount("scsi", 0);
            File.Delete(disk);

            Assert.That(timer.BlockClocks.Count, Is.GreaterThan(0), "the PROM reads block 0");
            double expected = 511 * machine.CpuClockHz / 1_500_000.0;
            Assert.That(timer.BlockClocks[0], Is.InRange(expected * 0.99, expected * 1.01));
        }

        /// <summary>
        /// A machine that only counts time.
        /// </summary>
        private static Sun2Machine CreateLoop(string variant)
        {
            return new Sun2Machine(variant, LoopProm(LoopEntry), Sun2TestFixtureFactory.TestClock);
        }

        private static int ClockSecondOfDay(Sun2Machine machine)
        {
            return FromBcd(machine.Rtc.Read(4 * 2)) * 3600 + FromBcd(machine.Rtc.Read(3 * 2)) * 60
                + FromBcd(machine.Rtc.Read(2 * 2));
        }

        private static int FromBcd(byte value)
        {
            return (value >> 4) * 10 + (value & 0x0F);
        }

        private static void WriteTimerCommand(Am9513STC timer, ushort command)
        {
            timer.Write(2, (byte)(command >> 8));
            timer.Write(3, (byte)command);
        }

        private static void WriteTimerData(Am9513STC timer, ushort data)
        {
            timer.Write(0, (byte)(data >> 8));
            timer.Write(1, (byte)data);
        }

        /// <summary>
        /// A boot PROM whose reset vectors point at one instruction that branches to itself, so the
        /// processor counts time and touches no chip.
        /// </summary>
        /// <param name="entry">
        /// The address the reset vector gives, inside the PROM.
        /// </param>
        /// <returns>
        /// The PROM bytes.
        /// </returns>
        internal static byte[] LoopProm(uint entry)
        {
            byte[] prom = new byte[0x8000];
            prom[2] = 0x10;                       // stack pointer 0x00001000
            prom[4] = (byte)(entry >> 24);
            prom[5] = (byte)(entry >> 16);
            prom[6] = (byte)(entry >> 8);
            prom[7] = (byte)entry;
            int at = (int)(entry & 0xFFFF);
            prom[at] = 0x60;                      // BRA.S to itself
            prom[at + 1] = 0xFE;
            return prom;
        }

        /// <summary>
        /// Starts channel A's baud rate generator with the zero count interrupt and nothing else.
        /// </summary>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="control">
        /// The address of channel A's control port.
        /// </param>
        /// <param name="timeConstant">
        /// The generator's time constant.
        /// </param>
        private static void StartBaudRateGenerator(Z8530SCC scc, uint control, ushort timeConstant)
        {
            WriteSccRegister(scc, control, 12, (byte)timeConstant);
            WriteSccRegister(scc, control, 13, (byte)(timeConstant >> 8));
            WriteSccRegister(scc, control, 14, 0x01);   // generator on
            WriteSccRegister(scc, control, 15, 0x02);   // zero count interrupt
            WriteSccRegister(scc, control, 1, 0x01);    // external and status interrupts
            WriteSccRegister(scc, control, 9, 0x08);    // master interrupt enable
        }

        private static void WriteSccRegister(Z8530SCC scc, uint control, byte register, byte value)
        {
            // Registers 8 and up need the "point high" command, 1 in bits 5-3 of register 0.
            scc.WriteByte(control, (byte)((register & 7) | (register >= 8 ? 0x08 : 0)));
            scc.WriteByte(control, value);
        }

        /// <summary>
        /// Counts the generator's zero counts in one second of machine time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="control">
        /// The address of channel A's control port.
        /// </param>
        /// <returns>
        /// The number of zero counts.
        /// </returns>
        private static int CountZeroCounts(MachineBase machine, Z8530SCC scc, uint control)
        {
            int zeroCounts = 0;
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                if (!scc.HasPendingInterrupt) continue;
                zeroCounts++;
                scc.WriteByte(control, 0x10);           // reset external and status interrupts
            }

            return zeroCounts;
        }

        /// <summary>
        /// Runs the machine for one second of its own time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        private static void RunOneSecond(MachineBase machine)
        {
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end) machine.Run(16);
        }

        /// <summary>
        /// Notes when each byte of a DATA IN phase is taken, in machine clocks.
        /// </summary>
        private sealed class DataInTimer : IScsiBusMonitor
        {
            private readonly MachineBase _machine;
            private long _first;
            private int _bytes;

            public DataInTimer(MachineBase machine)
            {
                _machine = machine;
            }

            /// <summary>Clocks from the first to the last byte of each 512-byte block.</summary>
            public List<long> BlockClocks { get; } = new List<long>();

            /// <inheritdoc/>
            public void OnBusEdge(SCSIControl previous, SCSIControl current, byte data)
            {
                if (((uint)current & 7u) != (uint)SCSIControl.PhaseDataIn || (current & SCSIControl.Busy) == 0)
                {
                    _bytes = 0;
                    return;
                }

                bool taken = (current & SCSIControl.Acknowledge) != 0 && (previous & SCSIControl.Acknowledge) == 0;
                if (!taken) return;
                long now = _machine.DeviceScheduler!.CurrentTick;
                if (_bytes == 0) _first = now;
                _bytes++;
                if (_bytes != 512) return;
                BlockClocks.Add(now - _first);
                _bytes = 0;
            }
        }

        /// <summary>
        /// A debugger with one breakpoint.
        /// </summary>
        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            /// <inheritdoc/>
            public bool HasBreakpoints => true;

            /// <inheritdoc/>
            public bool ShouldBreak(uint pc) => pc == _address;

            /// <inheritdoc/>
            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
