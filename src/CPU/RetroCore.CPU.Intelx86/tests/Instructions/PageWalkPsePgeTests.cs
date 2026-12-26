//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase C-15 (2026-05-19) — verifies 4 MB superpages
    /// (CR4.PSE + PDE.PS) and global pages (CR4.PGE + PTE.G / 4MB-PDE.G).
    /// Superpages short-circuit the PTE walk; global TLB entries survive
    /// FlushScope.NonGlobal invalidations.
    /// </summary>
    [TestFixture]
    public class PageWalkPsePgeTests
    {
        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;

        private static (Cpu8086 cpu, TestBus bus) MakeCpuPaged(uint cr4Extra = 0, CpuLevel level = CpuLevel.Intel80386)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.State.DS = 0x0010;
            cpu.Registers.State.DsBase = 0u;
            cpu.Registers.State.DsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.DsAccess = 0x93;
            cpu.Registers.State.ActiveSegment = 0x0010;
            cpu.Registers.State.CR3 = PageDirBase;
            cpu.Registers.State.CR0 = 0x8000_0001u;
            cpu.Registers.State.CR4 = cr4Extra;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16);
            bus.Memory[addr + 3] = (byte)(v >> 24);
        }

        // ── 4 MB superpage (CR4.PSE + PDE.PS) ────────────────────────────

        [Test]
        public void Superpage4MB_MapsViaPdeDirectly_NoPteWalk()
        {
            // CR4.PSE=1; PDE[0] with PS=1, frame at 0x40000000, P=1 R/W=1.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0x10);  // CR4.PSE
            WriteDword(bus, PageDirBase, 0x40000000u | 0x83u);  // PS=1, R/W=1, P=1
            // Deliberately do NOT seed any PTE — would crash if walked.
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            bool ok = pms.Translate(
                virtualAddr: 0x00200345,    // within first 4 MB
                kind: AccessKind.Read,
                sideChannel: 0x0010,
                out uint pa, out _, out TranslationFault f);

            Assert.That(ok, Is.True);
            Assert.That(f, Is.EqualTo(TranslationFault.None));
            // Superpage frame 0x40000000 + low 22 bits of linear = 0x40200345.
            Assert.That(pa, Is.EqualTo(0x40200345u));
        }

        [Test]
        public void Superpage4MB_WriteToReadOnly_FaultsWhenCr0Wp()
        {
            // CR0.WP is an 80486 addition (on the 80386 supervisor code may
            // write every page, 80386 Programmer's Reference Manual §6.4.1),
            // so this test runs on an 80486. Until 2026-11-04 it built an 80386.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0x10, level: CpuLevel.Intel80486);
            // PDE: PS=1, R/W=0 (read-only), P=1.
            WriteDword(bus, PageDirBase, 0x40000000u | 0x81u);
            // CR0.WP (bit 16) = 1 to enforce supervisor read-only.
            cpu.Registers.State.CR0 |= 0x10000u;
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            bool ok = pms.Translate(
                0x00100000, AccessKind.Write, 0x0010,
                out _, out _, out TranslationFault f);

            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void Superpage4MB_PseDisabled_FallsThroughToPteWalk()
        {
            // CR4.PSE=0 → PDE.PS is ignored; we walk to a PTE that
            // doesn't exist → page fault on PTE.P=0.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0);
            // PDE points at a page table; PS bit ignored without PSE.
            WriteDword(bus, PageDirBase, PageTblBase | 0x83u);
            // PTE absent at index 0 (bytes are 0x00 → P=0).
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            bool ok = pms.Translate(
                0x00000100, AccessKind.Read, 0x0010,
                out _, out _, out TranslationFault f);

            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.PageFault),
                "Without CR4.PSE the PDE.PS bit is ignored; walk continues to PTE");
        }

        // ── Global pages (CR4.PGE + PTE.G) ───────────────────────────────

        [Test]
        public void GlobalPage_SurvivesNonGlobalFlush()
        {
            // CR4.PGE=1 + PTE.G=1 → cached entry must NOT be flushed
            // by FlushScope.NonGlobal.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0x80);  // CR4.PGE
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, PageTblBase + 0x10 * 4, 0x3000u | 0x103u);  // PTE.G | R/W | P
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            // Prime the TLB.
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            // Now flush non-global entries. Damage the PTE in memory
            // so the cached entry is the only working source; if it
            // survives we'll still translate, otherwise we'll fault.
            WriteDword(bus, PageTblBase + 0x10 * 4, 0);
            pms.Flush(FlushScope.NonGlobal, 0, 0);

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out uint pa, out _, out _);

            Assert.That(ok, Is.True, "Global TLB entry must survive NonGlobal flush");
            Assert.That(pa, Is.EqualTo(0x3005u));
        }

        [Test]
        public void NonGlobalPage_FlushedByNonGlobalFlush()
        {
            // Same setup but WITHOUT PTE.G — entry must be invalidated.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0x80);
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, PageTblBase + 0x10 * 4, 0x3000u | 0x3u);  // no G
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            // Wipe the PTE then flush.
            WriteDword(bus, PageTblBase + 0x10 * 4, 0);
            pms.Flush(FlushScope.NonGlobal, 0, 0);

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out _, out _, out TranslationFault f);

            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.PageFault),
                "Non-global TLB entry must be invalidated by NonGlobal flush, forcing re-walk that now faults");
        }

        [Test]
        public void GlobalPage_CrPgeDisabled_GBitIgnored()
        {
            // PTE.G=1 but CR4.PGE=0 — entry must NOT be treated as global.
            var (cpu, bus) = MakeCpuPaged(cr4Extra: 0);
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, PageTblBase + 0x10 * 4, 0x3000u | 0x103u);
            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            pms.Translate(0x10005, AccessKind.Read, 0x0010, out _, out _, out _);

            WriteDword(bus, PageTblBase + 0x10 * 4, 0);
            pms.Flush(FlushScope.NonGlobal, 0, 0);

            bool ok = pms.Translate(0x10005, AccessKind.Read, 0x0010,
                out _, out _, out _);

            Assert.That(ok, Is.False,
                "PTE.G is ignored unless CR4.PGE is set — entry should flush");
        }
    }
}
