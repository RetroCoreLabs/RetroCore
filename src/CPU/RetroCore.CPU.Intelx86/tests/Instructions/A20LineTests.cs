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
    /// The board's A20 line (<see cref="Cpu8086.SetA20Line"/>): while it is low, address bit 20 of
    /// every physical address the processor puts on the bus is 0.
    /// </summary>
    /// <remarks>
    /// <para>The IBM PC/AT gates address line 20 between the processor and the board (8042 output
    /// port bit 1, port 92h bit 1); the i486 has the same gate as its A20M# pin, which "masks
    /// physical address bit 20" (i486 Microprocessor data sheet, pin descriptions). The gate acts
    /// on the physical address, after segmentation and paging.</para>
    /// <para>Every test reads or writes through a real instruction. Memory holds 0x11 at 000010
    /// and 0x22 at 100010, so the byte read says which address went on the bus.</para>
    /// </remarks>
    [TestFixture]
    public class A20LineTests
    {
        private const uint Low = 0x000010u;
        private const uint High = 0x100010u;
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x08;
        private const ushort SelFlat = 0x10;
        private const uint CodeAt = 0x00002000u;
        private const uint PageDir = 0x00080000u;
        private const uint PageTable = 0x00081000u;

        /// <summary>
        /// 80286 real mode, FFFF:0020 is 100010: with the line low the read gets the byte at 000010.
        /// </summary>
        [Test]
        public void RealMode286_LineLow_FfffColon0020_ReadsAddressZeroPlus10()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = RealMode(bus, CpuLevel.Intel80286);
            cpu.SetA20Line(false);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x11u), "the bus saw 000010");
        }

        /// <summary>
        /// The same read with the line high reaches 100010 (the 80286 has 24 address lines).
        /// </summary>
        [Test]
        public void RealMode286_LineHigh_FfffColon0020_ReadsAbove1MB()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = RealMode(bus, CpuLevel.Intel80286);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x22u), "the bus saw 100010");
        }

        /// <summary>
        /// 80386 real mode, a write to FFFF:0020 with the line low lands at 000010 and leaves 100010 alone.
        /// </summary>
        [Test]
        public void RealMode386_LineLow_WriteLandsBelow1MB()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.SetA20Line(false);
            SegmentLoader.Load(ref cpu.Registers.State, 0, 0xFFFF);   // ES = FFFF
            cpu.Registers.State.CS = 0x0000;
            cpu.Registers.State.EIP = CodeAt;
            cpu.Registers.State.EAX = 0x33;
            // MOV ES:[0020], AL
            Splat(bus, CodeAt, 0x26, 0xA2, 0x20, 0x00);
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0000);

            cpu.ExecuteOne();

            Assert.That(bus.Memory[Low], Is.EqualTo((byte)0x33), "the write went to 000010");
            Assert.That(bus.Memory[High], Is.EqualTo((byte)0x22), "100010 was not touched");
        }

        /// <summary>
        /// A word read at FFFF:000F (linear 0FFFFF) with the line low takes its second byte from address 0.
        /// </summary>
        [Test]
        public void RealMode286_LineLow_WordAtTopOf1MB_SecondByteFromAddressZero()
        {
            TestBus bus = NewBus();
            bus.Memory[0x0FFFFF] = 0x5A;
            bus.Memory[0x000000] = 0xAA;
            bus.Memory[0x100000] = 0x55;
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.SetA20Line(false);
            cpu.Registers.State.ES = 0xFFFF;
            cpu.Registers.State.CS = 0x0000;
            cpu.Registers.State.EIP = CodeAt;
            // MOV AX, ES:[000F]
            Splat(bus, CodeAt, 0x26, 0xA1, 0x0F, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFFFu, Is.EqualTo(0xAA5Au), "low byte from 0FFFFF, high byte from 000000");
        }

        /// <summary>
        /// 80386 protected mode, paging off: a flat read of 100010 with the line low gets 000010.
        /// </summary>
        [Test]
        public void ProtectedMode386_PagingOff_LineLow_ReadsBelow1MB()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = Protected(bus);
            cpu.SetA20Line(false);
            // MOV AL, [00100010]
            Splat(bus, CodeAt, 0xA0, 0x10, 0x00, 0x10, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x11u), "the bus saw 000010");
        }

        /// <summary>
        /// 80386 protected mode with paging: linear 00000010 maps to page frame 100000, so the
        /// physical address is 100010, and with the line low the bus sees 000010. The gate acts
        /// after paging.
        /// </summary>
        [Test]
        public void ProtectedMode386_Paging_LineLow_GatesThePhysicalAddress()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = Protected(bus);
            // Map the first 4 MB one to one, except linear page 0, which maps to frame 100000.
            WriteDword(bus, PageDir, PageTable | 0x3u);
            for (uint page = 0; page < 0x400u; page++)
            {
                WriteDword(bus, PageTable + (page << 2), (page << 12) | 0x3u);
            }
            WriteDword(bus, PageTable, 0x00100000u | 0x3u);
            cpu.Registers.State.CR3 = PageDir;
            cpu.Registers.State.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            // MOV AL, [00000010]
            Splat(bus, CodeAt, 0xA0, 0x10, 0x00, 0x00, 0x00);

            cpu.SetA20Line(false);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x11u), "physical 100010 went on the bus as 000010");
        }

        /// <summary>
        /// The line belongs to the board: a processor reset leaves it low.
        /// </summary>
        [Test]
        public void ProcessorReset_KeepsTheLineAsTheBoardDrivesIt()
        {
            TestBus bus = NewBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.SetA20Line(false);
            cpu.Reset();
            cpu.Registers.State.ES = 0xFFFF;
            cpu.Registers.State.CS = 0x0000;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, 0x26, 0xA0, 0x20, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x11u), "still gated after the reset");
        }

        // 2 MB of memory with 0x11 at 000010 and 0x22 at 100010.
        private static TestBus NewBus()
        {
            TestBus bus = new TestBus(0x200000);
            bus.Memory[Low] = 0x11;
            bus.Memory[High] = 0x22;
            return bus;
        }

        // Real mode at 0000:2000 with ES = FFFF and MOV AL, ES:[0020] there.
        private static Cpu8086 RealMode(TestBus bus, CpuLevel level)
        {
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.State.ES = 0xFFFF;
            cpu.Registers.State.CS = 0x0000;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, 0x26, 0xA0, 0x20, 0x00);
            return cpu;
        }

        // 80386 protected mode with flat 4 GB code (08) and data (10) segments, running at 2000.
        private static Cpu8086 Protected(TestBus bus)
        {
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelFlat, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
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
    }
}
