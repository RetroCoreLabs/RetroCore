//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.C128;
using RetroCore.Machines.C64;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// A disk drive runs on its own crystal: the cycles its processor makes in a second of machine
    /// time are the drive's 1 or 2 million, whatever the clock of the computer it hangs on.
    /// </summary>
    /// <remarks>
    /// The drives run their real ROMs. The cycles are counted by the drive's processor and the time by
    /// the scheduler, so nothing here depends on how the drive board shares out its cycles.
    /// </remarks>
    [TestFixture]
    public sealed class LleDriveClockTests
    {
        // ── Constants ──

        private const string Fast1571 = "1571 at 2 MHz";

        // 17.734475 MHz / 18, rounded as the machines declare it.
        private const int PalHz = 985_248;

        // 14.31818 MHz / 14. No machine of this program has an NTSC clock yet, so only the bus is run at it.
        private const int NtscHz = 1_022_727;

        // The ROM's first second goes by before the count starts.
        private const int WarmUpSeconds = 1;

        // The C128's start-up clears FAST; it is over by now (the test checks that FAST held).
        private const int C128StartSeconds = 4;

        private const int CountedSeconds = 1;

        // The count starts and stops inside an instruction. The longest thing the processor does in one
        // step is an interrupt entry or an instruction of 7 or 8 cycles; one of them at each end.
        private const int EndCycles = 16;

        // ── Tests ──

        /// <summary>A bus on a scheduler of the PAL and of the NTSC clock.</summary>
        /// <param name="model">
        /// The drive.
        /// </param>
        /// <param name="busHz">
        /// The clock of the computer.
        /// </param>
        /// <param name="driveHz">
        /// The clock of the drive's processor.
        /// </param>
        [TestCase("1541", PalHz, 1_000_000)]
        [TestCase("1541", NtscHz, 1_000_000)]
        [TestCase("1571", PalHz, 1_000_000)]
        [TestCase("1571", NtscHz, 1_000_000)]
        [TestCase(Fast1571, PalHz, 2_000_000)]
        [TestCase(Fast1571, NtscHz, 2_000_000)]
        [TestCase("1581", PalHz, 2_000_000)]
        [TestCase("1581", NtscHz, 2_000_000)]
        [TestCase("CMD HD", PalHz, 2_000_000)]
        [TestCase("CMD HD", NtscHz, 2_000_000)]
        public void OnTheBus_TheDriveKeepsItsOwnClock(string model, int busHz, int driveHz)
        {
            IECBus bus = new IECBus();
            LleDriveBoard drive = CreateDrive(model);
            bus.AddDevice(drive);
            DeviceScheduler scheduler = new DeviceScheduler(busHz);
            scheduler.RegisterDeviceByFrequency(bus, busHz, "IEC bus");
            drive.Reset();

            AssertDriveClock(model, drive, scheduler, busHz, driveHz, () => scheduler.ProcessTicks(1000));
        }

        /// <summary>The drives on a C64.</summary>
        /// <param name="model">
        /// The drive.
        /// </param>
        /// <param name="driveHz">
        /// The clock of the drive's processor.
        /// </param>
        [TestCase("1541", 1_000_000)]
        [TestCase("1571", 1_000_000)]
        [TestCase(Fast1571, 2_000_000)]
        [TestCase("1581", 2_000_000)]
        [TestCase("CMD HD", 2_000_000)]
        public void OnAC64_TheDriveKeepsItsOwnClock(string model, int driveHz)
        {
            TestRoms.Require(typeof(C64Machine));
            using C64Machine c64 = new C64Machine();
            c64.Cpu.TurboMode = true;
            LleDriveBoard drive = CreateDrive(model);
            c64.IecBus.AddDevice(drive);

            AssertDriveClock(model, drive, c64.DeviceScheduler!, PalHz, driveHz, () => c64.Run(1000));
        }

        /// <summary>The drives on a C128. In FAST mode its processor runs twice as fast and the drive does not.</summary>
        /// <param name="model">
        /// The drive.
        /// </param>
        /// <param name="driveHz">
        /// The clock of the drive's processor.
        /// </param>
        /// <param name="fast">
        /// Whether the C128 runs in FAST mode.
        /// </param>
        [TestCase("1541", 1_000_000, false)]
        [TestCase("1541", 1_000_000, true)]
        [TestCase("1571", 1_000_000, false)]
        [TestCase("1571", 1_000_000, true)]
        [TestCase(Fast1571, 2_000_000, false)]
        [TestCase(Fast1571, 2_000_000, true)]
        [TestCase("1581", 2_000_000, false)]
        [TestCase("1581", 2_000_000, true)]
        [TestCase("CMD HD", 2_000_000, false)]
        [TestCase("CMD HD", 2_000_000, true)]
        public void OnAC128_TheDriveKeepsItsOwnClock(string model, int driveHz, bool fast)
        {
            TestRoms.Require(typeof(C128Machine));
            C128Machine c128 = new C128Machine();
            c128.Cpu.TurboMode = true;
            LleDriveBoard drive = CreateDrive(model);
            c128.IecBus.AddDevice(drive);
            RunSeconds(c128.DeviceScheduler!, PalHz, C128StartSeconds, () => c128.Run(1000));
            // $D030 bit 0: FAST.
            c128.Poke(0xD030, fast ? (byte)1 : (byte)0);

            AssertDriveClock(model, drive, c128.DeviceScheduler!, PalHz, driveHz, () => c128.Run(1000));
            Assert.That(c128.Fast, Is.EqualTo(fast), "the speed held during the count");
        }

        /// <summary>Two runs are the same to the cycle, and so is a run in pieces of another size.</summary>
        [Test]
        public void EveryRunIsTheSame()
        {
            long first = CyclesAfterOneSecond(1000);
            long again = CyclesAfterOneSecond(1000);
            long tickByTick = CyclesAfterOneSecond(1);
            Assert.That(again, Is.EqualTo(first));
            Assert.That(tickByTick, Is.EqualTo(first));
        }

        // ── Private methods ──

        private static long CyclesAfterOneSecond(int ticksPerPiece)
        {
            IECBus bus = new IECBus();
            LleDriveBoard drive = CreateDrive("1541");
            bus.AddDevice(drive);
            DeviceScheduler scheduler = new DeviceScheduler(PalHz);
            scheduler.RegisterDeviceByFrequency(bus, PalHz, "IEC bus");
            drive.Reset();
            for (int ticks = 0; ticks < 985_000; ticks += ticksPerPiece)
            {
                scheduler.ProcessTicks(ticksPerPiece);
            }
            return drive.Cpu.TotalCycles;
        }

        private static LleDriveBoard CreateDrive(string model)
        {
            switch (model)
            {
                case "1541":
                case "1571":
                    return LleDriveTestRig.CreateDrive(model);
                case Fast1571:
                    return LleDriveTestRig.CreateDrive("1571");
                case "1581":
                    return new Lle1581Drive(Lle1581TestHost.RequireRom(), 8);
                default:
                    return new CmdHdTestRig(CmdHdTestRig.SmallDiskSectors).Drive;
            }
        }

        private static void RunSeconds(DeviceScheduler scheduler, int busHz, int seconds, Action run)
        {
            long end = scheduler.CurrentTick + (long)seconds * busHz;
            while (scheduler.CurrentTick < end)
            {
                run();
            }
        }

        private static void AssertDriveClock(string model, LleDriveBoard drive, DeviceScheduler scheduler, int busHz, int driveHz, Action run)
        {
            RunSeconds(scheduler, busHz, WarmUpSeconds, run);
            if (model == Fast1571)
            {
                // The ROM turns this on through VIA 1 PA5 for the fast serial bus.
                drive.ClockMultiplier = 2;
            }
            int multiplier = drive.ClockMultiplier;
            long startTick = scheduler.CurrentTick;
            long startCycles = drive.Cpu.TotalCycles;
            RunSeconds(scheduler, busHz, CountedSeconds, run);
            long ticks = scheduler.CurrentTick - startTick;
            long cycles = drive.Cpu.TotalCycles - startCycles;

            Assert.That(drive.IsHalted, Is.False);
            Assert.That(drive.ClockMultiplier, Is.EqualTo(multiplier), "the ROM left the clock as it was during the count");
            TestContext.Out.WriteLine($"CLOCK {TestContext.CurrentContext.Test.Name}: {(double)cycles * busHz / ticks:F0} drive cycles a second");
            Assert.That(cycles, Is.EqualTo((double)ticks * driveHz / busHz).Within(EndCycles));
        }
    }
}
