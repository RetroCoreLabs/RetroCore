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
    /// Phase C-6 (2026-05-18) — verifies real-descriptor semantics for
    /// LAR / LSL / VERR / VERW / ARPL / STR. Real-mode (PE=0) still
    /// produces the legacy placeholder behaviour (preserving Phase B
    /// tests); protected-mode (PE=1) consults the GDT via the new
    /// <see cref="DescriptorReader"/> helper.
    /// </summary>
    [TestFixture]
    public class DescriptorAccessTests
    {
        private const int CodeBase = 0x10000;
        private const uint GdtBase = 0x00020000u;

        // Seed three descriptors at GDT[1..3]:
        //   1 (sel 0x0008): code segment, P=1, DPL=0, readable, byte-granular limit 0xFFFF
        //   2 (sel 0x0010): data segment, P=1, DPL=0, writable, byte-granular limit 0x1234
        //   3 (sel 0x0018): code segment, P=0 (not present)
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            // Lay code at CS:0.
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }

            // Plant GDT.
            SeedDescriptor(bus, GdtBase + 0x08,
                limit: 0xFFFF, baseAddr: 0x00040000, access: 0x9A, flags: 0x0);   // code/ER
            SeedDescriptor(bus, GdtBase + 0x10,
                limit: 0x1234, baseAddr: 0x00050000, access: 0x92, flags: 0x0);   // data/RW
            SeedDescriptor(bus, GdtBase + 0x18,
                limit: 0xFFFF, baseAddr: 0x00060000, access: 0x1A, flags: 0x0);   // code/ER, P=0

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            // Flip to protected mode.
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            // Prime CS shadow for instruction fetch in protected mode.
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            // CS shadow Base after this is 0x10000 (selector<<4) because
            // selector 0x1000 isn't a valid GDT index (would be far past
            // limit). Test handlers will see SegmentLoader logged a
            // warning; functionally the shadow is left at its previous
            // value. To make CS fetches resolve, we explicitly override
            // the shadow:
            cpu.Registers.State.CsBase = 0x00010000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            return (cpu, bus);
        }

        private static void SeedDescriptor(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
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

        // ── LAR ─────────────────────────────────────────────────────────

        [Test]
        public void Lar_PresentDescriptor_LoadsAccessRights_SetsZf()
        {
            // LAR AX, BX — 0F 02 C3 (reg=000=AX, mod=11 rm=011=BX).
            // BX = selector 0x0008 → present code segment, access = 0x9A.
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x02, 0xC3);
            cpu.Registers.BX = 0x0008;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)(0x9A << 8)),
                "LAR loads the descriptor's access byte into bits 8..15 of the destination");
        }

        // 80386 Programmer's Reference Manual (1986), LAR page: ZF is cleared only "If the
        // selector is invisible or of the wrong type"; chapter 6 (pointer validation) names the
        // failures as RPL or CPL above DPL and a selector outside the table limit. The present
        // bit is not tested, so a not-present code segment is answered with its access byte.
        // Windows 3.1's KRNL386 relies on it for segments not yet loaded from disk. (Until
        // 2026-11-09 this test expected ZF clear, which no manual text supports.)
        [Test]
        public void Lar_NotPresentDescriptor_LoadsAccessRights_SetsZf()
        {
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x02, 0xC3);
            cpu.Registers.BX = 0x0018;     // P=0 in our seeded GDT
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)(0x1A << 8)),
                "LAR loads the access byte, present bit clear, into bits 8..15");
        }

        [Test]
        public void Lar_NullSelector_ClearsZf()
        {
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x02, 0xC3);
            cpu.Registers.BX = 0x0000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        [Test]
        public void Lar_DescriptorDplBelowCpl_ClearsZf()
        {
            // Phase 3 (mode-handling fix): the LAR/LSL/VERR/VERW privilege gate.
            // GDT[1] (selector 0x08) is a DPL0 code segment. Probing it from
            // CPL 3 makes the effective privilege 3 > DPL 0 → not visible → ZF=0.
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x02, 0xC3);
            cpu.Registers.CS = 0x1003;     // CPL = CS & 3 = 3
            cpu.Registers.BX = 0x0008;     // DPL0 present code segment
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False, "DPL0 descriptor not visible at CPL3");
        }

        // ── LSL ─────────────────────────────────────────────────────────

        [Test]
        public void Lsl_PresentDescriptor_LoadsLimit_SetsZf()
        {
            // LSL CX, BX — 0F 03 CB (reg=001=CX, mod=11 rm=011=BX).
            // BX = 0x0010 → data segment, limit 0x1234.
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x03, 0xCB);
            cpu.Registers.BX = 0x0010;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CX, Is.EqualTo((ushort)0x1234));
        }

        // 80386 Programmer's Reference Manual (1986), LSL page: ZF is set "provided that the
        // source selector is visible at the CPL weakened by RPL, and that the descriptor is a
        // type accepted by LSL". The present bit is not tested. (Until 2026-11-09 this test
        // expected ZF clear, which no manual text supports.)
        [Test]
        public void Lsl_NotPresentDescriptor_LoadsLimit_SetsZf()
        {
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x03, 0xCB);
            cpu.Registers.BX = 0x0018;     // P=0, limit 0xFFFF
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CX, Is.EqualTo((ushort)0xFFFF));
        }

        // ── VERR ────────────────────────────────────────────────────────

        [Test]
        public void Verr_ReadableCodeSegment_SetsZf()
        {
            // VERR BX — 0F 00 E3 (reg=4 rm=011=BX).
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x00, 0xE3);
            cpu.Registers.BX = 0x0008;     // code/readable
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Verr_DataSegment_AlwaysReadable_SetsZf()
        {
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x00, 0xE3);
            cpu.Registers.BX = 0x0010;     // data segment — always readable
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Verr_NotPresent_ClearsZf()
        {
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x00, 0xE3);
            cpu.Registers.BX = 0x0018;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        // ── VERW ────────────────────────────────────────────────────────

        [Test]
        public void Verw_WritableDataSegment_SetsZf()
        {
            // VERW BX — 0F 00 EB (reg=5 rm=011=BX).
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x00, 0xEB);
            cpu.Registers.BX = 0x0010;     // data/RW
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Verw_CodeSegment_ClearsZf()
        {
            // Code segments are NEVER writable.
            var (cpu, _) = MakeCpu386Pm(0x0F, 0x00, 0xEB);
            cpu.Registers.BX = 0x0008;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        // ── ARPL ────────────────────────────────────────────────────────

        [Test]
        public void Arpl_RplDstLessThanRplSrc_RaisesRplAndSetsZf()
        {
            // ARPL BX, AX — 63 C3 (mod=11 reg=000=AX rm=011=BX).
            // BX RPL = 0, AX RPL = 3 → adjust BX to RPL 3, set ZF.
            // Protected mode: in real and virtual-8086 mode ARPL is an invalid
            // opcode (80386 PRM, ARPL, 386INTEL.PT2 lines 3103-3109). Until
            // 2026-11-09 this test ran in real mode.
            var (cpu, _) = MakeCpu386Pm(0x63, 0xC3);
            cpu.Registers.BX = 0x1000;     // RPL = 0
            cpu.Registers.AX = 0x0003;     // RPL = 3
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.BX, Is.EqualTo((ushort)0x1003),
                "ARPL must raise BX's RPL to AX's RPL when BX's was lower");
        }

        [Test]
        public void Arpl_RplDstGreaterEqualSrc_LeavesUnchangedAndClearsZf()
        {
            // Protected mode, as above.
            var (cpu, _) = MakeCpu386Pm(0x63, 0xC3);
            cpu.Registers.BX = 0x1003;     // RPL = 3
            cpu.Registers.AX = 0x0001;     // RPL = 1
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.BX, Is.EqualTo((ushort)0x1003));
        }

        // ── STR ─────────────────────────────────────────────────────────

        [Test]
        public void LtrThenStr_InRealMode_LtrIsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; LTR is not recognized in Real Address Mode" (286prm.txt line 12325).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[CodeBase + 0] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x00;
            bus.Memory[CodeBase + 2] = 0xDB;        // LTR BX
            cpu.Registers.BX = 0x0050;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "LTR");
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0), "TR not loaded");
        }
    }
}
