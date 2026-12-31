//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// SRMMU access checks, fault registers and probe, each one taken from The SPARC
    /// Architecture Manual, Version 8, Appendix H.
    /// </summary>
    /// <remarks>
    /// Expected values are typed in from the manual, not computed from the chip:
    ///  - H.3.3 ACC table and the H.5 FT table (p. 257) for the permission checks.
    ///  - Figure H-13 for the fault status register layout and the H.5 overwrite rules.
    ///  - Table H-4 (p. 252) for what a probe returns.
    /// </remarks>
    [TestFixture]
    public class SrmmuSpecTests
    {
        private const uint ContextTable = 0x0100_0000u;
        private const uint L1Table = 0x0100_1000u;
        private const uint L2Table = 0x0100_2000u;
        private const uint L3Table = 0x0100_3000u;
        private const uint Frame = 0x1234_5000u;

        // A VA whose L1, L2 and L3 indexes are all zero, so every entry sits at its table base.
        private const uint Va = 0x0000_0456u;

        // The FT table of V8 Appendix H.5, PTE.V = 1, as printed: rows AT 0..7,
        // columns ACC 0..7, "." where the manual prints "<" (access allowed).
        private static readonly string[] s_manualFtRows =
        {
            "....2.33",
            "....2...",
            "22...233",
            "22...2..",
            "2.2.2233",
            "2.2.2.2.",
            "222.2233",
            "222.222.",
        };

        private Dictionary<uint, uint> _mem = null!;

        [SetUp]
        public void SetUp() => _mem = new Dictionary<uint, uint>();

        [Test]
        public void PermissionCheck_EveryAccessTypeAndAcc_MatchesTheManualTable()
        {
            for (int at = 0; at < 8; at++)
            {
                for (int acc = 0; acc < 8; acc++)
                {
                    _mem.Clear();
                    BuildThreeLevelTree(Pte(Frame, acc));
                    Srmmu mmu = NewMmu();
                    AccessFor(at, out AccessKind kind, out int asi);

                    bool ok = mmu.Translate(Va, kind, asi, out uint pa, out _, out TranslationFault fault);

                    char cell = s_manualFtRows[at][acc];
                    string where = $"AT {at}, ACC {acc}";
                    if (cell == '.')
                    {
                        Assert.That(ok, Is.True, where + " is allowed");
                        Assert.That(pa, Is.EqualTo(Frame | Va), where);
                        Assert.That(mmu.FaultStatus, Is.EqualTo(0u), where + ": no fault recorded");
                    }
                    else
                    {
                        uint ft = (uint)(cell - '0');
                        Assert.That(ok, Is.False, where + " must fault");
                        Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: at, ft: ft)), where);
                        Assert.That(mmu.FaultAddress, Is.EqualTo(Va), where + ": FAR holds the VA");
                        Assert.That(fault, Is.EqualTo(ft == 3 ? TranslationFault.SupervisorViolation : TranslationFault.ProtectionError), where);
                    }
                }
            }
        }

        [Test]
        public void InvalidEntryAtLevel1_IsInvalidAddressErrorWithLevel1()
        {
            Write(ContextTable, Ptd(L1Table));
            Write(L1Table, 0u);
            Srmmu mmu = NewMmu();

            bool ok = mmu.Translate(Va, AccessKind.Write, 0x0A, out _, out _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 1, at: 4, ft: 1)), "Store to user data, FT 1, L 1");
        }

        [Test]
        public void PtdInALevel3Table_IsTranslationError()
        {
            BuildThreeLevelTree(Ptd(L1Table));
            Srmmu mmu = NewMmu();

            bool ok = mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _);

            Assert.That(ok, Is.False, "H.5: a PTD found in a level-3 page table is a translation error");
            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 1, ft: 4)));
        }

        [Test]
        public void ReservedEntryType_IsTranslationErrorAtItsLevel()
        {
            Write(ContextTable, Ptd(L1Table));
            Write(L1Table, Ptd(L2Table));
            Write(L2Table, 0x0000_0003u);
            Srmmu mmu = NewMmu();

            bool ok = mmu.Translate(Va, AccessKind.InstructionFetch, 0x09, out _, out _, out _);

            Assert.That(ok, Is.False, "H.5: a PTE with ET = 3 is a translation error");
            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 2, at: 3, ft: 4)));
        }

        [Test]
        public void PteInTheContextTable_MapsTheWhole4GBLinearly()
        {
            // H.3.3: "If a PTE is found in the Context Table ... the address translation
            // process stops and that PTE is used." A PTE there maps 4 GB, so with
            // PPN 0 every VA maps to the same PA.
            Write(ContextTable, Pte(0u, acc: 3));
            Srmmu mmu = NewMmu();

            bool ok = mmu.Translate(0x8765_4321u, AccessKind.Read, 0x0B, out uint pa, out int space, out _);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x8765_4321u));
            Assert.That(space, Is.EqualTo(0));
        }

        [Test]
        public void ReadingTheFaultStatusRegister_ClearsItButNotTheFaultAddress()
        {
            BuildThreeLevelTree(0u);
            Srmmu mmu = NewMmu();
            mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _);

            uint fsr = mmu.ReadControlRegister(0x0300u);
            Assert.That(fsr, Is.EqualTo(Fsr(level: 3, at: 1, ft: 1)));
            Assert.That(mmu.ReadControlRegister(0x0300u), Is.EqualTo(0u), "H.5: reading the FSR clears it");
            Assert.That(mmu.ReadControlRegister(0x0400u), Is.EqualTo(Va), "The FAR is not cleared by the FSR read");
        }

        [Test]
        public void WritesToFaultStatusAndFaultAddress_AreIgnored()
        {
            BuildThreeLevelTree(0u);
            Srmmu mmu = NewMmu();
            mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _);
            uint fsr = mmu.FaultStatus;

            mmu.WriteControlRegister(0x0300u, 0u);
            mmu.WriteControlRegister(0x0400u, 0xDEAD_BEEFu);

            Assert.That(mmu.FaultStatus, Is.EqualTo(fsr), "H.5: writes to the FSR are ignored");
            Assert.That(mmu.FaultAddress, Is.EqualTo(Va), "H.6: writes to the FAR are ignored");
        }

        [Test]
        public void SecondDataFault_SetsOverwrite()
        {
            BuildThreeLevelTree(0u);
            Srmmu mmu = NewMmu();

            mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _);
            mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _);

            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 5, ft: 1) | 1u),
                "H.5: OW is set when the FSR is written twice by faults of the same class");
        }

        [Test]
        public void InstructionFault_DoesNotOverwriteADataFault()
        {
            BuildThreeLevelTree(0u);
            Srmmu mmu = NewMmu();

            mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _);
            mmu.Translate(Va, AccessKind.InstructionFetch, 0x09, out _, out _, out _);

            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 1, ft: 1)),
                "H.5: an instruction access fault may not overwrite a data access fault");
        }

        [Test]
        public void DataFault_OverwritesAnInstructionFaultAndClearsOverwrite()
        {
            BuildThreeLevelTree(0u);
            Srmmu mmu = NewMmu();

            mmu.Translate(Va, AccessKind.InstructionFetch, 0x09, out _, out _, out _);
            mmu.Translate(Va, AccessKind.InstructionFetch, 0x09, out _, out _, out _);
            Assert.That(mmu.FaultStatus & 1u, Is.EqualTo(1u), "Two instruction faults set OW");

            mmu.Translate(Va, AccessKind.Write, 0x0A, out _, out _, out _);

            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 4, ft: 1)),
                "H.5: data fault status over instruction fault status clears OW");
        }

        [Test]
        public void RefusedAccess_DoesNotSetReferencedOrModified()
        {
            uint pte = Pte(Frame, acc: 0);     // read only
            BuildThreeLevelTree(pte);
            Srmmu mmu = NewMmu();

            bool ok = mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _);

            Assert.That(ok, Is.False);
            Assert.That(Read(L3Table), Is.EqualTo(pte), "H.7: only a successful translation sets R and M");
        }

        [Test]
        public void TlbHit_IsCheckedAgainstTheAccessType()
        {
            // ACC 6: user no access, supervisor read/execute.
            BuildThreeLevelTree(Pte(Frame, acc: 6));
            Srmmu mmu = NewMmu();
            mmu.TlbEnabled = true;

            Assert.That(mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _), Is.True, "Supervisor read fills the TLB");
            bool ok = mmu.Translate(Va, AccessKind.Read, 0x0A, out _, out _, out _);

            Assert.That(ok, Is.False, "A user read of an ACC 6 page must fault even when the page is in the TLB");
            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 0, ft: 3)));
        }

        [Test]
        public void SecondStoreToAPage_DoesNotReadTheTablesAgain()
        {
            BuildThreeLevelTree(Pte(Frame, acc: 1));
            Srmmu mmu = NewMmu();
            mmu.TlbEnabled = true;
            int reads = 0;
            mmu.PhysicalReadUInt32 = pa => { reads++; return Read(pa); };

            Assert.That(mmu.Translate(Va, AccessKind.Read, 0x0B, out _, out _, out _), Is.True);
            Assert.That(Read(L3Table) & 0x60u, Is.EqualTo(0x20u), "a read sets R only");
            reads = 0;
            Assert.That(mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _), Is.True);
            Assert.That(reads, Is.EqualTo(4), "the first store walks: context table, L1, L2, L3");
            Assert.That(Read(L3Table) & 0x60u, Is.EqualTo(0x60u), "H.7: a successful write also sets M");
            reads = 0;
            Assert.That(mmu.Translate(Va + 4, AccessKind.Write, 0x0B, out uint pa2, out _, out _), Is.True);

            Assert.That(pa2, Is.EqualTo(Frame | (Va + 4)));
            Assert.That(reads, Is.EqualTo(0), "M is set already: nothing to do in the tables");
        }

        [Test]
        public void StoreAfterSoftwareClearedM_SetsItAgain()
        {
            uint pte = Pte(Frame, acc: 1);
            BuildThreeLevelTree(pte);
            Srmmu mmu = NewMmu();
            mmu.TlbEnabled = true;
            Assert.That(mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _), Is.True);

            // The program clears R and M in memory; the bus tells the MMU of the write.
            Write(L3Table, pte);
            mmu.OnBusWrite(L3Table, 0, 0, isWrite: true, "RAM", default);
            Assert.That(mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _), Is.True);

            Assert.That(Read(L3Table) & 0x60u, Is.EqualTo(0x60u));
        }

        [Test]
        public void StoreToARememberedPage_IsCheckedAgainstTheAccessType()
        {
            // ACC 5: user read only, supervisor read and write (H.3.3).
            BuildThreeLevelTree(Pte(Frame, acc: 5));
            Srmmu mmu = NewMmu();
            mmu.TlbEnabled = true;
            Assert.That(mmu.Translate(Va, AccessKind.Write, 0x0B, out _, out _, out _), Is.True, "a supervisor store");

            bool ok = mmu.Translate(Va, AccessKind.Write, 0x0A, out _, out _, out _);

            Assert.That(ok, Is.False, "a user store must fault although the page is remembered as written");
            Assert.That(mmu.FaultStatus, Is.EqualTo(Fsr(level: 3, at: 4, ft: 2)));
        }

        [Test]
        public void TestAddressAndTranslateAtContext_DoNotTouchTheFaultRegisters()
        {
            BuildThreeLevelTree(Pte(Frame, acc: 0));
            Srmmu mmu = NewMmu();

            Assert.That(mmu.TestAddress(Va, AccessKind.Write, 0x0B, out _, out _, out _), Is.False);
            Assert.That(mmu.TranslateAtContext(Va, AccessKind.Write, 0x0B, -1, out _, out _, out _), Is.False);

            Assert.That(mmu.FaultStatus, Is.EqualTo(0u));
            Assert.That(mmu.FaultAddress, Is.EqualTo(0u));
        }

        [Test]
        public void NoFaultBit_IsControlRegisterBit1()
        {
            Srmmu mmu = new Srmmu();

            mmu.ControlRegister = 0x0000_4001u;
            Assert.That(mmu.NoFault, Is.False, "Bit 14 is inside SC, not NF (Figure H-10)");

            mmu.ControlRegister = 0x0000_0003u;
            Assert.That(mmu.NoFault, Is.True, "NF is bit 1 (Figure H-10)");
        }

        [Test]
        public void Probe_ThreeLevelTree_ReturnsTheEntryAtTheProbedLevel()
        {
            uint pte = Pte(Frame, acc: 2);
            BuildThreeLevelTree(pte);
            Srmmu mmu = NewMmu();

            Assert.That(mmu.Probe(0x000u), Is.EqualTo(pte), "Type 0 (page): the level-3 PTE");
            Assert.That(mmu.Probe(0x100u), Is.EqualTo(Ptd(L3Table)), "Type 1 (segment): the level-2 PTD");
            Assert.That(mmu.Probe(0x200u), Is.EqualTo(Ptd(L2Table)), "Type 2 (region): the level-1 PTD");
            Assert.That(mmu.Probe(0x300u), Is.EqualTo(Ptd(L1Table)), "Type 3 (context): the context table PTD");
            Assert.That(mmu.Probe(0x400u), Is.EqualTo(pte), "Type 4 (entire): the PTE");
            Assert.That(mmu.Probe(0x500u), Is.EqualTo(0u), "Type 5: reserved");
            Assert.That(Read(L3Table), Is.EqualTo(pte), "A probe does not set R");
            Assert.That(mmu.FaultStatus, Is.EqualTo(0u), "A probe does not record a fault");
        }

        [Test]
        public void Probe_InvalidLevel3Entry_PageProbeReturnsItAndEntireProbeReturnsZero()
        {
            uint invalid = 0x1234_5670u;      // ET = 0, other bits non-zero
            BuildThreeLevelTree(invalid);
            Srmmu mmu = NewMmu();

            Assert.That(mmu.Probe(0x000u), Is.EqualTo(invalid), "Table H-4 type 0, level 3, inv: the entry itself");
            Assert.That(mmu.Probe(0x400u), Is.EqualTo(0u), "Table H-4 type 4, level 3, inv: 0");
        }

        [Test]
        public void Probe_ReservedOrPtdAtLevel3_ReturnsZero()
        {
            BuildThreeLevelTree(0x0000_0003u);
            Srmmu mmu = NewMmu();
            Assert.That(mmu.Probe(0x000u), Is.EqualTo(0u), "Table H-4 type 0, level 3, res: 0");

            _mem.Clear();
            BuildThreeLevelTree(Ptd(L1Table));
            mmu = NewMmu();
            Assert.That(mmu.Probe(0x000u), Is.EqualTo(0u), "Table H-4 type 0, level 3, PTD: 0");
            Assert.That(mmu.Probe(0x400u), Is.EqualTo(0u), "Table H-4 type 4, level 3, PTD: 0");
        }

        [Test]
        public void Probe_PteAtLevel2_PageProbeReturnsZeroSegmentAndEntireReturnIt()
        {
            uint pte = Pte(0x1200_0000u, acc: 1);
            Write(ContextTable, Ptd(L1Table));
            Write(L1Table, Ptd(L2Table));
            Write(L2Table, pte);
            Srmmu mmu = NewMmu();

            Assert.That(mmu.Probe(0x000u), Is.EqualTo(0u), "Table H-4 type 0, level 2, PTE: 0");
            Assert.That(mmu.Probe(0x100u), Is.EqualTo(pte), "Table H-4 type 1, level 2, PTE: the entry");
            Assert.That(mmu.Probe(0x400u), Is.EqualTo(pte), "Table H-4 type 4, level 2, PTE: the entry");
        }

        private static void AccessFor(int at, out AccessKind kind, out int asi)
        {
            // AT (Figure H-13): bit 2 store, bit 1 instruction space, bit 0 supervisor.
            bool store = (at & 4) != 0;
            bool instruction = (at & 2) != 0;
            bool supervisor = (at & 1) != 0;
            kind = store ? AccessKind.Write : (instruction ? AccessKind.InstructionFetch : AccessKind.Read);
            asi = instruction ? (supervisor ? 0x09 : 0x08) : (supervisor ? 0x0B : 0x0A);
        }

        private static uint Fsr(int level, int at, uint ft)
            => ((uint)level << 8) | ((uint)at << 5) | (ft << 2) | 0x2u;   // FAV set

        private static uint Ptd(uint tablePa) => ((tablePa >> 4) & ~3u) | 1u;

        private static uint Pte(uint framePa, int acc) => ((framePa >> 4) & 0xFFFF_FF00u) | ((uint)acc << 2) | 2u;

        private void BuildThreeLevelTree(uint level3Entry)
        {
            Write(ContextTable, Ptd(L1Table));
            Write(L1Table, Ptd(L2Table));
            Write(L2Table, Ptd(L3Table));
            Write(L3Table, level3Entry);
        }

        private Srmmu NewMmu()
        {
            Srmmu mmu = new Srmmu();
            mmu.PhysicalReadUInt32 = Read;
            mmu.PhysicalWriteUInt32 = Write;
            mmu.ContextTablePointer = ContextTable >> 4;
            mmu.ContextNumber = 0;
            mmu.ControlRegister = 1;          // E = 1
            mmu.TlbEnabled = false;
            return mmu;
        }

        private uint Read(uint pa) => _mem.TryGetValue(pa, out uint v) ? v : 0u;

        private void Write(uint pa, uint v) => _mem[pa] = v;
    }
}
