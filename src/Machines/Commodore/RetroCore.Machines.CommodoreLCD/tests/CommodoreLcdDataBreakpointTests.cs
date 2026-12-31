//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the Commodore LCD.
    /// </summary>
    [TestFixture]
    public sealed class CommodoreLcdDataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(1000);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0x0400, 0x0500));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(0x0400, 0x0500, 0xF802, 0x00));
        }

        /// <summary>
        /// A key the user tapped on the screen is pressed and released while the machine runs. It does not run on
        /// for that after the debugger has stopped it.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine_WhileATappedKeyWaits()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(1000);
            Assert.That(machine.MovePointerAbsolute(0, CommodoreLcdDisplay.ScreenHeight - 1, button1: true, button2: false), Is.True);
            Assert.That(machine.KeyTapsPending, Is.True, "F1, at the bottom of the screen");
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0x0400, 0x0500));
            Assert.That(machine.KeyTapsPending, Is.True, "the key has not come up yet");
        }

        /// <summary>
        /// The same while the machine starts an application the user chose on the screen.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine_WhileAnApplicationStarts()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.RequestAppLaunch(CommodoreLcdApp.Basic);
            machine.Run(1000);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0x0400, 0x0500));
            Assert.That(machine.AppLaunchPending, Is.True);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(0x0400, 0x0500, 0xF802, 0x00));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For6502(0x0400, 0x0500, 0xF802, 0x00));

        private static CommodoreLcdMachine Ready()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(1000);
            return machine;
        }
    }
}
