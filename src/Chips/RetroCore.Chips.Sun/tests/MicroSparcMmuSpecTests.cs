//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparcMmu"/> checked against the TI TMS390S10 microSPARC Reference Guide
    /// (Revision 02, 15 December 1992), chapter 4.
    /// </summary>
    [TestFixture]
    public class MicroSparcMmuSpecTests
    {
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;

        private Dictionary<uint, uint> _mem = null!;
        private long _clock;

        [SetUp]
        public void SetUp()
        {
            _mem = new Dictionary<uint, uint>();
            _clock = 0;
        }

        [Test]
        public void Reset_SetsBootModeAndReadsImplVer()
        {
            MicroSparcMmu mmu = NewMmu();

            Assert.That(mmu.ReadRegister(0x000u), Is.EqualTo(0x4100_4000u), "Figure 4.10: IMPL 4, VER 1; 4.0.5.1: reset sets BM");
        }

        [Test]
        public void Pcr_ImplVerAndReservedBitsAreNotWritable()
        {
            MicroSparcMmu mmu = NewMmu();

            mmu.WriteRegister(0x000u, 0xFFFF_FFFFu);

            Assert.That(mmu.ReadRegister(0x000u), Is.EqualTo(0x41F3_DF03u),
                "Figure 4.10: bits 19:18, 13 and 7:2 reserved, IMPL and VER read only");
        }

        [Test]
        public void BootMode_InstructionFetchGoesToPromSpace_DataPassesThrough()
        {
            MicroSparcMmu mmu = NewMmu();

            Assert.That(Translate(mmu, 0x0000_B944u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(0x7000_B944u),
                "Table 4.22 BootIFetch: PA[30:28] = 7, PA[27:0] = VA[27:0]");
            Assert.That(Translate(mmu, 0x0000_B944u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0000_B944u),
                "Table 4.22: data passes through with the MMU off");

            mmu.WriteRegister(0x000u, 0u);
            Assert.That(Translate(mmu, 0xFFD0_B944u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(0x7FD0_B944u),
                "Table 4.22 Pass Through: PA[30:0] = VA[30:0] once BM is clear");
        }

        [Test]
        public void LxPromSequence_Asi6LoadedEntryMapsTheRunningPage()
        {
            // The first TLB entry lx.bin loads before it sets EN: tag at entry 0 + 4, PTE at
            // entry 0. VA 0x0000B000 (context 0, level 111, S) to PA 0x7000B000.
            MicroSparcMmu mmu = NewMmu();
            Assert.That(mmu.WriteDiagnostic(0x4u, 0x0000_B03Cu), Is.True);
            Assert.That(mmu.WriteDiagnostic(0x0u, 0x0700_0B2Cu), Is.True);

            uint pcr = mmu.ReadRegister(0x000u);
            mmu.WriteRegister(0x000u, (pcr & ~0x4000u) | 1u);

            Assert.That(Translate(mmu, 0x0000_B944u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(0x7000_B944u),
                "Table 4.23 entry 0, Figure 4.28 tag, Table 4.6 level 111");
        }

        [Test]
        public void Asi6_DataReadsBackWithDerivedEntryType()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x0u, 0x0700_0B2Fu);
            mmu.WriteDiagnostic(0x4u, 0x0000_B03Cu);
            mmu.WriteDiagnostic(0x8u, 0x0012_3450u);
            mmu.WriteDiagnostic(0xCu, 0x0000_0039u);

            Assert.That(Read(mmu, 0x0u), Is.EqualTo(0x0700_0B2Eu), "Figure 4.4: ET of a PTE is derived as 10, not stored");
            Assert.That(Read(mmu, 0x4u), Is.EqualTo(0x0000_B03Cu));
            Assert.That(Read(mmu, 0x8u), Is.EqualTo(0x0012_3451u), "Figure 4.6: ET of a PTP is derived as 01 from the tag's PTP bit");
        }

        [Test]
        public void Asi6_ReservedAddressIsAControlSpaceError()
        {
            MicroSparcMmu mmu = NewMmu();

            Assert.That(mmu.ReadDiagnostic(0x100u, out _), Is.False, "Table 4.23: 0x100-0x7FC reserved");
            Assert.That(mmu.ReadRegister(0x1300u) & 0x1_0000u, Is.Not.EqualTo(0u), "Figure 4.13 CS: invalid VA field in a valid ASI space");
        }

        [Test]
        public void RegionLevelEntry_MatchesOnVa31To24_AndPassesTheLowBitsThrough()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x4u, 0xF000_0000u | (4u << 3) | 4u); // level 100, S
            mmu.WriteDiagnostic(0x0u, 0x0010_0000u | (7u << 2));      // PPN 0x00100000 -> PA 0x01000000, ACC 7
            Enable(mmu);

            Assert.That(Translate(mmu, 0xF012_3456u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0112_3456u),
                "Table 4.6 level 100: only VA[31:24] is compared; a 16 MB entry passes VA[23:0] through");
        }

        [Test]
        public void ContextMustMatch_UnlessSupervisorAccessToSupervisorPage()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x4u, 0x0040_0000u | (5u << 6) | (7u << 3) | 4u); // context 5, level 111, S
            mmu.WriteDiagnostic(0x0u, 0x0000_2000u | (7u << 2));
            mmu.WriteDiagnostic(0xCu, 0x0050_0000u | (5u << 6) | (7u << 3));      // context 5, user page
            mmu.WriteDiagnostic(0x8u, 0x0000_3000u | (3u << 2));
            Enable(mmu);

            Assert.That(Translate(mmu, 0x0040_0010u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0002_0010u),
                "4.0.3: no context match needed for a supervisor reference to an ACC 6/7 page");
            Assert.That(mmu.Translate(0x0050_0010u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.False,
                "4.0.3: a user page needs the context to match (CXR 0, tag 5), so this misses and the empty tables fault");
        }

        [Test]
        public void Miss_LoadsTheEntryTheReplacementCounterPointsAt()
        {
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, va: 0x0123_4000u, pte: 0x0000_5000u | (3u << 2) | 2u);
            Enable(mmu);
            _clock = 13;   // TRC counts CPU clocks from reset (4.0.5.6)

            Assert.That(Translate(mmu, 0x0123_4ABCu, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0005_0ABCu));
            Assert.That(Read(mmu, 13u * 8u + 4u) & 0xFFFF_F000u, Is.EqualTo(0x0123_4000u),
                "4.0.2.1: on a miss the TRC value addresses the entry replaced");
            Assert.That(_mem[0x2000u + 0x34u * 4u] & 0x20u, Is.Not.EqualTo(0u), "4.0.9: a table walk sets R");
        }

        [Test]
        public void StoreToUnmodifiedPage_ForcesAWalkThatSetsM()
        {
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, va: 0x0123_4000u, pte: 0x0000_5000u | (3u << 2) | 2u);
            Enable(mmu);

            Translate(mmu, 0x0123_4000u, AccessKind.Read, AsiSupervisorData);
            Assert.That(_mem[0x2000u + 0x34u * 4u] & 0x40u, Is.EqualTo(0u));
            Translate(mmu, 0x0123_4000u, AccessKind.Write, AsiSupervisorData);

            Assert.That(_mem[0x2000u + 0x34u * 4u] & 0x40u, Is.Not.EqualTo(0u),
                "4.0.9: a table walk forced by a store to an unmodified page sets M");
        }

        [Test]
        public void Trcr_ReadsBackCounterAndDisableBit()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteRegister(0x1000u, 0x23u);
            _clock = 1000;

            Assert.That(mmu.ReadRegister(0x1000u), Is.EqualTo(0x23u), "Figure 4.15: TCD bit 5 stops the counter");
        }

        [Test]
        public void Sfsr_ReadAt0x03Clears_ReadAt0x13DoesNot_WriteAt0x13Updates()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteRegister(0x0300u, 0x0000_0024u);
            Assert.That(mmu.ReadRegister(0x1300u), Is.EqualTo(0u), "4.0.5.4: writes at 0x03 have no effect");

            mmu.WriteRegister(0x1300u, 0x0000_0024u);
            Assert.That(mmu.ReadRegister(0x1300u), Is.EqualTo(0x24u), "4.0.5.4: writes at 0x13 update the register");
            Assert.That(mmu.ReadRegister(0x1300u), Is.EqualTo(0x24u), "4.0.5.4: reading at 0x13 does not clear");
            Assert.That(mmu.ReadRegister(0x0300u), Is.EqualTo(0x24u));
            Assert.That(mmu.ReadRegister(0x0300u), Is.EqualTo(0u), "4.0.5.4: reading at 0x03 clears");
        }

        [Test]
        public void InstructionFault_DoesNotLatchTheAddress()
        {
            MicroSparcMmu mmu = NewMmu();
            Enable(mmu);

            mmu.Translate(0x0040_0000u, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);

            uint sfsr = mmu.ReadRegister(0x1300u);
            Assert.That((sfsr >> 2) & 7u, Is.EqualTo(1u), "FT 1, invalid address");
            Assert.That(sfsr & 2u, Is.EqualTo(0u), "4.0.5.4 FAV: the SFAR is valid for data faults only");
            Assert.That(mmu.ReadRegister(0x1400u), Is.EqualTo(0u));
        }

        [Test]
        public void FlushType0_ClearsOnlyTheMatchingPage_Type1ClearsEverything()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x4u, 0x0000_B000u | (7u << 3));
            mmu.WriteDiagnostic(0xCu, 0x0000_C000u | (7u << 3));

            mmu.Flush(0x0000_B000u);   // type 0, page
            Assert.That(Read(mmu, 0x4u), Is.EqualTo(0u), "Table 4.7 type 0: VA[31:12] and context match");
            Assert.That(Read(mmu, 0xCu), Is.Not.EqualTo(0u));

            mmu.Flush(0x0000_0100u);   // type 1
            Assert.That(Read(mmu, 0xCu), Is.EqualTo(0u), "Table 4.7 types 1 to 4: entire TLB flush");
        }

        [Test]
        public void InstructionFetch_CopiesTheEntryIntoTheItbr()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x4u, 0x0000_B03Cu);
            mmu.WriteDiagnostic(0x0u, 0x0700_0B2Cu);
            Enable(mmu);

            Translate(mmu, 0x0000_B000u, AccessKind.InstructionFetch, AsiSupervisorInstruction);

            Assert.That(Read(mmu, 0x804u), Is.EqualTo(0x0000_B038u), "4.0.10: ITBR tag, bits 2:0 read as zero (Figure 4.28)");
            Assert.That(Read(mmu, 0x800u), Is.EqualTo(0x0000_0B2Eu),
                "Figure 4.27: the top four PPN bits are not kept, bits 5 and 1 read as one");
        }

        // Table 4.15 text and Table 10.1: a PTP in a level 3 table is a translation error, FT 4,
        // which takes the access error trap, not the access exception trap.
        [Test]
        public void PtpAtLevel3_IsATranslationErrorThatTakesTheAccessErrorTrap()
        {
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, va: 0x0123_4000u, pte: (0x3000u >> 4) | 1u);   // ET 1: a PTP where the PTE belongs
            Enable(mmu);

            Assert.That(mmu.Translate(0x0123_4000u, AccessKind.Read, AsiSupervisorData, out _, out _, out TranslationFault fault), Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.AccessError));
            uint sfsr = mmu.ReadRegister(0x1300u);
            Assert.That((sfsr >> 2) & 7u, Is.EqualTo(4u), "FT 4");
            Assert.That((sfsr >> 8) & 3u, Is.EqualTo(3u), "L 3");
        }

        // 4.0.5.1: with NF set a supervisor access that faults is recorded in the SFSR but not signalled.
        [Test]
        public void NoFault_SuppressesASupervisorFault_ButStillRecordsIt()
        {
            MicroSparcMmu mmu = NewMmu();
            Enable(mmu);
            uint pcr = mmu.ReadRegister(0x000u);

            // NF clear: the access to an unmapped address faults.
            Assert.That(mmu.Translate(0x0123_4000u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.False);

            // NF set: the supervisor access is not signalled and goes to the sink; the fault stays in the SFSR.
            mmu.WriteRegister(0x000u, pcr | 2u);
            Assert.That(mmu.Translate(0x0123_4000u, AccessKind.Read, AsiSupervisorData, out _, out int space, out TranslationFault fault), Is.True);
            Assert.That(space, Is.EqualTo(MicroSparcMmu.BusSpaceNoFaultSink));
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(mmu.SuppressedFaults, Is.EqualTo(1));
            Assert.That((mmu.ReadRegister(0x1300u) >> 2) & 7u, Is.Not.EqualTo(0u), "the fault type is in the SFSR");
            Assert.That(mmu.FaultAddress, Is.EqualTo(0x0123_4000u), "the fault address is in the SFAR");

            // A user access still faults with NF set: the guide names supervisor accesses only.
            Assert.That(mmu.Translate(0x0123_4000u, AccessKind.Read, AsiUserData, out _, out _, out _), Is.False);
        }

        // Table 10.1, "Control Space Error": FT 5, FAV and CS in the SFSR, the address in the SFAR.
        [Test]
        public void ControlSpaceError_SetsFt5FavCsAndSfar()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.RecordControlSpaceError(0x0000_0ABCu);

            uint sfsr = mmu.ReadRegister(0x1300u);
            Assert.That((sfsr >> 2) & 7u, Is.EqualTo(5u), "FT 5, access bus error");
            Assert.That(sfsr & 0x1_0000u, Is.Not.EqualTo(0u), "CS");
            Assert.That(sfsr & 2u, Is.Not.EqualTo(0u), "FAV");
            Assert.That(mmu.ReadRegister(0x1400u), Is.EqualTo(0x0000_0ABCu), "SFAR");
        }

        // Table 10.1, "SBus Controller Time Out" on a CPU SBus read: TO, FT 5, FAV, the VA in the SFAR.
        [Test]
        public void ReadTimeout_SetsToFt5FavAndTheVirtualAddress()
        {
            MicroSparcMmu mmu = NewMmu();
            Assert.That(mmu.Translate(0x7140_0004u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.True);
            mmu.RecordBusError(timeout: true);

            uint sfsr = mmu.ReadRegister(0x1300u);
            Assert.That(sfsr & (1u << 11), Is.Not.EqualTo(0u), "TO");
            Assert.That(sfsr & (1u << 10), Is.EqualTo(0u), "BE");
            Assert.That((sfsr >> 2) & 7u, Is.EqualTo(5u), "FT 5");
            Assert.That((sfsr >> 5) & 7u, Is.EqualTo(1u), "AT 1, load from supervisor data space");
            Assert.That(sfsr & 2u, Is.Not.EqualTo(0u), "FAV");
            Assert.That(mmu.ReadRegister(0x1400u), Is.EqualTo(0x7140_0004u), "SFAR");
        }

        // The lookup memo in front of the TLB search must never return a slot the search would
        // not: every TLB change, and a different context, must give the fresh answer.
        [Test]
        public void LookupMemo_FollowsAsi6RewriteFlushAndContextChange()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x04u, 0x0040_0000u | (7u << 3));             // entry 0: VA 0x00400000, ctx 0
            mmu.WriteDiagnostic(0x00u, (0x0300u << 8) | (1u << 6) | (3u << 2)); // PA 0x00300000, M, ACC 3
            Enable(mmu);
            Assert.That(Translate(mmu, 0x0040_0010u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0030_0010u));

            // ASI 6 rewrite of the data word: the same VA now maps elsewhere.
            mmu.WriteDiagnostic(0x00u, (0x0500u << 8) | (1u << 6) | (3u << 2));
            Assert.That(Translate(mmu, 0x0040_0010u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0050_0010u));

            // Context 1 has no entry (no S bit), so the search misses; context 0 still hits.
            mmu.WriteRegister(0x200u, 1u);
            Assert.That(mmu.Translate(0x0040_0010u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.False);
            mmu.WriteRegister(0x200u, 0u);
            Assert.That(Translate(mmu, 0x0040_0010u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0050_0010u));

            // Page flush: the entry goes, and the next access misses (no tables, so it faults).
            mmu.Flush(0x0040_0000u);
            Assert.That(mmu.Translate(0x0040_0010u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.False);
            Assert.That(Read(mmu, 0x04u), Is.EqualTo(0u));
        }

        [Test]
        public void TestPte_ReturnsTheWalkedPte_WithoutLoadingTheTlbOrSettingR()
        {
            // Figure 4.2 keeps the C bit (7) in the TLB data; the walk reads the PTE from memory.
            MicroSparcMmu mmu = NewMmu();
            const uint Pte = (0x0300u << 8) | (1u << 7) | (3u << 2) | 2u;   // PA 0x00300000, C, ACC 3, ET PTE
            BuildTables(mmu, 0x0040_0000u, Pte);
            Enable(mmu);
            uint tagBefore = Read(mmu, 0x04u);

            Assert.That(mmu.TestPte(0x0040_0010u, AsiSupervisorData, out uint pte), Is.True);
            Assert.That(pte & (1u << 7), Is.Not.EqualTo(0u), "C");
            Assert.That(_mem[0x2000u], Is.EqualTo(Pte), "R is not set in memory");
            Assert.That(Read(mmu, 0x04u), Is.EqualTo(tagBefore), "no TLB entry was loaded");
        }

        [Test]
        public void TestPte_SaysWhetherTheTlbHoldsThePte()
        {
            // A miss means a real access would walk the tables first; a translated access loads the entry.
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, 0x0040_0000u, (0x0300u << 8) | (3u << 2) | 2u);
            Enable(mmu);

            Assert.That(mmu.TestPte(0x0040_0010u, AsiSupervisorData, out _, out bool before), Is.True);
            Assert.That(mmu.Translate(0x0040_0010u, AccessKind.Read, AsiSupervisorData, out _, out _, out _), Is.True);
            Assert.That(mmu.TestPte(0x0040_0010u, AsiSupervisorData, out _, out bool after), Is.True);

            Assert.That(before, Is.False, "before the access");
            Assert.That(after, Is.True, "after the access");
        }

        [Test]
        public void RequestRecord_HoldsEachInstructionsFetchAndDataAccess()
        {
            // A fetch starts a new entry; the data access joins the entry of the instruction now executing.
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, 0x0040_0000u, (0x0300u << 8) | (1u << 7) | (3u << 2) | 2u);
            Enable(mmu);

            mmu.Translate(0x0040_0000u, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);
            mmu.Translate(0x0040_0100u, AccessKind.Write, AsiSupervisorData, out _, out _, out _);
            mmu.Translate(0x0040_0004u, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);

            Assert.That(mmu.RecentRequest(1, out MicroSparcMmu.RequestRecord first), Is.True);
            Assert.That(first.FetchAddress, Is.EqualTo(0x0030_0000u));
            Assert.That(first.DataAddress, Is.EqualTo(0x0030_0100u));
            Assert.That(first.DataKind, Is.EqualTo(AccessKind.Write));
            Assert.That(first.DataAccesses, Is.EqualTo(1));
            MicroSparcMmu.RequestFlags want = MicroSparcMmu.RequestFlags.Memory | MicroSparcMmu.RequestFlags.PteKnown
                | MicroSparcMmu.RequestFlags.Cacheable | MicroSparcMmu.RequestFlags.Supervisor;
            Assert.That(first.DataFlags & want, Is.EqualTo(want));

            Assert.That(mmu.RecentRequest(0, out MicroSparcMmu.RequestRecord now), Is.True);
            Assert.That(now.FetchAddress, Is.EqualTo(0x0030_0004u));
            Assert.That(now.DataAccesses, Is.EqualTo(0));
            Assert.That(mmu.RecentRequest(2, out _), Is.False, "nothing older was recorded");
        }

        [Test]
        public void RequestRecord_BypassAccess_HasNoPte_AndIsAMemoryRequestOnlyBelow0x10000000()
        {
            // Table 4.22 pass through: no PTE takes part. ASI 0x20 is a supervisor ASI.
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, 0x0040_0000u, (0x0300u << 8) | (3u << 2) | 2u);
            Enable(mmu);

            mmu.Translate(0x0040_0000u, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);
            mmu.RecordBypassAccess(0x1000_1020u, AccessKind.Read);
            mmu.Translate(0x0040_0004u, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);
            mmu.RecordBypassAccess(0x0034_0000u, AccessKind.Write);

            mmu.RecentRequest(1, out MicroSparcMmu.RequestRecord device);
            mmu.RecentRequest(0, out MicroSparcMmu.RequestRecord memory);
            Assert.That(device.DataFlags & MicroSparcMmu.RequestFlags.Memory, Is.EqualTo(MicroSparcMmu.RequestFlags.None));
            Assert.That(memory.DataFlags & MicroSparcMmu.RequestFlags.Memory, Is.EqualTo(MicroSparcMmu.RequestFlags.Memory));
            Assert.That(memory.DataFlags & MicroSparcMmu.RequestFlags.PteKnown, Is.EqualTo(MicroSparcMmu.RequestFlags.None));
            Assert.That(memory.DataFlags & MicroSparcMmu.RequestFlags.Supervisor, Is.EqualTo(MicroSparcMmu.RequestFlags.Supervisor));
        }

        [Test]
        public void TestAddress_WalkLoadsNoPtpIntoTheTlb()
        {
            // 4.0.2.4: a live walk caches the PTPs it reads in the TLB. A debugger lookup must not,
            // or it changes the TLB the guest sees, including what its ASI 6 diagnostics read back.
            MicroSparcMmu mmu = NewMmu();
            BuildTables(mmu, 0x0040_0000u, (0x0300u << 8) | (3u << 2) | 2u);
            Enable(mmu);
            uint[] before = new uint[32];
            for (int i = 0; i < 32; i++)
            {
                before[i] = Read(mmu, ((uint)i << 3) | 0x04u);
            }

            Assert.That(mmu.TestAddress(0x0040_0010u, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out _), Is.True);
            Assert.That(pa, Is.EqualTo(0x0030_0010u));
            for (int i = 0; i < 32; i++)
            {
                Assert.That(Read(mmu, ((uint)i << 3) | 0x04u), Is.EqualTo(before[i]), $"TLB entry {i} tag");
            }
        }

        [Test]
        public void TestPte_IsFalseWithTheMmuOff()
        {
            // Table 4.22: with EN clear no PTE takes part in the access.
            MicroSparcMmu mmu = NewMmu();
            Assert.That(mmu.TestPte(0x0040_0010u, AsiSupervisorData, out _), Is.False);
        }

        [Test]
        public void ParityEnable_IsRemembered_UntilPowerOnReset()
        {
            // PE is PCR bit 12 (Figure 4.10). Once set, a parity error may have been latched.
            MicroSparcMmu mmu = NewMmu();
            Assert.That(mmu.ParityCheckingEverEnabled, Is.False);

            mmu.WriteRegister(0x000u, 1u << 12);
            mmu.WriteRegister(0x000u, 0u);
            Assert.That(mmu.ParityCheckingEverEnabled, Is.True, "clearing PE again does not undo it");

            mmu.Reset();
            Assert.That(mmu.ParityCheckingEverEnabled, Is.False);
        }

        [Test]
        public void InstructionCacheAndMemoryDataView_FollowPcrBits9And20()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteRegister(0x000u, (1u << 9) | (1u << 20));
            Assert.That(mmu.InstructionCacheEnabled, Is.True);
            Assert.That(mmu.MemoryDataView, Is.True);
            mmu.WriteRegister(0x000u, 0u);
            Assert.That(mmu.InstructionCacheEnabled, Is.False);
            Assert.That(mmu.MemoryDataView, Is.False);
        }

        [Test]
        public void BusSpace_MmuOff_CachedOnlyWithAlternateCacheability()
        {
            // 5.0.10 and 6.0.8: with EN clear the caches are off unless AC is set; IE and DE still apply.
            MicroSparcMmu mmu = NewMmu();
            mmu.SplitMemoryBusSpaces = true;
            const uint Ac = 1u << 15, Ie = 1u << 9, De = 1u << 8;

            mmu.WriteRegister(0x000u, Ie | De);
            Assert.That(Space(mmu, 0x1000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(MicroSparcMmu.BusSpaceData));

            mmu.WriteRegister(0x000u, Ac | De);
            Assert.That(Space(mmu, 0x1000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(MicroSparcMmu.BusSpaceDataCached));
            Assert.That(Space(mmu, 0x1000u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(MicroSparcMmu.BusSpaceFetch), "IE clear");

            mmu.WriteRegister(0x000u, Ac | Ie | De | (1u << 14));
            Assert.That(Space(mmu, 0x1000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(MicroSparcMmu.BusSpaceData), "boot mode is never cached");
        }

        [Test]
        public void BusSpace_MmuOn_FollowsThePageCBit()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.SplitMemoryBusSpaces = true;
            const uint Ie = 1u << 9, De = 1u << 8;
            BuildTables(mmu, 0x0040_0000u, (0x0300u << 8) | (1u << 7) | (3u << 2) | 2u);   // C set
            BuildTables(mmu, 0x0040_1000u, (0x0301u << 8) | (3u << 2) | 2u);               // C clear
            mmu.WriteRegister(0x000u, Ie | De | 1u);

            Assert.That(Space(mmu, 0x0040_0000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(MicroSparcMmu.BusSpaceDataCached));
            Assert.That(Space(mmu, 0x0040_0000u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(MicroSparcMmu.BusSpaceFetchCached));
            Assert.That(Space(mmu, 0x0040_1000u, AccessKind.Write, AsiSupervisorData), Is.EqualTo(MicroSparcMmu.BusSpaceData));
        }

        [Test]
        public void BusSpace_IsZero_OutsideMainMemory_ForDebuggerLookups_AndWhenNotSplit()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.WriteRegister(0x000u, 1u << 8);
            Assert.That(Space(mmu, 0x1000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0), "not split");

            mmu.SplitMemoryBusSpaces = true;
            Assert.That(Space(mmu, 0x7000_0000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0), "PA space 7 is not memory");
            Assert.That(mmu.TestAddress(0x1000u, AccessKind.Read, AsiSupervisorData, out _, out int space, out _), Is.True);
            Assert.That(space, Is.EqualTo(0), "a side-effect-free lookup keeps space 0");
        }

        // Translate remembers whole pages the TLB answered. TestAddress does not, and changes
        // nothing, so it says what every translation must give, whatever changed since the last
        // one: TLB entries by table walk, flush or ASI 6, the context, the PCR, the page tables.
        [Test]
        public void Translate_AgreesWithTheLookupThatRemembersNothing_AfterEveryKindOfChange()
        {
            MicroSparcMmu mmu = NewMmu();
            mmu.SplitMemoryBusSpaces = true;
            const uint Pages = 40;   // more than the TLB holds
            const uint Cacheable = 1u << 7;
            Random random = new Random(20);
            for (uint n = 0; n < Pages; n++)
            {
                BuildTables(mmu, 0x0040_0000u + (n << 12), ((0x300u + n) << 8) | (n % 3 == 0 ? Cacheable : 0u) | ((n % 8) << 2) | 2u);
            }
            _mem[0x1004u] = _mem[0x1000u];   // context 1 uses the same tables
            mmu.WriteRegister(0x000u, 1u);
            int agreed = 0;

            for (int step = 0; step < 60_000; step++)
            {
                _clock += random.Next(1, 7);
                uint va = 0x0040_0000u + ((uint)random.Next(random.Next(4) == 0 ? (int)Pages : 5) << 12) + (uint)random.Next(4096);
                switch (random.Next(60))
                {
                    case 0:
                        // PTE changed in memory; the TLB may still hold the old one.
                        _mem[0x2000u + ((va >> 12) & 0x3Fu) * 4u] = ((0x300u + (uint)random.Next(64)) << 8) | ((uint)random.Next(2) << 7) | ((uint)random.Next(8) << 2) | 2u;
                        break;
                    case 1:
                        mmu.Flush(va & 0xFFFF_F000u);
                        break;
                    case 2:
                        mmu.WriteRegister(0x200u, (uint)random.Next(2));
                        break;
                    case 3:
                        // IE, DE, BM and, one time in four, EN clear.
                        mmu.WriteRegister(0x000u, ((uint)random.Next(4) << 8) | ((uint)random.Next(2) << 14) | (random.Next(4) == 0 ? 0u : 1u));
                        break;
                    case 4:
                        // One page entry's data into another. Tag bit 0 marks an entry that holds a
                        // table pointer (Figure 4.28); spoiling one would end every later walk.
                        uint to = (uint)random.Next(32) * 8;
                        uint from = (uint)random.Next(32) * 8;
                        if (((Read(mmu, to + 4) | Read(mmu, from + 4)) & 1u) == 0)
                        {
                            mmu.WriteDiagnostic(to, Read(mmu, from));
                        }
                        break;
                    default:
                        break;
                }
                AccessKind kind = random.Next(3) switch { 0 => AccessKind.Read, 1 => AccessKind.Write, _ => AccessKind.InstructionFetch };
                bool supervisor = random.Next(4) != 0;
                int asi = (kind == AccessKind.InstructionFetch ? 0x08 : AsiUserData) | (supervisor ? 1 : 0);

                bool expectedOk = mmu.TestAddress(va, kind, asi, out uint expectedPa, out _, out TranslationFault expectedFault);
                bool enabled = mmu.IsEnabled;
                bool ok = mmu.Translate(va, kind, asi, out uint pa, out int space, out TranslationFault fault);

                string what = $"step {step}: {kind} of 0x{va:X8} with ASI 0x{asi:X2}";
                Assert.That(ok, Is.EqualTo(expectedOk), what);
                Assert.That(fault, Is.EqualTo(expectedFault), what);
                if (!ok)
                {
                    continue;
                }
                Assert.That(pa, Is.EqualTo(expectedPa), what);
                Assert.That(mmu.RecentRequest(0, out MicroSparcMmu.RequestRecord record), Is.EqualTo(mmu.FetchCount > 0), what);
                if (kind == AccessKind.InstructionFetch)
                {
                    Assert.That(record.FetchAddress, Is.EqualTo(pa), what);
                }
                if (!enabled || pa >= 0x1000_0000u)
                {
                    continue;
                }
                Assert.That(mmu.TestPte(va, asi, out uint pte), Is.True, what);
                uint pcr = mmu.ProcessorControl;
                bool cached = (pte & Cacheable) != 0 && (pcr & (1u << 14)) == 0
                    && (pcr & (kind == AccessKind.InstructionFetch ? 1u << 9 : 1u << 8)) != 0;
                int expectedSpace = kind == AccessKind.InstructionFetch
                    ? (cached ? MicroSparcMmu.BusSpaceFetchCached : MicroSparcMmu.BusSpaceFetch)
                    : (cached ? MicroSparcMmu.BusSpaceDataCached : MicroSparcMmu.BusSpaceData);
                Assert.That(space, Is.EqualTo(expectedSpace), what);
                if (kind == AccessKind.InstructionFetch)
                {
                    Assert.That(Read(mmu, 0x800u) & 0x007F_FF9Cu, Is.EqualTo(pte & 0x007F_FF9Cu), what + ": ITBR (4.0.10)");
                }
                agreed++;
            }
            Assert.That(agreed, Is.GreaterThan(20_000), "translations compared");
        }

        private static int Space(MicroSparcMmu mmu, uint va, AccessKind kind, int asi)
        {
            Assert.That(mmu.Translate(va, kind, asi, out _, out int space, out TranslationFault fault), Is.True, $"translate 0x{va:X8}: {fault}");
            return space;
        }

        private MicroSparcMmu NewMmu()
        {
            MicroSparcMmu mmu = new MicroSparcMmu();
            mmu.PhysicalReadUInt32 = pa => _mem.TryGetValue(pa, out uint v) ? v : 0u;
            mmu.PhysicalWriteUInt32 = (pa, v) => _mem[pa] = v;
            mmu.ClockRead = () => _clock;
            mmu.Reset();
            return mmu;
        }

        private static void Enable(MicroSparcMmu mmu) => mmu.WriteRegister(0x000u, 1u);

        // Context table at 0x1000 (CTPR 0x100), context 0 -> L1 table 0x1400 -> L2 0x1800 -> L3 0x2000.
        private void BuildTables(MicroSparcMmu mmu, uint va, uint pte)
        {
            mmu.WriteRegister(0x100u, 0x1000u >> 4);   // Figure 4.11: CTPR[22:4] = PA[26:8]
            _mem[0x1000u] = (0x1400u >> 4) | 1u;
            _mem[0x1400u + ((va >> 24) & 0xFFu) * 4u] = (0x1800u >> 4) | 1u;
            _mem[0x1800u + ((va >> 18) & 0x3Fu) * 4u] = (0x2000u >> 4) | 1u;
            _mem[0x2000u + ((va >> 12) & 0x3Fu) * 4u] = pte;
        }

        private static uint Translate(MicroSparcMmu mmu, uint va, AccessKind kind, int asi)
        {
            Assert.That(mmu.Translate(va, kind, asi, out uint pa, out _, out TranslationFault fault), Is.True, $"translate 0x{va:X8}: {fault}");
            return pa;
        }

        private static uint Read(MicroSparcMmu mmu, uint diagAddress)
        {
            mmu.ReadDiagnostic(diagAddress, out uint v);
            return v;
        }
    }
}
