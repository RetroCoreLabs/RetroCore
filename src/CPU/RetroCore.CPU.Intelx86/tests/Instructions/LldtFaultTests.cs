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
    /// A fault raised by LLDT saves the address of the LLDT itself, so the handler can restart
    /// it, and leaves LDTR as it was.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), LLDT (486prm.txt lines 30538-30543):
    /// "#GP(selector) if the selector operand does not point into the Global Descriptor Table,
    /// or if the entry in the GDT is not a Local Descriptor Table; #NP(selector) if the LDT
    /// descriptor is not present". Section 9.1: for a fault "the saved contents of CS and EIP
    /// registers point to the instruction which generated the exception".</para>
    /// <para>Until 2026-11-10 these faults saved the address of the next instruction. Found
    /// comparing the core with the manual.</para>
    /// </remarks>
    [TestFixture]
    public class LldtFaultTests
    {
        private const byte LldtAx = 0xD0;

        [Test]
        public void SelectorWithTiSet_SavesTheLldt()
        {
            var (cpu, bus) = LtrTests.Make(0x89, 0x001C, LldtAx);

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0x001Cu, "LLDT with TI set");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0), "LDTR not loaded");
        }

        [Test]
        public void NotAnLdt_SavesTheLldt()
        {
            // GDT[18h] is a TSS, not an LDT.
            var (cpu, bus) = LtrTests.Make(0x89, 0x0018, LldtAx);

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0x0018u, "LLDT of a TSS");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0), "LDTR not loaded");
        }

        [Test]
        public void LdtNotPresent_SavesTheLldt()
        {
            // GDT[18h] is an LDT descriptor (type 2) that is not present.
            var (cpu, bus) = LtrTests.Make(0x02, 0x0018, LldtAx);

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x3000u, 0x0018u, "LLDT of a missing LDT");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0), "LDTR not loaded");
        }

        [Test]
        public void MovDs_SelectorPastTheGdtLimit_SavesTheMov()
        {
            // The same rule for a segment register load: "#GP(selector) if segment selector
            // index is outside descriptor table limits" (i486 PRM 1992, MOV, protected mode
            // exceptions) is a fault on the MOV.
            var (cpu, bus) = LtrTests.Make(0x89, 0x0028, LldtAx);
            cpu.Registers.State.GdtrLimit = 0x1F;
            bus.Memory[0x5000] = 0x8E;   // mov ds,ax
            bus.Memory[0x5001] = 0xD8;
            bus.Memory[0x5002] = 0x90;

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0x0028u, "MOV DS past the GDT limit");
            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)0x0010), "DS unchanged");
        }
    }
}
