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
    /// Phase C-5b (2026-05-18) — verifies the
    /// <see cref="ProtectedModeSegmenter"/> 32-bit page-table walk that
    /// activates when CR0.PG = 1. Covers happy-path translation,
    /// PDE / PTE present-bit faults, accessed/dirty bit updates,
    /// write-to-read-only with CR0.WP, TLB hit caching, and TLB
    /// invalidation on CR3 reload + INVLPG.
    /// </summary>
    [TestFixture]
    public class PageWalkTests
    {
        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;
        private const uint PhysFrame   = 0x0000_3000u;

        /// <summary>
        /// Construct a 386 CPU with paging enabled, an identity-mapped DS
        /// shadow (Base=0), a page directory at <see cref="PageDirBase"/>,
        /// and one PTE wired so that linear page 0x10 → physical
        /// <see cref="PhysFrame"/>. Linear addr 0x10000..0x10FFF maps to
        /// physical 0x3000..0x3FFF.
        /// </summary>
        private static (Cpu8086 cpu, TestBus bus) MakeCpuWithPaging(
            uint pteFlags = 0x3,   // P=1, R/W=1 by default
            uint cr0Extra = 0,
            CpuLevel level = CpuLevel.Intel80386)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            // Identity DS shadow for the segmenter step.
            cpu.Registers.State.DS = 0x0010;
            cpu.Registers.State.DsBase = 0u;
            cpu.Registers.State.DsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.DsAccess = 0x93;
            cpu.Registers.State.ActiveSegment = 0x0010;
            // CR3 → page directory; CR0 = PE | PG.
            cpu.Registers.State.CR3 = PageDirBase;
            cpu.Registers.State.CR0 = 0x8000_0001u | cr0Extra;
            cpu.OnCr0Changed();
            // Flush TLB to a clean slate (Reset already does this, but
            // make it explicit so tests aren't fragile to construction
            // order changes).
            cpu.OnCr3Changed();

            // Page-directory entry [0] (covers linear 0..4MB): point at
            // page-table base, P=1, R/W=1, U/S=1.
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            // Page-table entry [0x10] (covers linear 0x10000..0x10FFF):
            // physical frame, caller-controlled flags.
            WriteDword(bus, PageTblBase + 0x10 * 4, PhysFrame | pteFlags);

            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint addr)
        {
            return (uint)(bus.Memory[addr]
                | (bus.Memory[addr + 1] << 8)
                | (bus.Memory[addr + 2] << 16)
                | (bus.Memory[addr + 3] << 24));
        }

        // ── Happy path ───────────────────────────────────────────────────

        [Test]
        public void PagedTranslate_LinearMapsToPhysicalViaPTE()
        {
            var (cpu, _) = MakeCpuWithPaging();
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            // Linear 0x10005 → page 0x10, offset 0x005 → physical
            // PhysFrame + 0x005 = 0x3005.
            bool ok = pms.Translate(
                virtualAddr: 0x10005,
                kind: AccessKind.Read,
                sideChannel: 0x0010,
                out uint pa, out _, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x3005u));
        }

        [Test]
        public void PagedTranslate_SetsPteAccessedBit()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);  // P=1, R/W=1, A=0 initially
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            uint pte = ReadDword(bus, PageTblBase + 0x10 * 4);
            Assert.That((pte & 0x20u), Is.EqualTo(0x20u),
                "PTE.A (bit 5) must be set on every translation per Intel SDM Vol 3A §4.8");
        }

        [Test]
        public void PagedTranslate_SetsPteDirtyBitOnWrite()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);  // P=1, R/W=1
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            pms.Translate(0x10005, AccessKind.Write, 0x0010, out _, out _, out _);

            uint pte = ReadDword(bus, PageTblBase + 0x10 * 4);
            Assert.That((pte & 0x40u), Is.EqualTo(0x40u),
                "PTE.D (bit 6) must be set on write access");
        }

        [Test]
        public void PagedTranslate_DoesNotSetDirtyBitOnRead()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            uint pte = ReadDword(bus, PageTblBase + 0x10 * 4);
            Assert.That((pte & 0x40u), Is.EqualTo(0u),
                "Read-only access must NOT set PTE.D");
        }

        // ── Page fault paths ────────────────────────────────────────────

        [Test]
        public void PagedTranslate_PdeNotPresent_RaisesPageFault_SetsCr2()
        {
            var (cpu, bus) = MakeCpuWithPaging();
            // Clear PDE[0] so PDE.P = 0.
            WriteDword(bus, PageDirBase, 0u);
            // Flush TLB since the seeded mapping is now stale.
            cpu.OnCr3Changed();

            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10100, AccessKind.Read, 0x0010,
                out uint pa, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
            Assert.That(pa, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x10100u),
                "CR2 must hold the faulting linear address per Intel SDM Vol 3A §6.15");
        }

        [Test]
        public void PagedTranslate_PteNotPresent_RaisesPageFault()
        {
            var (cpu, _) = MakeCpuWithPaging(pteFlags: 0x0);  // P=0
            cpu.OnCr3Changed();
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10100, AccessKind.Read, 0x0010,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x10100u));
        }

        [Test]
        public void PagedTranslate_WriteToReadOnly_WithWP_RaisesFault()
        {
            // PTE has R/W=0 (read only). CR0.WP=1 (bit 16) enforces the
            // read-only restriction even for supervisor. WP is an 80486
            // addition: on the 80386 supervisor code may write every page
            // (80386 Programmer's Reference Manual §6.4.1), so this test
            // runs on an 80486. Until 2026-11-04 it built an 80386.
            var (cpu, _) = MakeCpuWithPaging(pteFlags: 0x1, cr0Extra: 0x10000u, level: CpuLevel.Intel80486);
            cpu.OnCr3Changed();
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10005, AccessKind.Write, 0x0010,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x10005u));
        }

        [Test]
        public void PagedTranslate_WriteToReadOnly_WithoutWP_Allowed()
        {
            // PTE has R/W=0 but CR0.WP=0: supervisor write succeeds per
            // pre-80486 behaviour (WP introduced on 80486+).
            var (cpu, _) = MakeCpuWithPaging(pteFlags: 0x1);  // CR0.WP defaults 0
            cpu.OnCr3Changed();
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(0x10005, AccessKind.Write, 0x0010,
                out uint pa, out _, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x3005u));
        }

        // ── TLB caching ──────────────────────────────────────────────────

        [Test]
        public void TlbCache_SecondAccessSamePage_DoesNotReWalk()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);
            // Corrupt the PDE / PTE after the first access. If the TLB
            // is consulted on the second access, translation still
            // succeeds with the cached PFN. If not, it would fault.
            WriteDword(bus, PageDirBase, 0u);
            WriteDword(bus, PageTblBase + 0x10 * 4, 0u);

            bool ok = pms.Translate(0x10010, AccessKind.Read, 0x0010,
                out uint pa, out _, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x3010u),
                "TLB hit must use cached PFN even when underlying tables changed");
        }

        [Test]
        public void Cr3Reload_FlushesTlb()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            // Corrupt tables and reload CR3 to a fresh location — TLB
            // should flush, so the next access does a fresh walk.
            WriteDword(bus, PageTblBase + 0x10 * 4, 0u);
            cpu.OnCr3Changed();

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault),
                "CR3 reload must flush TLB so the next access re-walks");
        }

        [Test]
        public void InvalidatePage_DropsMatchingTlbEntry()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            WriteDword(bus, PageTblBase + 0x10 * 4, 0u);
            cpu.InvalidatePage(0x10000);

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void InvalidatePage_DifferentPage_LeavesCachedEntry()
        {
            var (cpu, bus) = MakeCpuWithPaging(pteFlags: 0x3);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            // Invalidate an unrelated page; cached entry for 0x10000 stays.
            cpu.InvalidatePage(0x20000);
            WriteDword(bus, PageTblBase + 0x10 * 4, 0u);

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out uint pa, out _, out TranslationFault fault);
            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x3005u));
        }
    }
}
