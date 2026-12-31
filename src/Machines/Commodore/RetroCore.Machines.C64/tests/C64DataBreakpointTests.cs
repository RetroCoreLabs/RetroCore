//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the C64.
    /// </summary>
    [TestFixture]
    public sealed class C64DataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            using C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Run(1000);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0xC000, 0xC100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(0xC000, 0xC100, 0xD020, 0x06));
        }

        private static readonly string[] s_chips = { "VIC-II/phys:0x0400", "any/phys:0x0400" };

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            using C64Machine machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, Loop(), null, s_chips);
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost() => WholeMachineStopsCheck.LosesNothing(Ready, Loop(), null, s_chips);

        private static AccessLoop Loop() => AccessLoop.For6502(0xC000, 0xC100, 0xD020, 0x06);

        private static C64Machine Ready()
        {
            C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Run(1_200_000);
            return machine;
        }
    }
}
