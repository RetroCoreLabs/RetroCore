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
    /// Phase 3 (mode-handling fix, Finding 3) — a plain far JMP/CALL (not a call
    /// gate or task switch) validates the target in protected mode: the target
    /// must be a present code segment whose privilege permits the transfer, else
    /// #GP / #NP. Driven through <see cref="Cpu8086.ExecuteOne"/> on a far-JMP
    /// (0xEA) instruction; the fault is observed via a gate offset (#GP→0x1300,
    /// #NP→0x1100). 80386 PRM section 6.3.3 and JMP, operation.
    /// </summary>
    [TestFixture]
    public class FarTransferValidationTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;

        // GDT: 0x08 ring0 code present; 0x28 code NOT present; 0x30 writable data.
        private static (Cpu8086 cpu, TestBus bus) MakePm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0, 0x9A, 0);   // ring0 code, present
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0, 0x92, 0);   // ring0 data
            SeedSeg(bus, GdtBase + 0x28, 0xFFFF, 0, 0x18, 0);   // code, NOT present
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0, 0x92, 0);   // data (invalid far target)
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x00FF;
            InstallGate(bus, 11, 0x1100);   // #NP
            InstallGate(bus, 13, 0x1300);   // #GP
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);   // CS = ring0 (CPL0), base 0
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);
            cpu.Registers.State.SP = 0x1000;
            cpu.Registers.State.IP = 0x0100;
            return (cpu, bus);
        }

        // Lay a 16-bit far JMP (EA off16 sel16) at linear 0x0100 (CS base 0).
        private static void PlantFarJmp(TestBus bus, ushort off, ushort sel)
        {
            bus.Memory[0x0100] = 0xEA;
            bus.Memory[0x0101] = (byte)off;
            bus.Memory[0x0102] = (byte)(off >> 8);
            bus.Memory[0x0103] = (byte)sel;
            bus.Memory[0x0104] = (byte)(sel >> 8);
        }

        private static void InstallGate(TestBus bus, int vector, ushort offset)
        {
            uint g = IdtBase + (uint)vector * 8u;
            bus.Memory[g + 0] = (byte)(offset & 0xFF);
            bus.Memory[g + 1] = (byte)(offset >> 8);
            bus.Memory[g + 2] = 0x08;
            bus.Memory[g + 3] = 0x00;
            bus.Memory[g + 5] = 0x86;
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
        public void FarJmp_ToPresentCodeSegment_Loads()
        {
            var (cpu, bus) = MakePm();
            PlantFarJmp(bus, 0x0400, 0x08);   // valid: present ring0 code, CPL0
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x08));
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x0400));
        }

        [Test]
        public void FarJmp_ToNotPresentCodeSegment_RaisesNp()
        {
            var (cpu, bus) = MakePm();
            PlantFarJmp(bus, 0x0400, 0x28);   // code, present bit clear
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x1100), "not-present code → #NP");
        }

        [Test]
        public void FarJmp_ToDataSegment_RaisesGp()
        {
            var (cpu, bus) = MakePm();
            PlantFarJmp(bus, 0x0400, 0x30);   // data segment is not a valid far target
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x1300), "non-code far target → #GP");
        }
    }
}
