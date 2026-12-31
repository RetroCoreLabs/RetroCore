//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address, the linear address of the program, stops the PC/XT.
    /// </summary>
    [TestFixture]
    public sealed class PcXtDataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            using PcXtMachine machine = new PcXtMachine();
            // Both segments at 0, so an offset is a linear address.
            ref CpuState8086 s = ref ((Cpu8086)machine.Cpu).Registers.State;
            s.CS = 0;
            s.DS = 0;
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8086(0x5000, 0x6000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41));
        }

        [Test]
        public void WhileItWaits_TheChipsGoOn() => WholeMachineStopsCheck.WaitingIsNotHeld(Ready(), 0x5000, 0xFA, 0xF4);

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41, port: 0x80), null, "io:0x80");
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41, port: 0x80), null, "io:0x80");

        private static PcXtMachine Ready()
        {
            PcXtMachine machine = new PcXtMachine();
            ref CpuState8086 s = ref ((Cpu8086)machine.Cpu).Registers.State;
            s.CS = 0;
            s.DS = 0;
            return machine;
        }
    }
}
