//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class Tdv2200BreakpointTests
    {
        private const ushort Program = 0x5E00;

        // NOP, MVI A,$55, NOP, JMP back.
        private static readonly byte[] Code = { 0x00, 0x3E, 0x55, 0x00, 0xC3, 0x00, 0x5E };

        [Test]
        public void Tdv2200() => Check(new TDV2200Machine());

        /// <summary>A data breakpoint on a plain address stops the machine.</summary>
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            TDV2200Machine machine = new TDV2200Machine();
            // The user's saved set-up must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.BreakpointTests", Guid.NewGuid().ToString("N"));
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(Program, Program + 0x40));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x80));
        }

        private static void Check(TDV2200Machine machine)
        {
            // The user's saved set-up must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.BreakpointTests", Guid.NewGuid().ToString("N"));
            for (int i = 0; i < Code.Length; i++) machine.MemoryMap.WriteByte((ushort)(Program + i), Code[i]);
            machine.Intel8085.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => machine.Intel8085.Registers.A);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(Program, Program + 0x80, port: 0xAA), null, "io:0xAA");
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For8080(Program, Program + 0x80, port: 0xAA), null, "io:0xAA");

        private static TDV2200Machine Ready()
        {
            TDV2200Machine machine = new TDV2200Machine();
            // The user's saved set-up must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.BreakpointTests", Guid.NewGuid().ToString("N"));
            return machine;
        }
    }
}
