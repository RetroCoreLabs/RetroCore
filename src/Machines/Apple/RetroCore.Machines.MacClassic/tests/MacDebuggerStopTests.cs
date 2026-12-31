//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The debugger's breakpoints stop a compact Macintosh at once, not at the end of a batch of instructions.
    /// </summary>
    [TestFixture]
    public sealed class MacDebuggerStopTests
    {
        private const uint Program = 0x4000;

        private MacClassicMachine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            _machine.Cpu68000.State.SSP = 0x8000;
            _machine.Cpu68000.State.InterruptMask = 7;
        }

        [TearDown]
        public void TearDown() => _machine.Dispose();

        [Test]
        public void ABreakpoint_StopsTheMachineAtOnce()
        {
            // NOP ; MOVEQ #$55,D0 ; NOP ; BRA back
            _machine.Bus.WriteMemory32(Program, 0x4E71_7055);
            _machine.Bus.WriteMemory32(Program + 4, 0x4E71_60F8);
            _machine.Cpu68000.State.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(_machine, Program + 4, Program + 6, () => _machine.Cpu68000.State.D0);
        }

        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            BusSeesEveryAccessCheck.Run(_machine, _machine.Cpu68000, Program, Program);
        }

        [Test]
        public void ADataBreakpoint_IsOnTheProgramsAddress()
        {
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(_machine, _machine.Cpu68000, LogicalAccessProgram.For68000(Program, 0x5000));
            DataBreakpointFormsCheck.Run(_machine, _machine.Cpu68000, AccessLoop.For68000(Program, 0x5000, 0xEFEDFE, 0xFF));
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(Program, 0x5000, 0xEFEDFE, 0xFF));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For68000(Program, 0x5000, 0xEFEDFE, 0xFF));

        private static MacClassicMachine Ready()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.Cpu68000.State.SSP = 0x8000;
            machine.Cpu68000.State.InterruptMask = 7;
            return machine;
        }
    }
}
