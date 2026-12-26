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
    /// LAR and LSL under a 32-bit operand size.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), LAR: "r16 := r/m16 masked by FF00",
    /// "r32 := r/m32 masked by 00FxFF00" (x = the limit's top four bits, undefined): under a
    /// 32-bit operand size the G, B, 0 and AVL bits of descriptor byte 6 come back in bits
    /// 20-23. LSL: the byte-granular limit, all 32 bits in the 32-bit form.</para>
    /// <para>Found 2026-11-04 on the QNX 4.0 demo floppy. Its kernel runs
    /// <c>LAR EDX, EDX</c> on its caller's SS (descriptor <c>BF FF 00 00 04 B3 D0 F0</c>: a
    /// 32-bit stack, B = 1) and tests bit 22. The emulator returned 0000B300, the kernel took
    /// the stack for a 16-bit one and cut ESP 0F7C0F44 down to 0F44, and the next push faulted
    /// on an unmapped page: "Proc fault 1 ... fault e+2 cs:eip=e1:1a83b ss:esp=d:f40".</para>
    /// </remarks>
    [TestFixture]
    public class LarLsl32BitOperandTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelFlat = 0x0010;
        private const ushort SelQnxStack = 0x0018;
        private const uint CodeAt = 0x00001000u;

        [Test]
        public void Lar_r32_returns_the_flags_nibble_with_the_b_bit()
        {
            var cpu = Make(0x0F, 0x02, 0xD2);   // LAR EDX, EDX
            cpu.Registers.State.EDX = SelQnxStack;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ZF, Is.True);
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x00D0B300u), "G, B and AVL in bits 20-23, access byte B3 in bits 8-15");
            Assert.That(cpu.Registers.State.EDX & 0x00400000u, Is.Not.EqualTo(0u), "bit 22 = B: a 32-bit stack");
        }

        [Test]
        public void Lar_r16_returns_only_the_access_byte_and_keeps_the_upper_half()
        {
            var cpu = Make(0x66, 0x0F, 0x02, 0xD2);   // LAR DX, DX
            cpu.Registers.State.EDX = 0x12340000u | SelQnxStack;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ZF, Is.True);
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x1234B300u));
        }

        [Test]
        public void Lsl_r32_returns_the_whole_page_granular_limit()
        {
            var cpu = Make(0x0F, 0x03, 0xD2);   // LSL EDX, EDX
            cpu.Registers.State.EDX = SelQnxStack;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ZF, Is.True);
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x0FFBFFFFu), "raw limit 0FFBF, 4 KB pages: (0FFBF << 12) | FFF");
        }

        [Test]
        public void Lsl_r16_returns_the_low_16_bits_and_keeps_the_upper_half()
        {
            var cpu = Make(0x66, 0x0F, 0x03, 0xD2);   // LSL DX, DX
            cpu.Registers.State.EDX = 0x12340000u | SelQnxStack;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ZF, Is.True);
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x1234FFFFu));
        }

        // An 80386 in protected mode at CPL 0, no paging: CS a flat 32-bit code segment, SS a
        // flat data segment, GDT entry 0018 the QNX stack descriptor, code at CodeAt.
        private static Cpu8086 Make(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelFlat, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelQnxStack, 0xBF, 0xFF, 0x00, 0x00, 0x04, 0xB3, 0xD0, 0xF0);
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
    }
}
