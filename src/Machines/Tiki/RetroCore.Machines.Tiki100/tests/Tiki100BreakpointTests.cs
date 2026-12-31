//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class Tiki100BreakpointTests
    {
        private const ushort Program = 0x9000;

        // NOP, LD A,$55, NOP, JP back.
        private static readonly byte[] Code = { 0x00, 0x3E, 0x55, 0x00, 0xC3, 0x00, 0x90 };

        [Test]
        public void Tiki100() => Check(new Tiki100Machine());

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            Tiki100Machine machine = new Tiki100Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(Program, Program + 0x100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x100));
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = new Tiki100Machine();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x100, port: 0xAA), null, "io:0xAA");
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => new Tiki100Machine(), AccessLoop.For8080(Program, Program + 0x100, port: 0xAA), null, "io:0xAA");

        private static void Check(Tiki100Machine machine)
        {
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            machine.Z80.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => machine.Z80.Registers.A);
        }
    }
}
