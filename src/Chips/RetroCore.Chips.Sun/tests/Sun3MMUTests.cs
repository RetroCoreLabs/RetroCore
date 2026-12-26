//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies the Sun-3 MMU as an <see cref="IAddressTranslator"/> plug-in.
    /// Exercises the translation algorithm end-to-end without a CPU: each test
    /// programs the segment / page maps via the public helpers, then calls
    /// <see cref="Sun3MMU.Translate"/> with a synthetic (va, FC) input and
    /// asserts the (pa, space, fault) tuple.
    /// </summary>
    [TestFixture]
    public class Sun3MMUTests
    {
        private const int FcUserData = 1;
        private const int FcUserProgram = 2;
        private const int FcControlSpace = 3;
        private const int FcSupervisorData = 5;
        private const int FcSupervisorProgram = 6;

        // PTE bit positions — keep in sync with Sun3PteBits enum.
        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;
        private const uint PteSystem = 1u << 29;
        private const uint PteRef = 1u << 25;
        private const uint PteMod = 1u << 24;

        /// <summary>
        /// Build a PTE for unit tests. The page frame is the upper bits of the
        /// physical page address (PA shifted right by 13).
        /// </summary>
        private static uint MakePte(
            uint pageFrame,
            Sun3MemorySpace space = Sun3MemorySpace.OBMEM,
            bool valid = true,
            bool writable = true,
            bool system = false)
        {
            uint pte = pageFrame & 0x0007_FFFFu;
            pte |= (uint)space << 26;
            if (valid) pte |= PteValid;
            if (writable) pte |= PteWrite;
            if (system) pte |= PteSystem;
            return pte;
        }

        /// <summary>Programme a 1-to-1 page mapping for a single VA — segmap entry chosen, PTE installed. Caller chooses the PMEG so tests can verify segmap indirection.</summary>
        private static void Map(Sun3MMU mmu, byte pmeg, uint va, uint pte)
        {
            mmu.WriteSegmap(va, pmeg);
            mmu.WritePte(va, pte);
        }

        // ── Construction / reset ─────────────────────────────────────────

        [Test]
        public void NewlyConstructed_AnyTranslate_FaultsAsPageFault()
        {
            Sun3MMU mmu = new Sun3MMU();
            bool ok = mmu.Translate(0x1000, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False, "unprogrammed MMU must fault");
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void Reset_ClearsPreviouslyValidPte()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x10000, pte: MakePte(0x100));
            // sanity: now valid
            Assert.That(mmu.Translate(0x10000, AccessKind.Read, FcUserData, out _, out _, out _), Is.True);

            mmu.Reset();

            bool ok = mmu.Translate(0x10000, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault),
                "Reset must restore the 'unprogrammed' state — translation must fault");
        }

        [Test]
        public void ContextRegister_MaskedToThreeBits()
        {
            Sun3MMU mmu = new Sun3MMU();
            mmu.Context = 0xFF;
            Assert.That(mmu.Context, Is.EqualTo((byte)0x07));
        }

        // ── FC=3 control-space passthrough ───────────────────────────────

        [Test]
        public void Fc3_BypassesTranslation()
        {
            Sun3MMU mmu = new Sun3MMU();
            // Even without any PTE installed, FC=3 access returns the input VA.
            bool ok = mmu.Translate(0xDEAD_BEEF, AccessKind.Read, FcControlSpace,
                out uint pa, out int _, out TranslationFault fault);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0xDEAD_BEEFu));
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        // ── Basic translation (single page) ──────────────────────────────

        [Test]
        public void TranslateOnePage_OBMEM_ProducesExpectedPa()
        {
            Sun3MMU mmu = new Sun3MMU();
            // VA 0x0001_2345 → page offset 0x0345; want PA 0x00FE_0345 → page frame 0x07F0.
            Map(mmu, pmeg: 1, va: 0x0001_2345, pte: MakePte(pageFrame: 0x07F0));

            bool ok = mmu.Translate(0x0001_2345, AccessKind.Read, FcUserData,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x00FE_0345u));
            Assert.That(space, Is.EqualTo((int)Sun3MemorySpace.OBMEM));
        }

        [Test]
        public void TranslateOnePage_OBIO_SpaceIsReturned()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 2, va: 0x0080_0000, pte: MakePte(0x0400, Sun3MemorySpace.OBIO));

            bool ok = mmu.Translate(0x0080_0000, AccessKind.Read, FcSupervisorData,
                out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0080_0000u));
            Assert.That(space, Is.EqualTo((int)Sun3MemorySpace.OBIO));
        }

        [Test]
        public void TranslateOnePage_VME_D32_SpaceIsReturned()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 3, va: 0x0040_0000, pte: MakePte(0x0200, Sun3MemorySpace.VME_D32));

            bool ok = mmu.Translate(0x0040_0000, AccessKind.Read, FcSupervisorData,
                out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0040_0000u));
            Assert.That(space, Is.EqualTo((int)Sun3MemorySpace.VME_D32));
        }

        [Test]
        public void Translate_PageOffsetPreserved_AcrossThePage()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 0, va: 0x0000_0000, pte: MakePte(0x0100));

            for (uint off = 0; off < 0x2000u; off += 0x371)   // odd stride, scans the 8 KB page
            {
                bool ok = mmu.Translate(off, AccessKind.Read, FcUserData,
                    out uint pa, out _, out TranslationFault f);
                Assert.That(ok, Is.True);
                Assert.That(f, Is.EqualTo(TranslationFault.None));
                Assert.That(pa, Is.EqualTo(0x0020_0000u | off),
                    $"page-offset preservation failed at VA 0x{off:X8}");
            }
        }

        // ── Permission semantics (Sun-3 SYSTEM × WRITE matrix) ───────────

        [Test]
        public void User_AccessToSystemPage_IsSupervisorViolation()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000,
                pte: MakePte(0x0100, Sun3MemorySpace.OBMEM, valid: true, writable: true, system: true));

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.SupervisorViolation));
        }

        [Test]
        public void User_WriteToReadOnlyPage_IsWriteToReadOnly()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000,
                pte: MakePte(0x0100, Sun3MemorySpace.OBMEM, valid: true, writable: false, system: false));

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Write, FcUserData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void User_ReadOfReadOnlyPage_Succeeds()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000,
                pte: MakePte(0x0100, Sun3MemorySpace.OBMEM, valid: true, writable: false, system: false));

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Read, FcUserData,
                out _, out _, out _);

            Assert.That(ok, Is.True);
        }

        [Test]
        public void Supervisor_WriteToReadOnlyPage_IsWriteToReadOnly()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000,
                pte: MakePte(0x0100, Sun3MemorySpace.OBMEM, valid: true, writable: false, system: true));

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Write, FcSupervisorData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void Supervisor_ReadOfSystemPage_Succeeds()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000,
                pte: MakePte(0x0100, Sun3MemorySpace.OBMEM, valid: true, writable: true, system: true));

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Read, FcSupervisorData,
                out _, out _, out _);

            Assert.That(ok, Is.True);
        }

        // ── Ref / Mod bit updates ────────────────────────────────────────

        [Test]
        public void Read_SetsRefBit()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0100));

            Assert.That((mmu.ReadPte(0x0000_0000) & PteRef), Is.EqualTo(0u), "pre-condition: ref bit clear");

            mmu.Translate(0x0000_0000, AccessKind.Read, FcUserData, out _, out _, out _);

            Assert.That((mmu.ReadPte(0x0000_0000) & PteRef), Is.Not.Zero);
            Assert.That((mmu.ReadPte(0x0000_0000) & PteMod), Is.Zero,
                "read-only access must NOT set the modified bit");
        }

        [Test]
        public void Write_SetsRefAndModBits()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0100));

            mmu.Translate(0x0000_0000, AccessKind.Write, FcUserData, out _, out _, out _);

            uint pte = mmu.ReadPte(0x0000_0000);
            Assert.That(pte & PteRef, Is.Not.Zero);
            Assert.That(pte & PteMod, Is.Not.Zero);
        }

        [Test]
        public void TestAddress_DoesNotMutateRefMod()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0100));

            mmu.TestAddress(0x0000_0000, AccessKind.Write, FcUserData, out _, out _, out _);

            uint pte = mmu.ReadPte(0x0000_0000);
            Assert.That(pte & PteRef, Is.Zero, "TestAddress is dry-run — MUST NOT set ref bit");
            Assert.That(pte & PteMod, Is.Zero, "TestAddress is dry-run — MUST NOT set mod bit");
        }

        [Test]
        public void TranslateAtContext_DoesNotMutateRefMod()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0100));

            mmu.TranslateAtContext(0x0000_0000, AccessKind.Write, FcUserData,
                contextOverride: 0, out _, out _, out _);

            uint pte = mmu.ReadPte(0x0000_0000);
            Assert.That(pte & PteRef, Is.Zero, "TranslateAtContext is debugger-side — MUST NOT set ref bit");
            Assert.That(pte & PteMod, Is.Zero, "TranslateAtContext is debugger-side — MUST NOT set mod bit");
        }

        // ── Context isolation ────────────────────────────────────────────

        [Test]
        public void SameVa_InDifferentContext_TranslatesDifferently()
        {
            Sun3MMU mmu = new Sun3MMU();

            mmu.Context = 0;
            Map(mmu, pmeg: 1, va: 0x0001_0000, pte: MakePte(0x0100));   // ctx 0 → PA 0x0020_0000
            mmu.Context = 1;
            Map(mmu, pmeg: 2, va: 0x0001_0000, pte: MakePte(0x0200));   // ctx 1 → PA 0x0040_0000

            mmu.Context = 0;
            mmu.Translate(0x0001_0000, AccessKind.Read, FcUserData, out uint pa0, out _, out _);

            mmu.Context = 1;
            mmu.Translate(0x0001_0000, AccessKind.Read, FcUserData, out uint pa1, out _, out _);

            Assert.That(pa0, Is.EqualTo(0x0020_0000u));
            Assert.That(pa1, Is.EqualTo(0x0040_0000u));
        }

        [Test]
        public void TranslateAtContext_OverrideReadsRequestedContext()
        {
            Sun3MMU mmu = new Sun3MMU();

            mmu.Context = 0;
            Map(mmu, pmeg: 1, va: 0x0001_0000, pte: MakePte(0x0100));
            mmu.Context = 5;
            Map(mmu, pmeg: 2, va: 0x0001_0000, pte: MakePte(0x0500));

            mmu.Context = 0; // current context

            // Read mapping AT context 5, even though current context is 0.
            bool ok = mmu.TranslateAtContext(0x0001_0000, AccessKind.Read, FcUserData,
                contextOverride: 5, out uint pa, out _, out _);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x00A0_0000u),
                "context-override must read ctx 5's mapping, not ctx 0's");
        }

        // ── Segmap roundtrip ─────────────────────────────────────────────

        [Test]
        public void Segmap_WriteRead_RoundTrips()
        {
            Sun3MMU mmu = new Sun3MMU();
            mmu.Context = 3;
            mmu.WriteSegmap(0x0020_0000, pmeg: 42);
            Assert.That(mmu.ReadSegmap(0x0020_0000), Is.EqualTo((byte)42));
        }

        // ── Pagemap byte-addressed roundtrip ─────────────────────────────

        [Test]
        public void Pagemap_ByteWrites_AssembleInto32BitPte()
        {
            Sun3MMU mmu = new Sun3MMU();
            mmu.Context = 0;
            mmu.WriteSegmap(0x0000_0000, pmeg: 1);

            // Address 0x10000000 is the PGMAP region (reg = 0x1); low bits select
            // byte within the 32-bit PTE. Write 0xCA, 0xFE, 0xBA, 0xBE → 0xCAFEBABE.
            mmu.WritePagemapByte(0x10000000, 0xCA);
            mmu.WritePagemapByte(0x10000001, 0xFE);
            mmu.WritePagemapByte(0x10000002, 0xBA);
            mmu.WritePagemapByte(0x10000003, 0xBE);

            Assert.That(mmu.ReadPagemapByte(0x10000000), Is.EqualTo((byte)0xCA));
            Assert.That(mmu.ReadPagemapByte(0x10000001), Is.EqualTo((byte)0xFE));
            Assert.That(mmu.ReadPagemapByte(0x10000002), Is.EqualTo((byte)0xBA));
            Assert.That(mmu.ReadPagemapByte(0x10000003), Is.EqualTo((byte)0xBE));

            // Full PTE accessor should agree.
            Assert.That(mmu.ReadPte(0x0000_0000), Is.EqualTo(0xCAFEBABEu));
        }

        // ── Flush — no software TLB yet, so all scopes are no-ops ────────

        [Test]
        public void Flush_DoesNotInvalidateState()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0100));
            mmu.Flush(FlushScope.All, context: 0, virtualAddr: 0);

            bool ok = mmu.Translate(0x0000_0000, AccessKind.Read, FcUserData,
                out uint pa, out _, out _);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0020_0000u),
                "Flush is a no-op until a software TLB is added; mapping must remain valid");
        }

        // ── Diagnostic helpers smoke test ────────────────────────────────

        [Test]
        public void DumpMapping_RendersHumanReadableString()
        {
            Sun3MMU mmu = new Sun3MMU();
            Map(mmu, pmeg: 5, va: 0x0001_0000, pte: MakePte(0x0123, Sun3MemorySpace.OBMEM));

            string s = mmu.DumpMapping(0x0001_0000);

            Assert.That(s, Does.Contain("pmeg=0x05"));
            Assert.That(s, Does.Contain("PA=0x0024"));
            Assert.That(s, Does.Contain("valid=True"));
        }
    }
}
