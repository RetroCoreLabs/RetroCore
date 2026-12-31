//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// The Apple I's CPU and picture run at the rates in its manual.
    /// </summary>
    /// <remarks>
    /// The specifications in the Apple-1 Operation Manual (1976): clock 1.023 MHz, effective cycle frequency
    /// 0.960 MHz including refresh waits, frame rate 60.05 Hz. The tests write their own program, so they
    /// need no ROM file.
    /// </remarks>
    [TestFixture]
    public sealed class AppleITimeTests
    {
        private const ushort Program = 0x0300;

        /// <summary>One scheduler tick is one CPU cycle, and a second has the effective number of them.</summary>
        [Test]
        public void OneSchedulerTick_IsOneCpuCycle()
        {
            AppleIMachine machine = Looping();
            Assert.That(machine.CpuClockHz, Is.EqualTo(960_000).Within(500), "0.960 MHz");
            long ticks = machine.DeviceScheduler!.CurrentTick;

            long cycles = RunCycles(machine, 1_000_000);

            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(cycles));
        }

        /// <summary>A minute of the CPU's cycles has 60 x 60.05 pictures.</summary>
        [Test]
        public void AMinute_HasThePicturesOfTheManual()
        {
            AppleIMachine machine = Looping();
            long before = (long)machine.Video.GetDisplayStatistics().FrameCount;

            // 61 of 65 clocks are the CPU's, the others refresh the memory (section III, "Refresh").
            RunCycles(machine, 60L * 1_022_727 * 61 / 65);

            Assert.That((long)machine.Video.GetDisplayStatistics().FrameCount - before, Is.EqualTo(60 * 60.05).Within(1.0));
        }

        /// <summary>At a breakpoint the machine is paused, and no time goes by.</summary>
        [Test]
        public void Breakpoint_PausesTheMachine()
        {
            AppleIMachine machine = Looping();
            machine.Cpu.Debugger = new OneBreakpoint(Program + 1);
            long ticks = machine.DeviceScheduler!.CurrentTick;

            Assert.That(machine.Run(1000), Is.EqualTo(1));

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(2), "NOP");
        }

        /// <summary>The instruction that hits a data breakpoint has run, so its time goes by for the display and sound too.</summary>
        [Test]
        public void DataBreakpoint_LosesNoTime() => BreakpointCheck.DataBreakpointLosesNoTime(Looping());

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [Test]
        public void DataBreakpoint_StopsAtTheProgramsAddress()
        {
            AppleIMachine machine = Looping();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(Program, Program + 0x100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, Program + 0x100, 0xD011, 0xA7));
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Looping();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, Program + 0x100, 0xD011, 0xA7));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Looping(), AccessLoop.For6502(Program, Program + 0x100, 0xD011, 0xA7));

        /// <summary>The tape goes on after the reset button, and after switching off and on.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TapeGoesOnAfterAReset(bool power)
        {
            AppleIMachine machine = Looping();
            RunCycles(machine, 2_000_000);
            machine.Cassette.MountPayload(new byte[] { 0x00 });
            Assert.That(machine.Cassette.ReadInput(), Is.Zero);

            if (power) machine.ColdReset();
            else machine.Reset();
            WriteProgram(machine);
            RunCycles(machine, 1000);    // the tape's first half wave is 665 cycles

            Assert.That(machine.Cassette.ReadInput(), Is.EqualTo(0x80));
        }

        private static AppleIMachine Looping()
        {
            AppleIMachine machine = new AppleIMachine();
            WriteProgram(machine);
            return machine;
        }

        private static void WriteProgram(AppleIMachine machine)
        {
            byte[] code = { 0xEA, 0x4C, 0x00, 0x03 };    // NOP, JMP $0300
            for (int i = 0; i < code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), code[i]);
            machine.MOS6502.Registers.State.PC = Program;
        }

        private static long RunCycles(AppleIMachine machine, long cycles)
        {
            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < cycles) machine.Run(100);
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
    }
}
