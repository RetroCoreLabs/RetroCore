//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// SGDT / SIDT / LGDT / LIDT on the 80286 against the 80386: the 286 has a 24-bit
    /// descriptor-table base and stores 0xFF in the 6th byte.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Source: 80386 Programmer's Reference Manual, SGDT/SIDT compatibility note: "The
    /// 80286 stores 1's in these upper bits, whereas the 80386 stores 0's if the
    /// operand-size attribute is 16 bits." LGDT/LIDT: with a 16-bit operand "the high-order
    /// eight bits of the six-byte data operand are not used".
    /// </para>
    /// <para>
    /// Why it matters: MINIX 2.0's getprocessor() (lib/i86/misc/getprocessor.s) tells a 286
    /// from a 386 with SIDT and "top byte of IDT ptr is always FF on 286". With 0x00 there the
    /// MINIX boot monitor took the 80286 PC/AT for a 386, ran a 32-bit PUSHFD and looped for
    /// ever on the invalid-opcode exception (measured 2026-11-02).
    /// </para>
    /// <para>
    /// The 386 case: real 386s are reported to store all 32 bits whatever the operand size
    /// (the OS/2 Museum, "SGDT/SIDT Fiction and Reality"); the 386 tests here pin that the
    /// 6th byte is the base's top byte, not 0xFF.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class DescriptorTableRegister286Tests
    {
        private const int CodeBase = 0x10000;
        private const int DataBase = 0x20000;

        [Test]
        public void Sidt_on_286_stores_FF_in_the_sixth_byte()
        {
            // LIDT [BX] (0F 01 1F), then SIDT [BX+10] (0F 01 4F 10).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0x0F, 0x01, 0x1F, 0x0F, 0x01, 0x4F, 0x10);
            cpu.Registers.BX = 0x0100;
            Plant(bus, 0x0100, 0x03FF, 0x00123456u);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            AssertBytes(bus, 0x0110, 0xFF, 0x03, 0x56, 0x34, 0x12, 0xFF);
        }

        [Test]
        public void Sgdt_on_286_stores_FF_in_the_sixth_byte()
        {
            // LGDT [BX] (0F 01 17), then SGDT [BX+10] (0F 01 47 10).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0x0F, 0x01, 0x17, 0x0F, 0x01, 0x47, 0x10);
            cpu.Registers.BX = 0x0100;
            Plant(bus, 0x0100, 0x07FF, 0x00ABCDEFu);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            AssertBytes(bus, 0x0110, 0xFF, 0x07, 0xEF, 0xCD, 0xAB, 0xFF);
        }

        [Test]
        public void Lgdt_and_Lidt_on_286_do_not_use_the_sixth_byte()
        {
            // The 6th byte is 0x5A; the 286 keeps a 24-bit base.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0x0F, 0x01, 0x17, 0x0F, 0x01, 0x1F);
            cpu.Registers.BX = 0x0100;
            Plant(bus, 0x0100, 0x07FF, 0x5A123456u);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0x00123456u), "LGDT base on the 286");
            Assert.That(cpu.Registers.State.IdtrBase, Is.EqualTo(0x00123456u), "LIDT base on the 286");
            Assert.That(cpu.Registers.State.GdtrLimit, Is.EqualTo((ushort)0x07FF));
            Assert.That(cpu.Registers.State.IdtrLimit, Is.EqualTo((ushort)0x07FF));
        }

        [Test]
        public void Sidt_after_reset_tells_a_286_from_a_386_as_minix_does()
        {
            // MINIX getprocessor: sidt -6(bp); cmpb -1(bp), #0xFF; je it_is_a_286.
            (Cpu8086 cpu286, TestBus bus286) = MakeCpu(CpuLevel.Intel80286, 0x0F, 0x01, 0x0F);
            cpu286.Registers.BX = 0x0100;
            cpu286.ExecuteOne();
            Assert.That(bus286.Memory[DataBase + 0x0105], Is.EqualTo(0xFF), "80286: SIDT 6th byte");

            (Cpu8086 cpu386, TestBus bus386) = MakeCpu(CpuLevel.Intel80386, 0x0F, 0x01, 0x0F);
            cpu386.Registers.BX = 0x0100;
            cpu386.ExecuteOne();
            Assert.That(bus386.Memory[DataBase + 0x0105], Is.Not.EqualTo(0xFF), "80386: SIDT 6th byte is the base's top byte");
        }

        [Test]
        public void Lgdt_and_Lidt_on_386_with_a_16_bit_operand_do_not_use_the_sixth_byte()
        {
            // 80386 Programmer's Reference Manual, LGDT/LIDT: with a 16-bit operand "the
            // high-order eight bits of the six-byte data operand are not used". The SCO Xenix
            // 386 2.3.4 boot loader runs this form with 0x92 in the 6th byte.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80386, 0x0F, 0x01, 0x17, 0x0F, 0x01, 0x1F);
            cpu.Registers.BX = 0x0100;
            Plant(bus, 0x0100, 0x07FF, 0x5A123456u);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0x00123456u), "LGDT base, 16-bit operand");
            Assert.That(cpu.Registers.State.IdtrBase, Is.EqualTo(0x00123456u), "LIDT base, 16-bit operand");
        }

        [Test]
        public void Lgdt_and_Sgdt_on_386_with_a_32_bit_operand_keep_all_32_base_bits()
        {
            // 66 0F 01 17 = LGDT [bx] with a 32-bit operand; 66 0F 01 47 10 = SGDT [bx+10h].
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80386, 0x66, 0x0F, 0x01, 0x17, 0x66, 0x0F, 0x01, 0x47, 0x10);
            cpu.Registers.BX = 0x0100;
            Plant(bus, 0x0100, 0x07FF, 0x5A123456u);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0x5A123456u));
            AssertBytes(bus, 0x0110, 0xFF, 0x07, 0x56, 0x34, 0x12, 0x5A);
        }

        // A CPU at the given level with code at 1000:0000 and DS = 2000.
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(CpuLevel level, params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 3, 0x2000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // A 6-byte limit:base pseudo-descriptor at DS:offset.
        private static void Plant(TestBus bus, int offset, ushort limit, uint baseAddr)
        {
            bus.Memory[DataBase + offset] = (byte)limit;
            bus.Memory[DataBase + offset + 1] = (byte)(limit >> 8);
            bus.Memory[DataBase + offset + 2] = (byte)baseAddr;
            bus.Memory[DataBase + offset + 3] = (byte)(baseAddr >> 8);
            bus.Memory[DataBase + offset + 4] = (byte)(baseAddr >> 16);
            bus.Memory[DataBase + offset + 5] = (byte)(baseAddr >> 24);
        }

        private static void AssertBytes(TestBus bus, int offset, params byte[] expected)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(bus.Memory[DataBase + offset + i], Is.EqualTo(expected[i]), "byte " + i + " at DS:" + (offset + i).ToString("X4"));
            }
        }
    }
}
