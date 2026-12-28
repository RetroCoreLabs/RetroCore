//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The TLB of the SuperSPARC against "The Viking Microprocessor (T.I. TMS390Z50) User
    /// Documentation", Sun 800-4510-02: replacement (page 88), hits (page 90), probe and demap (pages
    /// 90 to 93) and the test space ASI 0x06 (pages 106 to 109).
    /// </summary>
    [TestFixture]
    public class SuperSparcTlbSpecTests
    {
        private const uint UserPte = 0x0012_340Eu;            // PPN 0x1234, ACC 3, a page
        private const uint SupervisorPte = 0x0012_341Eu;      // the same, ACC 7
        private const uint Valid = 1u << 5;

        // What ASI 0x06 shows (page 107).
        private const uint SelVirtualAddress = 0;
        private const uint SelContext = 1;
        private const uint SelPte = 2;
        private const uint SelLock = 3;

        private SuperSparcTlb _tlb = null!;

        [SetUp]
        public void SetUp()
        {
            _tlb = new SuperSparcTlb();
        }

        private static uint Diagnostic(int entry, uint sel) => ((uint)entry << 12) | (sel << 8);

        private uint Look(int entry, uint sel)
        {
            Assert.That(_tlb.TryReadDiagnostic(Diagnostic(entry, sel), out uint value), Is.True);
            return value;
        }

        // Page 108: PPN 31:8, C, M, V in the place of R, ACC, and the level in the place of ET.
        [Test]
        public void AFilledEntry_IsSeenInTheTestSpace()
        {
            _tlb.Fill(0x0040_3ABCu, 5, UserPte, 3);

            Assert.That(Look(0, SelVirtualAddress), Is.EqualTo(0x0040_3000u));
            Assert.That(Look(0, SelContext), Is.EqualTo(5u));
            Assert.That(Look(0, SelPte), Is.EqualTo(0x0012_342Fu));
            Assert.That(Look(1, SelPte) & Valid, Is.EqualTo(0u));
        }

        // Page 106: what is stored in the test space is used for translation.
        [Test]
        public void AnEntryStoredInTheTestSpace_Hits()
        {
            Assert.That(_tlb.TryWriteDiagnostic(Diagnostic(9, SelVirtualAddress), 0x0040_3000u), Is.True);
            Assert.That(_tlb.TryWriteDiagnostic(Diagnostic(9, SelContext), 5), Is.True);
            Assert.That(_tlb.TryWriteDiagnostic(Diagnostic(9, SelPte), 0x0012_342Fu), Is.True);

            Assert.That(_tlb.Find(0x0040_3FFFu, 5), Is.EqualTo(9));
            Assert.That(_tlb.CachedPte(9), Is.EqualTo(0x0012_342Fu));
        }

        // Sel 7 is not described on page 107.
        [Test]
        public void Select7_IsNotThere()
        {
            Assert.That(_tlb.TryReadDiagnostic(Diagnostic(0, 7), out _), Is.False);
            Assert.That(_tlb.TryWriteDiagnostic(Diagnostic(0, 7), 0), Is.False);
        }

        // Page 90: the address bits by the level, and the context but for ACC 6 and 7.
        [TestCase(UserPte, 3, 0x0040_3000u, 5u, true)]
        [TestCase(UserPte, 3, 0x0040_4000u, 5u, false)]
        [TestCase(UserPte, 2, 0x0040_4000u, 5u, true)]
        [TestCase(UserPte, 2, 0x0048_3000u, 5u, false)]
        [TestCase(UserPte, 1, 0x0048_3000u, 5u, true)]
        [TestCase(UserPte, 1, 0x0140_3000u, 5u, false)]
        [TestCase(UserPte, 0, 0x8000_0000u, 5u, true)]
        [TestCase(UserPte, 3, 0x0040_3000u, 6u, false)]
        [TestCase(SupervisorPte, 3, 0x0040_3000u, 6u, true)]
        public void Hit_ByLevelAndContext(uint pte, int level, uint address, uint context, bool hit)
        {
            _tlb.Fill(0x0040_3000u, 5, pte, level);
            Assert.That(_tlb.Find(address, context) >= 0, Is.EqualTo(hit));
        }

        // Page 88: first an invalid entry, then the first one not used; when all are used, the used
        // bits are cleared but for the last one.
        [Test]
        public void Replacement_TakesTheFirstNotUsed()
        {
            for (uint i = 0; i < SuperSparcTlb.EntryCount; i++)
            {
                _tlb.Fill(i << 12, 0, UserPte, 3);
                Assert.That(_tlb.Find(i << 12, 0), Is.EqualTo((int)i));
            }

            // Entry 63 was the last one set; 0 is used again, so 1 is the first not used.
            Assert.That(_tlb.Find(0, 0), Is.EqualTo(0));
            _tlb.Fill(0x0100_0000u, 0, UserPte, 3);
            Assert.That(_tlb.Find(0x0100_0000u, 0), Is.EqualTo(1));
        }

        // Page 88: a locked entry is not replaced; page 89: a reset clears the lock bits.
        [Test]
        public void ALockedEntry_Stays()
        {
            for (uint i = 0; i < SuperSparcTlb.EntryCount; i++)
            {
                _tlb.Fill(i << 12, 0, UserPte, 3);
            }
            _tlb.TryWriteDiagnostic(Diagnostic(0, SelLock), 1);
            _tlb.Fill(0x0100_0000u, 0, UserPte, 3);
            Assert.That(_tlb.Find(0, 0), Is.EqualTo(0));
            Assert.That(_tlb.Find(0x0100_0000u, 0), Is.EqualTo(1));

            _tlb.Reset();
            Assert.That(Look(0, SelLock), Is.EqualTo(0u));
        }

        // Page 91: a probe answers a PTE of its own level, "entire" one of any level, in the format of
        // memory (R in the place of V, ET 2); with no entry it answers 0.
        [Test]
        public void Probe_AnswersThePteOfItsLevel()
        {
            _tlb.Fill(0x0040_3000u, 5, UserPte, 3);
            Assert.That(_tlb.Probe(0x0040_3000u, 5, 0), Is.EqualTo(0x0012_342Eu), "page");
            Assert.That(_tlb.Probe(0x0040_3000u, 5, 1), Is.EqualTo(0u), "segment");
            Assert.That(_tlb.Probe(0x0040_3000u, 5, 4), Is.EqualTo(0x0012_342Eu), "entire");
            Assert.That(_tlb.Probe(0x0040_3000u, 6, 4), Is.EqualTo(0u), "another context");
        }

        // Page 92: a page demap takes no entry of a larger page, and a segment demap no 16 MB entry.
        [TestCase(2, 0, true)]
        [TestCase(2, 1, false)]
        [TestCase(1, 1, true)]
        [TestCase(1, 2, false)]
        public void Demap_LeavesAnEntryOfALargerPage(int level, int type, bool left)
        {
            _tlb.Fill(0x0040_3000u, 5, UserPte, level);
            _tlb.Demap(0x0040_3000u, 5, type);
            Assert.That((Look(0, SelPte) & Valid) != 0, Is.EqualTo(left));
        }

        // Pages 92 and 93: what each demap takes away. Entry 0 a page, 1 a page of the same segment,
        // 2 a page of the same region, 3 a supervisor page elsewhere, 4 a page of another context.
        [TestCase(0, new[] { false, true, true, true, true })]
        [TestCase(1, new[] { false, false, true, true, true })]
        [TestCase(2, new[] { false, false, false, true, true })]
        [TestCase(3, new[] { false, false, false, true, true })]
        [TestCase(4, new[] { false, false, false, false, false })]
        public void Demap_ByType(int type, bool[] left)
        {
            _tlb.Fill(0x0040_3000u, 5, UserPte, 3);
            _tlb.Fill(0x0040_4000u, 5, UserPte, 3);
            _tlb.Fill(0x0048_3000u, 5, UserPte, 3);
            _tlb.Fill(0x0240_3000u, 5, SupervisorPte, 3);
            _tlb.Fill(0x0040_3000u, 6, UserPte, 3);

            _tlb.Demap(0x0040_3000u, 5, type);

            for (int i = 0; i < left.Length; i++)
            {
                Assert.That((Look(i, SelPte) & Valid) != 0, Is.EqualTo(left[i]), $"entry {i}");
            }
        }
    }
}
