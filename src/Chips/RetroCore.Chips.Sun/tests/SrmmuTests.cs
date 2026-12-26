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
    /// Direct-walk tests for the SPARC v8 Reference MMU. Builds a tiny in-memory
    /// page-table tree, points the SRMMU at it, and verifies the 3-level walk
    /// produces the expected physical addresses. Golden-vector style — the
    /// tree values are computed off-line per the SPARC v8 spec, not derived
    /// from the chip under test.
    /// </summary>
    [TestFixture]
    public class SrmmuTests
    {
        // Toy backing memory for the page tables. Sparse — keyed by physical
        // address so writes from the SRMMU's accessed/modified update path
        // are observable.
        private Dictionary<uint, uint> _mem = null!;

        private uint Read(uint pa) => _mem.TryGetValue(pa, out uint v) ? v : 0u;
        private void Write(uint pa, uint v) => _mem[pa] = v;

        [SetUp]
        public void SetUp() => _mem = new Dictionary<uint, uint>();

        [Test]
        public void Translate_MmuDisabled_IsIdentity()
        {
            Srmmu mmu = new Srmmu();
            mmu.PhysicalReadUInt32 = Read;

            bool ok = mmu.Translate(0xDEADBEEFu, AccessKind.Read, sideChannel: 0x0B,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0xDEADBEEFu));
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void Translate_L3Pte_FourKBPage_ResolvesToCorrectPa()
        {
            // Build a 3-level table:
            //   Context table at PA 0x01000000 (so ContextTablePointer = 0x00100000 >> ... wait, base << 4 = 0x01000000 ⇒ base = 0x00100000)
            //   Context 0 → L1 PDE pointing at L1 table base 0x01001000
            //   L1[0] → L2 PDE pointing at L2 table 0x01002000
            //   L2[0] → L3 PDE pointing at L3 table 0x01003000
            //   L3[0] → PTE physical frame 0x12345 (PA bits 31:12 = 0x12345000)
            //
            // PTE encoding: bits 31:8 = page-frame >> 4, bits 1:0 = entry type.
            // For target frame 0x12345000, bits 31:12 = 0x12345 → PTE_ADDR field
            //   = 0x12345000 >> 4 = 0x01234500, shifted into bits 31:8 = 0x01234500 << 0 = ...
            // Actually PTE_ADDR is bits 31:8 of the word itself. PA = (pte & 0xFFFFFF00) << 4.
            // We want PA = 0x12345000 → (pte & 0xFFFFFF00) << 4 = 0x12345000
            //   → pte & 0xFFFFFF00 = 0x01234500 → pte = 0x01234500 | type 2 = 0x01234502
            //
            // VA we translate: 0x00000456 → page offset = 0x456 within the L3-mapped 4 KB page.
            //   Expected PA: 0x12345000 | 0x456 = 0x12345456
            const uint ContextTableBase = 0x01000000u;
            const uint L1Base = 0x01001000u;
            const uint L2Base = 0x01002000u;
            const uint L3Base = 0x01003000u;

            // Context table pointer is a PHYSICAL-address-shifted-right-by-4.
            // (base << 4) gives back the PA, so we want ContextTablePointer = 0x01000000 >> 4 = 0x00100000.
            uint ctxPtr = ContextTableBase >> 4;

            // Context entry (PDE pointing at L1 base). PDE's address field has
            // the same encoding as PTE: bits 31:2 of the entry word equal
            // (target_pa >> 4) — i.e. pde = (target << 0) ... actually pde
            // address field = (pde & ~3) << 4 = target PA.
            //   target L1Base = 0x01001000 → pde & ~3 = 0x01001000 >> 4 = 0x00100100
            //   pde = 0x00100100 | 1 = 0x00100101
            uint pdeCtx = ((L1Base >> 4) & ~3u) | 1u;       // entry type 1 = PDE
            uint pdeL1 = ((L2Base >> 4) & ~3u) | 1u;
            uint pdeL2 = ((L3Base >> 4) & ~3u) | 1u;

            // L3 PTE for target frame 0x12345000 → addr field = 0x12345000 >> 4 = 0x01234500
            //   pte = 0x01234500 | 2 = 0x01234502
            uint pteL3 = ((0x12345000u >> 4) & 0xFFFF_FF00u) | 2u;

            // Translation indices (VA = 0x00000456):
            //   L1 index = (VA >> 24) & 0xFF = 0
            //   L2 index = (VA >> 18) & 0x3F = 0
            //   L3 index = (VA >> 12) & 0x3F = 0
            // pde_ptr formulae from the walker:
            //   L0 → L1: ctxPtr<<4 + ctx*4              = ContextTableBase
            //   L1 → L2: ((va >> 22) & ~3) + ((pde&~3) << 4) = 0 + L1Base
            //   L2 → L3: ((va & 0xFC0000) >> 16) + ((pde&~3) << 4) = 0 + L2Base
            //   L3 → PTE: ((va & 0x3F000) >> 10) + ((pde&~3) << 4) = 0 + L3Base
            Write(ContextTableBase, pdeCtx);
            Write(L1Base, pdeL1);
            Write(L2Base, pdeL2);
            Write(L3Base, pteL3);

            Srmmu mmu = new Srmmu();
            mmu.PhysicalReadUInt32 = Read;
            mmu.PhysicalWriteUInt32 = Write;
            mmu.ContextTablePointer = ctxPtr;
            mmu.ContextNumber = 0;
            mmu.ControlRegister = 1;          // E = 1

            bool ok = mmu.Translate(0x00000456u, AccessKind.Read, sideChannel: 0x0B,
                out uint pa, out int _, out TranslationFault fault);

            Assert.That(ok, Is.True, "Walk must succeed");
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(pa, Is.EqualTo(0x12345456u),
                $"Expected PA 0x12345456, got 0x{pa:X8}");
        }

        [Test]
        public void Translate_InvalidContextEntry_FaultsWithPageFault()
        {
            // Context table entry = 0 (entry type INVALID)
            Write(0x01000000u, 0u);

            Srmmu mmu = new Srmmu();
            mmu.PhysicalReadUInt32 = Read;
            mmu.ContextTablePointer = 0x00100000u;
            mmu.ControlRegister = 1;

            bool ok = mmu.Translate(0xDEAD_0000u, AccessKind.Read, sideChannel: 0x0B,
                out uint _, out int _, out TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
            Assert.That(mmu.FaultAddress, Is.EqualTo(0xDEAD_0000u),
                "FAR must capture the faulting VA");
        }

        [Test]
        public void ControlRegister_AsiReadsAndWritesByOffset()
        {
            Srmmu mmu = new Srmmu();

            // Offset 0x000 → control register
            mmu.WriteControlRegister(0x0000u, 0x1234_5678u);
            Assert.That(mmu.ControlRegister, Is.EqualTo(0x1234_5678u));
            Assert.That(mmu.ReadControlRegister(0x0000u), Is.EqualTo(0x1234_5678u));

            // Offset 0x100 → context table pointer
            mmu.WriteControlRegister(0x0100u, 0x00ABCDEFu);
            Assert.That(mmu.ContextTablePointer, Is.EqualTo(0x00ABCDEFu));

            // Offset 0x200 → context number
            mmu.WriteControlRegister(0x0200u, 7u);
            Assert.That(mmu.ContextNumber, Is.EqualTo(7u));
        }

        [Test]
        public void Translate_UpdatesAccessedAndModifiedBits()
        {
            // Minimal walk: L3 PTE at context entry path with the leaf PTE
            // initially missing both Accessed and Modified bits.
            const uint ContextTableBase = 0x01000000u;
            const uint L1Base = 0x01001000u;
            const uint L2Base = 0x01002000u;
            const uint L3Base = 0x01003000u;
            uint ctxPtr = ContextTableBase >> 4;

            uint pdeCtx = ((L1Base >> 4) & ~3u) | 1u;
            uint pdeL1 = ((L2Base >> 4) & ~3u) | 1u;
            uint pdeL2 = ((L3Base >> 4) & ~3u) | 1u;
            // A=0, M=0, ACC=1 (read/write) so the write below is allowed (V8 H.3.3).
            uint pteL3 = ((0x12345000u >> 4) & 0xFFFF_FF00u) | (1u << 2) | 2u;

            Write(ContextTableBase, pdeCtx);
            Write(L1Base, pdeL1);
            Write(L2Base, pdeL2);
            Write(L3Base, pteL3);

            Srmmu mmu = new Srmmu();
            mmu.PhysicalReadUInt32 = Read;
            mmu.PhysicalWriteUInt32 = Write;
            mmu.ContextTablePointer = ctxPtr;
            mmu.ControlRegister = 1;

            // First a read — A bit must come on, M stays off.
            mmu.Translate(0x00000000u, AccessKind.Read, sideChannel: 0x0B,
                out _, out _, out _);
            uint pteAfterRead = Read(L3Base);
            Assert.That((pteAfterRead & 0x20u) != 0, Is.True, "Accessed bit must be set after read");
            Assert.That((pteAfterRead & 0x40u) == 0, Is.True, "Modified bit must NOT be set after read");

            // Then a write — M bit lights up.
            mmu.Translate(0x00000000u, AccessKind.Write, sideChannel: 0x0B,
                out _, out _, out _);
            uint pteAfterWrite = Read(L3Base);
            Assert.That((pteAfterWrite & 0x40u) != 0, Is.True, "Modified bit must be set after write");
        }
    }
}
