//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies the Sun-4c MMU as an <see cref="IAddressTranslator"/> plug-in.
    /// Exercises the translation algorithm end-to-end without a CPU: each test
    /// programs the segment / page maps via the public helpers, then calls
    /// <see cref="Sun4cMMU.Translate"/> with a synthetic (va, ASI) input and
    /// asserts the (pa, space, fault) tuple.
    /// </summary>
    [TestFixture]
    public class Sun4cMMUTests
    {
        // SPARC ASI side-channel values. Mirror the constants inside Sun4cMMU.
        private const int AsiControl = 0x02;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;

        // PTE bit positions — keep in sync with Sun4cPteBits enum.
        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;
        private const uint PteSystem = 1u << 29;

        private const int PageSizeLog2 = 12;
        private const uint PgframeMask = 0xFFFFu;

        private static uint MakePte(
            uint pageFrame,
            Sun4cMemorySpace space = Sun4cMemorySpace.OBMEM,
            bool valid = true,
            bool writable = true,
            bool system = false)
        {
            uint pte = pageFrame & PgframeMask;
            pte |= (uint)space << 26;
            if (valid) pte |= PteValid;
            if (writable) pte |= PteWrite;
            if (system) pte |= PteSystem;
            return pte;
        }

        /// <summary>Programme a 1-to-1 page mapping for a single VA — segmap entry chosen, PTE installed.</summary>
        private static void Map(Sun4cMMU mmu, byte pmeg, uint va, uint pte)
        {
            mmu.WriteSegmap(va, pmeg);
            mmu.WritePte(va, pte);
        }

        // ── Construction / reset ─────────────────────────────────────────

        [Test]
        public void Construct_DefaultIsSS2_16Contexts_256Pmegs()
        {
            // The SS2 has 16 contexts and 256 PMEGs (spec section 3 per-model table; not in
            // the Sun documents we have).
            Sun4cMMU mmu = new Sun4cMMU();
            Assert.That(mmu.ContextCount, Is.EqualTo(16));
            Assert.That(mmu.PmegCount, Is.EqualTo(256));
        }

        [Test]
        public void Construct_SS1Profile_8Contexts_128Pmegs()
        {
            // SS1 Programmer's Model (S4 Chip Set 960-1043-03, PDF p29): 8 contexts, 128 PMEGs.
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128);
            Assert.That(mmu.ContextCount, Is.EqualTo(8));
            Assert.That(mmu.PmegCount, Is.EqualTo(128));
        }

        [Test]
        public void NewlyConstructed_AnyTranslate_FaultsAsPageFault()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            bool ok = mmu.Translate(0x1000, AccessKind.Read, AsiSupervisorData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False, "unprogrammed MMU must fault");
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void Reset_ClearsPreviouslyValidPte()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 1, va: 0x10000, pte: MakePte(0x100));
            Assert.That(mmu.Translate(0x10000, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.True);

            mmu.Reset();

            bool ok = mmu.Translate(0x10000, AccessKind.Read, AsiSupervisorData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault),
                "Reset must restore the 'unprogrammed' state");
        }

        [Test]
        public void ContextRegister_WrapsModContextCount()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 16, pmegs: 128);
            mmu.Context = 0xFF;
            Assert.That(mmu.Context, Is.EqualTo((byte)(0xFF % 16)));
        }

        // ── Control-space ASI passthrough ────────────────────────────────

        [Test]
        public void Asi02_ControlSpace_IsNotTranslated_Throws()
        {
            // Only ASIs 0x08-0x0B are mapped (S4 Chip Set PDF p10). Control space is decoded
            // by the machine, so an MMU asked to translate ASI 2 is a wiring defect.
            Sun4cMMU mmu = new Sun4cMMU();
            Assert.Throws<InvalidOperationException>(() =>
                mmu.Translate(0xDEAD_BEEF, AccessKind.Read, AsiControl, out _, out _, out _));
        }

        // ── Basic translation ────────────────────────────────────────────

        [Test]
        public void TranslateOnePage_OBMEM_ProducesExpectedPa()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            // VA 0x0001_2345 → page offset 0x345; want PA 0x0010_0345 → page frame 0x0100.
            Map(mmu, pmeg: 1, va: 0x0001_2345, pte: MakePte(pageFrame: 0x0100));

            bool ok = mmu.Translate(0x0001_2345, AccessKind.Read, AsiSupervisorData,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.OBMEM));
            Assert.That(pa, Is.EqualTo((0x0100u << PageSizeLog2) | 0x345u));
        }

        [Test]
        public void TranslateOnePage_OBIO_AppliesFRangeFixup()
        {
            // OBIO pages land in the 0xF000_0000 range — the MMU folds the
            // top nibble in, matching the legacy MachineSun4Memory.MmuTranslate
            // behaviour. Without that, OBIO PA = page frame << 12 would
            // collide with low-memory RAM addresses.
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 2, va: 0x0040_0123, pte: MakePte(pageFrame: 0x6000, space: Sun4cMemorySpace.OBIO));

            bool ok = mmu.Translate(0x0040_0123, AccessKind.Read, AsiSupervisorData,
                out uint pa, out int space, out TranslationFault _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.OBIO));
            Assert.That(pa, Is.EqualTo(0xF600_0123u),
                "OBIO PTEs must produce PAs in the 0xF000_0000 OBIO range.");
        }

        // ── Protection ───────────────────────────────────────────────────

        [Test]
        public void UserAccess_ToSystemPage_Faults_SupervisorViolation()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 3, va: 0x0008_0000, pte: MakePte(0x0080, system: true));

            bool ok = mmu.Translate(0x0008_0000, AccessKind.Read, AsiUserData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.SupervisorViolation));
        }

        [Test]
        public void SupervisorAccess_ToSystemPage_Succeeds()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 3, va: 0x0008_0000, pte: MakePte(0x0080, system: true));

            bool ok = mmu.Translate(0x0008_0000, AccessKind.Read, AsiSupervisorData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void Write_ToReadOnlyPage_Faults_WriteToReadOnly()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 4, va: 0x000C_0000, pte: MakePte(0x00C0, writable: false));

            bool ok = mmu.Translate(0x000C_0000, AccessKind.Write, AsiSupervisorData,
                out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void Read_ToReadOnlyPage_Succeeds()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 4, va: 0x000C_0000, pte: MakePte(0x00C0, writable: false));

            bool ok = mmu.Translate(0x000C_0000, AccessKind.Read, AsiSupervisorData,
                out _, out _, out _);
            Assert.That(ok, Is.True);
        }

        // ── REF / MOD bookkeeping ────────────────────────────────────────

        [Test]
        public void Translate_Read_SetsRefBit_NotModBit()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 5, va: 0x0014_0000, pte: MakePte(0x0140));

            mmu.Translate(0x0014_0000, AccessKind.Read, AsiSupervisorData, out _, out _, out _);

            uint pteAfter = mmu.ReadPte(0x0014_0000);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Ref) != 0, Is.True, "REF must be set");
            Assert.That((pteAfter & (uint)Sun4cPteBits.Mod) == 0, Is.True, "MOD must NOT be set on read");
        }

        [Test]
        public void Translate_Write_SetsBothRefAndMod()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 5, va: 0x0014_0000, pte: MakePte(0x0140));

            mmu.Translate(0x0014_0000, AccessKind.Write, AsiSupervisorData, out _, out _, out _);

            uint pteAfter = mmu.ReadPte(0x0014_0000);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Ref) != 0, Is.True);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Mod) != 0, Is.True);
        }

        [Test]
        public void TestAddress_DoesNotSetRefOrMod()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 6, va: 0x0018_0000, pte: MakePte(0x0180));

            mmu.TestAddress(0x0018_0000, AccessKind.Write, AsiSupervisorData, out _, out _, out _);

            uint pteAfter = mmu.ReadPte(0x0018_0000);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Ref) == 0, Is.True, "TestAddress must be side-effect-free");
            Assert.That((pteAfter & (uint)Sun4cPteBits.Mod) == 0, Is.True);
        }

        [Test]
        public void TranslateAtContext_DoesNotSetRefOrMod()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 7, va: 0x001C_0000, pte: MakePte(0x01C0));

            mmu.TranslateAtContext(0x001C_0000, AccessKind.Write, AsiSupervisorData, contextOverride: 0,
                out _, out _, out _);

            uint pteAfter = mmu.ReadPte(0x001C_0000);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Ref) == 0, Is.True);
            Assert.That((pteAfter & (uint)Sun4cPteBits.Mod) == 0, Is.True);
        }

        // ── Context isolation ────────────────────────────────────────────

        [Test]
        public void DifferentContexts_HaveSeparateSegmaps()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            // Context 0: VA 0x0000_0000 → PMEG 1
            mmu.Context = 0;
            Map(mmu, pmeg: 1, va: 0x0000_0000, pte: MakePte(0x0010));

            // Context 1: VA 0x0000_0000 → PMEG 2 with a different PTE
            mmu.Context = 1;
            Map(mmu, pmeg: 2, va: 0x0000_0000, pte: MakePte(0x0020));

            mmu.Context = 0;
            mmu.Translate(0x0000_0000, AccessKind.Read, AsiSupervisorData, out uint pa0, out _, out _);
            mmu.Context = 1;
            mmu.Translate(0x0000_0000, AccessKind.Read, AsiSupervisorData, out uint pa1, out _, out _);

            Assert.That(pa0, Is.EqualTo(0x0010u << PageSizeLog2));
            Assert.That(pa1, Is.EqualTo(0x0020u << PageSizeLog2));
        }

        // ── Pagemap-byte access (control-space surface) ──────────────────

        [Test]
        public void PagemapByte_RoundTrip()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            mmu.WriteSegmap(0x0020_0000, pmeg: 8);
            mmu.WritePagemapByte(0x0020_0000, 0xCA);
            mmu.WritePagemapByte(0x0020_0001, 0xFE);
            mmu.WritePagemapByte(0x0020_0002, 0xBA);
            mmu.WritePagemapByte(0x0020_0003, 0xBE);

            byte b0 = mmu.ReadPagemapByte(0x0020_0000);
            byte b1 = mmu.ReadPagemapByte(0x0020_0001);
            byte b2 = mmu.ReadPagemapByte(0x0020_0002);
            byte b3 = mmu.ReadPagemapByte(0x0020_0003);

            // PTE bits 23:16 hold no field (S4 Chip Set PDF p230), so byte 1 reads 0; the
            // SS1+ PROM reads a PTE back and checks exactly that.
            Assert.That(b0, Is.EqualTo((byte)0xCA));
            Assert.That(b1, Is.EqualTo((byte)0x00), "bits 23:16 are not kept");
            Assert.That(b2, Is.EqualTo((byte)0xBA));
            Assert.That(b3, Is.EqualTo((byte)0xBE));

            uint pte = mmu.ReadPte(0x0020_0000);
            Assert.That(pte, Is.EqualTo(0xCA00BABEu));
        }

        // ── Page-offset preservation across boundaries ───────────────────

        [Test]
        public void OffsetWithinPage_PreservedAcrossTranslation()
        {
            Sun4cMMU mmu = new Sun4cMMU();
            Map(mmu, pmeg: 9, va: 0x0024_0000, pte: MakePte(0x0240));

            for (uint offset = 0; offset < 0x1000; offset += 0x100)
            {
                mmu.Translate(0x0024_0000 + offset, AccessKind.Read, AsiSupervisorData,
                    out uint pa, out _, out _);
                Assert.That(pa & 0xFFFu, Is.EqualTo(offset),
                    $"Page offset {offset:X3} not preserved");
            }
        }
    }
}
