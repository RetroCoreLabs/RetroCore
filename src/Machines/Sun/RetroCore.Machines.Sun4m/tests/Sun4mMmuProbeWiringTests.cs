//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// An ASI 0x03 load on the Sun-4m returns what SPARC V8 Table H-4 says the MMU probe
    /// returns: the page-table entry itself, read from the machine's RAM.
    /// </summary>
    [TestFixture]
    public class Sun4mMmuProbeWiringTests
    {
        private const uint ContextTable = 0x0010_0000u;
        private const uint L1Table = 0x0010_1000u;
        private const uint L2Table = 0x0010_2000u;
        private const uint L3Table = 0x0010_3000u;

        [Test]
        public void Asi03Load_ReturnsTheRealPageTableEntry()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            RetroCore.Chips.Sun.Srmmu mmu = machine.Mmu;

            // VA 0x0000_0000: every index is zero, so each entry is at its table base.
            // The PTE is read-only (ACC 0) with R, M and C clear: a value no
            // made-up "present, RWX" answer could match.
            uint pte = ((0x0123_4000u >> 4) & 0xFFFF_FF00u) | 2u;
            mmu.PhysicalWriteUInt32!(ContextTable, ((L1Table >> 4) & ~3u) | 1u);
            mmu.PhysicalWriteUInt32!(L1Table, ((L2Table >> 4) & ~3u) | 1u);
            mmu.PhysicalWriteUInt32!(L2Table, ((L3Table >> 4) & ~3u) | 1u);
            mmu.PhysicalWriteUInt32!(L3Table, pte);
            mmu.ContextTablePointer = ContextTable >> 4;
            mmu.ContextNumber = 0;

            uint page = machine.Sparc.State.AsiRead!(0x0000_0000u, 0x03, 4);
            uint segment = machine.Sparc.State.AsiRead!(0x0000_0100u, 0x03, 4);

            Assert.That(page, Is.EqualTo(pte), "Page probe returns the level-3 PTE unchanged");
            Assert.That(segment, Is.EqualTo(((L3Table >> 4) & ~3u) | 1u), "Segment probe returns the level-2 PTD");
        }
    }
}
