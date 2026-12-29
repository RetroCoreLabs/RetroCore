//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 machine's memory as the shared debugger sees it, with paging ON: the prefix
    /// picks the page table (instruction side or data side) and the level picks whose paging
    /// control register is used. The reading code came from the old machine; the join to the
    /// shared debugger is new.
    /// </summary>
    /// <remarks>
    /// Set-up, on a new machine (memory management with 16 page tables, extended mode):
    /// virtual page 1 (word addresses 0400 to 07FF hex) is mapped
    ///  - by page table 1 to physical page 40 hex (word 10000 hex and on),
    ///  - by page table 2 to physical page 80 hex (word 20000 hex and on),
    ///  - by page table 3 to physical page C0 hex (word 30000 hex and on).
    /// Level 0 uses table 1 for instructions and table 2 for data; level 3 uses table 3 for
    /// both. The CPU stays on level 0 the whole time. The page table entry and the paging
    /// control register are written the way the copied paging test (ND100_MMS1Test) writes them.
    /// </remarks>
    [TestFixture]
    public class ND100MachineDebugMemoryPagingTests
    {
        private const uint VirtualPage = 1;
        private const uint VirtualAddress = 0x0405;

        /// <summary>Page table entry, high word: write permitted (bit 15), read permitted (bit 14), ring 1 (bit 9).</summary>
        private const ushort EntryHighWord = 1 << 15 | 1 << 14 | 1 << 9;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private IMachineDebugMemory _memory = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
            _memory = _machine;
            Assert.That(_machine.GetCpuConfigValue("mms"), Is.EqualTo("MMS2"), "this set-up is for 16 page tables");
            Assert.That(_regs.PIL, Is.EqualTo(0));

            // The three physical words, written while paging is still off.
            WritePhysical(0x10005, 0x1111);
            WritePhysical(0x20005, 0x2222);
            WritePhysical(0x30005, 0x3333);

            MapPage(pageTable: 1, physicalPage: 0x40);
            MapPage(pageTable: 2, physicalPage: 0x80);
            MapPage(pageTable: 3, physicalPage: 0xC0);

            _regs.PCR[0] = PagingControl(level: 0, dataTable: 2, instructionTable: 1);
            _regs.PCR[3] = PagingControl(level: 3, dataTable: 3, instructionTable: 3);
            _regs.SEXI = true;
            _regs.PONI = true;
        }

        private void WritePhysical(uint wordAddress, ushort value)
        {
            byte[] bytes = { (byte)(value >> 8), (byte)value };
            Assert.That(_memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, wordAddress, -1), bytes, out _), Is.True);
        }

        private void MapPage(uint pageTable, ushort physicalPage)
        {
            int place = _regs.pagingTables.GetPTShadowAddress(pageTable, VirtualPage, true, CpuND100.PageTableMode.Sixteen);
            _regs.pagingTables.shadowRam[place] = EntryHighWord;
            _regs.pagingTables.shadowRam[place + 1] = physicalPage;
        }

        /// <summary>Paging control register: ring 1, bit 2 for 16 page tables, level, data table, instruction table.</summary>
        private static ushort PagingControl(int level, int dataTable, int instructionTable)
        {
            return (ushort)(1 | 1 << 2 | level << 3 | dataTable << 7 | instructionTable << 11);
        }

        private static DebugMemoryReference Reference(DebugAddressSpace space, uint address, int level)
        {
            DebugMemoryReference reference = default;
            reference.Space = space;
            reference.Pil = level;
            reference.Address = address;
            return reference;
        }

        private ushort ReadWord(DebugAddressSpace space, int level)
        {
            byte[] data = _memory.ReadDebugMemory(Reference(space, VirtualAddress, level), 2, out int unreadable);
            Assert.That(unreadable, Is.EqualTo(0), space + " level " + level);
            return (ushort)(data[0] << 8 | data[1]);
        }

        [Test]
        public void ThePrefix_PicksThePageTable()
        {
            Assert.That(ReadWord(DebugAddressSpace.ISpace, -1), Is.EqualTo(0x1111), "instruction side: page table 1");
            Assert.That(ReadWord(DebugAddressSpace.DSpace, -1), Is.EqualTo(0x2222), "data side: page table 2");
            Assert.That(ReadWord(DebugAddressSpace.Virtual, -1), Is.EqualTo(0x1111), "no prefix means the instruction side");
        }

        [Test]
        public void TheLevel_PicksWhosePagingIsUsed_AndTheCpuStaysWhereItIs()
        {
            Assert.That(ReadWord(DebugAddressSpace.ISpace, 3), Is.EqualTo(0x3333));
            Assert.That(ReadWord(DebugAddressSpace.DSpace, 3), Is.EqualTo(0x3333));
            Assert.That(ReadWord(DebugAddressSpace.ISpace, 0), Is.EqualTo(0x1111));

            Assert.That(_regs.PIL, Is.EqualTo(0), "reading for another level does not change the level");
        }

        [Test]
        public void APageThatIsNotMapped_IsReportedAsUnreadable_NotAsZeros()
        {
            // Virtual page 2 has no entry in page table 1.
            byte[] data = _memory.ReadDebugMemory(Reference(DebugAddressSpace.ISpace, 0x0805, -1), 4, out int unreadable);

            Assert.That(unreadable, Is.EqualTo(4));
            Assert.That(data, Is.EqualTo(new byte[] { 0, 0, 0, 0 }));

            bool written = _memory.WriteDebugMemory(Reference(DebugAddressSpace.ISpace, 0x0805, -1), new byte[] { 1, 2 }, out int bytesWritten);
            Assert.That(written, Is.False);
            Assert.That(bytesWritten, Is.EqualTo(0));
        }

        [Test]
        public void AWriteByVirtualAddress_LandsInThePhysicalPageOfThatSpace()
        {
            Assert.That(_memory.WriteDebugMemory(Reference(DebugAddressSpace.DSpace, VirtualAddress, -1), new byte[] { 0xBE, 0xEF }, out _), Is.True);

            byte[] data = _memory.ReadDebugMemory(Reference(DebugAddressSpace.Physical, 0x20005, -1), 2, out _);
            Assert.That(data, Is.EqualTo(new byte[] { 0xBE, 0xEF }), "data side of level 0 is physical page 80 hex");
            Assert.That(ReadWord(DebugAddressSpace.ISpace, -1), Is.EqualTo(0x1111), "the instruction side is untouched");
        }

        [Test]
        public void Reading_LeavesNoMarkInThePageTable()
        {
            int place = _regs.pagingTables.GetPTShadowAddress(1, VirtualPage, true, CpuND100.PageTableMode.Sixteen);
            ushort highBefore = _regs.pagingTables.shadowRam[place];
            ushort lowBefore = _regs.pagingTables.shadowRam[place + 1];

            ReadWord(DebugAddressSpace.ISpace, -1);
            _memory.WriteDebugMemory(Reference(DebugAddressSpace.ISpace, VirtualAddress, -1), new byte[] { 0x11, 0x11 }, out _);

            Assert.That(_regs.pagingTables.shadowRam[place], Is.EqualTo(highBefore), "no \"page used\" or \"written in page\" mark");
            Assert.That(_regs.pagingTables.shadowRam[place + 1], Is.EqualTo(lowBefore));
        }
    }
}
