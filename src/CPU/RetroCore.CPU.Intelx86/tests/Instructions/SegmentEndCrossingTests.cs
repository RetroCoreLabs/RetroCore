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
    /// In virtual-8086 mode a word operand that crosses offset FFFF faults: a general
    /// protection fault through a data segment, a stack fault through SS. The 8086 wrapped
    /// the second byte to offset 0.
    /// </summary>
    /// <remarks>
    /// i486 Programmer's Reference Manual (1992), chapter 23, differences from the 8086,
    /// item 7 (486prm.txt lines 21240-21250): "an attempt to access a memory operand which
    /// crosses offset 65,535 ... The Intel486 processor generates an exception in these cases,
    /// a general-protection exception if the segment is a data segment ... or a stack
    /// exception if the segment is a stack segment". The check ran only in real mode; in
    /// virtual-8086 and 16-bit protected mode the offset of the second byte wrapped to 0,
    /// which is inside the limit, so the access went to the start of the segment (found
    /// 2026-11-09 comparing the core with the manual).
    /// </remarks>
    [TestFixture]
    public class SegmentEndCrossingTests
    {
        [Test]
        public void WordThroughDs_AtOffsetFfff_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0x8B, 0x07);   // mov ax,[bx]
            cpu.Registers.State.EBX = 0xFFFF;

            cpu.ExecuteOne();

            V86TrapRestartTests.AssertTrapped(cpu, bus, "MOV AX,[FFFF]");
        }

        [Test]
        public void WordThroughSs_AtOffsetFfff_IsAStackFault()
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0x8B, 0x46, 0x00);   // mov ax,[bp+0]
            cpu.Registers.State.EBP = 0xFFFF;
            // IDT[0Ch], the stack fault: a 32-bit interrupt gate to 0008:00003000.
            uint gate = 0x00010000u + 0x0Cu * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.Vm, Is.False, "the monitor was entered");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00003000u), "the stack fault handler");
            Assert.That(bus.ReadMemory32(0x07D8), Is.EqualTo(0u), "error code 0");
            Assert.That(bus.ReadMemory32(0x07DC), Is.EqualTo(0x0100u), "the saved IP is the MOV");
        }

        [Test]
        public void WordThroughDs_AtOffsetFffe_IsFine()
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0x8B, 0x07);   // mov ax,[bx]
            cpu.Registers.State.EBX = 0xFFFE;
            bus.Memory[0x30000 + 0xFFFE] = 0x34;
            bus.Memory[0x30000 + 0xFFFF] = 0x12;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.Vm, Is.True, "no fault");
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0x1234));
        }
    }
}
