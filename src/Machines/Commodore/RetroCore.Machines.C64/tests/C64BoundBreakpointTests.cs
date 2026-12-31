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
    /// A break point on a physical address of the C64, which is the address the program uses.
    /// </summary>
    [TestFixture]
    public sealed class C64BoundBreakpointTests
    {
        [Test]
        public void ThePhysicalAddress_IsTheProgramsOwn()
        {
            using C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Run(1000);
            new BoundBreakpointCheck(machine, machine.Cpu, LogicalAccessProgram.For6502(0xC000, 0xC100)) { PhysicalCode = 0xC000 }.Run();
        }
    }
}
