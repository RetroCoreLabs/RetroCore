//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// At a process stop the own trap enable register goes back into the domain information table.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4 page 47, Table 6: own trap enable at 226B of the domain's 256-byte table (OTE2
    /// at 232B). SINTRAN's swapper reads bit 29 (PRT) there after a page fault; a program that set
    /// PRT with <c>OTE1:=</c> got NO SUCH PAGE because the table still held SINTRAN's 0 (nd-lang
    /// docs/measurements/ada-link-load-2026-12-01.md section 11). The process bridge calls
    /// <see cref="CpuND500.StoreOwnTrapEnablesInDIT"/> at every stop; these tests drive it directly.
    /// </remarks>
    [TestFixture]
    public class TestND500_OwnTrapEnablesGoBackToTheDit : ND500InstructionTestBase
    {
        /// <summary>Table base, clear of anything else the test touches.</summary>
        private const uint DitBase = 0x4000;

        /// <summary>Domain 2, so a table index that ignores CED*256 fails.</summary>
        private const byte Domain = 2;

        /// <summary>Byte address of OTE1 in domain 2's table: 226B.</summary>
        private const uint Ote1Address = DitBase + Domain * 256u + 150u;

        /// <summary>Byte address of OTE2 in domain 2's table: 232B.</summary>
        private const uint Ote2Address = DitBase + Domain * 256u + 154u;

        private uint ReadPhysical32(uint address)
        {
            return (uint)((mem.ReadMemory(address) << 24)
                        | (mem.ReadMemory(address + 1) << 16)
                        | (mem.ReadMemory(address + 2) << 8)
                        | mem.ReadMemory(address + 3));
        }

        /// <summary>The live OTE1/OTE2 reach the table at 226B/232B.</summary>
        [Test]
        public void LiveOte_IsWrittenToTheDomainTable()
        {
            Setup();
            cpu.DeclareDitBase(DitBase);
            regs.CED = Domain;
            regs.OTE1 = 0x20000000;   // PRT, bit 29
            regs.OTE2 = 0x00000005;

            Assert.That(cpu.StoreOwnTrapEnablesInDIT(), Is.True, "a table base is declared");
            Assert.That(ReadPhysical32(Ote1Address), Is.EqualTo(0x20000000u), "OTE1 at 226B");
            Assert.That(ReadPhysical32(Ote2Address), Is.EqualTo(0x00000005u), "OTE2 at 232B");
        }

        /// <summary>
        /// Inside the trap handler the live OTE is 0 (trap entry cleared it); the table keeps the
        /// value RETT reloads, not the 0.
        /// </summary>
        [Test]
        public void InsideTheTrapHandler_TheTableKeepsTheOteFromBeforeTheTrap()
        {
            Setup();
            cpu.DeclareDitBase(DitBase);
            regs.CED = Domain;
            CpuND500.ProcessControlBlock pcb = cpu.GetPCB(Domain);
            pcb.InsideTrapHandler = true;
            pcb.SavedOTE1 = 0xFC015800;
            pcb.SavedOTE2 = 0x0000001F;
            regs.OTE1 = 0;
            regs.OTE2 = 0;

            Assert.That(cpu.StoreOwnTrapEnablesInDIT(), Is.True, "a table base is declared");
            Assert.That(ReadPhysical32(Ote1Address), Is.EqualTo(0xFC015800u),
                "the table keeps the OTE1 from before the trap, not the cleared live one");
            Assert.That(ReadPhysical32(Ote2Address), Is.EqualTo(0x0000001Fu), "and OTE2");
        }
    }
}
