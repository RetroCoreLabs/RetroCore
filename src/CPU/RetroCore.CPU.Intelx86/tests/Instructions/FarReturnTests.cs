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
    /// Phase 3 (mode-handling fix, Finding 3) — RETF inter-privilege (outer-ring)
    /// return: when the popped CS RPL is less privileged than the current CPL the
    /// far RET must additionally pop the caller's SS:SP and switch to it (the
    /// ring0→ring3 service-return counterpart to call-gate entry). dosbox-x:
    /// CPU_RET (cpu.cpp:2244-2421). Same-privilege RETF leaves SS:SP untouched.
    /// </summary>
    [TestFixture]
    public class FarReturnTests
    {
        private const uint GdtBase = 0x00020000u;

        private static (Cpu8086 cpu, TestBus bus) MakePm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0, 0x9A, 0);   // ring0 code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0, 0x92, 0);   // ring0 data
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0, 0xFA, 0);   // ring3 code (DPL3)
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0, 0xF2, 0);   // ring3 data (DPL3)
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);   // CS = ring0 (CPL0)
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);   // SS = ring0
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
        public void Retf_ToOuterRing_RestoresSsSpAndCpl()
        {
            var (cpu, bus) = MakePm();
            // Build a 16-bit inter-privilege RETF frame on the ring0 stack
            // (SS base 0, SP = 0x1F00): IP, CS(RPL3), SP, SS(RPL3).
            cpu.Registers.State.SP = 0x1F00;
            bus.WriteMemory16(0x1F00, 0x0400);   // return IP
            bus.WriteMemory16(0x1F02, 0x001B);   // return CS = ring3 (RPL3)
            bus.WriteMemory16(0x1F04, 0x2000);   // return SP
            bus.WriteMemory16(0x1F06, 0x0023);   // return SS = ring3 (RPL3)
            cpu.Registers.State.OperandSize = 2;

            Insn.OpRet_CB_Far(ref cpu.Registers.State);

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x001B), "CS restored to ring3");
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x0400), "IP restored");
            Assert.That(cpu.Registers.State.SS, Is.EqualTo((ushort)0x0023), "SS restored to ring3");
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)0x2000), "SP restored to caller value");
            Assert.That(cpu.Registers.State.CS & 3, Is.EqualTo(3), "CPL is now 3");
        }

        [Test]
        public void Retf_SameRing_LeavesStackPointerOnCurrentStack()
        {
            var (cpu, bus) = MakePm();
            // Same-privilege RETF (return CS RPL0): only IP/CS popped, SP advances
            // by 4, SS unchanged.
            cpu.Registers.State.SP = 0x1F00;
            bus.WriteMemory16(0x1F00, 0x0400);   // return IP
            bus.WriteMemory16(0x1F02, 0x0008);   // return CS = ring0 (RPL0)
            cpu.Registers.State.OperandSize = 2;

            Insn.OpRet_CB_Far(ref cpu.Registers.State);

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0008));
            Assert.That(cpu.Registers.State.SS, Is.EqualTo((ushort)0x0010), "SS unchanged on same-ring RETF");
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)0x1F04), "SP advanced past IP+CS only");
        }
    }
}
