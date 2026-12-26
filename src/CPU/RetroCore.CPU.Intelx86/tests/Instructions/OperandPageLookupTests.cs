//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// A word or dword operand is translated once when all of it is inside the segment limit and
    /// on one page; these tests pin the cases where one lookup is not enough and every byte must
    /// be checked on its own.
    /// </summary>
    /// <remarks>
    /// Page layout used by every test:
    ///  - linear page 0x10 (0x10000..0x10FFF) maps to physical 0x3000.
    ///  - linear page 0x11 (0x11000..0x11FFF) maps to physical 0x5000, or is not present.
    /// The two frames are not next to each other, so an operand that crosses the page boundary
    /// read from one physical address comes back with the wrong upper bytes.
    /// </remarks>
    [TestFixture]
    public class OperandPageLookupTests
    {
        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;
        private const uint FrameLow = 0x0000_3000u;
        private const uint FrameHigh = 0x0000_5000u;

        [Test]
        public void Dword_inside_one_page_reads_and_writes_its_own_four_bytes()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(secondPagePresent: true, dsLimit: 0xFFFFFFFFu);
            WriteDword(bus, FrameLow + 0x104, 0x44332211u);

            uint read = MemoryAccess.ReadDword32(ref cpu.Registers.State, 0x10104);
            MemoryAccess.WriteDword32(ref cpu.Registers.State, 0x10200, 0xDDCCBBAAu);

            Assert.That(read, Is.EqualTo(0x44332211u));
            Assert.That(ReadDword(bus, FrameLow + 0x200), Is.EqualTo(0xDDCCBBAAu));
        }

        [Test]
        public void Dword_across_a_page_boundary_takes_its_upper_bytes_from_the_next_page()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(secondPagePresent: true, dsLimit: 0xFFFFFFFFu);
            bus.Memory[FrameLow + 0xFFE] = 0x11;
            bus.Memory[FrameLow + 0xFFF] = 0x22;
            bus.Memory[FrameHigh + 0x000] = 0x33;
            bus.Memory[FrameHigh + 0x001] = 0x44;

            uint read = MemoryAccess.ReadDword32(ref cpu.Registers.State, 0x10FFE);

            Assert.That(read, Is.EqualTo(0x44332211u),
                "bytes 2 and 3 are on linear page 0x11, which is physical 0x5000, not 0x4000");
        }

        [Test]
        public void Word_written_across_a_page_boundary_puts_its_high_byte_on_the_next_page()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(secondPagePresent: true, dsLimit: 0xFFFFFFFFu);

            MemoryAccess.WriteWord32(ref cpu.Registers.State, 0x10FFF, 0xBBAA);

            Assert.That(bus.Memory[FrameLow + 0xFFF], Is.EqualTo((byte)0xAA));
            Assert.That(bus.Memory[FrameHigh + 0x000], Is.EqualTo((byte)0xBB));
            Assert.That(bus.Memory[FrameLow + 0x1000], Is.EqualTo((byte)0x00),
                "physical 0x4000 is not part of the mapping and must not be written");
        }

        [Test]
        public void Dword_running_into_a_page_that_is_not_present_raises_a_page_fault_at_that_page()
        {
            (Cpu8086 cpu, _) = MakeCpu(secondPagePresent: false, dsLimit: 0xFFFFFFFFu);

            Cpu8086FaultException? ex = Assert.Throws<Cpu8086FaultException>(
                () => MemoryAccess.ReadDword32(ref cpu.Registers.State, 0x10FFE));

            Assert.That(ex!.Vector, Is.EqualTo((byte)14), "#PF is vector 14");
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x11000u),
                "CR2 holds the first linear address that is not present");
        }

        [Test]
        public void Dword_whose_last_byte_is_past_the_segment_limit_raises_a_general_protection_fault()
        {
            // Limit 0x10106: offsets 0x10104..0x10106 are inside, 0x10107 is not
            // (80386 PRM 5.1: every byte of an operand must be within the limit).
            (Cpu8086 cpu, _) = MakeCpu(secondPagePresent: true, dsLimit: 0x10106u);

            Cpu8086FaultException? ex = Assert.Throws<Cpu8086FaultException>(
                () => MemoryAccess.ReadDword32(ref cpu.Registers.State, 0x10104));

            Assert.That(ex!.Vector, Is.EqualTo((byte)13), "#GP is vector 13");
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(bool secondPagePresent, uint dsLimit)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            cpu.Registers.State.DS = 0x0010;
            cpu.Registers.State.DsBase = 0u;
            cpu.Registers.State.DsLimit = dsLimit;
            cpu.Registers.State.DsAccess = 0x93;
            cpu.Registers.State.ActiveSegment = 0x0010;
            cpu.Registers.State.CR3 = PageDirBase;
            cpu.Registers.State.CR0 = 0x8000_0001u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();

            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, PageTblBase + 0x10 * 4, FrameLow | 0x3u);
            WriteDword(bus, PageTblBase + 0x11 * 4, secondPagePresent ? (FrameHigh | 0x3u) : 0u);
            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint addr)
        {
            return (uint)(bus.Memory[addr]
                | (bus.Memory[addr + 1] << 8)
                | (bus.Memory[addr + 2] << 16)
                | (bus.Memory[addr + 3] << 24));
        }
    }
}
