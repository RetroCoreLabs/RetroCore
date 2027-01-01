//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// Phase C-1 (2026-05-18) — verifies that the protected-mode control /
    /// system registers added to <see cref="CpuState8086"/> exist at the
    /// documented offsets, are independently addressable (no Explicit-
    /// layout aliasing collision with the GPRs / segments / reference
    /// fields), and default to zero on a freshly-reset CPU. Phase C-1 is
    /// storage-only — no instruction handler reads or writes these fields
    /// yet; that lands in Phase C-2.
    /// </summary>
    [TestFixture]
    public class ProtectedModeStorageTests
    {
        [Test]
        public void ControlRegisters_HaveDocumentedResetValues()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            // Phase C-2 (2026-05-18) — CR0 reset to the legacy real-mode
            // CR0 image 0xFFF0 (PE=0, bits 4..15 of the MSW set), matching
            // the value SMSW returns and the codebase convention since the
            // Emulated.HW port. CR2..CR4 reset to zero per Intel SDM.
            Assert.That(s.CR0, Is.EqualTo(0x0000FFF0u));
            Assert.That(s.CR2, Is.EqualTo(0u));
            Assert.That(s.CR3, Is.EqualTo(0u));
            Assert.That(s.CR4, Is.EqualTo(0u));
        }

        [Test]
        public void DescriptorTableRegisters_SiliconResetValues_OnReset()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            // Phase 0 (mode-handling fix, Finding 7) — reset leaves IDTR at
            // base 0 / limit 0x3FF, the 256-vector real-mode IVT image (80286 PRM
            // section 10.4, 80386 PRM section 10.1), and GDTR at base 0 / limit
            // 0xFFFF (Intel SDM Vol 3A Table 9-1; undefined in the 80386 PRM).
            // Without the 0x3FF IDT limit the first protected-mode exception
            // falls into the degraded "no IDT wired" fallback instead of the
            // real IDT path. LDTR/TR stay zero (loaded only by LLDT/LTR).
            Assert.That(s.GdtrBase, Is.EqualTo(0u));
            Assert.That(s.GdtrLimit, Is.EqualTo((ushort)0xFFFF));
            Assert.That(s.IdtrBase, Is.EqualTo(0u));
            Assert.That(s.IdtrLimit, Is.EqualTo((ushort)0x3FF));
            Assert.That(s.LdtrSelector, Is.EqualTo((ushort)0));
            Assert.That(s.LdtrBase, Is.EqualTo(0u));
            Assert.That(s.LdtrLimit, Is.EqualTo(0u));
            Assert.That(s.LdtrAccess, Is.EqualTo((ushort)0));
            Assert.That(s.TrSelector, Is.EqualTo((ushort)0));
            Assert.That(s.TrBase, Is.EqualTo(0u));
            Assert.That(s.TrLimit, Is.EqualTo(0u));
            Assert.That(s.TrAccess, Is.EqualTo((ushort)0));
        }

        [Test]
        public void DebugRegisters_HaveDocumentedResetValues()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            // Phase C-2 — DR0..DR3 reset to zero; DR6/DR7 reset to the
            // silicon values documented in Intel SDM Vol 3B §17.2.4. DR4/DR5
            // alias DR6/DR7 unless CR4.DE=1 — on a freshly reset CPU CR4=0
            // so they are independent storage and stay zero until aliased.
            Assert.That(s.DR0, Is.EqualTo(0u));
            Assert.That(s.DR1, Is.EqualTo(0u));
            Assert.That(s.DR2, Is.EqualTo(0u));
            Assert.That(s.DR3, Is.EqualTo(0u));
            Assert.That(s.DR4, Is.EqualTo(0u));
            Assert.That(s.DR5, Is.EqualTo(0u));
            Assert.That(s.DR6, Is.EqualTo(0xFFFF0FF0u));
            Assert.That(s.DR7, Is.EqualTo(0x00000400u));
        }

        [Test]
        public void SegmentShadows_PrimedToRealModeImage_OnReset()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            // Phase C-4 (2026-05-18) — Cpu8086.Reset() now primes the
            // segment-descriptor shadows via SegmentLoader.Load. In real
            // mode (PE=0) every shadow gets the synthetic real-mode
            // descriptor: Base = selector << 4, Limit = 0xFFFF,
            // Access = 0x93 (Present, DPL=0, S=1, Data/RW/Accessed).
            // Reset selectors are CS=0xFFFF, all others = 0.
            Assert.That(s.CsBase, Is.EqualTo(0xFFFF0u));
            Assert.That(s.CsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.CsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.DsBase, Is.EqualTo(0u));
            Assert.That(s.DsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.DsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.EsBase, Is.EqualTo(0u));
            Assert.That(s.EsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.EsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.SsBase, Is.EqualTo(0u));
            Assert.That(s.SsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.SsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.FsBase, Is.EqualTo(0u));
            Assert.That(s.FsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.FsAccess, Is.EqualTo((ushort)0x93));

            Assert.That(s.GsBase, Is.EqualTo(0u));
            Assert.That(s.GsLimit, Is.EqualTo(0xFFFFu));
            Assert.That(s.GsAccess, Is.EqualTo((ushort)0x93));
        }

        // ─── Independence — write each field, prove no collision ────────
        //
        // Explicit-layout structs let you silently overlap fields. These
        // tests prove every new Phase C field lives at its own bytes by
        // poisoning the struct with non-zero values and reading every
        // other field back as unchanged. If any FieldOffset above
        // accidentally collides with an existing GPR / segment / flag /
        // reference field, one of these asserts will trip.

        [Test]
        public void ControlRegisters_DoNotAlias_GprsOrSegments()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            s.EAX = 0x11111111u;
            s.EBX = 0x22222222u;
            s.ECX = 0x33333333u;
            s.EDX = 0x44444444u;
            s.ESI = 0x55555555u;
            s.EDI = 0x66666666u;
            s.EBP = 0x77777777u;
            s.ESP = 0x88888888u;
            s.EIP = 0x99999999u;
            s.CS = 0xAAAA;
            s.DS = 0xBBBB;
            s.ES = 0xCCCC;
            s.SS = 0xDDDD;
            s.FS = 0xEEEE;
            s.GS = 0xFFFF;

            s.CR0 = 0xDEADBEEFu;
            s.CR2 = 0xCAFEBABEu;
            s.CR3 = 0xFEEDFACEu;
            s.CR4 = 0xBAADF00Du;
            s.GdtrBase = 0x12345678u;
            s.GdtrLimit = 0x9ABC;
            s.IdtrBase = 0xABCDEF01u;
            s.IdtrLimit = 0x2345;
            s.DR6 = 0xFFFF0FF0u;
            s.DR7 = 0x00000400u;
            s.CsBase = 0x10000000u;
            s.GsAccess = 0x9A;

            // GPRs / segments survived intact
            Assert.That(s.EAX, Is.EqualTo(0x11111111u));
            Assert.That(s.EBX, Is.EqualTo(0x22222222u));
            Assert.That(s.ECX, Is.EqualTo(0x33333333u));
            Assert.That(s.EDX, Is.EqualTo(0x44444444u));
            Assert.That(s.ESI, Is.EqualTo(0x55555555u));
            Assert.That(s.EDI, Is.EqualTo(0x66666666u));
            Assert.That(s.EBP, Is.EqualTo(0x77777777u));
            Assert.That(s.ESP, Is.EqualTo(0x88888888u));
            Assert.That(s.EIP, Is.EqualTo(0x99999999u));
            Assert.That(s.CS, Is.EqualTo((ushort)0xAAAA));
            Assert.That(s.DS, Is.EqualTo((ushort)0xBBBB));
            Assert.That(s.ES, Is.EqualTo((ushort)0xCCCC));
            Assert.That(s.SS, Is.EqualTo((ushort)0xDDDD));
            Assert.That(s.FS, Is.EqualTo((ushort)0xEEEE));
            Assert.That(s.GS, Is.EqualTo((ushort)0xFFFF));

            // And the Phase C writes round-tripped
            Assert.That(s.CR0, Is.EqualTo(0xDEADBEEFu));
            Assert.That(s.CR2, Is.EqualTo(0xCAFEBABEu));
            Assert.That(s.CR3, Is.EqualTo(0xFEEDFACEu));
            Assert.That(s.CR4, Is.EqualTo(0xBAADF00Du));
            Assert.That(s.GdtrBase, Is.EqualTo(0x12345678u));
            Assert.That(s.GdtrLimit, Is.EqualTo((ushort)0x9ABC));
            Assert.That(s.IdtrBase, Is.EqualTo(0xABCDEF01u));
            Assert.That(s.IdtrLimit, Is.EqualTo((ushort)0x2345));
            Assert.That(s.DR6, Is.EqualTo(0xFFFF0FF0u));
            Assert.That(s.DR7, Is.EqualTo(0x00000400u));
            Assert.That(s.CsBase, Is.EqualTo(0x10000000u));
            Assert.That(s.GsAccess, Is.EqualTo((ushort)0x9A));
        }

        [Test]
        public void NewFields_DoNotAlias_TranslatorOrBus()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Reset();
            ref var s = ref cpu.Registers.State;

            var translatorBefore = s.Translator;
            var busBefore = s.Bus;
            var physBefore = s.PhysicalBus;

            // Fill every new value field to 0xFF — if a reference field
            // happens to overlap, the runtime will tear it.
            s.CR0 = 0xFFFFFFFFu; s.CR2 = 0xFFFFFFFFu; s.CR3 = 0xFFFFFFFFu; s.CR4 = 0xFFFFFFFFu;
            s.GdtrBase = 0xFFFFFFFFu; s.GdtrLimit = 0xFFFF;
            s.IdtrBase = 0xFFFFFFFFu; s.IdtrLimit = 0xFFFF;
            s.LdtrSelector = 0xFFFF; s.LdtrBase = 0xFFFFFFFFu; s.LdtrLimit = 0xFFFFFFFFu; s.LdtrAccess = 0xFFFF;
            s.TrSelector = 0xFFFF; s.TrBase = 0xFFFFFFFFu; s.TrLimit = 0xFFFFFFFFu; s.TrAccess = 0xFFFF;
            s.DR0 = 0xFFFFFFFFu; s.DR1 = 0xFFFFFFFFu; s.DR2 = 0xFFFFFFFFu; s.DR3 = 0xFFFFFFFFu;
            s.DR4 = 0xFFFFFFFFu; s.DR5 = 0xFFFFFFFFu; s.DR6 = 0xFFFFFFFFu; s.DR7 = 0xFFFFFFFFu;
            s.CsBase = 0xFFFFFFFFu; s.CsLimit = 0xFFFFFFFFu; s.CsAccess = 0xFFFF;
            s.DsBase = 0xFFFFFFFFu; s.DsLimit = 0xFFFFFFFFu; s.DsAccess = 0xFFFF;
            s.EsBase = 0xFFFFFFFFu; s.EsLimit = 0xFFFFFFFFu; s.EsAccess = 0xFFFF;
            s.SsBase = 0xFFFFFFFFu; s.SsLimit = 0xFFFFFFFFu; s.SsAccess = 0xFFFF;
            s.FsBase = 0xFFFFFFFFu; s.FsLimit = 0xFFFFFFFFu; s.FsAccess = 0xFFFF;
            s.GsBase = 0xFFFFFFFFu; s.GsLimit = 0xFFFFFFFFu; s.GsAccess = 0xFFFF;

            Assert.That(s.Translator, Is.SameAs(translatorBefore), "Translator reference torn by Phase C field write");
            Assert.That(s.Bus, Is.SameAs(busBefore), "Bus reference torn by Phase C field write");
            Assert.That(s.PhysicalBus, Is.SameAs(physBefore), "PhysicalBus reference torn by Phase C field write");
        }
    }
}
