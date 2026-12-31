//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class ZXSpectrumBreakpointTests
    {
        private const ushort Program = 0x9000;

        // NOP, LD A,$55, NOP, JP back.
        private static readonly byte[] Code = { 0x00, 0x3E, 0x55, 0x00, 0xC3, 0x00, 0x90 };

        [TestCase("48k")]
        [TestCase("128k")]
        public void Spectrum(string model) => Check(new ZXSpectrumMachine(model));

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [TestCase("48k")]
        [TestCase("128k")]
        public void ADataBreakpoint_StopsTheMachine(string model)
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine(model);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(Program, Program + 0x100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x100));
        }

        [Test]
        public void WhileItWaits_TheChipsGoOn() => WholeMachineStopsCheck.WaitingIsNotHeld(new ZXSpectrumMachine("48k"), Program, 0xF3, 0x76);

        [TestCase("48k")]
        [TestCase("128k")]
        public void ABreakpoint_StopsTheWholeMachine(string model)
        {
            MachineBase machine = new ZXSpectrumMachine(model);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x100, port: 0xFE), null, "io:0xFE");
        }

        [TestCase("48k")]
        [TestCase("128k")]
        public void AfterABreakpoint_NothingIsLost(string model)
            => WholeMachineStopsCheck.LosesNothing(() => new ZXSpectrumMachine(model), AccessLoop.For8080(Program, Program + 0x100, port: 0xFE), null, "io:0xFE");

        private static void Check(ZXSpectrumMachine machine)
        {
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            machine.Z80.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => machine.Z80.Registers.A);
        }
    }
}
