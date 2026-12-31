//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.M68000.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class Machine68000BreakpointTests
    {
        private const uint Program = 0x4000;

        // NOP, MOVEQ #$55,D0, NOP, BRA back.
        private static readonly byte[] Code = { 0x4E, 0x71, 0x70, 0x55, 0x4E, 0x71, 0x60, 0xF8 };

        [Test]
        public void Machine68000()
        {
            Machine68000 machine = new Machine68000();
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            machine.Cpu68000.State.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 4, Program + 6, () => machine.Cpu68000.State.D0);
        }

        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            Machine68000 machine = new Machine68000();
            BusSeesEveryAccessCheck.Run(machine, machine.Cpu68000, Program, Program);
        }

        [Test]
        public void ADataBreakpoint_StopsInBothForms()
        {
            Machine68000 machine = new Machine68000();
            DataBreakpointFormsCheck.Run(machine, machine.Cpu68000, AccessLoop.For68000(Program, Program + 0x100));
        }

        [Test]
        public void WhileItWaits_TheChipsGoOn() => WholeMachineStopsCheck.WaitingIsNotHeld(new Machine68000(), Program, 0x4E, 0x72, 0x27, 0x00);

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = new Machine68000();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(Program, Program + 0x100));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => new Machine68000(), AccessLoop.For68000(Program, Program + 0x100));
    }
}
