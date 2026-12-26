//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 5 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates the 80486 alignment check: an unaligned data operand raises #AC
    /// (vector 17) only when CR0.AM and EFLAGS.AC are set AND the access is at
    /// CPL 3. CPL 0-2 never alignment-fault, and the check is off when CR0.AM
    /// or EFLAGS.AC is clear. Also confirms the existing CR0.WP page-protection
    /// gating (Finding 11). The alignment guard fires before any translation, so
    /// the helpers raise <see cref="Cpu8086FaultException"/> synchronously.
    /// </summary>
    [TestFixture]
    public class AlignmentCheckTests
    {
        private const uint Am = 0x00040000u;   // CR0.AM (bit 18)

        /// <summary>
        /// 486 CPU in protected mode with an identity DS shadow so aligned
        /// accesses translate, plus CS set to the requested privilege level and
        /// CR0.AM / EFLAGS.AC configured.
        /// </summary>
        private static Cpu8086 MakeAcCpu(int cpl, bool am, bool ac)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            // Identity DS so a non-faulting word access can translate.
            s.DS = 0x0010; s.DsBase = 0; s.DsLimit = 0xFFFFFFFFu; s.DsAccess = 0x93;
            s.ActiveSegment = 0x0010;
            // CS RPL encodes CPL for CurrentCpl / the alignment check.
            s.CS = (ushort)(0x0008 | (cpl & 3));
            s.CR0 = 0x0000_0001u | (am ? Am : 0u);   // PE (+ AM)
            cpu.OnCr0Changed();                       // sets Pmode
            s.Ac = ac;
            return cpu;
        }

        // ── #AC delivery conditions ──────────────────────────────────────

        [Test]
        public void Ac_Cpl3_AmAc_UnalignedWord_RaisesAc()
        {
            var cpu = MakeAcCpu(cpl: 3, am: true, ac: true);
            var ex = Assert.Throws<Cpu8086FaultException>(
                () => MemoryAccess.ReadWord(ref cpu.Registers.State, 0x0101));
            Assert.That(ex!.Vector, Is.EqualTo((byte)17), "#AC is vector 17");
            Assert.That(ex.ErrorCode, Is.EqualTo((ushort)0), "#AC pushes error code 0");
        }

        [Test]
        public void Ac_Cpl3_AmAc_UnalignedDword_RaisesAc()
        {
            var cpu = MakeAcCpu(cpl: 3, am: true, ac: true);
            var ex = Assert.Throws<Cpu8086FaultException>(
                () => MemoryAccess.ReadDword(ref cpu.Registers.State, 0x0102));   // not 4-aligned
            Assert.That(ex!.Vector, Is.EqualTo((byte)17));
        }

        [Test]
        public void Ac_Cpl3_AmAc_AlignedWord_NoFault()
        {
            var cpu = MakeAcCpu(cpl: 3, am: true, ac: true);
            Assert.DoesNotThrow(
                () => MemoryAccess.ReadWord(ref cpu.Registers.State, 0x0100));   // even → aligned
        }

        [Test]
        public void Ac_Cpl0_AmAc_UnalignedWord_NoFault()
        {
            // CPL 0-2 never alignment-fault even with AM+AC set.
            var cpu = MakeAcCpu(cpl: 0, am: true, ac: true);
            Assert.DoesNotThrow(
                () => MemoryAccess.ReadWord(ref cpu.Registers.State, 0x0101));
        }

        [Test]
        public void Ac_Cpl3_AmOff_UnalignedWord_NoFault()
        {
            // CR0.AM clear → no alignment checking regardless of EFLAGS.AC.
            var cpu = MakeAcCpu(cpl: 3, am: false, ac: true);
            Assert.DoesNotThrow(
                () => MemoryAccess.ReadWord(ref cpu.Registers.State, 0x0101));
        }

        [Test]
        public void Ac_Cpl3_AcOff_UnalignedWord_NoFault()
        {
            // EFLAGS.AC clear → no alignment checking regardless of CR0.AM.
            var cpu = MakeAcCpu(cpl: 3, am: true, ac: false);
            Assert.DoesNotThrow(
                () => MemoryAccess.ReadWord(ref cpu.Registers.State, 0x0101));
        }

        // ── CR0.WP page-protection confirmation (Finding 11) ─────────────

        [Test]
        public void Wp1_WriteToReadOnlyPage_PageFaults()
        {
            var (cpu, _) = MakeCpuWithPaging(pteFlags: 0x1, wp: true);   // P=1, R/W=0
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10000, AccessKind.Write, 0x0010,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False, "WP=1 write to RO page must fault");
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void Wp0_WriteToReadOnlyPage_Succeeds()
        {
            var (cpu, _) = MakeCpuWithPaging(pteFlags: 0x1, wp: false);  // P=1, R/W=0, WP=0
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10000, AccessKind.Write, 0x0010,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.True, "WP=0 supervisor write to RO page succeeds");
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        // ── Paging harness (mirrors PageWalkTests) ───────────────────────

        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;
        private const uint PhysFrame   = 0x0000_3000u;

        private static (Cpu8086 cpu, TestBus bus) MakeCpuWithPaging(uint pteFlags, bool wp)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref var s = ref cpu.Registers.State;
            s.DS = 0x0010; s.DsBase = 0; s.DsLimit = 0xFFFFFFFFu; s.DsAccess = 0x93;
            s.ActiveSegment = 0x0010;
            s.CR3 = PageDirBase;
            s.CR0 = 0x8000_0001u | (wp ? 0x0001_0000u : 0u);   // PE | PG (+ WP)
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);                  // PDE: P,R/W,U/S
            WriteDword(bus, PageTblBase + 0x10 * 4, PhysFrame | pteFlags);     // PTE caller-controlled
            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }
    }
}
