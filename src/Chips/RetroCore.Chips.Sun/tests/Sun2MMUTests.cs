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
    /// Verifies the Sun-2 MMU as an <see cref="IAddressTranslator"/> plug-in.
    /// Complements <see cref="Sun3MMUTests"/> — covers the same interface
    /// contract but on a different architecture (24-bit VA, 2 KB pages, 6-bit
    /// RWX/RWX protection, separate user / system context registers).
    /// </summary>
    [TestFixture]
    public class Sun2MMUTests
    {
        private const int FcUserData = 1;
        private const int FcUserProgram = 2;
        private const int FcControlSpace = 3;
        private const int FcSupervisorData = 5;
        private const int FcSupervisorProgram = 6;

        // Sun-2 PTE bits (kept local to avoid coupling the test to enum ordinals).
        private const uint PteValid = 1u << 31;
        private const uint PteSR = 1u << 30;
        private const uint PteSW = 1u << 29;
        private const uint PteSX = 1u << 28;
        private const uint PteUR = 1u << 27;
        private const uint PteUW = 1u << 26;
        private const uint PteUX = 1u << 25;
        private const uint PteAcc = 1u << 21;
        private const uint PteMod = 1u << 20;

        /// <summary>
        /// Build a PTE for unit tests. The page frame is the upper 12 bits
        /// (PA shifted right by 11). Permission bits default to "all permitted" so
        /// permission-specific tests can opt out individually.
        /// </summary>
        private static uint MakePte(
            uint pageFrame,
            Sun2MemorySpace space = Sun2MemorySpace.OBMEM,
            bool valid = true,
            bool sr = true, bool sw = true, bool sx = true,
            bool ur = true, bool uw = true, bool ux = true)
        {
            uint pte = pageFrame & 0xFFFu;
            pte |= (uint)space << 22;
            if (valid) pte |= PteValid;
            if (sr) pte |= PteSR;
            if (sw) pte |= PteSW;
            if (sx) pte |= PteSX;
            if (ur) pte |= PteUR;
            if (uw) pte |= PteUW;
            if (ux) pte |= PteUX;
            return pte;
        }

        /// <summary>Program a single-VA mapping. Uses USER context register per Sun-2 SEGMAP-write hardware behaviour.</summary>
        private static void Map(Sun2MMU mmu, byte pmeg, uint va, uint pte)
        {
            mmu.WriteSegmap(va, pmeg);
            mmu.WritePte(va, pte);
        }

        // ── Construction / reset ─────────────────────────────────────────

        [Test]
        public void NewlyConstructed_AnyTranslate_FaultsAsPageFault()
        {
            Sun2MMU mmu = new Sun2MMU();
            bool ok = mmu.Translate(0x1000, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void Reset_ClearsPreviouslyValidMapping()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0x10000, pte: MakePte(0x100));
            Assert.That(mmu.Translate(0x10000, AccessKind.Read, FcUserData, out _, out _, out _), Is.True);

            mmu.Reset();

            bool ok = mmu.Translate(0x10000, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void ContextRegisters_MaskedToThreeBits()
        {
            Sun2MMU mmu = new Sun2MMU();
            mmu.ContextUser = 0xFF;
            mmu.ContextSystem = 0xAA;
            Assert.That(mmu.ContextUser, Is.EqualTo((byte)0x07));
            Assert.That(mmu.ContextSystem, Is.EqualTo((byte)0x02));
        }

        // ── FC=3 control-space passthrough ───────────────────────────────

        [Test]
        public void Fc3_BypassesTranslation()
        {
            Sun2MMU mmu = new Sun2MMU();
            bool ok = mmu.Translate(0x123456, AccessKind.Read, FcControlSpace,
                out uint pa, out _, out TranslationFault fault);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x123456u));
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        // ── Basic translation ───────────────────────────────────────────

        [Test]
        public void TranslateOnePage_OBMEM_ProducesExpectedPa()
        {
            Sun2MMU mmu = new Sun2MMU();
            // VA 0x12345 -> page offset 0x345 (low 11 bits), page index from VA[14:11] = 0x2,
            // segindex from VA[23:15] = 0x2. With pageFrame 0xABC -> PA = (0xABC << 11) | 0x345 = 0x55E345.
            Map(mmu, pmeg: 1, va: 0x12345, pte: MakePte(0xABC));

            bool ok = mmu.Translate(0x12345, AccessKind.Read, FcUserData,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x55E345u));
            Assert.That(space, Is.EqualTo((int)Sun2MemorySpace.OBMEM));
        }

        [Test]
        public void TranslateOnePage_OBIO_SpaceIsReturned()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 2, va: 0x080000, pte: MakePte(0x400, Sun2MemorySpace.OBIO));

            mmu.ContextSystem = 0; // make sure system ctx matches user ctx so the write lands in the same place
            bool ok = mmu.Translate(0x080000, AccessKind.Read, FcSupervisorData,
                out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun2MemorySpace.OBIO));
            Assert.That(pa, Is.EqualTo(0x200000u));
        }

        [Test]
        public void TranslateOnePage_MBMEM_SpaceIsReturned()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 3, va: 0x040000, pte: MakePte(0x200, Sun2MemorySpace.MBMEM));

            bool ok = mmu.Translate(0x040000, AccessKind.Read, FcUserData,
                out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun2MemorySpace.MBMEM));
            Assert.That(pa, Is.EqualTo(0x100000u));
        }

        [Test]
        public void TranslateOnePage_MBIO_SpaceIsReturned()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 4, va: 0x020000, pte: MakePte(0x100, Sun2MemorySpace.MBIO));

            bool ok = mmu.Translate(0x020000, AccessKind.Read, FcUserData,
                out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun2MemorySpace.MBIO));
            Assert.That(pa, Is.EqualTo(0x080000u));
        }

        [Test]
        public void Translate_PageOffsetPreserved_AcrossThePage()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 0, va: 0x000000, pte: MakePte(0x100));

            for (uint off = 0; off < 0x800u; off += 0x4F)   // odd stride scans the 2 KB page
            {
                bool ok = mmu.Translate(off, AccessKind.Read, FcUserData,
                    out uint pa, out _, out TranslationFault f);
                Assert.That(ok, Is.True);
                Assert.That(f, Is.EqualTo(TranslationFault.None));
                Assert.That(pa, Is.EqualTo(0x080000u | off),
                    $"page-offset preservation failed at VA 0x{off:X8}");
            }
        }

        // ── 6-bit RWX/RWX permission matrix ──────────────────────────────

        [Test]
        public void UserRead_BlockedWhen_UserReadBitCleared()
        {
            Sun2MMU mmu = new Sun2MMU();
            // user-write-only page (no read for user)
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, ur: false));

            bool ok = mmu.Translate(0, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void UserWrite_OnReadOnlyPage_IsWriteToReadOnly()
        {
            Sun2MMU mmu = new Sun2MMU();
            // user-readable but not writable
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, uw: false));

            bool ok = mmu.Translate(0, AccessKind.Write, FcUserData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly),
                "user write to user-readable-only page must produce WriteToReadOnly");
        }

        [Test]
        public void UserExec_BlockedWhen_UserExecBitCleared()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, ux: false));

            bool ok = mmu.Translate(0, AccessKind.InstructionFetch, FcUserProgram,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void User_AccessToSupervisorOnlyPage_IsSupervisorViolation()
        {
            Sun2MMU mmu = new Sun2MMU();
            // System-only (all user bits cleared, supervisor bits set)
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, ur: false, uw: false, ux: false));

            bool ok = mmu.Translate(0, AccessKind.Read, FcUserData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.SupervisorViolation),
                "page with NO user bits and accessed from user mode must produce SupervisorViolation");
        }

        [Test]
        public void SupervisorWrite_OnSReadOnlyPage_IsWriteToReadOnly()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, sw: false));

            bool ok = mmu.Translate(0, AccessKind.Write, FcSupervisorData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void SupervisorRead_OnUserOnlyPage_FailsAsProtectionError()
        {
            Sun2MMU mmu = new Sun2MMU();
            // User-only — no supervisor bits
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, sr: false, sw: false, sx: false));

            bool ok = mmu.Translate(0, AccessKind.Read, FcSupervisorData,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        [Test]
        public void SupervisorExec_OnSReadOnlyPage_FailsAsProtectionError()
        {
            // page that allows S read but not S exec
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100, sx: false));

            bool ok = mmu.Translate(0, AccessKind.InstructionFetch, FcSupervisorProgram,
                out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.ProtectionError));
        }

        // ── Two-context-register semantics ───────────────────────────────

        [Test]
        public void UserAndSupervisor_UseDifferentContextRegisters()
        {
            Sun2MMU mmu = new Sun2MMU();

            // Programme user context 0 with one mapping…
            mmu.ContextUser = 0;
            Map(mmu, pmeg: 1, va: 0x10000, pte: MakePte(0x100));   // user ctx 0 -> PA 0x080000

            // …and user context 5 with a different mapping (segmap writes use user ctx).
            mmu.ContextUser = 5;
            Map(mmu, pmeg: 2, va: 0x10000, pte: MakePte(0x500));   // user ctx 5 -> PA 0x280000

            // Now distinct contexts: user accesses ctx 0, supervisor accesses ctx 5.
            mmu.ContextUser = 0;
            mmu.ContextSystem = 5;

            mmu.Translate(0x10000, AccessKind.Read, FcUserData, out uint paUser, out _, out _);
            mmu.Translate(0x10000, AccessKind.Read, FcSupervisorData, out uint paSup, out _, out _);

            Assert.That(paUser, Is.EqualTo(0x080000u),
                "user access must read via contextUser");
            Assert.That(paSup, Is.EqualTo(0x280000u),
                "supervisor access must read via contextSystem (this is the Sun-2-specific behaviour)");
        }

        [Test]
        public void TranslateAtContext_OverrideReadsRequestedContext()
        {
            Sun2MMU mmu = new Sun2MMU();

            mmu.ContextUser = 0;
            Map(mmu, pmeg: 1, va: 0x10000, pte: MakePte(0x100));
            mmu.ContextUser = 3;
            Map(mmu, pmeg: 2, va: 0x10000, pte: MakePte(0x300));

            mmu.ContextUser = 0;   // current

            bool ok = mmu.TranslateAtContext(0x10000, AccessKind.Read, FcUserData,
                contextOverride: 3, out uint pa, out _, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x180000u),
                "context override should read ctx 3's mapping (page frame 0x300 -> PA 0x180000)");
        }

        // ── Ref / Mod bit updates ────────────────────────────────────────

        [Test]
        public void Read_SetsAccessedBit_NotModified()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100));

            mmu.Translate(0, AccessKind.Read, FcUserData, out _, out _, out _);

            uint pte = mmu.ReadPte(0);
            Assert.That(pte & PteAcc, Is.Not.Zero);
            Assert.That(pte & PteMod, Is.Zero);
        }

        [Test]
        public void Write_SetsAccessedAndModifiedBits()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100));

            mmu.Translate(0, AccessKind.Write, FcUserData, out _, out _, out _);

            uint pte = mmu.ReadPte(0);
            Assert.That(pte & PteAcc, Is.Not.Zero);
            Assert.That(pte & PteMod, Is.Not.Zero);
        }

        [Test]
        public void TestAddress_DoesNotMutateRefMod()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100));

            mmu.TestAddress(0, AccessKind.Write, FcUserData, out _, out _, out _);

            uint pte = mmu.ReadPte(0);
            Assert.That(pte & PteAcc, Is.Zero);
            Assert.That(pte & PteMod, Is.Zero);
        }

        [Test]
        public void TranslateAtContext_DoesNotMutateRefMod()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100));

            mmu.TranslateAtContext(0, AccessKind.Write, FcUserData,
                contextOverride: 0, out _, out _, out _);

            uint pte = mmu.ReadPte(0);
            Assert.That(pte & PteAcc, Is.Zero);
            Assert.That(pte & PteMod, Is.Zero);
        }

        // ── FC=3 chip-wrapper helpers ────────────────────────────────────

        [Test]
        public void Segmap_WriteRead_RoundTrips()
        {
            Sun2MMU mmu = new Sun2MMU();
            mmu.ContextUser = 4;
            mmu.WriteSegmap(0x080000, pmeg: 73);
            Assert.That(mmu.ReadSegmap(0x080000), Is.EqualTo((byte)73));
        }

        [Test]
        public void Pagemap_ByteWrites_AssembleInto32BitPte()
        {
            Sun2MMU mmu = new Sun2MMU();
            mmu.ContextUser = 0;
            mmu.WriteSegmap(0, pmeg: 1);

            // Bytes 0..3 → PTE bits 31..24, 23..16, 15..8, 7..0.
            mmu.WritePagemapByte(0, 0, 0xDE);
            mmu.WritePagemapByte(0, 1, 0xAD);
            mmu.WritePagemapByte(0, 2, 0xBE);
            mmu.WritePagemapByte(0, 3, 0xEF);

            Assert.That(mmu.ReadPagemapByte(0, 0), Is.EqualTo((byte)0xDE));
            Assert.That(mmu.ReadPagemapByte(0, 3), Is.EqualTo((byte)0xEF));
            Assert.That(mmu.ReadPte(0), Is.EqualTo(0xDEADBEEFu));
        }

        // ── Flush / diag ────────────────────────────────────────────────

        [Test]
        public void Flush_IsNoOp()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 1, va: 0, pte: MakePte(0x100));
            mmu.Flush(FlushScope.All, context: 0, virtualAddr: 0);

            bool ok = mmu.Translate(0, AccessKind.Read, FcUserData,
                out uint pa, out _, out _);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x080000u));
        }

        [Test]
        public void DumpMapping_RendersHumanReadableString()
        {
            Sun2MMU mmu = new Sun2MMU();
            Map(mmu, pmeg: 5, va: 0x010000, pte: MakePte(0x123, Sun2MemorySpace.OBMEM));

            string s = mmu.DumpMapping(0x010000, fc: FcUserData);

            Assert.That(s, Does.Contain("pmeg=0x05"));
            Assert.That(s, Does.Contain("PA=0x09"));
            Assert.That(s, Does.Contain("valid=True"));
        }
    }
}
