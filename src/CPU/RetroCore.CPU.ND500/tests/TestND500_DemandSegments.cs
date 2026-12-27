//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Segment-level DEMAND allocation: a zero DATA capability in the kernel domain backs the
    /// segment instead of going straight to a protect violation.
    ///
    /// These tests exist for one measured question in particular - whether a demand-allocated PST
    /// entry is VISIBLE to the translation walk when PSTP points at a guest table. The walk reads
    /// the GUEST table whenever PSTP is set (ReadPstEntry), so an allocator that only fills the
    /// emulator-side array produces a capability that immediately page-faults.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    public class TestND500_DemandSegments
    {
        private CpuND500 _cpu;
        private SystemBusAdapter _systemBus;
        private GenericMachineMemory _mem;

        /// <summary>Page size on the ND-500: 2 KB.</summary>
        private const int PageSize = 2048;

        /// <summary>
        /// Physical byte address used for the guest Physical Segment Table in these tests.
        /// Page 25 is inside the region the loader reserves for the PST (pages 25-40), and the page
        /// allocator hands out pages from 300 upwards, so nothing can be allocated on top of it.
        /// </summary>
        private const uint GuestPstBase = 25 * PageSize;

        [SetUp]
        public void Setup()
        {
            _mem = new GenericMachineMemory(16 * 1024 * 1024);
            _systemBus = new SystemBusAdapter(_mem);
            _mem.SetEndian(Endian.BigEndian);
            _cpu = new CpuND500(new Registers(), _systemBus);
            // Demand segments are an NDIX-lane feature (nd500x mmu_demand_segments, the u-area in
            // segment 29). Since 2026-09-14 they also require NdixMode, default OFF, because on the
            // SINTRAN lanes the same back-fill invented capabilities SINTRAN owns. This fixture tests
            // the NDIX behaviour, so it runs with NdixMode on.
            _cpu.NdixMode = true;
        }

        [TearDown]
        public void TearDown()
        {
            _cpu = null;
            _systemBus = null;
            _mem = null;
        }

        /// <summary>Virtual address inside a logical segment.</summary>
        private static uint Va(uint segment, uint offset) => (segment << 27) | offset;

        /// <summary>Write one big-endian 32-bit word of the guest physical segment table.</summary>
        private void WriteGuestPstWord(uint physicalAddress, uint value)
        {
            _cpu.WritePhysicalByteForMonitor(physicalAddress, (byte)(value >> 24));
            _cpu.WritePhysicalByteForMonitor(physicalAddress + 1, (byte)(value >> 16));
            _cpu.WritePhysicalByteForMonitor(physicalAddress + 2, (byte)(value >> 8));
            _cpu.WritePhysicalByteForMonitor(physicalAddress + 3, (byte)value);
        }

        /// <summary>
        /// With PSTP set - the guest-table path - a demand-allocated data segment must TRANSLATE,
        /// both on the access that triggered the allocation and on every access after it.
        /// </summary>
        /// <remarks>
        /// This is the measurement that decides whether the allocator has to mirror its PST entry
        /// into the guest table at PSTP. If it only writes the emulator-side array, the capability
        /// it installs points at a PSN whose guest entry is still zero, and ND-05.009.4 section 4.3
        /// makes a zero entry a PAGE FAULT.
        /// </remarks>
        [Test]
        public void Demand_WithGuestPstp_SegmentTranslates()
        {
            _cpu.PSTP = GuestPstBase;
            _cpu.regs.CED = 0;      // kernel domain - the only domain that demand-allocates
            _cpu.regs.PS = 0;       // no process segment, so the capability comes from the shadow
            _cpu.EnableDataMMU();

            uint va = Va(5, 0x100);

            bool first = _cpu.TryTranslateDataForInspection(va, out uint firstPhys);
            ushort cap = _cpu.GetDataCapability(0, 5);
            uint psn = (uint)(cap & 0x1FFF);
            uint guestWord = _cpu.ReadPhysicalWord32ForInspection(GuestPstBase + psn * 4);

            bool second = _cpu.TryTranslateDataForInspection(va, out uint secondPhys);

            TestContext.WriteLine($"first={first} phys=0x{firstPhys:X8}");
            TestContext.WriteLine($"capability=0x{cap:X4} psn={psn} guest PST word=0x{guestWord:X8}");
            TestContext.WriteLine($"second={second} phys=0x{secondPhys:X8}");
            TestContext.WriteLine($"last page fault: {_cpu.LastPageFault ?? "(none)"}");

            Assert.That(cap, Is.Not.EqualTo(0), "the demand allocator must install a data capability");
            Assert.That(guestWord, Is.Not.EqualTo(0u),
                "the PST entry must be visible in the GUEST table at PSTP - that is what the walk reads");
            Assert.That(guestWord >> 30, Is.EqualTo((uint)CpuND500.PS_ADI),
                "a demand-allocated segment is two-level indexed");
            Assert.That(first, Is.True, "the access that triggered the allocation must translate");
            Assert.That(second, Is.True, "and so must every access after it");
        }

        /// <summary>
        /// A user domain (CED != 0) must NOT demand-allocate: its segments belong to the NDIX
        /// kernel's paging, so a missing capability there is a wild pointer and has to fault.
        /// </summary>
        [Test]
        public void Demand_UserDomain_DoesNotAllocate()
        {
            _cpu.PSTP = GuestPstBase;
            _cpu.regs.CED = 4;
            _cpu.regs.PS = 0;
            _cpu.EnableDataMMU();

            bool ok = _cpu.TryTranslateDataForInspection(Va(13, 0x200), out _);

            Assert.That(ok, Is.False, "a user-domain access to an unmapped segment must not translate");
            Assert.That(_cpu.GetDataCapability(4, 13), Is.EqualTo(0),
                "no capability may be installed for a user domain");
        }

        /// <summary>
        /// Segments outside the demand range still fault - only 1..30 are plausible work segments.
        /// </summary>
        [Test]
        public void Demand_OutOfRangeSegment_DoesNotAllocate()
        {
            _cpu.PSTP = GuestPstBase;
            _cpu.regs.CED = 0;
            _cpu.regs.PS = 0;
            _cpu.EnableDataMMU();

            bool ok = _cpu.TryTranslateDataForInspection(Va(31, 0x200), out _);

            Assert.That(ok, Is.False, "segment 31 is the SINTRAN window and is never demand-allocated");
            Assert.That(_cpu.GetDataCapability(0, 31), Is.EqualTo(0));
        }

        /// <summary>
        /// Backing segment 29 also publishes the kernel u-area into the PST slot NDIX derives from
        /// the ND-100 handshake, so _resume finds the same pages the capability points at.
        /// </summary>
        /// <remarks>
        /// NDIX machdep.c COMPUTES stackindex from Pst[FIRST_PHYS_SEG].ps_pfnum and never assigns
        /// that slot - on real hardware the ND-100 bootstrap filled it. Neither emulator has an
        /// ND-100 loader, so without this publication the slot keeps whatever value it had.
        /// </remarks>
        [Test]
        public void Demand_Segment29_PublishesKernelUarea()
        {
            const int firstPhysSeg = 13;    // FIRST_PHYS_SEG
            const int stackIndex = 3;       // STACKINDEX
            const uint firstPhysSegPfn = 400;

            _cpu.PSTP = GuestPstBase;
            _cpu.regs.CED = 0;
            _cpu.regs.PS = 0;
            _cpu.EnableDataMMU();

            // The handshake slot the kernel derives every other index from, written big-endian the
            // way the guest table is laid out.
            WriteGuestPstWord(GuestPstBase + firstPhysSeg * 4, firstPhysSegPfn);

            bool ok = _cpu.TryTranslateDataForInspection(Va(29, 0x40), out _);
            Assert.That(ok, Is.True, "segment 29 must be demand-backed");

            ushort cap = _cpu.GetDataCapability(0, 29);
            uint allocPsn = (uint)(cap & 0x1FFF);
            uint allocWord = _cpu.ReadPhysicalWord32ForInspection(GuestPstBase + allocPsn * 4);
            uint stackWord = _cpu.ReadPhysicalWord32ForInspection(
                GuestPstBase + (firstPhysSegPfn + stackIndex) * 4);

            TestContext.WriteLine($"alloc PSN {allocPsn} word=0x{allocWord:X8}, "
                + $"Pst[{firstPhysSegPfn + stackIndex}]=0x{stackWord:X8}");

            Assert.That(stackWord, Is.EqualTo(allocWord),
                "Pst[first_phys_seg + STACKINDEX] must alias the segment-29 mapping");
        }
    }
}
