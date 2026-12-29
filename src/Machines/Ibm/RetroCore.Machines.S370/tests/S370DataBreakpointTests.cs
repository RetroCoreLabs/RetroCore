//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address, the logical address of the program, stops the System/360 and the
    /// System/370.
    /// </summary>
    [TestFixture]
    public sealed class S370DataBreakpointTests
    {
        private static void Check(S370MachineBase machine)
        {
            using (machine)
            {
                // A PSW with every interruption off that starts at 800.
                byte[] image = new byte[0x1000];
                image[6] = 0x08;
                Assert.That(((IProgramLoadable)machine).LoadProgram(image, false), Is.True);
                LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.S370, LogicalAccessProgram.ForS370(0x800, 0x900));
            }
        }

        [Test]
        public void ADataBreakpoint_StopsTheSystem370() => Check(new System370Machine());

        [Test]
        public void ADataBreakpoint_StopsTheSystem360() => Check(new System360Machine());
    }
}
