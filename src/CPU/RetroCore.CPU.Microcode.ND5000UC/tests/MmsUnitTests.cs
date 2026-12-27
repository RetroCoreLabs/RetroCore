//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates the <see cref="MmsUnit"/> capability -> PST -> PTE walk against the DOCUMENTED
    /// ND-500 three-level model. The tables are hand-built in flat guest memory here, so these
    /// tests prove the unit matches the spec/nd500x model - they do NOT prove it matches real B30
    /// hardware translation (no such trace exists yet; see the MmsUnit remarks).
    /// </summary>
    /// <remarks>
    /// Layout used by these tests (all byte addresses into one flat <see cref="ArrayMicroMemory"/>):
    /// <list type="bullet">
    /// <item>PCB base 0x1000, domain 0 (pcb_dc[] at +64, pcb_pc[] at +0).</item>
    /// <item>PST base 0x2000 (4-byte big-endian PSTEs).</item>
    /// <item>Page tables + data pages placed at page-aligned addresses above 0x4000.</item>
    /// </list>
    /// All multi-byte writes go through <see cref="ArrayMicroMemory.Write"/> so byte order matches
    /// the unit's reads exactly.
    /// </remarks>
    [TestFixture]
    public class MmsUnitTests
    {
        private const uint PcbBase = 0x1000;
        private const uint PstBase = 0x2000;

        /// <summary>Builds a PSTE word: bits 31-30 = index mode, bits 29-0 = pfn (nd500x/hardware
        /// layout, CONFIRMED vs the real B30 PST 2026-08-17 - was wrongly bits 1-0 / 31-2).</summary>
        private static uint Pste(uint mode, uint pfn) => ((mode & 0x3) << 30) | (pfn & 0x3FFFFFFF);

        /// <summary>Builds a PTE word: bit 31 = write-protection (read-only), bits 29-0 = pfn
        /// (nd500x nd500_mmu.c:1317-1319).</summary>
        private static uint Pte(uint pfn, bool readOnly) => (pfn & 0x3FFFFFFF) | (readOnly ? (1u << 31) : 0u);

        /// <summary>Writes a 16-bit capability halfword into pcb_dc[segment] for a domain.</summary>
        private static void SetDataCap(ArrayMicroMemory mem, uint domain, uint segment, ushort cap)
        {
            uint addr = PcbBase + (domain * MmsUnit.PcbStride) + MmsUnit.PcbDataCapOffset + (segment * 2u);
            mem.Write(addr, 2, cap);
        }

        /// <summary>Writes a 16-bit capability halfword into pcb_pc[segment] for a domain.</summary>
        private static void SetProgramCap(ArrayMicroMemory mem, uint domain, uint segment, ushort cap)
        {
            uint addr = PcbBase + (domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (segment * 2u);
            mem.Write(addr, 2, cap);
        }

        /// <summary>Writes a 4-byte PSTE at PST[psn].</summary>
        private static void SetPste(ArrayMicroMemory mem, uint psn, uint word)
        {
            mem.Write(PstBase + (psn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize,word);
        }

        private static MmsUnit BuildUnit() => new MmsUnit { Enabled = true, PstBase = PstBase, PcbBase = PcbBase };

        /// <summary>
        /// AZI (direct) segment: the PSTE PFN is the physical page and only the 11-bit offset is
        /// applied. A data-cap with write-permit, PSN 5, PFN 0x100 -> physical (0x100 &lt;&lt; 11) | offset.
        /// </summary>
        [Test]
        public void Azi_DirectSegment_MapsOffsetOntoPstePfn()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5, pfn = 0x100;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, pfn));

            // VA: segment 3, page index 0, offset 0x123.
            uint va = (segment << 27) | 0x123;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Success, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo((pfn << MmsUnit.PageShift) | 0x123u));
        }

        /// <summary>AZI with a non-zero page index runs off the single page -> page fault.</summary>
        [Test]
        public void Azi_NonZeroPageIndex_PageFaults()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, 0x100));

            // L2 index bit set (bit 11) -> beyond the single page.
            uint va = (segment << 27) | (1u << 11);
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.PageFault));
            Assert.That(r.TrapNumber, Is.EqualTo(MmsUnit.TrapPageFault));
        }

        /// <summary>
        /// ASI (single-level) segment: PSTE PFN is the page table; the L2 index selects the PTE;
        /// the PTE PFN is the physical page.
        /// </summary>
        [Test]
        public void Asi_SingleLevel_WalksPageTable()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x400000);
            const uint domain = 0, segment = 2, psn = 7;
            const uint pageTablePfn = 0x40;   // page table at 0x40 << 11 = 0x20000
            const uint dataPfn = 0x333;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAsi, pageTablePfn));

            uint l2Index = 9;
            uint pteAddr = (pageTablePfn << MmsUnit.PageShift) + (l2Index * MmsUnit.EntrySize);
            mem.Write(pteAddr, (int)MmsUnit.EntrySize,Pte(dataPfn, readOnly: false));

            uint va = (segment << 27) | (l2Index << 11) | 0x55;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Success, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo((dataPfn << MmsUnit.PageShift) | 0x55u));
        }

        /// <summary>ASI with a not-present PTE (PFN == 0) -> page fault.</summary>
        [Test]
        public void Asi_NotPresentPte_PageFaults()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x400000);
            const uint domain = 0, segment = 2, psn = 7, pageTablePfn = 0x40;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAsi, pageTablePfn));
            // Leave the PTE zero -> PFN 0 -> not present.

            uint va = (segment << 27) | (3u << 11);
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.PageFault));
        }

        /// <summary>ASI write to a read-only PTE -> protection violation.</summary>
        [Test]
        public void Asi_WriteToReadOnlyPage_ProtectionViolation()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x400000);
            const uint domain = 0, segment = 2, psn = 7, pageTablePfn = 0x40, dataPfn = 0x333;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAsi, pageTablePfn));

            uint l2Index = 4;
            uint pteAddr = (pageTablePfn << MmsUnit.PageShift) + (l2Index * MmsUnit.EntrySize);
            mem.Write(pteAddr, (int)MmsUnit.EntrySize,Pte(dataPfn, readOnly: true));

            uint va = (segment << 27) | (l2Index << 11);
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: true, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.ProtectionViolation));
            Assert.That(r.TrapNumber, Is.EqualTo(MmsUnit.TrapProtectionViolation));
        }

        /// <summary>
        /// ADI (two-level) segment: PSTE PFN is the L1 table; L1 index selects the L1 PTE whose
        /// PFN is the L2 table; L2 index selects the leaf PTE.
        /// </summary>
        [Test]
        public void Adi_TwoLevel_WalksBothTables()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x800000);
            const uint domain = 1, segment = 4, psn = 9;
            const uint l1TablePfn = 0x50;    // 0x28000
            const uint l2TablePfn = 0x60;    // 0x30000
            const uint dataPfn = 0x777;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAdi, l1TablePfn));

            uint l1Index = 2;
            uint l2Index = 5;
            uint l1PteAddr = (l1TablePfn << MmsUnit.PageShift) + (l1Index * MmsUnit.EntrySize);
            mem.Write(l1PteAddr, (int)MmsUnit.EntrySize,Pte(l2TablePfn, readOnly: false));
            uint l2PteAddr = (l2TablePfn << MmsUnit.PageShift) + (l2Index * MmsUnit.EntrySize);
            mem.Write(l2PteAddr, (int)MmsUnit.EntrySize,Pte(dataPfn, readOnly: false));

            uint va = (segment << 27) | (l1Index << 20) | (l2Index << 11) | 0x7FF;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: true, isInstruction: false);

            Assert.That(r.Success, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo((dataPfn << MmsUnit.PageShift) | 0x7FFu));
        }

        /// <summary>ADI with a not-present L1 PTE (L2 table absent) -> page fault.</summary>
        [Test]
        public void Adi_NotPresentL1_PageFaults()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x800000);
            const uint domain = 1, segment = 4, psn = 9, l1TablePfn = 0x50;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAdi, l1TablePfn));
            // Leave the L1 PTE zero.

            uint va = (segment << 27) | (2u << 20) | (5u << 11);
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.PageFault));
        }

        /// <summary>A data write to a segment whose capability lacks DC_WRP -> protection violation,
        /// before any PST/PTE access.</summary>
        [Test]
        public void DataWrite_WithoutWritePermit_ProtectionViolation()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5;
            // Capability has PSN but NO DC_WRP bit.
            SetDataCap(mem, domain, segment, (ushort)psn);
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, 0x100));

            uint va = segment << 27;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: true, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.ProtectionViolation));
        }

        /// <summary>A read without DC_WRP is still allowed (write permit only gates writes).</summary>
        [Test]
        public void DataRead_WithoutWritePermit_Allowed()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5, pfn = 0x100;
            SetDataCap(mem, domain, segment, (ushort)psn);
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, pfn));

            uint va = (segment << 27) | 0x10;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: false);

            Assert.That(r.Success, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo((pfn << MmsUnit.PageShift) | 0x10u));
        }

        /// <summary>An instruction fetch uses pcb_pc[], not pcb_dc[]; a data-cap for the same
        /// segment must not satisfy it.</summary>
        [Test]
        public void InstructionFetch_UsesProgramCapability()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 6;
            const uint dataPsn = 5, progPsn = 11;
            const uint dataPfn = 0x100, progPfn = 0x200;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | dataPsn));
            SetProgramCap(mem, domain, segment, (ushort)progPsn);
            SetPste(mem, dataPsn, Pste(MmsUnit.PsAzi, dataPfn));
            SetPste(mem, progPsn, Pste(MmsUnit.PsAzi, progPfn));

            uint va = (segment << 27) | 0x40;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: true);

            Assert.That(r.Success, Is.True);
            // Must have resolved through the PROGRAM capability's PFN, not the data one.
            Assert.That(r.PhysicalAddress, Is.EqualTo((progPfn << MmsUnit.PageShift) | 0x40u));
        }

        /// <summary>An indirect (inter-domain call) PROGRAM capability with PC_OMC CLEAR is
        /// surfaced as fault information code 7 - a call WITHIN this machine. Indirect is a
        /// program-capability concept only; bit 15 on a DATA capability is DC_WRP, not the type
        /// bit.</summary>
        [Test]
        public void IndirectProgramCapability_WithoutOtherMachineBit_IsWithinMachine()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3;
            // 0x42 = domain 2, segment 2 in the PC_DOM/PC_SEG layout; PC_OMC is clear.
            SetProgramCap(mem, domain, segment, (ushort)(MmsUnit.CapTypeIndirectBit | 0x42));

            uint va = segment << 27;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: true);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.IndirectWithinMachine));
            Assert.That(r.Success, Is.False);
        }

        /// <summary>An indirect PROGRAM capability with PC_OMC SET is surfaced as fault information
        /// code 6 - "indirect capability to another computer", the ND-100 / SINTRAN side. This is
        /// the bit that marks a monitor-call target; collapsing it into the within-machine case
        /// discarded the only signal that distinguishes the two.</summary>
        /// <remarks>
        /// The shape asserted here is the real SINTRAN trampoline: RetroCore's own macro CPU builds
        /// exactly this capability for the ND-100 seam - see <c>MMUConfiguration.cs:767</c> ("Add
        /// ND-100 communication segment (segment 31 with PC_OMC)") and
        /// <c>CpuND500.Loader.cs:2230</c>, which composes <c>PC_IND | PC_OMC | domain | segment</c>.
        /// </remarks>
        [Test]
        public void IndirectProgramCapability_WithOtherMachineBit_IsOtherMachine()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 31; // segment 31 = the SINTRAN monitor trampoline
            SetProgramCap(mem, domain, segment,
                (ushort)(MmsUnit.CapTypeIndirectBit | MmsUnit.CapOtherMachineBit | segment));

            uint va = segment << 27;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: false, isInstruction: true);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.IndirectOtherMachine));
            Assert.That(r.Success, Is.False);
        }

        /// <summary>The two indirect kinds are told apart by PC_OMC ALONE - the same capability
        /// with only bit 14 flipped must produce different outcomes. Without this, a walk that
        /// hard-coded either answer would still pass both single-case tests above.</summary>
        [Test]
        public void IndirectProgramCapability_OtherMachineBitAloneDecidesTheFaultCode()
        {
            const uint domain = 0, segment = 3;
            const ushort baseCap = MmsUnit.CapTypeIndirectBit | 0x42;

            ArrayMicroMemory withoutOmc = new ArrayMicroMemory(0x100000);
            SetProgramCap(withoutOmc, domain, segment, baseCap);

            ArrayMicroMemory withOmc = new ArrayMicroMemory(0x100000);
            SetProgramCap(withOmc, domain, segment, (ushort)(baseCap | MmsUnit.CapOtherMachineBit));

            uint va = segment << 27;
            MmsResult a = BuildUnit().Translate(withoutOmc, va, domain, isWrite: false, isInstruction: true);
            MmsResult b = BuildUnit().Translate(withOmc, va, domain, isWrite: false, isInstruction: true);

            Assert.That(a.Kind, Is.EqualTo(MmsFaultKind.IndirectWithinMachine));
            Assert.That(b.Kind, Is.EqualTo(MmsFaultKind.IndirectOtherMachine));
            Assert.That(a.Kind, Is.Not.EqualTo(b.Kind), "PC_OMC must be what discriminates the two codes");
        }

        /// <summary>Bit 14 is PC_OMC only on a PROGRAM capability. On a DATA capability that bit is
        /// "parameter access" (ND-05.020.01's Data Segment Capability layout: write permitted /
        /// parameter access / shared segment / 13-bit PST index), so a data access with it set must
        /// resolve normally and never be diverted to an indirect fault.</summary>
        [Test]
        public void DataCapabilityBit14_IsNotOtherMachine()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5, pfn = 0x100;
            SetDataCap(mem, domain, segment,
                (ushort)(MmsUnit.DcWritePermitBit | MmsUnit.CapOtherMachineBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, pfn));

            uint va = (segment << 27) | 0x20;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: true, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.None));
            Assert.That(r.PhysicalAddress, Is.EqualTo((pfn << MmsUnit.PageShift) | 0x20u));
        }

        /// <summary>Bit 15 on a DATA capability is DC_WRP (write-permit), NOT an indirect type
        /// bit - a data read/write with it set must resolve normally, never as indirect.</summary>
        [Test]
        public void DataCapabilityBit15_IsWritePermit_NotIndirect()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x100000);
            const uint domain = 0, segment = 3, psn = 5, pfn = 0x100;
            SetDataCap(mem, domain, segment, (ushort)(MmsUnit.DcWritePermitBit | psn));
            SetPste(mem, psn, Pste(MmsUnit.PsAzi, pfn));

            uint va = (segment << 27) | 0x10;
            MmsResult r = BuildUnit().Translate(mem, va, domain, isWrite: true, isInstruction: false);

            Assert.That(r.Kind, Is.EqualTo(MmsFaultKind.None));
            Assert.That(r.PhysicalAddress, Is.EqualTo((pfn << MmsUnit.PageShift) | 0x10u));
        }
    }
}
