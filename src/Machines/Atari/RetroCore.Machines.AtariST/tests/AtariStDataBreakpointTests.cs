//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the Atari ST, whose CPU goes through an address translator.
    /// </summary>
    [TestFixture]
    public sealed class AtariStDataBreakpointTests
    {
        // The vector register of the MC68901.
        private const uint MfpVector = 0xFFFA17;

        [Test]
        public void ADataBreakpoint_IsOnTheProgramsAddress()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            machine.Cpu68000.State.SSP = 0x8000;
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu68000, LogicalAccessProgram.For68000(0x2000, 0x3000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu68000, AccessLoop.For68000(0x2000, 0x3000, MfpVector, 0x40));
        }

        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            machine.Cpu68000.State.SSP = 0x8000;
            BusSeesEveryAccessCheck.Run(machine, machine.Cpu68000, 0x2000, 0x2000, chipsRead: true);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(0x2000, 0x3000, MfpVector, 0x40));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For68000(0x2000, 0x3000, MfpVector, 0x40));

        private static AtariSTMachine Ready()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            machine.Cpu68000.State.SSP = 0x8000;
            return machine;
        }
    }
}
