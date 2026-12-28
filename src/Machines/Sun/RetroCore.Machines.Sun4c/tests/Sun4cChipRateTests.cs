//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.CPU.SPARC;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Every timed chip of every Sun-4c model does what its document says in the processor's own
    /// time, measured through <see cref="Sun4cMachine.Run"/>.
    /// </summary>
    [TestFixture]
    public class Sun4cChipRateTests
    {
        private const uint CounterBase = 0xF300_0000;
        private const uint FloppyBase = 0xF720_0000;
        private const uint KeyboardChipBase = 0xF000_0000;
        private const uint LanceBase = 0xF8C0_0000;
        private const uint SerialChipBase = 0xF100_0000;

        private static readonly string[] Models = { "ss1", "ss1+", "ss2", "ipc", "ipx", "elc", "slc" };

        // The IPC, ELC and SLC are built without the network chip, the ELC and SLC without SCSI.
        private static readonly string[] NetworkModels = { "ss1", "ss1+", "ss2", "ipx" };
        private static readonly string[] ScsiModels = { "ss1", "ss1+", "ss2", "ipc", "ipx" };

        [TestCaseSource(nameof(Models))]
        public void SchedulerTicks_AreTheProcessorsClocks(string model)
        {
            Sun4cMachine machine = CreateLoop(model);
            // The IPC, ELC and SLC have no cycle table here and no EPROM waits, so each instruction
            // takes one clock and a loop that counts instructions would look right.
            if (machine.Sparc.Timing == SparcTimingModel.OneCyclePerInstruction) machine.Sparc.Timing = SparcTimingModel.CY7C601;
            long cycles = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            long executed = machine.Run(3000);

            long clocks = machine.Cpu.TotalCycles - cycles;
            Assert.That(clocks, Is.GreaterThan(executed), "a jump takes more than one clock");
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(clocks));
        }

        [TestCaseSource(nameof(Models))]
        public void ProcessorClock_IsTheModels(string model)
        {
            Sun4cMachine machine = CreateLoop(model);

            Assert.That(machine.CpuClockHz, Is.EqualTo((double)machine.Config.CpuClockHz));
        }

        [Test]
        public void Breakpoint_StopsTheChipsWithTheProcessor()
        {
            Sun4cMachine machine = CreateLoop("ss2");
            machine.Run(100);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            machine.Cpu.Debugger = new SunChipRates.OneBreakpoint(machine.Sparc.State.PC);

            long executed = machine.Run(1000);

            Assert.That(executed, Is.Zero, "nothing ran");
            Assert.That(machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticks), "time stands still");
        }

        [TestCaseSource(nameof(Models))]
        public void SerialPortsChip_CountsAtItsFourPointNineMegahertzClock(string model)
        {
            Sun4cMachine machine = CreateLoop(model);

            Assert.That(SunChipRates.SerialZeroCounts(machine, machine.SccConsole, SerialChipBase), Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(Models))]
        public void KeyboardAndMouseChip_CountsAtItsFourPointNineMegahertzClock(string model)
        {
            Sun4cMachine machine = CreateLoop(model);

            Assert.That(SunChipRates.SerialZeroCounts(machine, machine.SccKeyboard, KeyboardChipBase), Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(Models))]
        public void Mouse_SendsTwentyFourPacketsASecond(string model)
        {
            Sun4cMachine machine = CreateLoop(model);

            Assert.That(SunChipRates.MousePackets(machine, machine.Mouse), Is.InRange(23, 25));
        }

        // The counters count microseconds in bits 30:10 (S4 Chip Set, counter/timers).
        [Test]
        public void CounterTimer_ReachesAOneMillisecondLimitAThousandTimesASecond(
            [ValueSource(nameof(Models))] string model, [Values(0u, 1u)] uint counter)
        {
            Sun4cMachine machine = CreateLoop(model);
            uint limit = CounterBase + (counter * 8) + 4;
            const uint Value = 1000u << 10;
            for (int i = 0; i < 4; i++) machine.CounterTimer.WriteByte(limit + (uint)i, (byte)(Value >> (24 - (8 * i))));

            int reached = 0;
            long end = machine.Cpu.TotalCycles + (long)(machine.CpuClockHz / 10);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(4);
                if ((machine.CounterTimer.PeekByte(limit) & 0x80) == 0) continue;
                reached++;
                for (int i = 0; i < 4; i++) machine.CounterTimer.ReadByte(limit + (uint)i);     // takes L back
            }

            Assert.That(reached, Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(Models))]
        public void ClockChip_MovesOneSecondInAMachineSecond(string model)
        {
            Sun4cMachine machine = CreateLoop(model);
            uint seconds = machine.Nvram.StartAddress + 0x7F9;
            int before = FromBcd(machine.Nvram.ReadByte(seconds));

            SunChipRates.RunSeconds(machine, 2.5);

            Assert.That((FromBcd(machine.Nvram.ReadByte(seconds)) - before + 60) % 60, Is.EqualTo(2));
        }

        [TestCaseSource(nameof(NetworkModels))]
        public void NetworkChip_LooksForWorkEverySixteenHundredMicroseconds(string model)
        {
            Sun4cMachine machine = CreateLoop(model);
            Assert.That(machine.Lance, Is.Not.Null);

            int polls = SunChipRates.NetworkPolls(machine, machine.Lance!, LanceBase);

            Assert.That(polls, Is.InRange(SunChipRates.NetworkPollsPerSecond - 1, SunChipRates.NetworkPollsPerSecond + 1));
        }

        [TestCaseSource(nameof(ScsiModels))]
        public void ScsiChip_GivesAnEmptyTargetUpAfterItsOwnClocks(string model)
        {
            Sun4cMachine machine = CreateLoop(model);
            Assert.That(machine.EspBoard, Is.Not.Null);

            double seconds = SunChipRates.SelectionTimeout(machine, machine.EspBoard!, out long clocks);

            double expected = clocks / (double)machine.EspBoard!.ClockHz;
            Assert.That(seconds, Is.InRange(expected, expected * 1.005));
        }

        [TestCaseSource(nameof(Models))]
        public void FloppyController_EndsItsFirstPollingLoopInTime(string model)
        {
            // Up to 250 us at 250 Kbps (82077 data sheet, section 8.1); the model takes all of it.
            // The reset is bit 7 of the data rate register, with rate 2, 250 Kbps, beside it.
            Sun4cMachine machine = CreateLoop(model);

            double seconds = SunChipRates.FloppyPollingLoop(machine, machine.FloppyController, FloppyBase, Intel82072.DSR_RESET | 0x02);

            Assert.That(seconds, Is.InRange(250e-6, 260e-6));
        }

        [TestCaseSource(nameof(Models))]
        public void Picture_IsRefreshedSixtySixTimesASecond(string model)
        {
            Sun4cMachine machine = CreateLoop(model);

            Assert.That(SunChipRates.Pictures(machine, machine.Display), Is.InRange(65, 67));
        }

        /// <summary>
        /// A machine whose boot PROM only jumps to its own start, so the processor counts time and
        /// touches no chip.
        /// </summary>
        private static Sun4cMachine CreateLoop(string model)
        {
            uint[] words = { 0x81C0_0000u, 0x0100_0000u };      // jmpl %g0 + %g0, %g0 ; nop
            byte[] prom = new byte[256 * 1024];
            for (int i = 0; i < words.Length; i++)
            {
                prom[4 * i] = (byte)(words[i] >> 24);
                prom[(4 * i) + 1] = (byte)(words[i] >> 16);
                prom[(4 * i) + 2] = (byte)(words[i] >> 8);
                prom[(4 * i) + 3] = (byte)words[i];
            }

            Sun4cMachine machine = new Sun4cMachine(model, prom);
            machine.Reset();
            return machine;
        }

        private static int FromBcd(byte value) => ((value >> 4) * 10) + (value & 0x0F);
    }
}
