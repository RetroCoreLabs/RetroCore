//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The debugger's memory on a processor with paging on: an address means what the program means by it,
    /// and looking changes nothing.
    /// </summary>
    /// <remarks>
    /// Page tables: Intel "80386 Programmer's Reference Manual" (1986), section 5.2. The directory is at
    /// 1000, the table for linear 00400000-007FFFFF at 2000. Linear 00401000 is the page at 5000, linear
    /// 00402000 the page at 9000, and linear 00403000 is not present.
    /// </remarks>
    [TestFixture(CpuLevel.Intel80386)]
    [TestFixture(CpuLevel.Intel80486)]
    public sealed class PagedDebuggerMemoryTests
    {
        private const uint Directory = 0x1000;
        private const uint Table = 0x2000;
        private const uint MappedPage = 0x5000;
        private const uint NextPage = 0x9000;
        private const uint Linear = 0x0040_1000;
        private const uint NotPresent = 0x0040_3000;
        private const uint FaultAddress = 0x1234_5678;

        private readonly CpuLevel _level;
        private RetroCore.SystemBus.SystemBus _bus = null!;
        private Cpu8086 _cpu = null!;
        private int _seenOnTheBus;

        /// <summary>
        /// Makes the tests of one processor.
        /// </summary>
        /// <param name="level">The processor.</param>
        public PagedDebuggerMemoryTests(CpuLevel level)
        {
            _level = level;
        }

        /// <summary>
        /// A processor with paging on, and something that watches every access on its bus.
        /// </summary>
        [SetUp]
        public void Setup()
        {
            _bus = new RetroCore.SystemBus.SystemBus();
            _bus.InstallFastMemory(0, 0xFFFFF, new byte[0x100000], false, "RAM");
            WriteDword(Directory + 4, Table | 7);
            WriteDword(Table + 4, MappedPage | 7);
            WriteDword(Table + 8, NextPage | 7);
            _bus.WriteMemory(MappedPage, 0xA5);
            _bus.WriteMemory(MappedPage + 0xFFF, 0x11);
            _bus.WriteMemory(NextPage, 0x22);
            _cpu = new Cpu8086(_bus, _level);
            _cpu.Reset();
            ref CpuState8086 s = ref _cpu.Registers.State;
            s.A20ClearMask = 0;
            s.CR3 = Directory;
            s.CR2 = FaultAddress;
            s.CR0 = 0x8000_0001u;
            _cpu.OnCr0Changed();
            _seenOnTheBus = 0;
            _bus.MemoryAccessed += CountAccess;
        }

        private void CountAccess(uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => _seenOnTheBus++;

        private void WriteDword(uint address, uint value)
        {
            for (int i = 0; i < 4; i++) _bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
        }

        private uint PeekDword(uint address)
        {
            uint value = 0;
            for (int i = 3; i >= 0; i--) value = (value << 8) | _bus.PeekMemory(address + (uint)i);
            return value;
        }

        /// <summary>
        /// A linear address shows the byte of the page it is mapped to, and the next page starts where its own
        /// entry says.
        /// </summary>
        [Test]
        public void Read_GoesThroughThePageTables()
        {
            Assert.That(_cpu.ReadByteForDebugger(Linear), Is.EqualTo(0xA5));
            Assert.That(_cpu.ReadByteForDebugger(Linear + 0xFFF), Is.EqualTo(0x11));
            Assert.That(_cpu.ReadByteForDebugger(Linear + 0x1000), Is.EqualTo(0x22));
        }

        /// <summary>
        /// A page that is not present shows FF, by its table entry and by its directory entry.
        /// </summary>
        [Test]
        public void Read_PageNotPresent_ShowsFF()
        {
            Assert.That(_cpu.ReadByteForDebugger(NotPresent), Is.EqualTo(0xFF));
            Assert.That(_cpu.ReadByteForDebugger(MappedPage), Is.EqualTo(0xFF), "linear 00005000 has no directory entry");
        }

        /// <summary>
        /// The physical address shows the byte itself, whatever the page tables say.
        /// </summary>
        [Test]
        public void PhysicalRead_DoesNotGoThroughThePageTables()
        {
            Assert.That(_cpu.TryReadPhysicalByteForDebugger(MappedPage, out byte value), Is.True);
            Assert.That(value, Is.EqualTo(0xA5));
        }

        /// <summary>
        /// Looking leaves the fault address and the accessed and dirty bits alone, and nothing that watches
        /// the bus sees it.
        /// </summary>
        [Test]
        public void Look_ChangesNothing()
        {
            _cpu.ReadByteForDebugger(Linear);
            _cpu.ReadByteForDebugger(NotPresent);
            _cpu.TryReadPhysicalByteForDebugger(MappedPage, out _);

            Assert.That(_cpu.Registers.State.CR2, Is.EqualTo(FaultAddress), "CR2");
            Assert.That(PeekDword(Directory + 4), Is.EqualTo(Table | 7), "directory entry");
            Assert.That(PeekDword(Table + 4), Is.EqualTo(MappedPage | 7), "table entry");
            Assert.That(_seenOnTheBus, Is.EqualTo(0), "accesses seen on the bus");
        }

        /// <summary>
        /// The disassembler reads the same bytes in the same quiet way.
        /// </summary>
        [Test]
        public void Disassembly_IsNotSeenOnTheBus()
        {
            string text = _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(Linear);

            Assert.That(text, Does.Contain("movs"), "A5 is MOVS");
            Assert.That(_seenOnTheBus, Is.EqualTo(0), "accesses seen on the bus");
        }

        /// <summary>
        /// A write lands in the page the address is mapped to; on a page that is not present it is dropped.
        /// </summary>
        [Test]
        public void Write_GoesThroughThePageTables()
        {
            _cpu.WriteByteForDebugger(Linear, 0x3C);
            _cpu.WriteByteForDebugger(NotPresent, 0x77);

            Assert.That(_bus.PeekMemory(MappedPage), Is.EqualTo(0x3C));
            Assert.That(_bus.PeekMemory(0), Is.EqualTo(0), "a dropped write must not land at physical 0");
            Assert.That(PeekDword(Table + 4), Is.EqualTo(MappedPage | 7), "table entry");
            Assert.That(_cpu.Registers.State.CR2, Is.EqualTo(FaultAddress), "CR2");
        }

        /// <summary>
        /// With paging off the address is the physical one.
        /// </summary>
        [Test]
        public void PagingOff_TheAddressIsPhysical()
        {
            _cpu.Registers.State.CR0 = 1;
            _cpu.OnCr0Changed();

            Assert.That(_cpu.ReadByteForDebugger(MappedPage), Is.EqualTo(0xA5));
        }
    }
}
