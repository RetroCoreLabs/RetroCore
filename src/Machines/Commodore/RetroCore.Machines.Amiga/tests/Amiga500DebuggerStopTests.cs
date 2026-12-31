//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The debugger stops the Amiga by the rule all machines share.
    /// </summary>
    [TestFixture]
    public sealed class Amiga500DebuggerStopTests
    {
        /// <summary>
        /// At a data breakpoint and at a breakpoint on an instruction, with the program in chip memory.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            // The OVL pin of CIA-A low: the ROM goes away from address 0 and the chip memory is there.
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Processor, LogicalAccessProgram.For68000(0x1000, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.Processor, AccessLoop.For68000(0x1000, 0x2000, 0xBFE301, 0x00));
        }

        /// <summary>
        /// The bus activity window sees each instruction fetch, read and write of the program.
        /// </summary>
        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            BusSeesEveryAccessCheck.Run(machine, machine.Processor, 0x1000, 0x1000);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(0x1000, 0x2000, 0xBFE301, 0x00));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For68000(0x1000, 0x2000, 0xBFE301, 0x00));

        private static Amiga500Machine Ready()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            return machine;
        }
    }
}
