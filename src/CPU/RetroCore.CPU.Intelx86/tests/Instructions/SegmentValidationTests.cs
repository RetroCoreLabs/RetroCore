//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 3 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates the protected-mode descriptor rules now enforced on an explicit
    /// data / stack segment load (MOV Sreg / POP Sreg / LDS / LES / LxS) through
    /// <see cref="Operand.WriteSeg"/> → <see cref="SegmentLoader.LoadDataChecked"/>.
    /// All tests run at CPL 0 so the #GP/#NP/#SS delivery is same-ring (no TSS
    /// stack switch); the fault is observed by a per-vector gate offset
    /// (#GP→0x1300, #NP→0x1100, #SS→0x1200). dosbox-x reference: CPU_SetSegGeneral
    /// data branch (cpu.cpp:3036-3072) and SS branch (cpu.cpp:2993-3035).
    /// </summary>
    [TestFixture]
    public class SegmentValidationTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;

        // GDT slots:
        //   0x08 ring0 code (gate target)
        //   0x10 ring0 data, DPL0, writable, present     → valid DS/SS at CPL0
        //   0x28 DPL0 data, writable, NOT present        → #NP (data) / #SS (SS)
        //   0x30 system descriptor (S=0)                 → #GP
        //   0x38 execute-only code (non-readable)        → #GP for a data load
        private static (Cpu8086 cpu, TestBus bus) MakePm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0, 0x9A, 0);   // ring0 code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0, 0x92, 0);   // ring0 data (P,DPL0,writable)
            SeedSeg(bus, GdtBase + 0x28, 0xFFFF, 0, 0x12, 0);   // data, writable, NOT present
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0, 0x82, 0);   // system descriptor (S=0)
            SeedSeg(bus, GdtBase + 0x38, 0xFFFF, 0, 0x98, 0);   // execute-only code

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x00FF;

            InstallGate(bus, 11, 0x1100);   // #NP
            InstallGate(bus, 12, 0x1200);   // #SS
            InstallGate(bus, 13, 0x1300);   // #GP

            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Run at CPL 0: CS = ring0 code, SS = ring0 data.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);
            cpu.Registers.State.SP = 0x1000;
            cpu.Registers.State.IP = 0x0500;
            return (cpu, bus);
        }

        private static void InstallGate(TestBus bus, int vector, ushort offset)
        {
            uint g = IdtBase + (uint)vector * 8u;
            bus.Memory[g + 0] = (byte)(offset & 0xFF);
            bus.Memory[g + 1] = (byte)(offset >> 8);
            bus.Memory[g + 2] = 0x08;     // ring0 code selector
            bus.Memory[g + 3] = 0x00;
            bus.Memory[g + 5] = 0x86;     // P=1 DPL0 16-bit interrupt gate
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

        // The load is called directly here, outside the CPU step, so a fault comes out as
        // the thrown Cpu8086FaultException; Cpu8086.ExecuteOne catches it, puts EIP and ESP
        // back to the start of the instruction and delivers it (since 2026-11-09, see
        // SegmentLoadFaultRestartTests, which run the real instructions through the step and
        // check the handler is entered with the right frame). Before that the loader
        // delivered the fault itself and these tests checked the handler address.
        private static void ExpectFault(Cpu8086 cpu, int segIndex, ushort selector, byte vector, string what)
        {
            Cpu8086FaultException? fault = null;
            try
            {
                Operand.WriteSeg(ref cpu.Registers.State, segIndex, selector);
            }
            catch (Cpu8086FaultException thrown)
            {
                fault = thrown;
            }
            Assert.That(fault, Is.Not.Null, what + ": no fault was raised");
            Assert.That(fault!.Vector, Is.EqualTo(vector), what);
        }

        // ── Data segment (DS) ────────────────────────────────────────────

        [Test]
        public void LoadDs_ValidDataSelector_Loads()
        {
            var (cpu, _) = MakePm();
            Operand.WriteSeg(ref cpu.Registers.State, 3, 0x10);
            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)0x10), "valid DS loaded");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0500), "no fault");
        }

        [Test]
        public void LoadDs_NullSelector_LoadsUnusable_NoFault()
        {
            var (cpu, _) = MakePm();
            Operand.WriteSeg(ref cpu.Registers.State, 3, 0x0000);
            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)0x0000), "null DS allowed");
            Assert.That(cpu.Registers.State.DsAccess, Is.EqualTo((ushort)0), "shadow marked unusable");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0500), "null data load does not fault");
        }

        [Test]
        public void LoadDs_RplGreaterThanDpl_RaisesGp()
        {
            var (cpu, _) = MakePm();
            // Selector 0x13 = index 2 (the DPL0 data at 0x10), RPL 3 → RPL > DPL.
            ExpectFault(cpu, 3, 0x13, 13, "RPL>DPL data load → #GP");
        }

        [Test]
        public void LoadDs_NotPresent_RaisesNp()
        {
            var (cpu, _) = MakePm();
            ExpectFault(cpu, 3, 0x28, 11, "not-present data load → #NP");
        }

        [Test]
        public void LoadDs_SystemDescriptor_RaisesGp()
        {
            var (cpu, _) = MakePm();
            ExpectFault(cpu, 3, 0x30, 13, "system descriptor into DS → #GP");
        }

        [Test]
        public void LoadDs_ExecuteOnlyCode_RaisesGp()
        {
            var (cpu, _) = MakePm();
            ExpectFault(cpu, 3, 0x38, 13, "execute-only code into DS → #GP");
        }

        // ── Stack segment (SS) ───────────────────────────────────────────

        [Test]
        public void LoadSs_ValidDataSelector_Loads()
        {
            var (cpu, _) = MakePm();
            Operand.WriteSeg(ref cpu.Registers.State, 2, 0x10);   // RPL0 == CPL0 == DPL0
            Assert.That(cpu.Registers.State.SS, Is.EqualTo((ushort)0x10));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0500), "no fault");
        }

        [Test]
        public void LoadSs_NullSelector_RaisesGp()
        {
            var (cpu, _) = MakePm();
            ExpectFault(cpu, 2, 0x0000, 13, "null SS → #GP(0)");
        }

        [Test]
        public void LoadSs_RplNotEqualCpl_RaisesGp()
        {
            var (cpu, _) = MakePm();
            // 0x13 = the DPL0 data, RPL3 — RPL != CPL(0) → #GP.
            ExpectFault(cpu, 2, 0x13, 13, "SS RPL != CPL → #GP");
        }

        [Test]
        public void LoadSs_NotPresent_RaisesStackFault()
        {
            var (cpu, _) = MakePm();
            ExpectFault(cpu, 2, 0x28, 12, "not-present SS → #SS");   // RPL0 DPL0 writable, not present
        }
    }
}
