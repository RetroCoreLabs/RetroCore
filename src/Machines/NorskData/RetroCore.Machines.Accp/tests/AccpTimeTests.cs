//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The card's CPU, serial chip and octobus run at their own clocks, in the same time.
    /// </summary>
    /// <remarks>
    /// The rates: the CPU 10 MHz (ND-05.020.01, chapter 5), the SCN2681 3.6864 MHz (its data sheet),
    /// an octobus frame 8 microseconds (ND-05.020.01, appendix 2). The tests write their own EPROM, so
    /// they need no firmware file.
    /// </remarks>
    [TestFixture]
    public sealed class AccpTimeTests
    {
        private const uint Program = 0x1000;
        private const uint Handler = 0x2000;
        private const uint HandlerFlag = AccpMachine.RamStart;

        // The registers of the SCN2681 on this card: register N is at 0xDD0000 + 2N + 1.
        private const uint DuartModeA = 0x00DD0001;
        private const uint DuartClockA = 0x00DD0003;
        private const uint DuartCommandA = 0x00DD0005;
        private const uint DuartDataA = 0x00DD0007;
        private const uint DuartInterrupt = 0x00DD000B;
        private const uint DuartControl = 0x00DD0009;
        private const uint DuartUpper = 0x00DD000D;
        private const uint DuartLower = 0x00DD000F;
        private const uint DuartStart = 0x00DD001D;
        private const uint DuartStop = 0x00DD001F;
        private const byte CounterReady = 0x08;

        private string _rom = "";

        /// <summary>Writes an EPROM with a loop, an octobus loop and a handler for the serial chip's interrupt.</summary>
        [SetUp]
        public void WriteRom()
        {
            byte[] rom = new byte[AccpMachine.RomSize];
            Put(rom, 0x0000, 0x0011, 0x7FF0, 0x0000, 0x1000);    // stack, program
            Put(rom, 0x0074, 0x0000, 0x2000);                    // level 5, the serial chip
            Put(rom, (int)Program, 0x4E71, 0x60FC);              // NOP, BRA back
            // MOVE.W #1,flag; TST.B stop register (takes the request away); RTE
            Put(rom, (int)Handler, 0x33FC, 0x0001, 0x0011, 0x0000, 0x4A39, 0x00DD, 0x001F, 0x4E73);
            _rom = Path.Combine(TestContext.CurrentContext.WorkDirectory, "accp-time-" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(_rom, rom);
        }

        /// <summary>Takes the EPROM file away.</summary>
        [TearDown]
        public void DeleteRom() => File.Delete(_rom);

        /// <summary>One scheduler tick is one CPU cycle, and a second has ten million.</summary>
        [Test]
        public void OneSchedulerTick_IsOneCpuCycle()
        {
            AccpMachine machine = Machine();
            Assert.That(machine.CpuClockHz, Is.EqualTo(10_000_000));
            Assert.That(machine.DeviceScheduler, Is.Not.Null);
            long ticks = machine.DeviceScheduler!.CurrentTick;

            long cycles = RunCycles(machine, 10_000_000);

            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(cycles));
        }

        /// <summary>
        /// The firmware's own timer setting gives 50 "counter ready" a second.
        /// </summary>
        /// <remarks>
        /// The firmware writes E0h to the control register (timer, from the crystal) and 9000h to the
        /// counter registers at 0x16A2-0x1714. The timer gives one "ready" for each two times through
        /// the count: 3,686,400 / (2 x 36,864) = 50.
        /// </remarks>
        [Test]
        public void SerialTimer_IsReadyFiftyTimesASecond()
        {
            AccpMachine machine = Machine();
            StartTimer(machine);

            int ready = 0;
            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < 10_000_000)
            {
                RunCycles(machine, 1000);
                if ((machine.Bus.ReadMemory(DuartInterrupt) & CounterReady) == 0) continue;
                ready++;
                machine.Bus.ReadMemory(DuartStop);
            }

            Assert.That(ready, Is.EqualTo(50).Within(1));
        }

        /// <summary>A frame sent into the loopback is back after eight frame times: 64 microseconds.</summary>
        [Test]
        public void OctobusLoopback_TakesEightFrameTimes()
        {
            AccpMachine machine = Machine();
            RunCycles(machine, 5000);
            machine.Bus.WriteMemory(AccpMachine.OctobusTxDataAddress, 0x12);
            machine.Bus.WriteMemory(AccpMachine.OctobusTxDataAddress + 1, 0x34);
            Assert.That(machine.Obcon.PendingReplyCount, Is.EqualTo(1));

            long start = machine.Cpu.TotalCycles;
            while (!machine.Obcon.ReceiveAvailable && machine.Cpu.TotalCycles - start < 100_000) machine.Run(1);

            // The frame clock does not start with the frame, so the first of the eight is a part of one.
            Assert.That(machine.Cpu.TotalCycles - start, Is.EqualTo(600).Within(60), "10 cycles a microsecond");
        }

        /// <summary>A CPU that waits in STOP is woken by the serial timer: time goes on while it waits.</summary>
        [Test]
        public void Stop_WaitsForTheSerialTimer()
        {
            AccpMachine machine = Machine();
            StartTimer(machine);
            machine.Bus.WriteMemory(DuartInterrupt, CounterReady);    // the mask register
            WriteWord(machine, HandlerFlag + 0x100, 0x4E72);          // STOP #$2000, BRA to itself
            WriteWord(machine, HandlerFlag + 0x102, 0x2000);
            WriteWord(machine, HandlerFlag + 0x104, 0x60FE);
            machine.MC68K.State.PC = HandlerFlag + 0x100;

            long start = machine.Cpu.TotalCycles;
            while (machine.ReadWordBE(HandlerFlag) == 0 && machine.Cpu.TotalCycles - start < 1_000_000) machine.Run(10);

            Assert.That(machine.ReadWordBE(HandlerFlag), Is.EqualTo(1), "the handler ran");
            Assert.That(machine.Cpu.TotalCycles - start, Is.EqualTo(200_000).Within(500), "a fiftieth of a second");
        }

        /// <summary>The serial timer runs again after switching off and on.</summary>
        [Test]
        public void SerialTimer_RunsAfterSwitchingOffAndOn()
        {
            AccpMachine machine = Machine();
            StartTimer(machine);
            RunCycles(machine, 3_000_000);

            machine.ColdReset();
            Assert.That(machine.DeviceScheduler!.CurrentTick, Is.Zero);
            StartTimer(machine);
            RunCycles(machine, 210_000);

            Assert.That(machine.Bus.ReadMemory(DuartInterrupt) & CounterReady, Is.Not.Zero);
        }

        /// <summary>
        /// Data breakpoints in both forms, on RAM and on the mode register of the serial chip.
        /// </summary>
        [Test]
        public void ADataBreakpoint_StopsInBothForms()
        {
            AccpMachine machine = Machine();
            const uint Code = AccpMachine.RamStart + 0x200;
            DataBreakpointFormsCheck.Run(machine, machine.MC68K, AccessLoop.For68000(Code, Code + 0x100, DuartModeA, 0x13));
        }

        /// <summary>At a breakpoint the machine is paused, and no time goes by.</summary>
        [Test]
        public void Breakpoint_PausesTheMachine()
        {
            AccpMachine machine = Machine();
            machine.Cpu.Debugger = new OneBreakpoint(Program + 2);
            long cycles = machine.Cpu.TotalCycles;

            Assert.That(machine.Run(1000), Is.EqualTo(1));

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.Cpu.TotalCycles - cycles, Is.EqualTo(4), "NOP");
            Assert.That(machine.DeviceScheduler!.CurrentTick, Is.EqualTo(machine.Cpu.TotalCycles));
        }

        /// <summary>
        /// The bus activity window sees each instruction fetch, read and write of the program.
        /// </summary>
        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            AccpMachine machine = Machine();
            BusSeesEveryAccessCheck.Run(machine, machine.MC68K, AccpMachine.RamStart + 0x1000, AccpMachine.RamStart + 0x1000);
        }

        /// <summary>
        /// The console runs at 9600 baud, 7 data bits, parity and 2 stop bits: 11 bits, 11,458 CPU
        /// cycles, for each character, out and in.
        /// </summary>
        [Test]
        public void ConsoleCharacters_TakeTheirTimeOnTheLine()
        {
            const double Character = 11 * 10_000_000.0 / 9600;
            AccpMachine machine = Machine();
            SetUpConsole(machine);

            machine.Bus.WriteMemory(DuartDataA, 0x41);
            machine.Bus.WriteMemory(DuartDataA, 0x42);
            long start = machine.Cpu.TotalCycles;
            while (machine.ConsoleText.Length < 2 && machine.Cpu.TotalCycles - start < 1_000_000) machine.Run(1);
            Assert.That(machine.Cpu.TotalCycles - start, Is.EqualTo(2 * Character).Within(20), "two out");

            for (byte i = 1; i <= 3; i++) machine.PrimaryConsole.TryWriteByte(i);
            start = machine.Cpu.TotalCycles;
            while (machine.Duart.GetReceiveCount(0) < 3 && machine.Cpu.TotalCycles - start < 1_000_000) machine.Run(1);
            Assert.That(machine.Cpu.TotalCycles - start, Is.EqualTo(3 * Character).Within(20), "three in");
        }

        /// <summary>The reset line reaches the serial chip and the octobus, not only the CPU.</summary>
        [Test]
        public void Reset_ReachesTheChips()
        {
            AccpMachine machine = Machine();
            SetUpConsole(machine);
            machine.Bus.WriteMemory(DuartInterrupt, 0x22);
            machine.Duart.ReceiveByte(0, 0x41);
            Assert.That(machine.Duart.InterruptAsserted, Is.True);
            machine.Bus.WriteMemory(AccpMachine.OctobusTxDataAddress, 0x12);
            machine.Bus.WriteMemory(AccpMachine.OctobusTxDataAddress + 1, 0x34);
            Assert.That(machine.Obcon.PendingReplyCount, Is.EqualTo(1));

            machine.Reset();

            Assert.That(machine.Duart.InterruptMask, Is.Zero);
            Assert.That(machine.Duart.InterruptAsserted, Is.False);
            Assert.That(machine.Duart.IsReceiverEnabled(0), Is.False);
            Assert.That(machine.Obcon.PendingReplyCount, Is.Zero);
        }

        /// <summary>The instruction that hits a data breakpoint has run, so its time goes by for the chips too.</summary>
        [Test]
        public void DataBreakpoint_LosesNoTime() => BreakpointCheck.DataBreakpointLosesNoTime(Machine());

        // Channel A the way the card's firmware sets it up.
        private static void SetUpConsole(AccpMachine machine)
        {
            machine.Bus.WriteMemory(DuartControl, 0xE0);
            machine.Bus.WriteMemory(DuartModeA, 0x02);
            machine.Bus.WriteMemory(DuartModeA, 0x0F);
            machine.Bus.WriteMemory(DuartClockA, 0xBB);
            machine.Bus.WriteMemory(DuartCommandA, 0x05);
        }

        private AccpMachine Machine() => new AccpMachine(new AccpMachineConfig { RomPath = _rom });

        // The values the card's firmware writes, and a start command so that the count begins here.
        private static void StartTimer(AccpMachine machine)
        {
            machine.Bus.WriteMemory(DuartControl, 0xE0);
            machine.Bus.WriteMemory(DuartUpper, 0x90);
            machine.Bus.WriteMemory(DuartLower, 0x00);
            machine.Bus.ReadMemory(DuartStart);
            machine.Bus.ReadMemory(DuartStop);
        }

        private static void Put(byte[] rom, int address, params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                rom[address + 2 * i] = (byte)(words[i] >> 8);
                rom[address + 2 * i + 1] = (byte)words[i];
            }
        }

        private static void WriteWord(AccpMachine machine, uint address, ushort value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)value);
        }

        private static long RunCycles(AccpMachine machine, long cycles)
        {
            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < cycles) machine.Run(10);
            return machine.Cpu.TotalCycles - start;
        }

        // A debugger with one breakpoint.
        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Machine();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(AccpMachine.RamStart + 0x200, AccpMachine.RamStart + 0x300, DuartModeA, 0x13));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Machine(), AccessLoop.For68000(AccpMachine.RamStart + 0x200, AccpMachine.RamStart + 0x300, DuartModeA, 0x13));
    }
}
