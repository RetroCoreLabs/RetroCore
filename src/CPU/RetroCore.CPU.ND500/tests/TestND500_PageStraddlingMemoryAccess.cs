//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Multi-byte (16/32-bit) virtual memory accesses that cross a 2KB page boundary.
    ///
    /// A multi-byte access used to be translated ONCE, for its first byte, and the tail bytes
    /// were then read/written at paddr+1..N-1. That is only valid while the whole access stays
    /// inside one page: consecutive VIRTUAL pages are NOT physically contiguous, so the tail
    /// bytes of a straddling access landed in whatever frame physically FOLLOWS the first one
    /// instead of the frame the next virtual page maps to.
    ///
    /// Every fixture here maps virtual page 0 and virtual page 1 of one segment to two
    /// deliberately NON-ADJACENT physical frames, so a stale "paddr+N" tail is always visible.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    [Category("PageStraddle")]
    public class TestND500_PageStraddlingMemoryAccess
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;
        private Registers regs;

        private const uint MEMSIZE = 16 * 1024 * 1024;

        private const uint NBPG = 2048;             // ND-500 bytes per page

        private const uint DOMAIN = 1;
        private const uint SEGMENT = 5;
        private const uint SEG_BASE = SEGMENT << 27;    // 0x28000000
        private const uint PSN = 20;                    // physical segment number for this segment

        // Physical page frame numbers. FRAME_A and FRAME_B are far apart on purpose;
        // FRAME_AFTER_A is the frame that physically FOLLOWS page 0 and must never be touched.
        private const uint PAGE_TABLE_PFN = 0x40;       // page table at physical 0x00020000
        private const uint FRAME_A = 0x100;             // virtual page 0 -> physical 0x00080000
        private const uint FRAME_B = 0x200;             // virtual page 1 -> physical 0x00100000
        private const uint FRAME_AFTER_A = FRAME_A + 1; // physical 0x00080800 - the wrong target

        private const uint PHYS_A = FRAME_A << 11;
        private const uint PHYS_B = FRAME_B << 11;
        private const uint PHYS_AFTER_A = FRAME_AFTER_A << 11;

        // Virtual addresses of the two mapped pages
        private const uint VPAGE0 = SEG_BASE;               // 0x28000000
        private const uint VPAGE1 = SEG_BASE + NBPG;        // 0x28000800

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(MEMSIZE);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
            regs = cpu.regs;

            MapTwoNonAdjacentPages();
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        /// <summary>
        /// Map virtual page 0 and virtual page 1 of SEGMENT to FRAME_A and FRAME_B, which are
        /// NOT adjacent. Single-index (PS_ASI) paging: the PST entry points at a page table
        /// whose entry N holds the physical page number of virtual page N.
        /// </summary>
        private void MapTwoNonAdjacentPages()
        {
            cpu.SetupPSTEntry(PSN, (byte)CpuND500.PS_ASI, PAGE_TABLE_PFN);

            WritePageTableEntry(0, FRAME_A);
            WritePageTableEntry(1, FRAME_B);

            cpu.SetupDomainCapability(DOMAIN, SEGMENT, PSN, writable: true, isProgram: false);

            // Both CED and CAD, the way every production writer sets them. Translation resolves
            // the capability in CED (ND-05.009.4 section 4.2.2: data is taken from CAD only
            // under an ALT prefix, which this fixture does not use); CAD is set to match so the
            // fixture describes one unambiguous current domain.
            regs.CED = DOMAIN;
            regs.CAD = DOMAIN;
            cpu.EnableDataMMU();
        }

        /// <summary>
        /// Page table entry layout: bit 31 = read-only, bits 29-0 = physical page number
        /// (see CpuND500.ReadPageTableEntry). Written MSB first - the ND-500 is big-endian.
        /// </summary>
        private void WritePageTableEntry(uint index, uint pfn)
        {
            uint pa = (PAGE_TABLE_PFN << 11) + index * 4;
            mem.WriteMemory(pa + 0, (byte)((pfn >> 24) & 0xFF));
            mem.WriteMemory(pa + 1, (byte)((pfn >> 16) & 0xFF));
            mem.WriteMemory(pa + 2, (byte)((pfn >> 8) & 0xFF));
            mem.WriteMemory(pa + 3, (byte)(pfn & 0xFF));
        }

        private void PokePhys(uint pa, byte value) => mem.WriteMemory(pa, value);

        private byte PeekPhys(uint pa) => mem.ReadMemory(pa);

        /// <summary>
        /// Sanity check that the fixture really did map two non-adjacent frames, so a failure of
        /// any other test below is about the access split and not about the mapping.
        /// </summary>
        [Test]
        public void Test_Fixture_MapsTwoNonAdjacentFrames()
        {
            Assert.That(cpu.IsDataMMUEnabled(), Is.True, "data MMU must be on for this fixture");

            uint pa0 = cpu.TranslateVirtualAddress(VPAGE0, isWrite: false, isInstruction: false);
            uint pa1 = cpu.TranslateVirtualAddress(VPAGE1, isWrite: false, isInstruction: false);

            Assert.That(pa0, Is.EqualTo(PHYS_A), "virtual page 0 must map to FRAME_A");
            Assert.That(pa1, Is.EqualTo(PHYS_B), "virtual page 1 must map to FRAME_B");
            Assert.That(pa1, Is.Not.EqualTo(pa0 + NBPG),
                "the two frames must NOT be physically adjacent, or the bug is invisible");
        }

        // ===================================================================
        // VALIDATION - correct behaviour, independent of the old bug
        // ===================================================================

        /// <summary>
        /// A 32-bit read that straddles the boundary must take its head bytes from FRAME_A and
        /// its tail bytes from FRAME_B, at every straddling alignment (offset 0x7FD/0x7FE/0x7FF).
        /// </summary>
        [Test]
        public void Test_Read32_Straddling_TakesTailBytesFromSecondPagesFrame()
        {
            // Last four bytes of page 0's frame
            PokePhys(PHYS_A + 0x7FC, 0xA1);
            PokePhys(PHYS_A + 0x7FD, 0xA2);
            PokePhys(PHYS_A + 0x7FE, 0xA3);
            PokePhys(PHYS_A + 0x7FF, 0xA4);

            // First four bytes of page 1's frame
            PokePhys(PHYS_B + 0, 0xB1);
            PokePhys(PHYS_B + 1, 0xB2);
            PokePhys(PHYS_B + 2, 0xB3);
            PokePhys(PHYS_B + 3, 0xB4);

            // Decoy: the frame that physically FOLLOWS page 0. A single-translation read
            // would pick these bytes up instead of page 1's.
            PokePhys(PHYS_AFTER_A + 0, 0xEE);
            PokePhys(PHYS_AFTER_A + 1, 0xEE);
            PokePhys(PHYS_AFTER_A + 2, 0xEE);
            PokePhys(PHYS_AFTER_A + 3, 0xEE);

            Assert.That(cpu.ReadVirtualMemory32(VPAGE0 + 0x7FD), Is.EqualTo(0xA2A3A4B1u),
                "read32 at offset 0x7FD (3 bytes in page 0, 1 in page 1)");
            Assert.That(cpu.ReadVirtualMemory32(VPAGE0 + 0x7FE), Is.EqualTo(0xA3A4B1B2u),
                "read32 at offset 0x7FE (2 bytes in page 0, 2 in page 1)");
            Assert.That(cpu.ReadVirtualMemory32(VPAGE0 + 0x7FF), Is.EqualTo(0xA4B1B2B3u),
                "read32 at offset 0x7FF (1 byte in page 0, 3 in page 1)");
        }

        /// <summary>
        /// A 16-bit read straddles at exactly one alignment: offset 0x7FF.
        /// </summary>
        [Test]
        public void Test_Read16_Straddling_TakesTailByteFromSecondPagesFrame()
        {
            PokePhys(PHYS_A + 0x7FF, 0xA4);
            PokePhys(PHYS_B + 0, 0xB1);
            PokePhys(PHYS_AFTER_A + 0, 0xEE);

            Assert.That(cpu.ReadVirtualMemory16(VPAGE0 + 0x7FF), Is.EqualTo((ushort)0xA4B1),
                "read16 at offset 0x7FF (1 byte in page 0, 1 in page 1)");
        }

        /// <summary>
        /// Reads that stay inside one page must be unchanged by the split logic.
        /// </summary>
        [Test]
        public void Test_Read_NonStraddling_StillWorks()
        {
            PokePhys(PHYS_A + 0x7FC, 0xA1);
            PokePhys(PHYS_A + 0x7FD, 0xA2);
            PokePhys(PHYS_A + 0x7FE, 0xA3);
            PokePhys(PHYS_A + 0x7FF, 0xA4);

            Assert.That(cpu.ReadVirtualMemory32(VPAGE0 + 0x7FC), Is.EqualTo(0xA1A2A3A4u),
                "read32 wholly inside page 0");
            Assert.That(cpu.ReadVirtualMemory16(VPAGE0 + 0x7FE), Is.EqualTo((ushort)0xA3A4),
                "read16 wholly inside page 0");
            Assert.That(cpu.ReadVirtualMemory32(VPAGE1 + 0x000), Is.EqualTo(0u),
                "read32 wholly inside page 1 (untouched, reads zero)");
        }

        /// <summary>
        /// A 32-bit write must put its head bytes in FRAME_A, its tail bytes in FRAME_B, and
        /// nothing at all in the frame that physically follows FRAME_A - at every straddling
        /// alignment.
        /// </summary>
        [Test]
        public void Test_Write32_Straddling_PutsTailBytesInSecondPagesFrame(
            [Values(0x7FDu, 0x7FEu, 0x7FFu)] uint offset)
        {
            const uint VALUE = 0x11223344u;

            byte[] expected = { 0x11, 0x22, 0x33, 0x44 };

            Assert.That(cpu.WriteVirtualMemory32(VPAGE0 + offset, VALUE), Is.True,
                "the straddling write must report success");

            for (uint i = 0; i < 4; i++)
            {
                uint byteOffset = offset + i;
                uint pa = byteOffset < NBPG
                    ? PHYS_A + byteOffset
                    : PHYS_B + (byteOffset - NBPG);

                Assert.That(PeekPhys(pa), Is.EqualTo(expected[i]),
                    $"byte {i} of the write at offset 0x{offset:X} belongs at physical 0x{pa:X}");
            }

            for (uint i = 0; i < 4; i++)
            {
                Assert.That(PeekPhys(PHYS_AFTER_A + i), Is.EqualTo((byte)0),
                    $"the frame physically FOLLOWING page 0 must be untouched (byte {i})");
            }
        }

        /// <summary>
        /// A 16-bit write straddles at exactly one alignment: offset 0x7FF.
        /// </summary>
        [Test]
        public void Test_Write16_Straddling_PutsTailByteInSecondPagesFrame()
        {
            Assert.That(cpu.WriteVirtualMemory16(VPAGE0 + 0x7FF, 0x5566), Is.True,
                "the straddling write must report success");

            Assert.That(PeekPhys(PHYS_A + 0x7FF), Is.EqualTo((byte)0x55),
                "high byte belongs at the end of page 0's frame");
            Assert.That(PeekPhys(PHYS_B + 0), Is.EqualTo((byte)0x66),
                "low byte belongs at the start of page 1's frame");
            Assert.That(PeekPhys(PHYS_AFTER_A + 0), Is.EqualTo((byte)0),
                "the frame physically FOLLOWING page 0 must be untouched");
        }

        /// <summary>
        /// Writes that stay inside one page must be unchanged by the split logic.
        /// </summary>
        [Test]
        public void Test_Write_NonStraddling_StillWorks()
        {
            Assert.That(cpu.WriteVirtualMemory32(VPAGE0 + 0x7FC, 0x11223344u), Is.True);
            Assert.That(PeekPhys(PHYS_A + 0x7FC), Is.EqualTo((byte)0x11));
            Assert.That(PeekPhys(PHYS_A + 0x7FD), Is.EqualTo((byte)0x22));
            Assert.That(PeekPhys(PHYS_A + 0x7FE), Is.EqualTo((byte)0x33));
            Assert.That(PeekPhys(PHYS_A + 0x7FF), Is.EqualTo((byte)0x44));
            Assert.That(PeekPhys(PHYS_B + 0), Is.EqualTo((byte)0),
                "a non-straddling write must not reach page 1");

            Assert.That(cpu.WriteVirtualMemory16(VPAGE1 + 0x10, 0x7788), Is.True);
            Assert.That(PeekPhys(PHYS_B + 0x10), Is.EqualTo((byte)0x77));
            Assert.That(PeekPhys(PHYS_B + 0x11), Is.EqualTo((byte)0x88));
        }

        /// <summary>
        /// A straddling write followed by a straddling read of the same address must round-trip.
        /// </summary>
        [Test]
        public void Test_Write32_Then_Read32_Straddling_RoundTrips()
        {
            const uint VALUE = 0xDEADBEEFu;

            Assert.That(cpu.WriteVirtualMemory32(VPAGE0 + 0x7FE, VALUE), Is.True);
            Assert.That(cpu.ReadVirtualMemory32(VPAGE0 + 0x7FE), Is.EqualTo(VALUE),
                "a straddling store must be readable back through a straddling load");
        }

        // ===================================================================
        // REGRESSION - fails against the pre-fix single-translation behaviour
        // ===================================================================

        /// <summary>
        /// REGRESSION, exact shape of the NDIX kernel crash.
        ///
        /// In the NDIX guest, ino_close()'s "cfunc = cdevsw[major(dev)].d_close" stores a 32-bit
        /// word to the kernel stack at u-area virtual address 0xE8000FFE. Bytes 0 and 1 belong to
        /// virtual page 0xE8000800, bytes 2 and 3 to virtual page 0xE8001000.
        ///
        /// Before the fix the whole word was translated once, for its first byte, and the tail
        /// two bytes were written at paddr+2 and paddr+3 - i.e. into the frame that physically
        /// FOLLOWS the first page's frame. In the guest that frame happened to be another
        /// process' u-area page 0, so the store overwrote the high half of that process' u_pcb
        /// (0xE0000300 -> 0xD5640300); the kernel dereferenced the wild pointer and died.
        ///
        /// This test reproduces that shape: a 32-bit store at offset 0x7FE of page 0, with page 1
        /// mapped to a frame that is NOT the one following page 0.
        ///
        /// Pre-fix behaviour: bytes 0x33 and 0x44 appear in FRAME_AFTER_A and FRAME_B stays zero,
        /// so both assertions below fail.
        /// </summary>
        [Test]
        public void Test_Regression_Write32_At_PageEnd_MustNotSpillIntoFollowingFrame()
        {
            const uint VALUE = 0x11223344u;

            cpu.WriteVirtualMemory32(VPAGE0 + 0x7FE, VALUE);

            // Head bytes: end of page 0's own frame.
            Assert.That(PeekPhys(PHYS_A + 0x7FE), Is.EqualTo((byte)0x11), "head byte 0");
            Assert.That(PeekPhys(PHYS_A + 0x7FF), Is.EqualTo((byte)0x22), "head byte 1");

            // Tail bytes: start of page 1's frame - the frame the NEXT VIRTUAL page maps to.
            Assert.That(PeekPhys(PHYS_B + 0), Is.EqualTo((byte)0x33),
                "tail byte 2 must land in virtual page 1's frame");
            Assert.That(PeekPhys(PHYS_B + 1), Is.EqualTo((byte)0x44),
                "tail byte 3 must land in virtual page 1's frame");

            // The frame that merely FOLLOWS page 0 physically is somebody else's memory.
            // This is the byte pair that shredded another process' u_pcb in the NDIX guest.
            Assert.That(PeekPhys(PHYS_AFTER_A + 0), Is.EqualTo((byte)0),
                "the frame after page 0 must be untouched - this is the NDIX u_pcb corruption");
            Assert.That(PeekPhys(PHYS_AFTER_A + 1), Is.EqualTo((byte)0),
                "the frame after page 0 must be untouched - this is the NDIX u_pcb corruption");
        }

        // ===================================================================
        // SECOND PAGE MISSING - nothing may be stored
        // ===================================================================

        /// <summary>Takes the traps and monitor calls of the CPU and counts the traps.</summary>
        private sealed class CountingSink : IMonitorCallSink, ITrapSink
        {
            private readonly CpuND500 _cpu;
            public int Count;
            public uint LastTrapAddress;

            public CountingSink(CpuND500 cpu) { _cpu = cpu; }

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress) => true;

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                Count++;
                LastTrapAddress = trapAddress;
                return true;
            }
        }

        /// <summary>
        /// A store whose SECOND page is missing must store nothing: ND-05.009.4 6.5.4, an
        /// instruction with one destination operand that is stopped by a trap with "during"
        /// timing "will not have stored a result". The bytes of the first page keep their value.
        /// </summary>
        [Test]
        public void Test_Write_SecondPageMissing_StoresNothing(
            [Values("16:7FF", "32:7FD", "32:7FE", "32:7FF",
                    "64:7F9", "64:7FA", "64:7FB", "64:7FC", "64:7FD", "64:7FE", "64:7FF")] string shape)
        {
            int colon = shape.IndexOf(':');
            int width = int.Parse(shape.Substring(0, colon));
            uint offset = System.Convert.ToUInt32(shape.Substring(colon + 1), 16);

            // With a MonitorCallSink the CPU runs under a real SINTRAN and a missing page faults;
            // without one it maps a new page (CpuND500.MMU.cs TryGrowEmulationDataPage).
            var sink = new CountingSink(cpu);
            cpu.MonitorCallSink = sink;
            cpu.TrapSink = sink;
            WritePageTableEntry(1, 0);      // page 1 is missing
            for (uint o = offset; o < NBPG; o++) PokePhys(PHYS_A + o, 0xCC);

            bool stored;
            switch (width)
            {
                case 16: stored = cpu.WriteVirtualMemory16(VPAGE0 + offset, 0x1122); break;
                case 32: stored = cpu.WriteVirtualMemory32(VPAGE0 + offset, 0x11223344u); break;
                default: stored = cpu.WriteVirtualMemory64(VPAGE0 + offset, 0x1122334455667788UL); break;
            }

            Assert.That(stored, Is.False, "the store must report that it failed");
            Assert.That(sink.Count, Is.EqualTo(1), "the missing page must raise one trap");
            Assert.That(sink.LastTrapAddress, Is.EqualTo(VPAGE1), "the fault is at the first byte of the second page");
            for (uint o = offset; o < NBPG; o++)
            {
                Assert.That(PeekPhys(PHYS_A + o), Is.EqualTo((byte)0xCC),
                    $"the first page must be unchanged at offset 0x{o:X}");
            }
        }
    }
}
