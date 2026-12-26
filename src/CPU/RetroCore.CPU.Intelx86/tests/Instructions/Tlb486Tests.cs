//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The 80486 translation lookaside buffer (TLB): 32 entries, four-way set-associative, eight
    /// sets picked by linear-address bits 12-14, three pseudo-LRU bits per set.
    /// </summary>
    /// <remarks>
    /// <para>Sources: i486 Programmer's Reference Manual (1992) 10.6.1 "Structure of the TLB" and
    /// 5.3.5 "Translation Lookaside Buffer"; i486 Microprocessor data sheet (April 1989) 5.5
    /// "Cache Replacement" (the bit rules and the order L0, L1, L2, L3 for invalid lines) and 5.8
    /// ("The pseudo-LRU replacement algorithm is the same as that used in the on-chip cache").</para>
    /// <para>What software can see of the TLB: a page whose entry is in the TLB keeps its old
    /// mapping when the page table in memory changes without a flush (5.3.5: "old data which has
    /// not received the changes might get used for address translation"); a page whose entry was
    /// replaced, flushed or never loaded is walked again and shows the new mapping. These tests
    /// change the page tables behind the TLB's back and read which mapping each page uses.</para>
    /// </remarks>
    [TestFixture]
    public class Tlb486Tests
    {
        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;
        // Five linear pages that all fall in set 0 (bits 12-14 clear): pages 0x10, 0x18, 0x20, 0x28, 0x30.
        private static readonly uint[] Pages = { 0x10u, 0x18u, 0x20u, 0x28u, 0x30u };
        private const uint OldFrameBase = 0x0010_0000u;   // page i first maps to OldFrameBase + i * 0x1000
        private const uint NewFrameBase = 0x0020_0000u;   // and after the change to NewFrameBase + i * 0x1000

        /// <summary>
        /// Four pages of one set fill its four entries; a fifth replaces the one the pseudo-LRU
        /// bits pick. Touch order A, B, C, D, then A again leaves B0 = 1 (L0 used last), B1 = 1,
        /// B2 = 0 (L3 used after L2), so the replacement takes the L2:L3 pair and in it L2 (B2 = 0),
        /// which holds C. Only C then shows its new mapping; A, B and D still use their old one.
        /// </summary>
        [Test]
        public void FifthPageInASet_ReplacesThePseudoLruChoice_TheOthersKeepTheirOldMapping()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            Touch(pms, 0);   // A -> L0
            Touch(pms, 1);   // B -> L1
            Touch(pms, 2);   // C -> L2
            Touch(pms, 3);   // D -> L3
            Touch(pms, 0);   // A again (hit)
            RemapAll(bus);
            Touch(pms, 4);   // E replaces the pseudo-LRU choice: L2, which holds C

            Assert.That(Physical(pms, 0), Is.EqualTo(OldFrame(0)), "A is still in the TLB");
            Assert.That(Physical(pms, 1), Is.EqualTo(OldFrame(1)), "B is still in the TLB");
            Assert.That(Physical(pms, 3), Is.EqualTo(OldFrame(3)), "D is still in the TLB");
            Assert.That(Physical(pms, 2), Is.EqualTo(NewFrame(2)), "C was replaced by E, so it is walked again");
        }

        /// <summary>
        /// Without the second touch of A the bits are B0 = 0 (L3 used last), B2 = 0, B1 = 0 (L1
        /// used after L0): the replacement takes the L0:L1 pair and in it L0 (B1 = 0), which holds A.
        /// </summary>
        [Test]
        public void FifthPageInASet_AfterAPlainFill_ReplacesL0()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;

            Touch(pms, 0);
            Touch(pms, 1);
            Touch(pms, 2);
            Touch(pms, 3);
            RemapAll(bus);
            Touch(pms, 4);

            // The page that was replaced is read last: reading it loads it again, and that load
            // replaces another entry.
            Assert.That(Physical(pms, 1), Is.EqualTo(OldFrame(1)));
            Assert.That(Physical(pms, 2), Is.EqualTo(OldFrame(2)));
            Assert.That(Physical(pms, 3), Is.EqualTo(OldFrame(3)));
            Assert.That(Physical(pms, 0), Is.EqualTo(NewFrame(0)), "A (in L0) was replaced");
        }

        /// <summary>
        /// Pages in different sets do not compete: eight pages, one per set, all stay cached.
        /// </summary>
        [Test]
        public void OnePagePerSet_AllEightStayCached()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            for (uint page = 0x40; page < 0x48; page++)
            {
                WriteDword(bus, PageTblBase + page * 4, (OldFrameBase + page * 0x1000u) | 0x3u);
                Translate(pms, page << 12);
            }
            for (uint page = 0x40; page < 0x48; page++)
            {
                WriteDword(bus, PageTblBase + page * 4, (NewFrameBase + page * 0x1000u) | 0x3u);
            }
            for (uint page = 0x40; page < 0x48; page++)
            {
                Assert.That(Translate(pms, page << 12), Is.EqualTo(OldFrameBase + page * 0x1000u), "page " + page.ToString("X") + " is still cached");
            }
        }

        /// <summary>
        /// INVLPG removes one entry (5.3.5: "An individual entry in the TLB can be flushed using an
        /// INVLPG instruction"); the other entries of the set stay.
        /// </summary>
        [Test]
        public void Invlpg_RemovesOnlyThatPage()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            Touch(pms, 0);
            Touch(pms, 1);
            RemapAll(bus);

            cpu.InvalidatePage(Pages[1] << 12);

            Assert.That(Physical(pms, 0), Is.EqualTo(OldFrame(0)), "A is still cached");
            Assert.That(Physical(pms, 1), Is.EqualTo(NewFrame(1)), "B was flushed and is walked again");
        }

        /// <summary>
        /// Loading CR3 empties the TLB (5.3.5; 10.6.2: "All V bits are cleared by writing to the
        /// CR3 register").
        /// </summary>
        [Test]
        public void Cr3Load_EmptiesTheTlb()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            Touch(pms, 0);
            Touch(pms, 1);
            RemapAll(bus);

            cpu.OnCr3Changed();

            Assert.That(Physical(pms, 0), Is.EqualTo(NewFrame(0)));
            Assert.That(Physical(pms, 1), Is.EqualTo(NewFrame(1)));
        }

        /// <summary>
        /// A not-present page is never cached (5.3.5: "entries for not-present pages are not
        /// cached"): after the page is made present, the next access walks and finds it.
        /// </summary>
        [Test]
        public void NotPresentPage_IsNotCached()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            WriteDword(bus, PageTblBase + Pages[0] * 4, OldFrame(0));   // P = 0
            bool ok = pms.Translate(Pages[0] << 12, AccessKind.Read, 0x0010, out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));

            WriteDword(bus, PageTblBase + Pages[0] * 4, NewFrame(0) | 0x3u);
            Assert.That(Physical(pms, 0), Is.EqualTo(NewFrame(0)), "made present, it is found without a flush");
        }

        /// <summary>
        /// The first write to a cached page whose dirty bit is still clear sets D in the page table
        /// (Intel SDM Vol 3A 4.8); the cached entry keeps serving the page afterwards, with no
        /// second entry for the same page (the data sheet leaves duplicate tags undefined).
        /// </summary>
        [Test]
        public void FirstWriteToACachedPage_SetsDirty_AndKeepsOneEntry()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu486();
            ProtectedModeSegmenter pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            Touch(pms, 0);   // read: entry with D clear
            bool ok = pms.Translate(Pages[0] << 12, AccessKind.Write, 0x0010, out uint pa, out _, out _);
            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(OldFrame(0)));
            Assert.That(ReadDword(bus, PageTblBase + Pages[0] * 4) & 0x40u, Is.EqualTo(0x40u), "D set by the write");

            // A, B, C, D in the four ways: if the write had made a second entry for A, the fill
            // of D would have pushed something else out and B or C would show its new mapping.
            Touch(pms, 1);
            Touch(pms, 2);
            Touch(pms, 3);
            RemapAll(bus);
            Assert.That(Physical(pms, 0), Is.EqualTo(OldFrame(0)));
            Assert.That(Physical(pms, 1), Is.EqualTo(OldFrame(1)));
            Assert.That(Physical(pms, 2), Is.EqualTo(OldFrame(2)));
            Assert.That(Physical(pms, 3), Is.EqualTo(OldFrame(3)));
        }

        // A 486 with paging on, DS flat, and the five pages of set 0 mapped to their old frames.
        private static (Cpu8086 cpu, TestBus bus) MakeCpu486()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            cpu.Registers.State.DS = 0x0010;
            cpu.Registers.State.DsBase = 0u;
            cpu.Registers.State.DsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.DsAccess = 0x93;
            cpu.Registers.State.ActiveSegment = 0x0010;
            cpu.Registers.State.CR3 = PageDirBase;
            cpu.Registers.State.CR0 = 0x8000_0001u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            for (int i = 0; i < Pages.Length; i++)
            {
                WriteDword(bus, PageTblBase + Pages[i] * 4, OldFrame(i) | 0x3u);
            }
            return (cpu, bus);
        }

        private static uint OldFrame(int i) => OldFrameBase + (uint)i * 0x1000u;

        private static uint NewFrame(int i) => NewFrameBase + (uint)i * 0x1000u;

        // Points every page of set 0 at its new frame, without a flush.
        private static void RemapAll(TestBus bus)
        {
            for (int i = 0; i < Pages.Length; i++)
            {
                WriteDword(bus, PageTblBase + Pages[i] * 4, NewFrame(i) | 0x3u);
            }
        }

        private static void Touch(ProtectedModeSegmenter pms, int i) => Translate(pms, Pages[i] << 12);

        private static uint Physical(ProtectedModeSegmenter pms, int i) => Translate(pms, Pages[i] << 12);

        // A read through DS; returns the physical address.
        private static uint Translate(ProtectedModeSegmenter pms, uint linear)
        {
            bool ok = pms.Translate(linear, AccessKind.Read, 0x0010, out uint pa, out _, out TranslationFault fault);
            Assert.That(ok, Is.True, "translate " + linear.ToString("X8") + ": " + fault);
            return pa;
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint addr)
        {
            return (uint)(bus.Memory[addr]
                | (bus.Memory[addr + 1] << 8)
                | (bus.Memory[addr + 2] << 16)
                | (bus.Memory[addr + 3] << 24));
        }
    }
}
