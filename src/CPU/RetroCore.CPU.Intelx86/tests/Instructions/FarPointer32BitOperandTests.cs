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
    /// Far pointers in memory under a 32-bit operand size, and the address a far-transfer
    /// fault saves.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), CALL, JMP, LDS/LES/LFS/LGS/LSS: the
    /// memory operand of an indirect far CALL / JMP or a far-pointer load is m16:16 (offset
    /// word, selector word at +2) under a 16-bit operand size and m16:32 (offset dword,
    /// selector word at +4) under a 32-bit operand size. A 32-bit far CALL pushes CS and the
    /// return EIP as dwords. §9.1: a fault saves the CS:EIP of the instruction that faulted.</para>
    /// <para>Found 2026-11-04 on the QNX 4.0 demo floppy: its kernel runs
    /// <c>36 FF 5A 04</c> (<c>CALL FAR [SS:EDX+4]</c>) on 00 50 00 00 F0 00. The emulator read
    /// m16:16, took selector 0000, raised #GP(0) and saved the address of the next
    /// instruction - the kernel printed "kernel fault ldt 0 fault d+0" at 00F0:0B3A, four
    /// bytes past the CALL at 00F0:0B36.</para>
    /// </remarks>
    [TestFixture]
    public class FarPointer32BitOperandTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const uint IdtPhysical = 0x00091000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const uint CodeAt = 0x00001000u;
        private const uint GpHandlerAt = 0x00003000u;

        [Test]
        public void Indirect_far_call_reads_m16_32_and_pushes_dwords()
        {
            var (cpu, bus) = Make(0x36, 0xFF, 0x5A, 0x04);    // CALL FAR [SS:EDX+4]
            cpu.Registers.State.EDX = 0x00002CC4u;
            Splat(bus, 0x00002CC8u, 0x00, 0x50, 0x00, 0x00, 0x08, 0x00);   // offset 00005000, selector 0008
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode32), "selector from +4, not from +2");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00005000u), "offset is the whole dword");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00011FF8u), "two dwords pushed");
            Assert.That(ReadDword(bus, 0x00011FFCu), Is.EqualTo((uint)SelCode32), "CS pushed as a dword");
            Assert.That(ReadDword(bus, 0x00011FF8u), Is.EqualTo(CodeAt + 4u), "return EIP pushed as a dword");
        }

        [Test]
        public void Indirect_far_call_keeps_an_offset_above_64_KB()
        {
            var (cpu, bus) = Make(0xFF, 0x1D, 0x00, 0x20, 0x00, 0x00);   // CALL FAR [00002000]
            Splat(bus, 0x00002000u, 0x45, 0x23, 0x01, 0x00, 0x08, 0x00);   // offset 00012345, selector 0008
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00012345u));
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode32));
        }

        [Test]
        public void Indirect_far_jmp_reads_m16_32_and_pushes_nothing()
        {
            var (cpu, bus) = Make(0x36, 0xFF, 0x6A, 0x04);    // JMP FAR [SS:EDX+4]
            cpu.Registers.State.EDX = 0x00002CC4u;
            Splat(bus, 0x00002CC8u, 0x00, 0x50, 0x00, 0x00, 0x08, 0x00);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode32));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00005000u));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00012000u));
        }

        [Test]
        public void Operand_size_prefix_gives_the_16_bit_form_m16_16()
        {
            var (cpu, bus) = Make(0x66, 0x36, 0xFF, 0x5A, 0x04);   // o16 CALL FAR [SS:EDX+4]
            cpu.Registers.State.EDX = 0x00002CC4u;
            Splat(bus, 0x00002CC8u, 0x34, 0x12, 0x08, 0x00);        // offset 1234, selector 0008
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode32), "selector from +2");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00001234u));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00011FFCu), "two words pushed");
            Assert.That(bus.Memory[0x00011FFEu] | (bus.Memory[0x00011FFFu] << 8), Is.EqualTo((int)SelCode32), "CS word");
            Assert.That(bus.Memory[0x00011FFCu] | (bus.Memory[0x00011FFDu] << 8), Is.EqualTo((int)(CodeAt + 5u)), "IP word");
        }

        [Test]
        public void A_far_call_to_a_null_selector_saves_the_address_of_the_call()
        {
            var (cpu, bus) = Make(0x36, 0xFF, 0x5A, 0x04);    // CALL FAR [SS:EDX+4]
            cpu.Registers.State.EDX = 0x00002CC4u;
            Splat(bus, 0x00002CC8u, 0x00, 0x50, 0x00, 0x00, 0x00, 0x00);   // selector 0000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(GpHandlerAt), "#GP handler entered");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00012000u - 16u), "error code + EIP + CS + EFLAGS");
            Assert.That(ReadDword(bus, 0x00012000u - 16u), Is.EqualTo(0u), "#GP(0)");
            Assert.That(ReadDword(bus, 0x00012000u - 12u), Is.EqualTo(CodeAt), "saved EIP = the CALL, prefix included");
            Assert.That(ReadDword(bus, 0x00012000u - 8u) & 0xFFFFu, Is.EqualTo((uint)SelCode32), "saved CS");
        }

        [Test]
        public void Lfs_with_a_32_bit_address_above_64_KB_reads_there()
        {
            var (cpu, bus) = Make(0x0F, 0xB4, 0x05, 0x56, 0x34, 0x02, 0x00);   // LFS EAX, [00023456]
            Splat(bus, 0x00023456u, 0xBE, 0xBA, 0xFE, 0xCA, 0x10, 0x00);       // CAFEBABE, selector 0010
            Splat(bus, 0x00003456u, 0x11, 0x11, 0x11, 0x11, 0x00, 0x00);       // what a 16-bit cut would read
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0xCAFEBABEu));
            Assert.That(cpu.Registers.State.FS, Is.EqualTo(SelData32));
        }

        // An 80386 in protected mode, no paging: CS a flat 32-bit code segment, DS / ES / SS
        // flat 32-bit data segments (SS.B = 1), ESP = 00012000, code at CodeAt, and an IDT
        // whose #GP gate (vector 13) is a 32-bit interrupt gate to SelCode32:GpHandlerAt.
        private static (Cpu8086 cpu, TestBus bus) Make(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            Splat(bus, IdtPhysical + (13u * 8u), (byte)(GpHandlerAt & 0xFFu), (byte)(GpHandlerAt >> 8), (byte)SelCode32, 0x00, 0x00, 0x8E, 0x00, 0x00);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.IdtrBase = IdtPhysical;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        private static void Splat(TestBus bus, uint physical, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[physical + (uint)i] = bytes[i];
            }
        }

        private static uint ReadDword(TestBus bus, uint physical)
        {
            return (uint)(bus.Memory[physical] | (bus.Memory[physical + 1] << 8)
                | (bus.Memory[physical + 2] << 16) | (bus.Memory[physical + 3] << 24));
        }
    }
}
