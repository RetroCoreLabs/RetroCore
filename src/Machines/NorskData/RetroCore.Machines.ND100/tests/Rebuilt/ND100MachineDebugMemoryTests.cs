//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 machine as the shared debugger sees its memory (IMachineDebugMemory): reads,
    /// writes and disassembly by address space. The reading and writing code came from the old
    /// machine; the join to the shared debugger is new in this repository.
    /// </summary>
    /// <remarks>
    /// An address is a WORD address. A word comes back as two bytes, high byte first. A new
    /// machine has paging off (checked in the first test), so a virtual address is the same
    /// word of physical memory.
    /// </remarks>
    [TestFixture]
    public class ND100MachineDebugMemoryTests
    {
        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private IMachineDebugMemory _memory = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _memory = _machine;
        }

        private static DebugMemoryReference Reference(DebugAddressSpace space, uint address)
        {
            DebugMemoryReference reference = default;
            reference.Space = space;
            reference.Pil = -1;      // the level the CPU is on
            reference.Address = address;
            return reference;
        }

        [Test]
        public void PhysicalWrite_IsReadBackHighByteFirst_AndSeenByTheCpu()
        {
            Assert.That(((Registers)_cpu.CpuRegisters).PONI, Is.False, "a new machine has paging off");

            bool written = _memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, 0x0700),
                new byte[] { 0x12, 0x34, 0xAB, 0xCD }, out int bytesWritten);
            Assert.That(written, Is.True);
            Assert.That(bytesWritten, Is.EqualTo(4));

            byte[] back = _memory.ReadDebugMemory(Reference(DebugAddressSpace.Physical, 0x0700), 4, out int unreadable);
            Assert.That(unreadable, Is.EqualTo(0));
            Assert.That(back, Is.EqualTo(new byte[] { 0x12, 0x34, 0xAB, 0xCD }));

            // The same two words through the CPU's own memory read.
            Assert.That(_cpu.ReadVirtualMemory(0x0700, CpuND100.PageTable.StandardPageTable), Is.EqualTo(0x1234));
            Assert.That(_cpu.ReadVirtualMemory(0x0701, CpuND100.PageTable.StandardPageTable), Is.EqualTo(0xABCD));
        }

        [Test]
        public void WithPagingOff_EveryVirtualSpaceReadsTheSamePhysicalWord()
        {
            _cpu.WriteVirtualMemory(0x0710, 0x5AA5, CpuND100.PageTable.StandardPageTable);

            DebugAddressSpace[] spaces = { DebugAddressSpace.Virtual, DebugAddressSpace.ISpace, DebugAddressSpace.DSpace, DebugAddressSpace.Physical };
            for (int i = 0; i < spaces.Length; i++)
            {
                byte[] data = _memory.ReadDebugMemory(Reference(spaces[i], 0x0710), 2, out int unreadable);
                Assert.That(unreadable, Is.EqualTo(0), spaces[i].ToString());
                Assert.That(data, Is.EqualTo(new byte[] { 0x5A, 0xA5 }), spaces[i].ToString());
            }
        }

        [Test]
        public void PhysicalAddress_DoesNotWrapAt64KWords()
        {
            // Word 0x10700 is in the second 64K words; a 16 bit wrap would land on word 0x0700.
            _memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, 0x0700), new byte[] { 0x11, 0x11 }, out _);
            _memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, 0x10700), new byte[] { 0x22, 0x22 }, out int bytesWritten);
            Assert.That(bytesWritten, Is.EqualTo(2));

            Assert.That(_memory.ReadDebugMemory(Reference(DebugAddressSpace.Physical, 0x0700), 2, out _), Is.EqualTo(new byte[] { 0x11, 0x11 }));
            Assert.That(_memory.ReadDebugMemory(Reference(DebugAddressSpace.Physical, 0x10700), 2, out _), Is.EqualTo(new byte[] { 0x22, 0x22 }));
        }

        [Test]
        public void OddByteCount_ReportsTheHalfWordAsUnreadable()
        {
            _memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, 0x0720), new byte[] { 0x01, 0x02, 0x03, 0x04 }, out _);

            byte[] data = _memory.ReadDebugMemory(Reference(DebugAddressSpace.Physical, 0x0720), 3, out int unreadable);

            Assert.That(data, Is.EqualTo(new byte[] { 0x01, 0x02, 0x00 }), "whole words only; the half word stays zero");
            Assert.That(unreadable, Is.EqualTo(1));
        }

        [Test]
        public void Disassembly_GivesOneLinePerWord_AtTheAskedAddresses()
        {
            // JMP * (octal 124000) twice.
            _memory.WriteDebugMemory(Reference(DebugAddressSpace.Physical, 0x0730), new byte[] { 0xA8, 0x00, 0xA8, 0x00 }, out _);

            Dictionary<uint, string> lines = _memory.DisassembleDebugMemory(Reference(DebugAddressSpace.Virtual, 0x0730), 2);

            Assert.That(lines.Count, Is.EqualTo(2));
            Assert.That(lines.ContainsKey(0x0730), Is.True);
            Assert.That(lines.ContainsKey(0x0731), Is.True);
            Assert.That(lines[0x0730], Does.Contain("JMP"));
        }
    }
}
