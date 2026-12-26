//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 4.2 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates the 32-bit ("big") stack: when the SS descriptor's B bit is set
    /// in protected mode, PUSH/POP use the full 32-bit ESP and a 32-bit segment
    /// offset (no 64 KB wrap), instead of the 16-bit SP. The 16-bit path is
    /// unchanged (SS.B is never set by real-mode / 16-bit-PM code).
    /// dosbox-x: cpu.stack.big / stack.mask.
    /// </summary>
    [TestFixture]
    public class StackBigTests
    {
        private const uint GdtBase = 0x00020000u;

        // 32-bit flat data stack at GDT[2] (sel 0x10): base 0, 4 GB limit
        // (G=1), writable, B bit set (flags = G|B = 0xC).
        private static (Cpu8086 cpu, TestBus bus) MakeBigStack()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x10, 0xFFFFF, 0, 0x92, 0xC);
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);   // SS = big 32-bit stack
            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4));
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        [Test]
        public void BigStack_PushDword_UsesEsp_NoWrap()
        {
            var (cpu, bus) = MakeBigStack();
            cpu.Registers.State.ESP = 0x00020000;    // beyond 16-bit SP range
            Insn.PushDword(ref cpu.Registers.State, 0x12345678u);
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x0001FFFCu), "ESP decremented by 4");
            Assert.That(bus.ReadMemory32(0x0001FFFC), Is.EqualTo(0x12345678u), "dword stored at the 32-bit offset");
        }

        [Test]
        public void BigStack_PushPopWord_RoundTrips_Above16Bit()
        {
            var (cpu, _) = MakeBigStack();
            cpu.Registers.State.ESP = 0x00030000;
            Insn.PushWord(ref cpu.Registers.State, 0xBEEF);
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x0002FFFEu));
            ushort popped = Insn.PopWord(ref cpu.Registers.State);
            Assert.That(popped, Is.EqualTo((ushort)0xBEEF));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00030000u), "ESP restored");
        }

        [Test]
        public void SixteenBitStack_StillUses16BitSp()
        {
            // A 16-bit protected-mode stack (no B bit) keeps the legacy SP path:
            // a push from SP=0x0002 wraps within the 16-bit pointer.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0, 0x92, 0x0);   // no B bit
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.State.ESP = 0xFFFF0002;    // upper half must be preserved by the 16-bit path
            Insn.PushWord(ref cpu.Registers.State, 0x1234);
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)0x0000), "SP decremented by 2");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0xFFFF0000u), "upper ESP preserved on the 16-bit path");
        }
    }
}
