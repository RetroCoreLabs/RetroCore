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
    /// Phase C-10 (2026-05-18) — verifies the 32-bit gate push width
    /// in protected-mode INT delivery. 32-bit gates (type 0xE / 0xF)
    /// push 4-byte EFLAGS / CS / EIP frames; 16-bit gates (type 0x6 /
    /// 0x7) push 2-byte words. The width is determined by the gate
    /// type, not by the CS descriptor's D bit.
    /// </summary>
    [TestFixture]
    public class Gate32PushTests
    {
        private const uint IdtBase = 0x00080000u;
        private const uint GdtBase = 0x00020000u;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;

            // GDT[1]: code/DPL=0 base 0xA0000.
            uint d = GdtBase + 0x08;
            bus.Memory[d + 0] = 0xFF; bus.Memory[d + 1] = 0xFF;
            bus.Memory[d + 2] = 0x00; bus.Memory[d + 3] = 0x00;
            bus.Memory[d + 4] = 0x0A;
            bus.Memory[d + 5] = 0x9A;
            bus.Memory[d + 6] = 0x00;
            bus.Memory[d + 7] = 0x00;

            // IDT[0x40] — 32-bit interrupt gate (access 0x8E):
            //   offset = 0xDEADBEEF, selector = 0x0008.
            SeedGate32(bus, IdtBase + 0x40 * 8, offset: 0xDEADBEEF, selector: 0x0008, access: 0x8E);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            cpu.Registers.State.CsBase = 0x00010000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            cpu.Registers.State.SsBase = 0x00030000u;
            cpu.Registers.State.SsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.SsAccess = 0x93;
            cpu.Registers.State.InterruptInhibit = false;
            return (cpu, bus);
        }

        private static void SeedGate32(TestBus bus, uint addr, uint offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }

        [Test]
        public void Gate32_LoadsFull32BitOffset()
        {
            var (cpu, _) = MakeCpu386Pm();
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(
                ref cpu.Registers.State, 0x40);
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0xDEADBEEFu),
                "32-bit gate must load the full 32-bit EIP from the gate's high-offset bytes");
        }

        [Test]
        public void Gate32_PushesFourByteFrame()
        {
            var (cpu, bus) = MakeCpu386Pm();
            cpu.Registers.IP = 0x5555;
            cpu.Registers.SP = 0x0100;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseInterrupt(
                ref cpu.Registers.State, 0x40);

            // 32-bit gate pushes 3 dwords = 12 bytes. SP from 0x100 → 0xF4.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x00F4),
                "32-bit gate must decrement SP by 12 (3 dwords)");
            // Pushed (high to low addresses): FLAGS(4) CS(4) IP(4)
            uint pushedEip = (uint)(bus.Memory[0x300F4] | (bus.Memory[0x300F5] << 8)
                | (bus.Memory[0x300F6] << 16) | (bus.Memory[0x300F7] << 24));
            uint pushedCs = (uint)(bus.Memory[0x300F8] | (bus.Memory[0x300F9] << 8)
                | (bus.Memory[0x300FA] << 16) | (bus.Memory[0x300FB] << 24));
            Assert.That(pushedEip, Is.EqualTo(0x5555u),
                "EIP pushed as a dword (high 16 bits zero for 16-bit IP)");
            Assert.That(pushedCs & 0xFFFFu, Is.EqualTo(0x1000u),
                "CS pushed as a dword (low 16 = selector)");
        }
    }
}
