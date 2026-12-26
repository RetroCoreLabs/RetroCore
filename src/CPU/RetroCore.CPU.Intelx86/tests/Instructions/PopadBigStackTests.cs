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
    /// POPAD on a 32-bit stack (the SS descriptor's B bit set) moves ESP up by 32 bytes,
    /// all 32 bits of it.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), POPA/POPAD: the ESP slot is skipped
    /// ("ESP is not restored from the stack; it is incremented") and the stack width is the
    /// stack segment's B bit (section 17.2.2.3: SS.B selects ESP or SP for the stack
    /// pointer).</para>
    /// <para>The CPU kept a 16-bit-stack quirk for every POPAD: on a 16-bit stack the 80386
    /// leaves the top half of ESP holding the high word of the skipped slot, and that merge was
    /// applied to a 32-bit stack too. Windows 3.11 in 386 enhanced mode ran POPAD at
    /// 0028:80006D16 with ESP = 80010D50; ESP came out as 00000D70 instead of 80010D70, the
    /// IRET that followed read its frame from the wrong place, raised a general protection
    /// fault and Windows went back to DOS (traced 2026-11-09).</para>
    /// </remarks>
    [TestFixture]
    public class PopadBigStackTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint StackTop = 0x00030000u;

        [Test]
        public void Popad_On32BitStackAbove64K_KeepsTheWholeEsp()
        {
            var (cpu, bus) = MakePm();
            // The eight dwords POPAD reads, lowest address first: EDI, ESI, EBP, the skipped
            // ESP slot, EBX, EDX, ECX, EAX.
            uint[] frame = { 0x11111111u, 0x22222222u, 0x33333333u, 0xDEAD0000u, 0x55555555u, 0x66666666u, 0x77777777u, 0x88888888u };
            for (int i = 0; i < frame.Length; i++)
            {
                uint a = StackTop + (uint)i * 4u;
                bus.Memory[a] = (byte)frame[i];
                bus.Memory[a + 1] = (byte)(frame[i] >> 8);
                bus.Memory[a + 2] = (byte)(frame[i] >> 16);
                bus.Memory[a + 3] = (byte)(frame[i] >> 24);
            }

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(StackTop + 32u), "ESP moves up 32 bytes, top half kept");
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x11111111u));
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x22222222u));
            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x33333333u));
            Assert.That(cpu.Registers.State.EBX, Is.EqualTo(0x55555555u));
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x66666666u));
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x77777777u));
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x88888888u));
        }

        // Protected mode at CPL 0: CS a 16-bit code segment, SS a 32-bit (B = 1) data segment,
        // both base 0, limit 4 GB. The code is 66 61 (POPAD) at 0500.
        private static (Cpu8086 cpu, TestBus bus) MakePm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, 0x9A, 0x8F);   // code, granularity 4 KB, 16-bit
            SeedSeg(bus, GdtBase + 0x10, 0x92, 0xCF);   // data, granularity 4 KB, B = 1

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);
            SegmentLoader.Load(ref cpu.Registers.State, 3, 0x10);
            cpu.Registers.State.ESP = StackTop;
            cpu.Registers.State.EIP = 0x0500;
            bus.Memory[0x0500] = 0x66;
            bus.Memory[0x0501] = 0x61;
            return (cpu, bus);
        }

        // Limit FFFFF, base 0; byte 6 holds the high limit nibble and the G / D-B bits.
        private static void SeedSeg(TestBus bus, uint addr, byte access, byte byte6)
        {
            bus.Memory[addr] = 0xFF;
            bus.Memory[addr + 1] = 0xFF;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = byte6;
        }
    }
}
