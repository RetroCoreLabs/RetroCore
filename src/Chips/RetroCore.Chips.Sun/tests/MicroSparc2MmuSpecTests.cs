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
    /// <see cref="MicroSparc2Mmu"/> checked against the microSPARC-II User's Manual (Sun, Rev 1.1
    /// July 1994), chapter 5. Page numbers are the printed ones.
    /// </summary>
    [TestFixture]
    public class MicroSparc2MmuSpecTests
    {
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;

        // A page table set up by BuildTables: context table at 0x1000 (CTPR 0x100), one level-1
        // table at 0x2000, one level-2 table at 0x3000, one level-3 table at 0x4000.
        private const uint ContextTable = 0x1000u;
        private const uint Level1Table = 0x2000u;
        private const uint Level2Table = 0x3000u;
        private const uint Level3Table = 0x4000u;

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
            MicroSparc2Mmu mmu = NewMmu();

            Assert.That(mmu.ReadRegister(0x000u), Is.EqualTo(0x0400_4000u), "Figure 5.10: IMPL 0, VER 4; page 78: reset sets BM");
        }

        [Test]
        public void Pcr_WritableBitsFollowFigure510()
        {
            MicroSparc2Mmu mmu = NewMmu();

            mmu.WriteRegister(0x000u, 0xFF3F_FFFFu);

            Assert.That(mmu.ReadRegister(0x000u), Is.EqualTo(0x043F_FF83u),
                "Figure 5.10: IMPL/VER read only, bits 6:2 reserved; ST and WP left clear by this store");
            Assert.That(mmu.ParityCheckEnabled, Is.True, "Figure 5.10: PE is bit 18");
        }

        [Test]
        public void NoFaultWrites_CountsThePcrStoresThatSetNf()
        {
            MicroSparc2Mmu mmu = NewMmu();

            mmu.WriteRegister(0x000u, 0x0000_0001u);
            Assert.That(mmu.NoFaultWrites, Is.EqualTo(0L), "NF clear");
            mmu.WriteRegister(0x000u, 0x0000_0003u);
            mmu.WriteRegister(0x000u, 0x0000_0003u);
            mmu.WriteRegister(0x100u, 0x0000_0002u);
            Assert.That(mmu.NoFaultWrites, Is.EqualTo(2L), "two PCR stores with bit 1; a store to another register is none");

            mmu.Reset();
            Assert.That(mmu.NoFaultWrites, Is.EqualTo(0L));
        }

        [Test]
        public void FaultsWhileNoFault_CountsLiveFaultsOnAnyAsi_OnlyWithNfSet()
        {
            // No tables: every translation faults.
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteRegister(0x000u, 0x0000_0001u);
            mmu.Translate(0x1000u, AccessKind.Read, 0x0B, out _, out _, out _);
            Assert.That(mmu.FaultsWhileNoFault, Is.EqualTo(0L), "NF clear");

            mmu.WriteRegister(0x000u, 0x0000_0003u);
            mmu.TestAddress(0x1000u, AccessKind.Read, 0x0B, out _, out _, out _);
            Assert.That(mmu.FaultsWhileNoFault, Is.EqualTo(0L), "a debugger's look is no fault");
            mmu.Translate(0x1000u, AccessKind.InstructionFetch, 0x09, out _, out _, out _);
            Assert.Throws<NotSupportedException>(() => mmu.Translate(0x1000u, AccessKind.Read, 0x0B, out _, out _, out _));
            Assert.That(mmu.FaultsWhileNoFault, Is.EqualTo(2L), "ASI 9, which still traps, and ASI 0xB");
        }

        [Test]
        public void Pcr_SoftwareTablewalkIsNotModelled_Throws()
        {
            MicroSparc2Mmu mmu = NewMmu();

            Assert.Throws<NotSupportedException>(() => mmu.WriteRegister(0x000u, 1u << 23), "ST (page 79) has no model");
            Assert.Throws<NotSupportedException>(() => mmu.WriteRegister(0x000u, 1u << 22), "WP (page 79) has no model");
        }

        [Test]
        public void ContextRegisters_HaveTheirFigureWidths()
        {
            MicroSparc2Mmu mmu = NewMmu();

            mmu.WriteRegister(0x100u, 0xFFFF_FFFFu);
            mmu.WriteRegister(0x200u, 0xFFFF_FFFFu);

            Assert.That(mmu.ReadRegister(0x100u), Is.EqualTo(0x00FF_FFC0u), "Figure 5.11: CTPR bits 23:6");
            Assert.That(mmu.ReadRegister(0x200u), Is.EqualTo(0xFFu), "Figure 5.12: CXR bits 7:0");
        }

        [Test]
        public void BootMode_FetchGoesToPromEvenWithTheMmuOn()
        {
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteRegister(0x000u, 0x4000u | 1u);   // BM and EN

            Assert.That(Translate(mmu, 0x0000_C0A4u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(0x7000_C0A4u),
                "Table 40 Boot IFetch: BM yes, EN X: PA[30:28] = 7, PA[27:0] = VA[27:0]");
        }

        [Test]
        public void BootMode_DataPassesThroughWithTheMmuOff()
        {
            MicroSparc2Mmu mmu = NewMmu();

            Assert.That(Translate(mmu, 0x71F0_0000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x71F0_0000u),
                "Table 40 Pass Through: ASI A/B, EN off: PA[30:0] = VA[30:0]");
        }

        [Test]
        public void Ss5PromSequence_Asi6LoadedEntryMapsTheRunningPage()
        {
            // What ss5.bin does in its first 90 instructions (measured 2026-11-02): it writes entry 0
            // as upper tag 0x0000C008 (VA 0xC000, context 0, V, level 000), lower tag 0x3F8 (every
            // permission and S) and data 0xE7000C2C (level 3, PPN for PA 0x7000C000, R, ACC 3), then
            // clears BM and sets EN in one store, and fetches the next instruction at VA 0xC0A4.
            MicroSparc2Mmu mmu = NewMmu();
            Assert.That(mmu.WriteDiagnostic(0x300u, 0x0000_C008u), Is.True, "Table 41: entry 0 upper tag");
            Assert.That(mmu.WriteDiagnostic(0x100u, 0x3F8u), Is.True, "Table 41: entry 0 lower tag");
            Assert.That(mmu.WriteDiagnostic(0x000u, 0xE700_0C2Cu), Is.True, "Table 41: entry 0 PTE");

            uint pcr = mmu.ReadRegister(0x000u);
            mmu.WriteRegister(0x000u, (pcr & ~0x4000u) | 1u);

            Assert.That(Translate(mmu, 0x0000_C0A4u, AccessKind.InstructionFetch, AsiSupervisorInstruction), Is.EqualTo(0x7000_C0A4u),
                "Table 16 level 000 compares VA[31:12]; Table 40 Translate: PA[30:12] = PTE[26:8]");
        }

        [Test]
        public void Asi6_DataWordDropsBits28To27AndDerivesEt()
        {
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x0FCu, 0xFFFF_FFFFu);

            Assert.That(mmu.ReadDiagnostic(0x0FCu, out uint pte), Is.True);
            Assert.That(pte, Is.EqualTo(0xE7FF_FFFEu), "Figure 5.4: 28:27 read 0; ET reads 10 without the PTP bit");

            mmu.WriteDiagnostic(0x1FCu, 0x2u);   // entry 63 lower tag: PTP
            mmu.ReadDiagnostic(0x0FCu, out uint ptp);
            Assert.That(ptp & 3u, Is.EqualTo(1u), "page 69: ET is derived; a PTP entry reads 01");

            mmu.ReadDiagnostic(0x1FCu, out uint lower);
            Assert.That(lower, Is.EqualTo(0x2u), "Figure 5.36: the lower tag keeps bits 9:0");
        }

        [Test]
        public void Asi6_ReservedAddressIsAControlSpaceError()
        {
            MicroSparc2Mmu mmu = NewMmu();

            Assert.That(mmu.WriteDiagnostic(0x200u, 1u), Is.False, "Table 41: 0x200-0x2FF reserved");
            Assert.That(mmu.ReadRegister(0x1300u) & (1u << 16), Is.Not.Zero, "page 83: CS for an invalid address in a valid ASI");
            Assert.That(mmu.ReadDiagnostic(0x400u, out _), Is.False, "Table 41: 0x400 and up reserved");
        }

        [Test]
        public void Walk_LoadsTheTlbInTheMicroSparc2Format()
        {
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 5u);   // WP 63, TC set, TLBRC 5
            mmu.WriteRegister(0x000u, 1u);

            Assert.That(Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData), Is.EqualTo(0x0045_6456u),
                "page 113: context table, levels 1 to 3, PA[30:12] from the PPN");

            mmu.ReadDiagnostic(0x314u, out uint upper);
            mmu.ReadDiagnostic(0x114u, out uint lower);
            mmu.ReadDiagnostic(0x014u, out uint data);
            Assert.That(upper, Is.EqualTo(0x0012_3008u), "Figure 5.35: VA tag, context 0, V, level 000 (Table 16) in entry 5, the counter");
            Assert.That(lower, Is.EqualTo(0x1B0u), "Figure 5.36 / Table 9: ACC 1 is user and supervisor read/write; M clear after a read");
            Assert.That(data, Is.EqualTo(0xE004_5626u), "Figure 5.4: Lvl 111, PPN, R set, ACC 1, ET 10");
            Assert.That(_mem[Level3Table + 0x8Cu] & 0x20u, Is.Not.Zero, "page 114: the walk sets R in the PTE");
        }

        [TestCase(true, 1)]
        [TestCase(false, 3)]
        public void VirtuallyTaggedPtp2_LetsTheNextWalkReadOnlyTheLevel3Entry(bool vp, int readsOnSecondWalk)
        {
            // Pages 65, 89, 114: with TRCR VP set the walk first looks for a level-2 PTP tagged with
            // the context and VA index 1 and index 2; on a hit it goes straight to the level 3 entry.
            // The level 0 and level 1 PTPs are taken out of the TLB first, so without VP the second
            // walk reads them again from memory (and finds the level-2 PTP by its physical tag).
            MicroSparc2Mmu mmu = NewMmuWithTickingClock(out int[] reads);
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            _mem[Level3Table + (0x25u << 2)] = ((0x0047_7000u >> 12) << 8) | (1u << 2) | 2u;
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, (vp ? 1u << 20 : 0u) | 63u << 7);   // VP, WP 63, counter running
            mmu.WriteRegister(0x000u, 1u);

            Assert.That(Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData), Is.EqualTo(0x0045_6456u));
            Assert.That(reads[0], Is.EqualTo(4), "the first walk reads all four levels");
            InvalidatePtps(mmu, level: 0);
            InvalidatePtps(mmu, level: 1);

            reads[0] = 0;
            Assert.That(Translate(mmu, 0x0012_5010u, AccessKind.Read, AsiUserData), Is.EqualTo(0x0047_7010u),
                "same VA[31:18], another page");
            Assert.That(reads[0], Is.EqualTo(readsOnSecondWalk));
        }

        [Test]
        public void VirtuallyTaggedPtp2_ItsUpperTagIsNotGiven_SoAnAsi6ReadThrows()
        {
            MicroSparc2Mmu mmu = NewMmuWithTickingClock(out _);
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 1u << 20 | 63u << 7);
            mmu.WriteRegister(0x000u, 1u);
            Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData);

            int entry = FindPtp(mmu, level: 2);
            Assert.That(entry, Is.Not.EqualTo(-1), "the level-2 PTP is in the TLB");
            Assert.That(mmu.ReadDiagnostic((uint)entry << 2, out uint data), Is.True, "the data word is Table 14's");
            Assert.That(data >> 29, Is.EqualTo(6u), "Table 11: level 110");
            Assert.Throws<NotSupportedException>(() => mmu.ReadDiagnostic(0x300u + ((uint)entry << 2), out _));
            Assert.Throws<NotSupportedException>(() => mmu.WriteDiagnostic(0x300u + ((uint)entry << 2), 0));
        }

        [Test]
        public void VirtuallyTaggedPtp2_ReplacedByAPte_IsNoLongerUsedAsAPtp()
        {
            // Page 70: a PTP leaves the TLB by natural replacement. Once the entry that held the
            // virtually tagged level-2 PTP is taken by a PTE, a walk must not use that PTE's data
            // word as a level-2 PTP. Every page of one level 3 table is walked several times, its
            // PTE taken out by a page flush first (which leaves the PTPs, Table 17), while the
            // counter moves on at each read: the PTE loads go round the TLB and one of them lands
            // on the PTP's entry.
            MicroSparc2Mmu mmu = NewMmuWithTickingClock(out _);
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            for (uint i = 0; i < 64; i++)
            {
                _mem[Level3Table + (i << 2)] = (((0x0080_0000u + (i << 12)) >> 12) << 8) | (1u << 2) | 2u;
            }
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 1u << 20 | 63u << 7);   // VP, WP 63, counter running
            mmu.WriteRegister(0x000u, 1u);

            for (int round = 0; round < 3; round++)
            {
                for (uint i = 0; i < 64; i++)
                {
                    uint va = 0x0010_0000u + (i << 12) + 0x10u;
                    mmu.Flush(va & 0xFFFF_F000u);   // type 0, page
                    Assert.That(Translate(mmu, va, AccessKind.Read, AsiUserData), Is.EqualTo(0x0080_0010u + (i << 12)),
                        $"round {round}, page {i}");
                }
            }
        }

        [Test]
        public void ChangingVp_WithoutAFlush_ThenAWalk_Throws_AFlushClearsIt()
        {
            // Page 89: "The TLB should be flushed after setting, or resetting this bit to avoid
            // mixing physically tagged level2 PTPs and virtually tagged level2 PTPs."
            MicroSparc2Mmu mmu = NewMmuWithTickingClock(out _);
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            _mem[Level3Table + (0x25u << 2)] = ((0x0047_7000u >> 12) << 8) | (1u << 2) | 2u;
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7);
            mmu.WriteRegister(0x000u, 1u);
            Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData);

            mmu.WriteRegister(0x1000u, 1u << 20 | 63u << 7);
            Assert.Throws<NotSupportedException>(() => mmu.Translate(0x0012_5010u, AccessKind.Read, AsiUserData, out _, out _, out _));

            mmu.Flush(0x400u);   // type 4: the entire TLB (Table 17)
            Assert.That(Translate(mmu, 0x0012_5010u, AccessKind.Read, AsiUserData), Is.EqualTo(0x0047_7010u));
        }

        [Test]
        public void TranslateWithPte_GivesCAndAccFromTheWalkAndFromTheTlb()
        {
            // The caches fill a line only from a page with C set and copy its ACC into the tag
            // (pages 127, 130 and 135), so the translation hands back the PTE it used.
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 3);
            _mem[Level3Table + 0x8Cu] |= 0x80u;   // C
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 5u);   // WP 63, TC set, TLBRC 5

            Assert.That(mmu.TranslateWithPte(0x0012_3456u, AccessKind.Read, AsiUserData, out _, out _, out uint off, out _), Is.True);
            Assert.That(off, Is.Zero, "MMU off: no PTE takes part");

            mmu.WriteRegister(0x000u, 1u);
            Assert.That(mmu.TranslateWithPte(0x0012_3456u, AccessKind.Read, AsiUserData, out uint pa, out _, out uint walked, out _), Is.True);
            Assert.That(pa, Is.EqualTo(0x0045_6456u));
            Assert.That(walked & 0x9Cu, Is.EqualTo(0x80u | (3u << 2)), "the walk: C and ACC 3");

            Assert.That(mmu.TranslateWithPte(0x0012_3456u, AccessKind.Read, AsiUserData, out _, out _, out uint cached, out _), Is.True);
            Assert.That(cached & 0x9Cu, Is.EqualTo(0x80u | (3u << 2)), "a TLB hit: the same C and ACC");
            Assert.That(cached >> 29, Is.EqualTo(7u), "the TLB data word, level code 111");
        }

        [Test]
        public void Walk_StoreToUnmodifiedPageWalksAgainAndSetsM()
        {
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 5u);
            mmu.WriteRegister(0x000u, 1u);
            Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData);

            Translate(mmu, 0x0012_3456u, AccessKind.Write, AsiUserData);

            Assert.That(_mem[Level3Table + 0x8Cu] & 0x40u, Is.Not.Zero, "page 114: a walk forced by a store sets M");
            mmu.ReadDiagnostic(0x114u, out uint lower);
            Assert.That(lower & 1u, Is.EqualTo(1u), "page 67: M is in the tag");
        }

        [Test]
        public void Replacement_BeforeTheTrcrIsWritten_Throws()
        {
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x000u, 1u);

            Assert.Throws<NotSupportedException>(() => Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData),
                "page 89: the reset value of WP is not given");
        }

        [Test]
        public void Counter_RunsFromZeroToTheWrapPointInclusive()
        {
            // ASSUMPTION (BUGS.md), derived from the IL text on page 89: entries 0 to WP are used.
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteRegister(0x1000u, 2u << 7 | 1u);   // WP 2, counter 1
            uint[] seen = new uint[6];
            for (int i = 0; i < seen.Length; i++)
            {
                seen[i] = mmu.ReplacementCounter;
                _clock++;
            }

            Assert.That(seen, Is.EqualTo(new uint[] { 1, 2, 0, 1, 2, 0 }));
        }

        [Test]
        public void Counter_WithWrapPointZero_UsesAllEntries()
        {
            // ASSUMPTION (BUGS.md): the SS5 PROM writes the TRCR as 0 and SunOS leaves WP 0.
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 0u);
            mmu.WriteRegister(0x000u, 1u);
            _clock += 37;

            Translate(mmu, 0x0012_3456u, AccessKind.Read, AsiUserData);

            mmu.ReadDiagnostic(0x300u + (37u << 2), out uint upper);
            Assert.That(upper & 0xFFFF_F000u, Is.EqualTo(0x0012_3000u), "the PTE went to entry 37");
        }

        [Test]
        public void Counter_WrittenAboveTheWrapPoint_ThrowsUntilItTurnsOver()
        {
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteRegister(0x1000u, 2u << 7 | 60u);   // WP 2, counter 60

            Assert.Throws<NotSupportedException>(() => _ = mmu.ReplacementCounter, "page 65: reset at WP on the way or not is not given");
            _clock += 4;   // 60 + 4 turns over to 0
            Assert.That(mmu.ReplacementCounter, Is.EqualTo(0u));
            _clock += 4;
            Assert.That(mmu.ReplacementCounter, Is.EqualTo(1u));
        }

        [Test]
        public void Trcr_CounterIsSixBitsAndTcIsBit6()
        {
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteRegister(0x1000u, 63u << 7 | 62u);
            _clock += 3;

            Assert.That(mmu.ReadRegister(0x1000u), Is.EqualTo(63u << 7 | 1u), "page 89: TLBRC counts CPU clocks modulo 64");

            mmu.WriteRegister(0x1000u, 1u << 6 | 9u);
            _clock += 10;
            Assert.That(mmu.ReadRegister(0x1000u), Is.EqualTo(1u << 6 | 9u), "page 89: TC stops the counter");
        }

        // Table 29 (page 88) and Table 30 (page 89); the bits are pins of the chip, so the PROM's
        // write of 0 leaves them.
        [TestCase(0u, 2, 3)]
        [TestCase(1u, 3, 0)]
        [TestCase(2u, 4, 1)]
        [TestCase(3u, 5, 2)]
        public void Trcr_ReadsTheSpeedPins_WhateverIsWritten(uint sbsp, int divisor, int memorySpeed)
        {
            MicroSparc2Mmu mmu = new MicroSparc2Mmu { SbusClockDivisor = divisor, MemorySpeedSelect = memorySpeed };
            uint pins = sbsp << 23 | (uint)memorySpeed << 21;

            mmu.WriteRegister(0x1000u, 1u << 6);
            Assert.That(mmu.ReadRegister(0x1000u), Is.EqualTo(pins | 1u << 6));
            mmu.WriteRegister(0x1000u, 0x01E0_0000u | 1u << 6);
            Assert.That(mmu.ReadRegister(0x1000u), Is.EqualTo(pins | 1u << 6));
        }

        [Test]
        public void Protection_UserAccessToSupervisorPageIsAPrivilegeViolation()
        {
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 6);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7);
            mmu.WriteRegister(0x000u, 1u);

            bool ok = mmu.Translate(0x0012_3456u, AccessKind.Read, AsiUserData, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.SupervisorViolation));
            Assert.That((mmu.ReadRegister(0x1300u) >> 2) & 7u, Is.EqualTo(3u), "Table 26: AT 0, ACC 6 is FT 3");
        }

        [Test]
        public void FaultRule_ReproducesTable26ForEveryAcc()
        {
            // The protection check uses the tag's permission bits (page 67); for every entry a walk
            // loads, the rule on those bits must give Table 26 (pages 85-86) cell for cell.
            for (int at = 0; at < 8; at++)
            {
                for (uint acc = 0; acc < 8; acc++)
                {
                    int expected = MicroSparcMmu.s_faultTypeByAccess[(at << 3) | (int)acc];
                    int actual = MicroSparc2Mmu.FaultTypeFromPermissions(MicroSparc2Mmu.LowerTagForAccess(acc), at);
                    Assert.That(actual, Is.EqualTo(expected), $"Table 26 AT {at}, ACC {acc}");
                }
            }
        }

        [Test]
        public void Flush_PageKeepsPtps_SegmentRemovesThemAndKeepsOtherPtes()
        {
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0x0012_3000u, 0x0045_6000u, acc: 1);
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 10u);   // counter held at 10: the walk's PTPs and PTE all land there
            mmu.WriteRegister(0x000u, 1u);
            // A PTP in entry 20 and an unrelated PTE in entry 21, written by ASI 6.
            mmu.WriteDiagnostic(0x350u, 0x0000_1008u | 7u);   // V, level 111
            mmu.WriteDiagnostic(0x150u, 0x2u);                // PTP
            mmu.WriteDiagnostic(0x354u, 0x00FF_F008u);        // VA 0x00FFF000, level 000
            mmu.WriteDiagnostic(0x154u, 0x1B0u);              // ACC 1 permissions
            mmu.WriteDiagnostic(0x054u, 0xE000_0006u);        // ACC 1

            mmu.Flush(0x0012_3000u);   // type 0
            mmu.ReadDiagnostic(0x350u, out uint ptpAfterPage);
            Assert.That(ptpAfterPage & 8u, Is.Not.Zero, "page 76: a page flush only removes matching PTEs");

            mmu.Flush(0x0080_0100u);   // type 1, a different segment
            mmu.ReadDiagnostic(0x350u, out uint ptpAfterSegment);
            mmu.ReadDiagnostic(0x354u, out uint pteAfterSegment);
            Assert.That(ptpAfterSegment & 8u, Is.Zero, "page 76: all other flushes remove all PTPs");
            Assert.That(pteAfterSegment & 8u, Is.Not.Zero, "Table 17: a segment flush keeps PTEs outside VA[31:18]");
        }

        // Page 76: these flushes remove "the PTEs and PTPs"; an IOPTE has its own (5.7.4, page 94).
        [TestCase(0x0012_3000u, Description = "page")]
        [TestCase(0x0012_3100u, Description = "segment")]
        [TestCase(0x0012_3200u, Description = "region")]
        [TestCase(0x0012_3300u, Description = "context")]
        public void Flush_LeavesAnIoEntry_AndRemovesThePteNextToIt(uint flushAddress)
        {
            MicroSparc2Mmu mmu = NewMmu();
            mmu.WriteDiagnostic(0x350u, 0x0012_3008u);   // entry 20: V, VA 0x00123000
            mmu.WriteDiagnostic(0x150u, 0x4u);           // the IO bit (Figure 5.36)
            mmu.WriteDiagnostic(0x354u, 0x0012_3008u);   // entry 21: a PTE for the same address
            mmu.WriteDiagnostic(0x154u, 0x1B0u);
            mmu.WriteDiagnostic(0x054u, 0xE000_0006u);

            mmu.Flush(flushAddress);

            mmu.ReadDiagnostic(0x350u, out uint io);
            mmu.ReadDiagnostic(0x354u, out uint pte);
            Assert.That(io, Is.EqualTo(0x0012_3008u));
            Assert.That(pte & 8u, Is.Zero);
        }

        // ASSUMPTION in FlushMatching: an entry that maps a larger area goes when it maps the address.
        [TestCase(0x0012_7000u, true, Description = "a page inside the 256 KB segment")]
        [TestCase(0x0016_3000u, false, Description = "a page of the next segment")]
        public void Flush_OfAPage_RemovesTheSegmentPteThatMapsIt(uint flushAddress, bool removed)
        {
            MicroSparc2Mmu mmu = NewMmu();
            _mem[ContextTable] = (Level1Table >> 4) | 1u;
            _mem[Level1Table] = (Level2Table >> 4) | 1u;
            _mem[Level2Table + (4u << 2)] = ((0x0040_0000u >> 12) << 8) | (1u << 2) | 2u;   // a PTE in level 2
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x1000u, 63u << 7);
            mmu.WriteRegister(0x000u, 1u);
            Assert.That(Translate(mmu, 0x0012_3000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0042_3000u));
            _mem[Level2Table + (4u << 2)] = ((0x0080_0000u >> 12) << 8) | (1u << 2) | 2u;

            mmu.Flush(flushAddress);

            Assert.That(Translate(mmu, 0x0012_3000u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(removed ? 0x0082_3000u : 0x0042_3000u));
        }

        [Test]
        public void Probe_Types0To3InvalidateAnUnnamedEntry_Throw()
        {
            MicroSparc2Mmu mmu = NewMmu();

            Assert.Throws<NotSupportedException>(() => mmu.Probe(0x0012_3000u), "page 77: which entry is invalidated is not given");
        }

        [Test]
        public void CpuAndDvmaLookups_PassOverTheOtherKindOfEntry_ForTheSameAddress()
        {
            // ASSUMPTION (BUGS.md, decided 2026-11-04): a CPU lookup passes over IOPTE entries and a
            // DVMA lookup passes over PTE entries; read from pages 67, 75, 76 and 94 and Figure 5.8.
            // The SS5 PROM maps VA 0xFFED9000 in both tables. Here the two tables give different
            // pages, so the test shows which table each lookup used.
            MicroSparc2Mmu mmu = NewMmu();
            BuildTables(0xFFED_9000u, 0x0045_6000u, acc: 1);
            // IOPTE (Figure 5.7) for DVMA page 0xED9 in a 16 MB range at IBAR PA 0x01000000 (page 115).
            _mem[0x0100_0000u + 0xED9u * 4] = (0x0077_7000u >> 4) | 0x4u | 0x2u;
            const uint Iocr = 0x1u;
            const uint Ibar = 0x0100_0000u >> 4;
            mmu.WriteRegister(0x100u, ContextTable >> 4);
            mmu.WriteRegister(0x000u, 1u);

            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 5u);   // WP 63, TC set, TLBRC 5
            Assert.That(mmu.TranslateIo(0xFFED_9040u, isWrite: false, Iocr, Ibar, out uint ioPa), Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(ioPa, Is.EqualTo(0x0077_7040u), "the IOPTE, loaded into entry 5");

            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 6u);   // TLBRC 6
            Assert.That(Translate(mmu, 0xFFED_9123u, AccessKind.Read, AsiSupervisorData), Is.EqualTo(0x0045_6123u),
                "the CPU lookup passes over the IOPTE in entry 5 and walks its own tables");
            mmu.ReadDiagnostic(0x314u, out uint upper5);
            mmu.ReadDiagnostic(0x114u, out uint lower5);
            Assert.That(upper5, Is.EqualTo(0xFFED_9008u), "entry 5 still holds the IOPTE tag, valid");
            Assert.That(lower5 & 0x4u, Is.EqualTo(0x4u), "entry 5 still has the IO bit (Figure 5.36)");

            // Entry 5 removed by the IOMMU address flush (page 94); entry 6 now holds the CPU PTE.
            mmu.FlushIoEntry(0xFFED_9000u);
            mmu.WriteRegister(0x1000u, 63u << 7 | 1u << 6 | 7u);   // TLBRC 7
            Assert.That(mmu.TranslateIo(0xFFED_9080u, isWrite: false, Iocr, Ibar, out ioPa), Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(ioPa, Is.EqualTo(0x0077_7080u), "the DVMA lookup passes over the CPU PTE in entry 6 and walks the IO table");
            mmu.ReadDiagnostic(0x31Cu, out uint upper7);
            Assert.That(upper7, Is.EqualTo(0xFFED_9008u), "the IOPTE was loaded again, into entry 7");
        }

        private MicroSparc2Mmu NewMmu()
        {
            MicroSparc2Mmu mmu = new MicroSparc2Mmu
            {
                PhysicalReadUInt32 = pa => _mem.TryGetValue(pa, out uint v) ? v : 0u,
                PhysicalWriteUInt32 = (pa, v) => _mem[pa] = v,
                ClockRead = () => _clock,
            };
            mmu.Reset();
            return mmu;
        }

        // An MMU whose clock moves on at every read, so each TLB load in one walk takes another
        // entry (the counter "is incremented by one during each CPU clock cycle", page 89).
        // reads[0] counts the table entries the walks read from memory.
        private MicroSparc2Mmu NewMmuWithTickingClock(out int[] reads)
        {
            int[] count = new int[1];
            reads = count;
            MicroSparc2Mmu mmu = new MicroSparc2Mmu
            {
                PhysicalReadUInt32 = pa => _mem.TryGetValue(pa, out uint v) ? v : 0u,
                PhysicalWriteUInt32 = (pa, v) => _mem[pa] = v,
                ClockRead = () => _clock++,
                TableWalkReadMade = pa => count[0]++,
            };
            mmu.Reset();
            return mmu;
        }

        // The TLB entry holding a PTP of a level (data word level 000, 100 or 110), or -1.
        private static int FindPtp(MicroSparc2Mmu mmu, int level)
        {
            uint code = level == 2 ? 6u : level == 1 ? 4u : 0u;
            for (int i = 0; i < 64; i++)
            {
                mmu.ReadDiagnostic((uint)i << 2, out uint data);
                mmu.ReadDiagnostic(0x100u + ((uint)i << 2), out uint lower);
                if ((lower & 2u) != 0 && (data & 3u) == 1u && (data >> 29) == code)
                {
                    return i;
                }
            }
            return -1;
        }

        // Clears V in the upper tag of the PTP of a level (Table 41: ASI 6 at 0x300 + 4n).
        private static void InvalidatePtps(MicroSparc2Mmu mmu, int level)
        {
            int entry = FindPtp(mmu, level);
            Assert.That(entry, Is.Not.EqualTo(-1), $"a level {level} PTP is in the TLB");
            mmu.ReadDiagnostic(0x300u + ((uint)entry << 2), out uint upper);
            mmu.WriteDiagnostic(0x300u + ((uint)entry << 2), upper & ~8u);
        }

        // Maps one 4 KB page in context 0 through all three levels.
        private void BuildTables(uint va, uint pa, uint acc)
        {
            _mem[ContextTable] = (Level1Table >> 4) | 1u;
            _mem[Level1Table + ((va >> 24) << 2)] = (Level2Table >> 4) | 1u;
            _mem[Level2Table + (((va >> 18) & 0x3Fu) << 2)] = (Level3Table >> 4) | 1u;
            _mem[Level3Table + (((va >> 12) & 0x3Fu) << 2)] = ((pa >> 12) << 8) | (acc << 2) | 2u;
        }

        private static uint Translate(MicroSparc2Mmu mmu, uint va, AccessKind kind, int asi)
        {
            Assert.That(mmu.Translate(va, kind, asi, out uint pa, out _, out TranslationFault fault), Is.True, $"fault {fault}");
            return pa;
        }
    }
}
