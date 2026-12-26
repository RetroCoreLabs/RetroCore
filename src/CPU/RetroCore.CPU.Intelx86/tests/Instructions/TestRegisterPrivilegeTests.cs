//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// MOV to and from a test register is privileged.
    /// </summary>
    /// <remarks>
    /// i486 PRM 1992, MOV to/from special registers (486prm.txt lines 31076-31115): "#GP(0) if
    /// the current privilege level is not 0", and in virtual-8086 mode "#GP(0) if instruction
    /// execution is attempted".
    /// </remarks>
    [TestFixture]
    public class TestRegisterPrivilegeTests
    {
        [Test]
        public void ReadingTr6_InV86_IsTrapped()
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0x0F, 0x24, 0xF0);   // mov eax,tr6

            cpu.ExecuteOne();

            V86TrapRestartTests.AssertTrapped(cpu, bus, "MOV EAX,TR6");
        }

        [Test]
        public void WritingTr6_InV86_IsTrapped()
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0x0F, 0x26, 0xF0);   // mov tr6,eax

            cpu.ExecuteOne();

            V86TrapRestartTests.AssertTrapped(cpu, bus, "MOV TR6,EAX");
        }
    }
}
