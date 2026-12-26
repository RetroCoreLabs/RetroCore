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
    /// Phase C-13 (2026-05-19) — verifies conforming-code-segment
    /// behaviour on INT delivery. A conforming target with DPL ≤ CPL
    /// preserves the caller's CPL (no stack switch, no privilege
    /// change); the loaded CS RPL reflects the caller's CPL.
    /// </summary>
    [TestFixture]
    public class ConformingSegmentTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint TssBase = 0x000C0000u;

        // GDT layout:
        //   0x08: ring-0 code (non-conforming) base 0xA0000
        //   0x10: ring-0 data base 0xB0000
        //   0x18: ring-3 code (non-conforming) base 0xE0000
        //   0x20: ring-3 data base 0xF0000
        //   0x28: TSS, base TssBase
        //   0x30: ring-0 CONFORMING code base 0x90000 (access 0x9E: P=1 DPL=0 S=1 type=0xE conforming/exec/read)
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A, 0);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x000B0000, 0x92, 0);
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0x000E0000, 0xFA, 0);
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0x000F0000, 0xF2, 0);
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBase,    0x89, 0);
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0x00090000, 0x9E, 0);   // conforming DPL=0

            // 386 TSS (type 9): ESP0 at +04, SS0 at +08 (80386 PRM Figure 7-1).
            bus.Memory[TssBase + 4] = 0x00;
            bus.Memory[TssBase + 5] = 0x10;    // ESP0 = 0x00001000
            bus.Memory[TssBase + 6] = 0x00;
            bus.Memory[TssBase + 7] = 0x00;
            bus.Memory[TssBase + 8] = 0x10;
            bus.Memory[TssBase + 9] = 0x00;    // SS0 = 0x0010

            // IDT vec 0x70: ring-3 callable interrupt gate (DPL=3)
            // targeting the CONFORMING code segment 0x0030 (DPL=0).
            SeedGate(bus, IdtBase + 0x70 * 8, offset: 0x4321, selector: 0x0030, access: 0xE6);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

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

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access)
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

        // ── SegmentDescriptor.IsConforming probe ─────────────────────────

        [Test]
        public void Descriptor_NonConformingCode_IsConformingFalse()
        {
            // 0x9A: P=1 DPL=0 S=1 type=0xA (exec/read non-conforming).
            byte[] raw = new byte[] { 0xFF, 0xFF, 0, 0, 0, 0x9A, 0, 0 };
            var d = SegmentDescriptor.Parse(raw);
            Assert.That(d.IsConforming, Is.False);
        }

        [Test]
        public void Descriptor_ConformingCode_IsConformingTrue()
        {
            // 0x9E: type=0xE (exec/read CONFORMING).
            byte[] raw = new byte[] { 0xFF, 0xFF, 0, 0, 0, 0x9E, 0, 0 };
            var d = SegmentDescriptor.Parse(raw);
            Assert.That(d.IsConforming, Is.True);
        }

        [Test]
        public void Descriptor_DataSegment_IsConformingFalse()
        {
            // 0x96 would set bit 2 on a data segment — IsConforming
            // must still return false because IsCode is false.
            byte[] raw = new byte[] { 0xFF, 0xFF, 0, 0, 0, 0x96, 0, 0 };
            var d = SegmentDescriptor.Parse(raw);
            Assert.That(d.IsConforming, Is.False);
        }

        // ── INT delivery into conforming target ──────────────────────────

        [Test]
        public void Int_IntoConformingTarget_PreservesCpl_NoStackSwitch()
        {
            // CPL=3 calling DPL=3 gate targeting CONFORMING DPL=0 code.
            // Without conforming logic this would switch SS:SP from
            // TSS (CPL drop 3→0). With conforming logic the CPL stays
            // at 3 and SS is NOT switched.
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);   // user CS DPL=3 RPL=3
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);   // user SS
            cpu.Registers.SP = 0x0F00;
            ushort origSs = cpu.Registers.SS;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x70);

            Assert.That(cpu.Registers.SS, Is.EqualTo(origSs),
                "Conforming target must NOT switch SS (CPL is preserved)");
            // CS RPL must equal caller's CPL (3) — i.e. selector 0x30 | 3 = 0x33.
            Assert.That(cpu.Registers.CS & 0x3, Is.EqualTo(3),
                "Conforming target preserves caller's CPL in the loaded CS RPL");
            Assert.That(cpu.Registers.CS & 0xFFFC, Is.EqualTo(0x30),
                "Conforming target loads gate selector index (0x30)");
        }

        [Test]
        public void Int_IntoNonConformingTarget_StillSwitchesStack()
        {
            // Regression: ensure non-conforming code still triggers
            // the C-9 CPL transition path. We reuse the CplTransition
            // test setup pattern — gate 0x80 → 0x0008 (non-conforming).
            var (cpu, _) = MakeCpu386Pm();
            // Add the same gate the CplTransitionTests uses.
            byte[] gate = new byte[] {
                0x34, 0x12,    // offset low
                0x08, 0x00,    // selector
                0x00,          // reserved
                0xE6,          // access P=1 DPL=3 type=0xE
                0x00, 0x00,    // offset high
            };
            for (int i = 0; i < 8; i++)
            {
                cpu.Registers.State.Bus.WriteMemory(IdtBase + 0x80 * 8 + (uint)i, gate[i]);
            }

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0F00;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0010),
                "Non-conforming target with CPL drop must still switch to TSS.SS0");
            Assert.That(cpu.Registers.CS & 0x3, Is.EqualTo(0),
                "Non-conforming target lowers CPL to target DPL=0");
        }
    }
}
