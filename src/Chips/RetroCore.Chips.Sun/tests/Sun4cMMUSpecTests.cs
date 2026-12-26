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
    /// One test per line of the Sun-4c hardware spec that the MMU owns
    /// (src/docs/architecture/sun4c-hardware-spec.md §3 and §4).
    /// "CS pN" = PDF page N of 960-1043-03 SPARCstation 1 S4 Chip Set.
    /// </summary>
    [TestFixture]
    public class Sun4cMMUSpecTests
    {
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;

        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;
        private const uint PteSystem = 1u << 29;
        private const uint PteRef = 1u << 25;
        private const uint PteMod = 1u << 24;

        // ── Geometry: segment index VA[29:18], CS p28-29 ─────────────────

        [Test]
        public void Pte_Bits23To16_AreNotKept()
        {
            // CS p230: PTE bits 23:16 hold no field. The SS1+ PROM writes the AuxIO PTE as
            // 0xF40F7400 and loops until it reads back 0xF4007400.
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0xFFD0_E000, 3);

            mmu.WritePte(0xFFD0_E000, 0xF40F_7400);
            Assert.That(mmu.ReadPte(0xFFD0_E000), Is.EqualTo(0xF400_7400u), "word store");

            mmu.WritePagemapByte(0xFFD0_E001, 0xAB);
            Assert.That(mmu.ReadPte(0xFFD0_E000), Is.EqualTo(0xF400_7400u), "byte store to bits 23:16");
        }

        [Test]
        public void SegmentIndex_IsVa29To18_SoVa31And30DoNotSelectASegment()
        {
            // A segment map access at ASI 3 decodes A29:18 only (CS p29), so
            // 0x00040000 and 0xC0040000 (differing in A31:30 alone) name one entry.
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0004_0000, 5);

            Assert.That(mmu.ReadSegmap(0xC004_0000), Is.EqualTo(5), "A31:30 are not part of the segment index");
        }

        [Test]
        public void SegmentIndex_TopIndexBit_IsVa29()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0000_0000, 3);
            mmu.WriteSegmap(0xE000_0000, 4);

            Assert.That(mmu.ReadSegmap(0x0000_0000), Is.EqualTo(3), "segment 0x000 and segment 0x800 are different entries");
            Assert.That(mmu.ReadSegmap(0xE000_0000), Is.EqualTo(4));
        }

        // ── The VA hole, CS p29 ──────────────────────────────────────────

        [TestCase(0x2000_0000u)]
        [TestCase(0x4000_0000u)]
        [TestCase(0x8000_0000u)]
        [TestCase(0xDFFF_FFFFu)]
        public void VaHole_VA31To29NotAllEqual_Faults(uint va)
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            // Map the alias the hole would hit if VA31:29 were ignored.
            mmu.WriteSegmap(va, 1);
            mmu.WritePte(va, PteValid | PteWrite | 0x0100);

            bool ok = mmu.Translate(va, AccessKind.Read, AsiSupervisorData, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False, "VA31:29 must all be the same, otherwise SE_INVALID");
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [TestCase(0x1FFF_F000u)]
        [TestCase(0xE000_0000u)]
        [TestCase(0xFFFF_F000u)]
        public void VaHole_EdgesOfTheTwoLegalHalves_Translate(uint va)
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(va, 1);
            mmu.WritePte(va, PteValid | 0x0123);

            bool ok = mmu.Translate(va, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0012_3000u));
        }

        // ── Contexts and PMEGs per model ─────────────────────────────────

        [TestCase(8, 128)]
        [TestCase(8, 256)]
        [TestCase(16, 256)]
        public void Construct_EveryModelGeometry_IsAccepted(int contexts, int pmegs)
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts, pmegs, 128 * 1024);

            Assert.That(mmu.ContextCount, Is.EqualTo(contexts));
            Assert.That(mmu.PmegCount, Is.EqualTo(pmegs));
        }

        [TestCase(8, 64)]
        [TestCase(16, 512)]
        [TestCase(4, 128)]
        public void Construct_GeometryNoModelHas_Throws(int contexts, int pmegs)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new Sun4cMMU(contexts, pmegs, 128 * 1024));
        }

        [Test]
        public void Construct_PromSizeNoModelHas_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new Sun4cMMU(8, 128, 512 * 1024));
        }

        [Test]
        public void SegmapEntry_On128PmegMachine_Bit7ReadsZero()
        {
            // "8 bits with the low 7 used (bit 7 is 0)" (CS p29).
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);
            mmu.WriteSegmap(0x0004_0000, 0xFF);

            Assert.That(mmu.ReadSegmap(0x0004_0000), Is.EqualTo(0x7F));
        }

        [Test]
        public void SegmapEntry_On256PmegMachine_HoldsAllEightBits()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 16, pmegs: 256, promSize: 256 * 1024);
            mmu.WriteSegmap(0x0004_0000, 0xFF);

            Assert.That(mmu.ReadSegmap(0x0004_0000), Is.EqualTo(0xFF));
        }

        [Test]
        public void Pmeg255_On256PmegMachine_Translates()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 16, pmegs: 256, promSize: 256 * 1024));
            mmu.WriteSegmap(0x0004_0000, 200);
            mmu.WritePte(0x0004_0000, PteValid | 0x0042);

            bool ok = mmu.Translate(0x0004_0000, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out _);

            Assert.That(ok, Is.True, "PMEG 200 exists on a 256-PMEG model");
            Assert.That(pa, Is.EqualTo(0x0004_2000u));
        }

        [Test]
        public void ContextRegister_On8ContextMachine_UsesThreeBits()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);
            mmu.Context = 0x0D;

            Assert.That(mmu.Context, Is.EqualTo(5), "only CID2:0 are used on an 8-context machine (CS p28)");
        }

        // ── Boot state, spec §4 ──────────────────────────────────────────

        [Test]
        public void Reset_EntersBootState()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);
            mmu.BootState = false;
            mmu.Reset();

            Assert.That(mmu.BootState, Is.True, "reset clears ENA_NOTBOOT (CS p11)");
        }

        [Test]
        public void BootState_SupervisorFetch_GoesToEprom_WithVa16To0()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);

            bool ok = mmu.Translate(0x0001_2344, AccessKind.InstructionFetch, AsiSupervisorInstruction,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.OBIO));
            Assert.That(pa, Is.EqualTo(0xF601_2344u));
        }

        [Test]
        public void BootState_128KiBEprom_WrapsEvery128KiB()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);

            mmu.Translate(0xFFFE_0010, AccessKind.InstructionFetch, AsiSupervisorInstruction, out uint high, out _, out _);
            mmu.Translate(0x0002_0010, AccessKind.InstructionFetch, AsiSupervisorInstruction, out uint low, out _, out _);

            Assert.That(high, Is.EqualTo(0xF600_0010u), "PA[16:0] come from VA[16:0] (CS p21)");
            Assert.That(low, Is.EqualTo(0xF600_0010u));
        }

        [Test]
        public void BootState_256KiBEprom_PassesVa17()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 16, pmegs: 256, promSize: 256 * 1024);

            mmu.Translate(0x0002_0010, AccessKind.InstructionFetch, AsiSupervisorInstruction, out uint pa, out _, out _);

            Assert.That(pa, Is.EqualTo(0xF602_0010u));
        }

        [Test]
        public void BootState_SupervisorDataRead_StillGoesThroughTheMaps()
        {
            // S4-Cache CS p81: "All other types of references are unaffected".
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | PteWrite | 0x0300);

            bool ok = mmu.Translate(0x0001_0040, AccessKind.Read, AsiSupervisorData, out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.OBMEM));
            Assert.That(pa, Is.EqualTo(0x0030_0040u));
        }

        [Test]
        public void BootState_SupervisorDataRead_UnmappedPage_Faults()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);

            bool ok = mmu.Translate(0x0001_0040, AccessKind.Read, AsiSupervisorData, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False, "boot state must not open a path from data reads to the EPROM");
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void BootState_UserFetch_GoesThroughTheMaps()
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);

            bool ok = mmu.Translate(0x0001_0040, AccessKind.InstructionFetch, AsiUserInstruction, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False, "only SUPERVISOR fetches are redirected");
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void NotBoot_SupervisorFetch_GoesThroughTheMaps()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | 0x0300);

            bool ok = mmu.Translate(0x0001_0040, AccessKind.InstructionFetch, AsiSupervisorInstruction, out uint pa, out _, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0030_0040u));
        }

        // ── Protection, CS p230, p234 ────────────────────────────────────

        [Test]
        public void SupervisorWrite_ToPageWithoutW_Faults()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | PteSystem | 0x0300);

            bool ok = mmu.Translate(0x0001_0000, AccessKind.Write, AsiSupervisorData, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False, "W is checked for the supervisor too");
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void UserFetch_FromSupervisorPage_Faults()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | PteSystem | 0x0300);

            bool ok = mmu.Translate(0x0001_0000, AccessKind.InstructionFetch, AsiUserInstruction, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.SupervisorViolation));
        }

        [Test]
        public void FaultingAccess_DoesNotSetRefOrMod()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | 0x0300);  // read-only

            mmu.Translate(0x0001_0000, AccessKind.Write, AsiSupervisorData, out _, out _, out _);

            Assert.That(mmu.ReadPte(0x0001_0000) & (PteRef | PteMod), Is.EqualTo(0u));
        }

        // ── ASI side channel, CS p10 ─────────────────────────────────────

        [TestCase(0x02)]
        [TestCase(0x03)]
        [TestCase(0x04)]
        [TestCase(0x0C)]
        [TestCase(0x0F)]
        [TestCase(0x00)]
        public void ControlSpaceAsi_ReachingTheTranslator_Throws(int asi)
        {
            Sun4cMMU mmu = new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024);

            Assert.Throws<InvalidOperationException>(() =>
                mmu.Translate(0x0000_1000, AccessKind.Read, asi, out _, out _, out _));
        }

        [TestCase(AsiUserInstruction)]
        [TestCase(AsiSupervisorInstruction)]
        [TestCase(AsiUserData)]
        [TestCase(AsiSupervisorData)]
        public void DeviceSpaceAsi_IsTranslated(int asi)
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | 0x0300);
            AccessKind kind = (asi == AsiUserInstruction || asi == AsiSupervisorInstruction)
                ? AccessKind.InstructionFetch
                : AccessKind.Read;

            bool ok = mmu.Translate(0x0001_0000, kind, asi, out uint pa, out _, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0030_0000u));
        }

        // ── Physical address, CS p17, p29 ────────────────────────────────

        [Test]
        public void Type0_HighestPpn_GivesA28BitAddress()
        {
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | 0xFFFF);

            mmu.Translate(0x0001_0ABC, AccessKind.Read, AsiSupervisorData, out uint pa, out int space, out _);

            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.OBMEM));
            Assert.That(pa, Is.EqualTo(0x0FFF_FABCu));
        }

        [Test]
        public void Type2_Translates_TheBusDecidesTheTimeout()
        {
            // TYP 2/3 is VMEbus, absent on Sun-4c: the MMU still translates and the
            // access then times out on the bus (CS p17).
            Sun4cMMU mmu = NotBoot(new Sun4cMMU(contexts: 8, pmegs: 128, promSize: 128 * 1024));
            mmu.WriteSegmap(0x0001_0000, 1);
            mmu.WritePte(0x0001_0000, PteValid | (2u << 26) | 0x0001);

            bool ok = mmu.Translate(0x0001_0000, AccessKind.Read, AsiSupervisorData, out _, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(space, Is.EqualTo((int)Sun4cMemorySpace.VME_D16));
        }

        private static Sun4cMMU NotBoot(Sun4cMMU mmu)
        {
            mmu.BootState = false;
            return mmu;
        }
    }
}
