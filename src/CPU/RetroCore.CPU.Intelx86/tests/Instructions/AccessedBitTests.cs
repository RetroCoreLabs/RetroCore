//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The accessed (A) bit of a code or data descriptor is set in the descriptor table when a
    /// selector for it is loaded into a segment register.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) §5.1.1 (page 93): "Accessed bit: The
    /// processor sets this bit when the segment is accessed; i.e., a selector for the
    /// descriptor is loaded into a segment register or used by a selector test instruction."
    /// 80286 Programmer's Reference Manual (1983), chapter 7 (page 7-12): "Whenever a segment
    /// descriptor is loaded into a segment register, the accessed bit in the descriptor table
    /// is set to 1."</para>
    /// <para>Found 2026-11-06 on the Slackware kernel start: its GDT descriptors 0x10 and 0x18
    /// have A = 0, and the emulator never set it, so an operating system that clears the A bits
    /// to see which segments were used would never see one set again.</para>
    /// </remarks>
    [TestFixture]
    public class AccessedBitTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelFlat = 0x0010;
        private const ushort SelData = 0x0018;
        private const ushort SelCode = 0x0020;
        private const uint CodeAt = 0x00001000u;
        private const uint PageDir = 0x00070000u;
        private const uint PageTable = 0x00071000u;
        private const uint GdtPte = PageTable + ((GdtPhysical >> 12) << 2);   // the table entry of the GDT page

        /// <summary>
        /// MOV DS, AX with a data descriptor whose access byte is 92 (A = 0) leaves 93 in the
        /// GDT.
        /// </summary>
        [Test]
        public void Mov_ds_sets_the_accessed_bit_in_the_gdt()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = Make(bus, 0x8E, 0xD8);   // MOV DS, AX
            cpu.Registers.State.EAX = SelData;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.DS, Is.EqualTo(SelData), "DS is loaded");
            Assert.That(bus.Memory[GdtPhysical + SelData + 5u], Is.EqualTo((byte)0x93), "access byte 92 becomes 93: A set");
        }

        /// <summary>
        /// JMP FAR to a code descriptor whose access byte is 9A (A = 0) leaves 9B in the GDT.
        /// </summary>
        [Test]
        public void Far_jmp_sets_the_accessed_bit_of_the_code_descriptor()
        {
            TestBus bus = new TestBus();
            // JMP FAR 0020:00003000 (32-bit operand size in a 32-bit code segment).
            Cpu8086 cpu = Make(bus, 0xEA, 0x00, 0x30, 0x00, 0x00, 0x20, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode), "CS is loaded");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00003000u));
            Assert.That(bus.Memory[GdtPhysical + SelCode + 5u], Is.EqualTo((byte)0x9B), "access byte 9A becomes 9B: A set");
        }

        /// <summary>
        /// The rest of the descriptor is not changed by the write-back.
        /// </summary>
        [Test]
        public void Only_the_accessed_bit_changes()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = Make(bus, 0x8E, 0xD8);   // MOV DS, AX
            cpu.Registers.State.EAX = SelData;

            cpu.ExecuteOne();

            byte[] expected = { 0xFF, 0xFF, 0x00, 0x30, 0x12, 0x93, 0xCF, 0x00 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(bus.Memory[GdtPhysical + SelData + (uint)i], Is.EqualTo(expected[i]), "descriptor byte " + i);
            }
        }

        /// <summary>
        /// An 80386 writes the access byte back even when A is already 1. i486 Processor
        /// Programmer's Reference Manual (1990) §13.1.2 (page 13-4): "the 386 DX processor
        /// always updates the Accessed bit, whether it is clear or not." The write is seen
        /// through paging: it sets the dirty bit of the page that holds the GDT.
        /// </summary>
        [Test]
        public void A_386_writes_the_access_byte_even_when_the_accessed_bit_is_set()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakePaged(bus, CpuLevel.Intel80386, 0x8E, 0xD8);   // MOV DS, AX
            cpu.Registers.State.EAX = SelFlat;   // access byte 93: A already 1

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.DS, Is.EqualTo(SelFlat), "DS is loaded");
            Assert.That(ReadDword(bus, GdtPte) & 0x40u, Is.EqualTo(0x40u), "the GDT page is dirty: the byte was written");
            Assert.That(bus.Memory[GdtPhysical + SelFlat + 5u], Is.EqualTo((byte)0x93), "the byte written is the same 93");
        }

        /// <summary>
        /// An 80486 writes the access byte only when A is 0. i486 Processor Programmer's
        /// Reference Manual (1990) §13.1.2 (page 13-4): "The i486 processor only updates the
        /// Accessed bit if it is not already set."
        /// </summary>
        [Test]
        public void A_486_does_not_write_the_access_byte_when_the_accessed_bit_is_set()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakePaged(bus, CpuLevel.Intel80486, 0x8E, 0xD8);   // MOV DS, AX
            cpu.Registers.State.EAX = SelFlat;   // access byte 93: A already 1

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.DS, Is.EqualTo(SelFlat), "DS is loaded");
            Assert.That(ReadDword(bus, GdtPte) & 0x40u, Is.EqualTo(0u), "the GDT page is not dirty: nothing was written");
        }

        /// <summary>
        /// An 80486 does write the access byte when A is 0.
        /// </summary>
        [Test]
        public void A_486_writes_the_accessed_bit_when_it_is_clear()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakePaged(bus, CpuLevel.Intel80486, 0x8E, 0xD8);   // MOV DS, AX
            cpu.Registers.State.EAX = SelData;   // access byte 92: A = 0

            cpu.ExecuteOne();

            Assert.That(bus.Memory[GdtPhysical + SelData + 5u], Is.EqualTo((byte)0x93), "access byte 92 becomes 93: A set");
            Assert.That(ReadDword(bus, GdtPte) & 0x40u, Is.EqualTo(0x40u), "the GDT page is dirty");
        }

        // An 80386 in protected mode at CPL 0, no paging: CS a flat 32-bit code segment, SS a
        // flat data segment. GDT entry 0018 is a data segment at base 00123000 with A = 0
        // (access byte 92); entry 0020 a flat 32-bit code segment with A = 0 (access byte 9A).
        private static Cpu8086 Make(TestBus bus, params byte[] code)
        {
            return Make(bus, CpuLevel.Intel80386, code);
        }

        // The same, with paging turned on after the segments are loaded: the first 1 MB is
        // mapped one to one (present, writable, supervisor), and every table entry starts with
        // its accessed and dirty bits clear.
        private static Cpu8086 MakePaged(TestBus bus, CpuLevel level, params byte[] code)
        {
            Cpu8086 cpu = Make(bus, level, code);
            WriteDword(bus, PageDir, PageTable | 0x3u);
            for (uint page = 0; page < 0x100u; page++)
            {
                WriteDword(bus, PageTable + (page << 2), (page << 12) | 0x3u);
            }
            cpu.Registers.State.CR3 = PageDir;
            cpu.Registers.State.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            return cpu;
        }

        private static Cpu8086 Make(TestBus bus, CpuLevel level, params byte[] code)
        {
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelFlat, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelData, 0xFF, 0xFF, 0x00, 0x30, 0x12, 0x92, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelCode, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9A, 0xCF, 0x00);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelFlat);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelFlat);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return cpu;
        }

        private static void Splat(TestBus bus, uint at, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[at + (uint)i] = bytes[i];
            }
        }

        private static void WriteDword(TestBus bus, uint physical, uint value)
        {
            bus.Memory[physical] = (byte)value;
            bus.Memory[physical + 1] = (byte)(value >> 8);
            bus.Memory[physical + 2] = (byte)(value >> 16);
            bus.Memory[physical + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint physical)
        {
            return (uint)(bus.Memory[physical] | (bus.Memory[physical + 1] << 8)
                | (bus.Memory[physical + 2] << 16) | (bus.Memory[physical + 3] << 24));
        }
    }
}
