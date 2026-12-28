//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The debugger's view of the Sun MMUs: what the map lists, and that looking changes nothing.
    /// </summary>
    /// <remarks>
    /// The page tables are built by hand from the SPARC Architecture Manual Version 8, Figures H-7
    /// and H-8: a pointer is the table's address shifted right by 4 with 1 in the low bits, a page
    /// entry the page's address shifted right by 4 with ACC in bits 4:2 and 2 in the low bits.
    /// </remarks>
    [TestFixture]
    public class MmuViewTests
    {
        private const int SupervisorData = 0x0B;

        private Dictionary<uint, uint> _memory = null!;
        private int _guestReads;

        [SetUp]
        public void SetUp()
        {
            _guestReads = 0;
            // Context table 1000, level 1 at 2000, level 2 at 3000, level 3 at 4000.
            _memory = new Dictionary<uint, uint>
            {
                [0x1000] = 0x201,
                [0x2000] = 0x301,
                [0x2004] = 0xD000_001Eu,     // 01000000: 16 MB at D 00000000, supervisor rwx
                [0x3000] = 0x401,
                [0x3004] = 0x0004_008Eu,     // 00040000: 256 KB at 00400000, rwx, cacheable
                [0x4000] = 0x0000_100Eu,     // 00000000 and 00001000: two pages side by side
                [0x4004] = 0x0000_116Eu,     // ... the second one referenced and modified
                [0x4008] = 0x0000_900Eu,     // 00002000: a page elsewhere
            };
        }

        [Test]
        public void ReferenceMmu_TheMapJoinsPagesSideBySide_AndShowsEveryLevel()
        {
            Srmmu mmu = ReferenceMmu();

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();

            Assert.That(map, Has.Count.EqualTo(4));
            AssertArea(map[0], 0x0000_0000, 0x0000_1FFF, 0x0001_0000);
            AssertArea(map[1], 0x0000_2000, 0x0000_2FFF, 0x0009_0000);
            AssertArea(map[2], 0x0004_0000, 0x0007_FFFF, 0x0040_0000);
            AssertArea(map[3], 0x0100_0000, 0x01FF_FFFF, 0xD_0000_0000);
            Assert.That(map[2].Detail, Is.EqualTo("user rwx, supervisor rwx, cacheable"));
            Assert.That(map[3].Detail, Is.EqualTo("user ---, supervisor rwx"));
            Assert.That(_guestReads, Is.Zero, "a look reads memory as the debugger does");
        }

        [Test]
        public void ReferenceMmu_Translate_ShowsTheEntry_AndLeavesTheMmuAndMemoryAlone()
        {
            Srmmu mmu = ReferenceMmu();
            mmu.FaultStatus = 0x126;

            Assert.That(mmu.TryTranslateForDebug(0x0100_0010, out MmuTranslationResult result), Is.True);
            Assert.That(result.PhysicalAddress, Is.EqualTo(0xD_0000_0010));
            Assert.That(mmu.TryTranslateForDebug(0x0000_3000, out result), Is.False);
            Assert.That(result.Detail, Is.EqualTo("supervisor load: PageFault"));

            Assert.That(mmu.FaultStatus, Is.EqualTo(0x126));
            Assert.That(_memory[0x2004], Is.EqualTo(0xD000_001Eu), "R stays clear");
            Assert.That(_guestReads, Is.Zero);
        }

        [Test]
        public void ReferenceMmu_ATableFullOfRubbish_GivesACutList()
        {
            Srmmu mmu = ReferenceMmu();
            // Every page entry differs from its neighbour: 256 regions of 64 segments of 64 pages.
            mmu.PhysicalPeekUInt32 = address => address == 0x1000 ? 0x201u
                : address < 0x3000 ? 0x301u
                : address < 0x4000 ? 0x401u
                : 0x0000_000Eu;

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();

            Assert.That(map, Has.Count.EqualTo(4097));
            Assert.That(map[4096].Kind, Is.EqualTo("not listed"));
            Assert.That(map[4096].LogicalStart, Is.EqualTo(4096ul * 0x1000));
        }

        [Test]
        public void SuperSparc_ShowsItsControlRegister_AndTheWalkersMap()
        {
            SuperSparcMmu mmu = new SuperSparcMmu(ReferenceMmu(), mbusMode: true);
            mmu.Walker.ContextTablePointer = 0x100;
            Assert.That(mmu.GetMmuStatus()[0].Value, Is.EqualTo("0x00002800 BT MB"), "Table 4-1: BT after reset; MB is the pin");
            Assert.That(mmu.GetMmuMappings(), Is.Empty, "the MMU is off");

            mmu.WriteRegister(0, 1);

            Assert.That(mmu.GetMmuStatus()[0].Value, Is.EqualTo("0x00000801 EN MB"));
            Assert.That(mmu.GetMmuMappings(), Has.Count.EqualTo(4));
        }

        [Test]
        public void MicroSparc_TheMapIsWhatTheTlbHolds()
        {
            MicroSparcMmu mmu = new MicroSparcMmu
            {
                PhysicalReadUInt32 = GuestRead,
                PhysicalWriteUInt32 = (address, value) => _memory[address] = value,
                PhysicalPeekUInt32 = Peek,
                ProcessorControl = 1,
                ContextTablePointer = 0x100,
            };
            Assert.That(mmu.TryTranslateForDebug(0x0000_2004, out MmuTranslationResult result), Is.True);
            Assert.That(result.PhysicalAddress, Is.EqualTo(0x0009_0004));
            Assert.That(mmu.GetMmuMappings(), Is.Empty, "a look loads nothing into the TLB");
            Assert.That(_guestReads, Is.Zero);

            Assert.That(mmu.Translate(0x0004_0000, AccessKind.Read, SupervisorData, out _, out _, out _), Is.True);
            mmu.ReplacementCounterDisabled = true;
            mmu.WriteRegister(0x700, 0x20 | 9);
            Assert.That(mmu.Translate(0x0000_2004, AccessKind.Read, SupervisorData, out _, out _, out _), Is.True);

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
            AssertArea(map[0], 0x0000_2000, 0x0000_2FFF, 0x0009_0000);
            Assert.That(mmu.TryTranslateForDebug(0x0000_2004, out result), Is.True);
            Assert.That(result.Detail, Does.EndWith(", in the TLB"));
        }

        [Test]
        public void Sun4c_TheMapFollowsTheTwoMaps_AndALookLeavesTheErrorRegistersAlone()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            mmu.Context = 3;
            // Programmer's Model, page map entry: V 31, W 30, S 29, X 28, type 27:26, page frame 15:0.
            mmu.WriteSegmap(0x0004_0000, 5);
            mmu.WritePte(0x0004_0000, 0xC000_0010);
            mmu.WritePte(0x0004_1000, 0xC000_0011);
            mmu.WriteSegmap(0xFFD0_0000, 6);
            mmu.WritePte(0xFFD0_0000, 0xF400_7100);
            mmu.ErrorRegisters.LatchSync(Sun4cSyncErrorBits.Timeout, 0x1234, isWrite: false);
            Assert.That(mmu.Translate(0x0004_0000, AccessKind.Read, SupervisorData, out _, out _, out _), Is.True);

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();

            Assert.That(map, Has.Count.EqualTo(2));
            AssertArea(map[0], 0x0004_0000, 0x0004_1FFF, 0x0001_0000);
            AssertArea(map[1], 0xFFD0_0000, 0xFFD0_0FFF, 0xF710_0000);
            Assert.That(map[1].Kind, Is.EqualTo("type 1 I/O"));
            Assert.That(map[1].Detail, Is.EqualTo("user --, supervisor rw, not cacheable"));
            Assert.That(mmu.TryTranslateForDebug(0x0004_1010, out MmuTranslationResult result), Is.True);
            Assert.That(result.PhysicalAddress, Is.EqualTo(0x0001_1010));
            Assert.That(mmu.TryTranslateForDebug(0x2000_0000, out _), Is.False, "the hole between the two halves");
            Assert.That(mmu.GetMmuStatus()[2].Value, Is.EqualTo("0x00000020 Timeout"));
            Assert.That(mmu.ErrorRegisters.SyncError, Is.EqualTo(0x20));
            Assert.That(mmu.ReadPte(0x0004_1000), Is.EqualTo(0xC000_0011u), "referenced stays clear");
            Assert.That(mmu.LastWasCpuAccess, Is.True, "a bus time-out after the look still belongs to the CPU");
        }

        private static void AssertArea(MmuMappingEntry area, ulong start, ulong end, ulong physical)
        {
            Assert.That(area.LogicalStart, Is.EqualTo(start));
            Assert.That(area.LogicalEnd, Is.EqualTo(end));
            Assert.That(area.PhysicalStart, Is.EqualTo(physical));
        }

        private Srmmu ReferenceMmu() => new Srmmu
        {
            PhysicalReadUInt32 = GuestRead,
            PhysicalWriteUInt32 = (address, value) => _memory[address] = value,
            PhysicalPeekUInt32 = Peek,
            ControlRegister = 1,
            ContextTablePointer = 0x100,
        };

        private uint GuestRead(uint address)
        {
            _guestReads++;
            return Peek(address);
        }

        private uint Peek(uint address) => _memory.TryGetValue(address, out uint value) ? value : 0;
    }
}
