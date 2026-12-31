//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class BbcBreakpointTests
    {
        private const ushort Program = 0x2000;

        // NOP, LDA #$55, NOP, JMP back.
        private static readonly byte[] Code = { 0xEA, 0xA9, 0x55, 0xEA, 0x4C, 0x00, 0x20 };

        [Test]
        public void BbcMicro() => Check(new BBCMicroMachine());

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            BBCMicroMachine machine = new BBCMicroMachine();
            machine.Run(1);    // the reset
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(Program, Program + 0x100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, Program + 0x100, 0xFE62, 0x00));
        }

        private static void Check(BBCMicroMachine machine)
        {
            machine.Run(1);    // the reset, which loads the PC from its vector
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            machine.MOS6502.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => machine.MOS6502.Registers.A);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, Program + 0x100, 0xFE62, 0x00));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For6502(Program, Program + 0x100, 0xFE62, 0x00));

        private static BBCMicroMachine Ready()
        {
            BBCMicroMachine machine = new BBCMicroMachine();
            machine.Run(1);    // the reset
            return machine;
        }
    }
}
