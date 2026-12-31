//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class DragonBreakpointTests
    {
        private const ushort Program = 0x2000;

        // NOP, LDA #$55, NOP, BRA back.
        private static readonly byte[] Code = { 0x12, 0x86, 0x55, 0x12, 0x20, 0xFA };

        [Test]
        public void Dragon32()
        {
            Dragon32Machine machine = new Dragon32Machine();
            Check(machine, machine.Cpu6809);
        }

        [Test]
        public void Dragon64()
        {
            Dragon64Machine machine = new Dragon64Machine();
            Check(machine, machine.Cpu6809);
        }

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ADataBreakpoint_StopsTheMachine(bool is64)
        {
            MachineBase machine = is64 ? new Dragon64Machine() : new Dragon32Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6809(Program, Program + 0x100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6809(Program, Program + 0x100, 0xFF00, 0x00));
        }

        [Test]
        public void WhileItWaits_TheChipsGoOn() => WholeMachineStopsCheck.WaitingIsNotHeld(new Dragon32Machine(), Program, 0x1A, 0x50, 0x3C, 0xFF);

        [TestCase(false)]
        [TestCase(true)]
        public void ABreakpoint_StopsTheWholeMachine(bool is64)
        {
            MachineBase machine = is64 ? new Dragon64Machine() : new Dragon32Machine();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For6809(Program, Program + 0x100, 0xFF00, 0x00));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AfterABreakpoint_NothingIsLost(bool is64)
            => WholeMachineStopsCheck.LosesNothing(() => is64 ? new Dragon64Machine() : new Dragon32Machine(), AccessLoop.For6809(Program, Program + 0x100, 0xFF00, 0x00));

        private static void Check(MachineBase machine, CpuMC6809 cpu)
        {
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            cpu.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => cpu.Registers.A);
        }
    }
}
