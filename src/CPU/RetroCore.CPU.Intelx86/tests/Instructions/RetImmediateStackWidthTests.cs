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
    /// RET imm16 (C2h) releases its bytes in the stack's own width: ESP on a 32-bit stack (SS
    /// B bit set), SP on a 16-bit one (i486 PRM 1992, RET: "IF StackAddressSize = 16 THEN SP
    /// &lt;- SP + imm16 ELSE ESP &lt;- ESP + imm16").
    /// </summary>
    /// <remarks>
    /// Found under Windows 95: a RET 8 at ESP 801BFFF8 on its 32-bit stack left 801B0004, so the
    /// next push went below the stack and Windows stopped on a fatal exception 0E.
    /// </remarks>
    [TestFixture]
    public class RetImmediateStackWidthTests
    {
        // ── Public methods ──

        /// <summary>
        /// A 32-bit stack: the release carries into the high half of ESP.
        /// </summary>
        [Test]
        public void RetImm16_On32BitStack_AddsToTheWholeEsp()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x493);
            cpu.Registers.ESP = 0x0001FFF8u;
            bus.Memory[0x30000 + 0x1FFF8] = 0x34;
            bus.Memory[0x30000 + 0x1FFF9] = 0x12;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x1234u), "the return address");
            Assert.That(cpu.Registers.ESP, Is.EqualTo(0x00020002u), "1FFF8h + 2 + 8, not wrapped at 64 KB");
        }

        /// <summary>
        /// A 16-bit stack: SP wraps inside 64 KB and the high half of ESP stays.
        /// </summary>
        [Test]
        public void RetImm16_On16BitStack_WrapsSp()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x93);
            cpu.Registers.ESP = 0x0001FFF8u;
            bus.Memory[0x30000 + 0xFFF8] = 0x34;
            bus.Memory[0x30000 + 0xFFF9] = 0x12;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x1234u), "the return address");
            Assert.That(cpu.Registers.ESP, Is.EqualTo(0x00010002u), "SP FFF8h + 2 + 8 wraps to 0002h");
        }

        // ── Private methods ──

        // An 80386 in protected mode running 16-bit code at 10000h with RET 8 at its start, and
        // the stack segment at 30000h with the access word given (bit 10 = the B bit).
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(ushort ssAccess)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.EIP = 0;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            cpu.Registers.State.CsBase = 0x00010000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            cpu.Registers.State.SsBase = 0x00030000u;
            cpu.Registers.State.SsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.SsAccess = ssAccess;
            bus.Memory[0x10000] = 0xC2;
            bus.Memory[0x10001] = 0x08;
            bus.Memory[0x10002] = 0x00;
            return (cpu, bus);
        }
    }
}
