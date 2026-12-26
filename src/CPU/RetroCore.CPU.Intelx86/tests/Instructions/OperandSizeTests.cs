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
    /// Phase 4 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates that the code-segment D/B bit drives the default operand size:
    /// a 32-bit code segment runs <c>MOV EAX, imm32</c> as a 32-bit instruction
    /// with NO 0x66 prefix, while a 16-bit code segment runs the same opcode byte
    /// as <c>MOV AX, imm16</c>. dosbox-x: cpu.code.big = cs_desc.Big().
    /// </summary>
    [TestFixture]
    public class OperandSizeTests
    {
        private const uint GdtBase = 0x00020000u;

        /// <summary>386 in protected mode with a flat CS (base 0) whose D bit is <paramref name="big"/>.</summary>
        private static (Cpu8086 cpu, TestBus bus) MakePm(bool big)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            // Code descriptor at 0x08: base 0, limit 0xFFFFF, P/DPL0/code/readable.
            // flags nibble carries G (0x8) + D (0x4); we set D per `big`.
            byte flags = (byte)(big ? 0x4 : 0x0);
            SeedSeg(bus, GdtBase + 0x08, 0xFFFFF, 0, 0x9A, flags);
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);   // CS = 0x08 (D per `big`)
            cpu.Registers.State.IP = 0x0100;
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
        public void Big32CodeSegment_MovEax_RunsAs32Bit_NoPrefix()
        {
            var (cpu, bus) = MakePm(big: true);
            // B8 78 56 34 12 — MOV EAX, 0x12345678 under a 32-bit default.
            bus.Memory[0x100] = 0xB8;
            bus.Memory[0x101] = 0x78; bus.Memory[0x102] = 0x56;
            bus.Memory[0x103] = 0x34; bus.Memory[0x104] = 0x12;
            cpu.Registers.State.EAX = 0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x12345678u),
                "32-bit CS → MOV EAX,imm32 (4 immediate bytes)");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0105), "consumed opcode + 4 imm bytes");
        }

        [Test]
        public void Small16CodeSegment_MovAx_RunsAs16Bit()
        {
            var (cpu, bus) = MakePm(big: false);
            // B8 78 56 — MOV AX, 0x5678 under a 16-bit default; 34 12 are the
            // next instruction's bytes, not consumed here.
            bus.Memory[0x100] = 0xB8;
            bus.Memory[0x101] = 0x78; bus.Memory[0x102] = 0x56;
            cpu.Registers.State.EAX = 0xFFFF0000u;   // upper half must survive a 16-bit load
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.AX, Is.EqualTo((ushort)0x5678));
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0xFFFF5678u), "16-bit load preserves EAX[31:16]");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0103), "consumed opcode + 2 imm bytes");
        }
    }
}
