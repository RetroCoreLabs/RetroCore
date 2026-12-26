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
    /// LLDT in protected mode, checked against the Intel 80386 Programmer's Reference Manual.
    /// </summary>
    /// <remarks>
    /// The instruction must load the LDT descriptor's base and limit from the GDT, not only
    /// the selector. Before 2026-11-02 it stored the selector alone, the LDT limit stayed 0,
    /// and MINIX 2.0.4 took a general protection fault on its first POP ES of an LDT selector.
    /// </remarks>
    [TestFixture]
    public class LldtProtectedModeTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint CodeBase = 0x000A0000u;
        private const uint StackBase = 0x000B0000u;
        private const uint LdtBase = 0x00019766u;
        private const ushort GpHandler = 0x1300;
        private const ushort NpHandler = 0x1100;

        [Test]
        public void Lldt_LdtDescriptor_LoadsBaseLimitAndAccess()
        {
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0030);

            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0x0030));
            Assert.That(cpu.Registers.State.LdtrBase, Is.EqualTo(LdtBase),
                "LLDT must take the base from the GDT descriptor");
            Assert.That(cpu.Registers.State.LdtrLimit, Is.EqualTo(0x1Fu),
                "LLDT must take the limit from the GDT descriptor");
            Assert.That(cpu.Registers.State.LdtrAccess & 0xFF, Is.EqualTo(0x82),
                "LLDT must keep the descriptor's access byte");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)3), "no fault: next instruction");
        }

        [Test]
        public void Lldt_ThenLoadLdtSelector_UsesTheLdt()
        {
            // The MINIX case: after LLDT, a data selector with TI=1 (index 1 of the LDT)
            // must load from the LDT, not fault on a zero LDT limit.
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0030);

            SegmentLoader.Load(ref cpu.Registers.State, 0, 0x000C);

            Assert.That(cpu.Registers.State.ES, Is.EqualTo((ushort)0x000C));
            Assert.That(cpu.Registers.State.EsBase, Is.EqualTo(0x00054000u),
                "ES must take its base from LDT entry 1");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)3), "no fault");
        }

        [Test]
        public void Lldt_NullSelector_MarksLdtrInvalidWithoutFault()
        {
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0030);
            RunLldt(cpu, 0x0000);

            Assert.That(cpu.Registers.State.LdtrBase, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.LdtrLimit, Is.EqualTo(0u));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)3), "a null selector does not fault");
        }

        [Test]
        public void Lldt_DataSegmentDescriptor_RaisesGpWithSelector()
        {
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0010);

            Assert.That(cpu.Registers.IP, Is.EqualTo(GpHandler), "#GP must be raised");
            Assert.That(ReadStackWord(cpu, 0), Is.EqualTo((ushort)0x0010), "error code = selector");
            Assert.That(cpu.Registers.State.LdtrBase, Is.EqualTo(0u), "LDTR unchanged");
        }

        [Test]
        public void Lldt_SelectorWithTiBit_RaisesGp()
        {
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0034);

            Assert.That(cpu.Registers.IP, Is.EqualTo(GpHandler), "#GP must be raised");
            Assert.That(ReadStackWord(cpu, 0), Is.EqualTo((ushort)0x0034), "error code = selector");
        }

        [Test]
        public void Lldt_NotPresentLdt_RaisesNp()
        {
            Cpu8086 cpu = MakeCpu386Pm();
            RunLldt(cpu, 0x0038);

            Assert.That(cpu.Registers.IP, Is.EqualTo(NpHandler), "#NP must be raised");
            Assert.That(ReadStackWord(cpu, 0), Is.EqualTo((ushort)0x0038), "error code = selector");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.Not.EqualTo((ushort)0x0038));
        }

        // GDT layout:
        //   0x08: ring-0 code, base CodeBase
        //   0x10: ring-0 data, base StackBase (also used as the stack)
        //   0x30: LDT, limit 0x1F, base LdtBase (the descriptor MINIX builds: 1F 00 66 97 01 82 00 00)
        //   0x38: LDT, not present
        // LDT entry 1 (selector 0x0C): ring-0 data, base 0x54000.
        private static Cpu8086 MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, CodeBase, 0x9A);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, StackBase, 0x92);
            SeedSeg(bus, GdtBase + 0x30, 0x001F, LdtBase, 0x82);
            SeedSeg(bus, GdtBase + 0x38, 0x001F, LdtBase, 0x02);
            SeedSeg(bus, LdtBase + 0x08, 0xFFFF, 0x00054000u, 0x92);
            SeedGate(bus, IdtBase + 13 * 8, GpHandler, 0x0008);
            SeedGate(bus, IdtBase + 11 * 8, NpHandler, 0x0008);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x1000;

            // LLDT BX = 0F 00 D3 (mod=11 reg=010=LLDT rm=011=BX).
            bus.Memory[CodeBase] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x00;
            bus.Memory[CodeBase + 2] = 0xD3;
            return cpu;
        }

        private static void RunLldt(Cpu8086 cpu, ushort selector)
        {
            cpu.Registers.BX = selector;
            cpu.Registers.IP = 0;
            cpu.ExecuteOne();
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
