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
    /// The 32-bit forms of the 80486 instructions XADD (<c>0F C1</c>) and CMPXCHG
    /// (<c>0F B1</c>), selected by the <c>66</c> operand-size prefix.
    /// </summary>
    /// <remarks>
    /// <para>i486 Processor Programmer's Reference Manual (1990): XADD, page 26-283,
    /// "XADD r/m32,r32 ... Exchange dword register and r/m dword; load sum into r/m dword";
    /// CMPXCHG, page 26-62, "Compare EAX with r/m dword. If equal, set ZF and load dword reg
    /// into r/m dword. Else, clear ZF and load r/m dword into EAX."</para>
    /// <para>Every test here fails on the code before the fix: XADD ran its 16-bit form
    /// whatever the operand size, and CMPXCHG with a 32-bit operand size read and wrote
    /// only the low 16 bits of the destination.</para>
    /// </remarks>
    [TestFixture]
    public class Locking32Tests
    {
        private const int CodeBase = 0x10000; // CS=0x1000 << 4 + IP=0.

        // An 80486 with the code at CS:IP 1000:0000 and DS = 2000.
        private static Cpu8086 MakeCpu486(TestBus bus, params byte[] code)
        {
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return cpu;
        }

        /// <summary>
        /// 66 0F C1 C3 = XADD EBX, EAX. The sum carries out of the low word into the high
        /// word, so a 16-bit XADD gives a different EBX (00010000 instead of 00030000) and
        /// leaves the high word of EAX alone.
        /// </summary>
        [Test]
        public void Xadd_Op32_RegisterForm_AddsAndExchangesTheWholeDword()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakeCpu486(bus, 0x66, 0x0F, 0xC1, 0xC3);
            cpu.Registers.EAX = 0x00010001u;
            cpu.Registers.EBX = 0x0001FFFFu;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x00030000u), "EBX (the destination) gets the dword sum");
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x0001FFFFu), "EAX (the source) gets the original EBX");
            Assert.That(cpu.Registers.CF, Is.False, "no carry out of bit 31");
            Assert.That(cpu.Registers.ZF, Is.False, "the dword sum is not zero");
        }

        /// <summary>
        /// 66 0F C1 06 00 01 = XADD [0100], EAX with DS = 2000: the dword at 20100 gets the
        /// sum, EAX the dword that was there.
        /// </summary>
        [Test]
        public void Xadd_Op32_MemoryForm_AddsAndExchangesTheWholeDword()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakeCpu486(bus, 0x66, 0x0F, 0xC1, 0x06, 0x00, 0x01);
            bus.Memory[0x20100] = 0xFF;
            bus.Memory[0x20101] = 0xFF;
            bus.Memory[0x20102] = 0x01;
            bus.Memory[0x20103] = 0x00;     // [0100] = 0001FFFF
            cpu.Registers.EAX = 0x00010001u;

            cpu.ExecuteOne();

            uint stored = (uint)(bus.Memory[0x20100] | (bus.Memory[0x20101] << 8) | (bus.Memory[0x20102] << 16) | (bus.Memory[0x20103] << 24));
            Assert.That(stored, Is.EqualTo(0x00030000u), "the dword in memory gets the sum");
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x0001FFFFu), "EAX gets the dword that was in memory");
        }

        /// <summary>
        /// 66 0F B1 0E 00 01 = CMPXCHG [0100], ECX with DS = 2000. EAX equals the dword in
        /// memory, so ZF is set and the whole of ECX is stored. A 16-bit read sees 5678, which
        /// does not equal EAX, so the old code took the other path.
        /// </summary>
        [Test]
        public void Cmpxchg_Op32_MemoryForm_Equal_StoresTheWholeSource()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakeCpu486(bus, 0x66, 0x0F, 0xB1, 0x0E, 0x00, 0x01);
            bus.Memory[0x20100] = 0x78;
            bus.Memory[0x20101] = 0x56;
            bus.Memory[0x20102] = 0x34;
            bus.Memory[0x20103] = 0x12;     // [0100] = 12345678
            cpu.Registers.EAX = 0x12345678u;
            cpu.Registers.ECX = 0xCAFEBABEu;

            cpu.ExecuteOne();

            uint stored = (uint)(bus.Memory[0x20100] | (bus.Memory[0x20101] << 8) | (bus.Memory[0x20102] << 16) | (bus.Memory[0x20103] << 24));
            Assert.That(cpu.Registers.ZF, Is.True, "EAX equals the destination dword");
            Assert.That(stored, Is.EqualTo(0xCAFEBABEu), "the whole of ECX is stored");
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x12345678u), "EAX is unchanged on the equal path");
        }

        /// <summary>
        /// 66 0F B1 CB = CMPXCHG EBX, ECX. EAX = 00000001 and EBX = ABCD0001 differ only in
        /// the high word, so the compare fails: ZF is clear and EAX gets EBX. A 16-bit compare
        /// sees 0001 = 0001 and exchanges instead.
        /// </summary>
        [Test]
        public void Cmpxchg_Op32_RegisterForm_HighWordDiffers_LoadsTheAccumulator()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = MakeCpu486(bus, 0x66, 0x0F, 0xB1, 0xCB);
            cpu.Registers.EAX = 0x00000001u;
            cpu.Registers.EBX = 0xABCD0001u;
            cpu.Registers.ECX = 0x99999999u;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.ZF, Is.False, "EAX and EBX differ in the high word");
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xABCD0001u), "EAX gets the destination dword");
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0xABCD0001u), "EBX is unchanged on the not-equal path");
        }
    }
}
