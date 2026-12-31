//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the C128, on each of its two processors.
    /// </summary>
    [TestFixture]
    public sealed class C128DataBreakpointTests
    {
        private const uint Program = 0x1300;
        private const uint Data = 0x1400;

        [Test]
        public void OnThe8502_ADataBreakpointStopsTheMachine()
        {
            using C128Machine machine = Started();
            Assert.That(machine.IsZ80Active, Is.False, "the 8502 runs");
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(Program, Data));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(Program, Data, 0xD020, 0x06));
        }

        [Test]
        public void OnTheZ80_ADataBreakpointStopsTheMachine()
        {
            using C128Machine machine = Started();
            const uint mode = 0xD505;
            machine.Poke(mode, 0x00);
            Assert.That(machine.IsZ80Active, Is.True, "the Z80 runs");
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Z80, LogicalAccessProgram.For8080(Program, Data));
            DataBreakpointFormsCheck.Run(machine, machine.Z80, AccessLoop.For8080(Program, Data));
        }

        private static C128Machine Started()
        {
            C128Machine machine = C128TestSupport.BuildBootMachine();
            machine.Cpu.TurboMode = true;
            machine.Run(2_000_000);
            return machine;
        }
    }
}
