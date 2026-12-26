//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Common.Tests
{
    /// <summary>
    /// Mandatory translator fixtures (retrocore-cpu-mmu) for the shared <see cref="Nd500Mmu"/>:
    /// hand-built PCB/PST/PTE tables in a flat physical memory, asserting the three-level
    /// capability -&gt; PST -&gt; PTE walk. Guest-memory model (all three levels read from memory).
    /// </summary>
    [TestFixture]
    public class Nd500MmuTests
    {
        // Flat big-endian physical memory implementing the walk seam.
        private sealed class FlatMem : IPhysicalMemory
        {
            public readonly byte[] Bytes;
            public FlatMem(int size) { Bytes = new byte[size]; }

            public uint Read(uint addr, int width)
            {
                uint v = 0;
                for (int i = 0; i < width; i++) { v = (v << 8) | Bytes[addr + i]; }
                return v;
            }

            public void Write(uint addr, int width, uint value)
            {
                for (int i = width - 1; i >= 0; i--) { Bytes[addr + (uint)i] = (byte)value; value >>= 8; }
            }
        }

        private const uint PcbBase = 0x1000;
        private const uint PstBase = 0x4000;
        private const int MemSize = 0x30000;

        private static uint Va(uint seg, uint l1, uint l2, uint offset)
            => (seg << 27) | (l1 << 20) | (l2 << 11) | offset;

        // PCB cap slot: base + domain*256 + (instr?0:64) + seg*2.
        private static void SetCap(FlatMem m, uint domain, bool instr, uint seg, ushort cap)
            => m.Write(PcbBase + domain * 256 + (instr ? 0u : 64u) + seg * 2u, 2, cap);

        private static void SetPste(FlatMem m, uint psn, uint word) => m.Write(PstBase + psn * 4u, 4, word);

        private static void SetPte(FlatMem m, uint tablePfn, uint index, uint word)
            => m.Write((tablePfn << 11) + index * 4u, 4, word);

        private static Nd500Mmu NewMmu(FlatMem m) => new Nd500Mmu(m)
        {
            PcbBase = PcbBase,
            PstBase = PstBase,
            ProgramMmuEnabled = true,
            DataMmuEnabled = true,
            CurrentDomain = 1,
        };

        [Test]
        public void TranslateIdentity_WhenMmuDisabled()
        {
            Nd500Mmu mmu = new Nd500Mmu(new FlatMem(0x100)) { ProgramMmuEnabled = false, DataMmuEnabled = false };
            bool ok = mmu.Translate(0x1234_5678, AccessKind.Read, 0, out uint pa, out int space, out TranslationFault f);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x1234_5678u), "MMU off -> identity");
            Assert.That(f, Is.EqualTo(TranslationFault.None));
            Assert.That(space, Is.EqualTo((int)Nd500Space.Data));
        }

        [Test]
        public void TranslatePageHit_Asi()
        {
            FlatMem m = new FlatMem(MemSize);
            // domain 1, data seg 2 -> PSN 7 (DC_WRP set); PSTE ASI -> page-table pfn 0x40; PTE[5] -> page 0x50.
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));       // mode ASI(1), pt pfn 0x40
            SetPte(m, 0x40, 5, 0x50u << 2);         // page pfn 0x50, RW
            Nd500Mmu mmu = NewMmu(m);

            bool ok = mmu.Translate(Va(2, 0, 5, 0x10), AccessKind.Read, 0, out uint pa, out int space, out TranslationFault f);
            Assert.That(ok, Is.True);
            Assert.That(f, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo((0x50u << 11) | 0x10u));
            Assert.That(space, Is.EqualTo((int)Nd500Space.Data));
        }

        [Test]
        public void TranslatePageMiss_NotPresent_PageFault()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));
            // PTE[5] left zero -> PFN 0 -> not present.
            Nd500Mmu mmu = NewMmu(m);

            bool ok = mmu.Translate(Va(2, 0, 5, 0), AccessKind.Read, 0, out _, out _, out TranslationFault f);
            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.PageFault));
        }

        [Test]
        public void WriteToReadOnlyPage_Fault()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));
            SetPte(m, 0x40, 5, (0x50u << 2) | 0x1);   // bit0 = read-only
            Nd500Mmu mmu = NewMmu(m);

            bool ok = mmu.Translate(Va(2, 0, 5, 0), AccessKind.Write, 0, out _, out _, out TranslationFault f);
            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void WriteToSegmentWithoutDcWrp_Fault()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 2, 0x0007);   // DC_WRP (bit15) CLEAR -> read-only segment
            SetPste(m, 7, 1u | (0x40u << 2));
            SetPte(m, 0x40, 5, 0x50u << 2);
            Nd500Mmu mmu = NewMmu(m);

            bool ok = mmu.Translate(Va(2, 0, 5, 0), AccessKind.Write, 0, out _, out _, out TranslationFault f);
            Assert.That(ok, Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void TranslateAzi_DirectSegment_Hit_And_BoundaryFault()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 3, 0x8008);        // data seg 3 -> PSN 8
            SetPste(m, 8, PsAziWord(0x60));        // mode AZI(0), page pfn 0x60
            Nd500Mmu mmu = NewMmu(m);

            // Hit: L1=L2=0.
            bool ok = mmu.Translate(Va(3, 0, 0, 0x20), AccessKind.Read, 0, out uint pa, out _, out TranslationFault f);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo((0x60u << 11) | 0x20u));
            Assert.That(f, Is.EqualTo(TranslationFault.None));

            // Boundary: any non-zero L2 runs off the single direct page.
            bool ok2 = mmu.Translate(Va(3, 0, 1, 0), AccessKind.Read, 0, out _, out _, out TranslationFault f2);
            Assert.That(ok2, Is.False);
            Assert.That(f2, Is.EqualTo(TranslationFault.PageFault));

            static uint PsAziWord(uint pfn) => 0u | (pfn << 2);
        }

        [Test]
        public void TranslateAdi_TwoLevel_Hit()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 4, 0x8009);            // data seg 4 -> PSN 9
            SetPste(m, 9, 2u | (0x30u << 2));          // mode ADI(2), L1-table pfn 0x30
            SetPte(m, 0x30, 1, 0x35u << 2);            // L1[1] -> L2-table pfn 0x35
            SetPte(m, 0x35, 3, 0x70u << 2);            // L2[3] -> page pfn 0x70, RW
            Nd500Mmu mmu = NewMmu(m);

            bool ok = mmu.Translate(Va(4, 1, 3, 4), AccessKind.Read, 0, out uint pa, out _, out TranslationFault f);
            Assert.That(ok, Is.True);
            Assert.That(f, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo((0x70u << 11) | 4u));
        }

        [Test]
        public void AddressZero_NullDataRead_SucceedsAsPhysicalZero()
        {
            FlatMem m = new FlatMem(MemSize);
            // No capability for seg 0 (left zero). VA 0 data read = ignorable Address-Zero.
            Nd500Mmu mmu = NewMmu(m);
            bool ok = mmu.Translate(0, AccessKind.Read, 0, out uint pa, out _, out TranslationFault f);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0u));
            Assert.That(f, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void IndirectProgramSegment_StubsToIdentity()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, true, 5, 0x8000);   // program cap, PC_TYP set -> indirect
            Nd500Mmu mmu = NewMmu(m);
            uint va = Va(5, 0, 2, 0x40);
            bool ok = mmu.Translate(va, AccessKind.InstructionFetch, 0, out uint pa, out int space, out TranslationFault f);
            Assert.That(ok, Is.True, "indirect is a deferred identity stub");
            Assert.That(pa, Is.EqualTo(va));
            Assert.That(space, Is.EqualTo((int)Nd500Space.Instruction));
            Assert.That(f, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void ContextSwitch_SameVa_DifferentDomain_DifferentPa()
        {
            FlatMem m = new FlatMem(MemSize);
            // Domain 1 seg2 -> PSN 7 -> page 0x50; Domain 2 seg2 -> PSN 11 -> page 0x90.
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));
            SetPte(m, 0x40, 5, 0x50u << 2);
            SetCap(m, 2, false, 2, 0x800B);
            SetPste(m, 11, 1u | (0x41u << 2));
            SetPte(m, 0x41, 5, 0x90u << 2);
            Nd500Mmu mmu = NewMmu(m);
            uint va = Va(2, 0, 5, 0x10);

            mmu.CurrentDomain = 1;
            mmu.Translate(va, AccessKind.Read, 0, out uint pa1, out _, out _);
            mmu.CurrentDomain = 2;
            mmu.Translate(va, AccessKind.Read, 0, out uint pa2, out _, out _);

            Assert.That(pa1, Is.EqualTo((0x50u << 11) | 0x10u));
            Assert.That(pa2, Is.EqualTo((0x90u << 11) | 0x10u));
            Assert.That(pa1, Is.Not.EqualTo(pa2));
        }

        [Test]
        public void SpaceByKind_InstructionVsData()
        {
            FlatMem m = new FlatMem(MemSize);
            // Program seg 2 -> PSN 7; data seg 2 -> PSN 7 (share the page for the test).
            SetCap(m, 1, true, 2, 0x0007);
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));
            SetPte(m, 0x40, 5, 0x50u << 2);
            Nd500Mmu mmu = NewMmu(m);
            uint va = Va(2, 0, 5, 0);

            mmu.Translate(va, AccessKind.InstructionFetch, 0, out _, out int si, out _);
            mmu.Translate(va, AccessKind.Read, 0, out _, out int sd, out _);
            Assert.That(si, Is.EqualTo((int)Nd500Space.Instruction));
            Assert.That(sd, Is.EqualTo((int)Nd500Space.Data));
        }

        [Test]
        public void TestAddress_DoesNotMutateMemory()
        {
            FlatMem m = new FlatMem(MemSize);
            SetCap(m, 1, false, 2, 0x8007);
            SetPste(m, 7, 1u | (0x40u << 2));
            SetPte(m, 0x40, 5, 0x50u << 2);
            byte[] before = (byte[])m.Bytes.Clone();
            Nd500Mmu mmu = NewMmu(m);

            mmu.TestAddress(Va(2, 0, 5, 0x10), AccessKind.Read, 0, out uint pa, out _, out _);
            Assert.That(pa, Is.EqualTo((0x50u << 11) | 0x10u));
            Assert.That(m.Bytes, Is.EqualTo(before), "TestAddress must not mutate the tables");
        }
    }
}
