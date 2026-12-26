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
    /// The empty slots of the <c>0F 00</c> and <c>0F 01</c> instruction groups raise the
    /// invalid-opcode fault (#UD, interrupt 6) in protected mode.
    /// </summary>
    /// <remarks>
    /// <para>The i486 Programmer's Reference Manual (1992) opcode map, "Opcodes determined by
    /// bits 5,4,3 of modR/M byte" (486prm.txt lines 34712-34723), gives group 6 (<c>0F 00</c>)
    /// SLDT, STR, LLDT, LTR, VERR, VERW for /0 to /5 and nothing for /6 and /7, and group 7
    /// (<c>0F 01</c>) SGDT, SIDT, LGDT, LIDT, SMSW, LMSW, INVLPG with nothing for /5. "The
    /// invalid-opcode fault is generated when an invalid opcode is detected by the execution
    /// unit" (9.9.6, line 10600). Table 9-3 lists the reserved opcodes that "do not generate
    /// interrupt 6" (lines 10619-10620, 10639-10668); these encodings are not on it.</para>
    /// <para>Until 2026-11-10 the three encodings were logged and skipped, so execution went
    /// on at the next instruction.</para>
    /// </remarks>
    [TestFixture]
    public class ReservedGroupEncodingTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint CodeBase = 0x000A0000u;
        private const uint StackBase = 0x000B0000u;
        private const ushort UdHandler = 0x1600;

        [TestCase(CpuLevel.Intel80386, (byte)0x00, (byte)0xF3, "0F 00 /6")]
        [TestCase(CpuLevel.Intel80386, (byte)0x00, (byte)0xFB, "0F 00 /7")]
        [TestCase(CpuLevel.Intel80386, (byte)0x01, (byte)0xEB, "0F 01 /5")]
        [TestCase(CpuLevel.Intel80486, (byte)0x00, (byte)0xF3, "0F 00 /6")]
        [TestCase(CpuLevel.Intel80486, (byte)0x00, (byte)0xFB, "0F 00 /7")]
        [TestCase(CpuLevel.Intel80486, (byte)0x01, (byte)0xEB, "0F 01 /5")]
        public void EmptyGroupSlot_InProtectedMode_IsAnInvalidOpcode(CpuLevel level, byte group, byte modRm, string what)
        {
            Cpu8086 cpu = MakeCpuPm(level, group, modRm);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo(UdHandler), level + " " + what + ": #UD must be raised");
            Assert.That(ReadStackWord(cpu, 0), Is.EqualTo((ushort)0),
                what + ": the fault's return address is the instruction itself");
        }

        // GDT: 0x08 ring-0 code at CodeBase, 0x10 ring-0 data at StackBase (the stack).
        // IDT: vector 6 to 0008:UdHandler. The instruction is at 0008:0000.
        private static Cpu8086 MakeCpuPm(CpuLevel level, byte group, byte modRm)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, CodeBase, 0x9A);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, StackBase, 0x92);
            SeedGate(bus, IdtBase + 6 * 8, UdHandler, 0x0008);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x1000;
            cpu.Registers.IP = 0;

            bus.Memory[CodeBase] = 0x0F;
            bus.Memory[CodeBase + 1] = group;
            bus.Memory[CodeBase + 2] = modRm;
            return cpu;
        }

        private static ushort ReadStackWord(Cpu8086 cpu, int offset)
        {
            uint addr = StackBase + cpu.Registers.SP + (uint)offset;
            return (ushort)(cpu.Registers.State.Bus.ReadMemory(addr) | (cpu.Registers.State.Bus.ReadMemory(addr + 1) << 8));
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        // A 286-style interrupt gate (type 6), DPL 0, present.
        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = 0x86;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }
    }
}
