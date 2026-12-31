//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// The block cache finds an entry by PC and both key words, counts entries up to the
    /// threshold, and empties.
    /// </summary>
    [TestFixture]
    public class JitBlockCacheTests
    {
        [Test]
        public void Construct_SlotsMustBeAPowerOfTwo()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new JitBlockCache(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new JitBlockCache(1000));
            Assert.That(new JitBlockCache(1024).Blocks.Length, Is.EqualTo(1024));
        }

        [Test]
        public void Slot_SamePcSameSlot_PcsOneSlotApartDiffer()
        {
            JitBlockCache cache = new JitBlockCache(256);
            ref JitBlock a = ref cache.Slot(0x8000_1000);
            JitBlockCache.Start(ref a, 0x8000_1000, 3, 9);
            Assert.That(cache.Slot(0x8000_1000).Holds(0x8000_1000, 3, 9), Is.True);
            Assert.That(cache.Slot(0x8000_1002).Holds(0x8000_1002, 3, 9), Is.False, "the next 2-byte PC is the next slot, still empty");
        }

        [Test]
        public void Holds_NeedsPcAndBothKeyWords()
        {
            JitBlockCache cache = new JitBlockCache(256);
            ref JitBlock b = ref cache.Slot(0x1000);
            Assert.That(b.Holds(0, 0, 0), Is.False, "an empty entry holds nothing, not even PC 0");
            JitBlockCache.Start(ref b, 0x1000, 3, 9);
            Assert.That(b.Holds(0x1000, 3, 9), Is.True);
            Assert.That(b.Holds(0x1000, 1, 9), Is.False, "another mode word");
            Assert.That(b.Holds(0x1000, 3, 8), Is.False, "another address space");
            Assert.That(b.Holds(0x1000 + 256 * 2, 3, 9), Is.False, "another PC landing in the same slot");
        }

        [Test]
        public void Construct_WithWays_HoldsSetsTimesWaysEntries()
        {
            Assert.That(new JitBlockCache(256, 1024, 4).Blocks.Length, Is.EqualTo(1024));
            Assert.Throws<ArgumentOutOfRangeException>(() => new JitBlockCache(256, 1024, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new JitBlockCache(256, 1024, 3), "the ways must be a power of two, for the shift");
        }

        [Test]
        public unsafe void ASetsWays_LieSideBySide_AndSlotShiftFindsWayZero()
        {
            // Two PCs in one set of a 16-set, 4-way cache: the second goes into way 0 and the first
            // moves to way 1, the next entry in memory. Slot and the address generated code works
            // out (Address + (set << SlotShift)) are way 0.
            JitBlockCache cache = new JitBlockCache(16, 1024, 4);
            ulong a = 0x1000;
            ulong b = a + 16 * 2;                                       // same set: (pc >> 1) & 15
            cache.Lookup(a, 0, 0, new byte[] { 1, 2 });
            cache.Lookup(b, 0, 0, new byte[] { 3, 4 });

            int set = (int)(a >> 1) & cache.SlotMask;
            Assert.That(cache.SlotShift, Is.EqualTo(JitBlockCache.EntryShift + 2));
            Assert.That(cache.SlotAddress(a), Is.EqualTo(cache.Address + ((nint)set << cache.SlotShift)));
            Assert.That(cache.Slot(a).Pc, Is.EqualTo(b), "way 0: the latest");
            Assert.That(cache.Blocks[set * 4 + 1].Pc, Is.EqualTo(a), "way 1, next to way 0");
        }

        [Test]
        public void Lookup_TwoCodesAtOnePc_BothKept_EachFoundByItsBytes()
        {
            // Two processes with different code at the same virtual address.
            JitBlockCache cache = new JitBlockCache(16, 1024, 4);
            byte[] first = { 1, 2, 3, 4 };
            byte[] second = { 5, 6, 7, 8 };
            MakeCode(cache, 0x40, first, 0x1111);
            MakeCode(cache, 0x40, second, 0x2222);

            Assert.That(cache.Lookup(0x40, 0, 0, first).Code, Is.EqualTo((nint)0x1111), "the first code is still there");
            Assert.That(cache.Lookup(0x40, 0, 0, second).Code, Is.EqualTo((nint)0x2222), "the second code is still there");
            Assert.That(cache.Evictions, Is.EqualTo(0));
            Assert.That(cache.Mismatches, Is.GreaterThan(0), "each lookup passed the other code over");
        }

        [Test]
        public void Lookup_MovesTheFoundBlockToTheFront()
        {
            JitBlockCache cache = new JitBlockCache(16, 1024, 4);
            byte[] first = { 1, 2, 3, 4 };
            byte[] second = { 5, 6, 7, 8 };
            MakeCode(cache, 0x40, first, 0x1111);
            MakeCode(cache, 0x40, second, 0x2222);
            cache.Lookup(0x40, 0, 0, first);
            Assert.That(cache.Slot(0x40).Code, Is.EqualTo((nint)0x1111), "Slot and generated code see the block last looked up");
        }

        [Test]
        public void Lookup_AFullSet_DropsTheLeastRecentlyUsed()
        {
            // 16 sets of 2: PCs 0x40, 0x40 + 32 and 0x40 + 64 share a set.
            JitBlockCache cache = new JitBlockCache(16, 1024, 2);
            byte[] code = { 1, 2, 3, 4 };
            MakeCode(cache, 0x40, code, 0x1111);
            MakeCode(cache, 0x60, code, 0x2222);
            cache.Lookup(0x40, 0, 0, code);                        // 0x40 used last, 0x60 now the oldest
            MakeCode(cache, 0x80, code, 0x3333);
            Assert.That(cache.Evictions, Is.EqualTo(1));
            Assert.That(cache.Lookup(0x40, 0, 0, code).Code, Is.EqualTo((nint)0x1111), "the recently used block stays");
            Assert.That(cache.Lookup(0x60, 0, 0, code).Code, Is.EqualTo((nint)0), "the oldest was dropped and starts over");
        }

        [Test]
        public void Lookup_ANewStart_TakesAnEntryWithNoCode_BeforeCode()
        {
            // 16 sets of 2: PCs 0x40, 0x60 and 0x80 share a set. 0x40 has code, 0x60 was only
            // entered; a third start must replace 0x60, not push the code out, even though the
            // code is the least recently used.
            JitBlockCache cache = new JitBlockCache(16, 1024, 2);
            byte[] code = { 1, 2, 3, 4 };
            MakeCode(cache, 0x40, code, 0x1111);
            cache.Lookup(0x60, 0, 0, code);
            cache.Lookup(0x80, 0, 0, code);
            Assert.That(cache.Evictions, Is.EqualTo(0));
            Assert.That(cache.Lookup(0x40, 0, 0, code).Code, Is.EqualTo((nint)0x1111), "the code stayed");
        }

        [Test]
        public void Lookup_ABlockWithNoCodeYet_KeepsCountingItsEntries()
        {
            JitBlockCache cache = new JitBlockCache(16, 1024, 4) { Threshold = 3 };
            byte[] code = { 1, 2, 3, 4 };
            Assert.That(cache.Enter(ref cache.Lookup(0x40, 0, 0, code)), Is.False);
            Assert.That(cache.Enter(ref cache.Lookup(0x40, 0, 0, code)), Is.False);
            Assert.That(cache.Enter(ref cache.Lookup(0x40, 0, 0, code)), Is.True, "the same block was counted each time");
        }

        [Test]
        public void Lookup_ANewStartTakingAnEntryThatWasCounting_CountsTheLostEntries()
        {
            // One set of one entry: 0x80 takes the entry 0x40 had entered twice.
            JitBlockCache cache = new JitBlockCache(1, 1024, 1) { Threshold = 3 };
            byte[] code = { 1, 2, 3, 4 };
            cache.Enter(ref cache.Lookup(0x40, 0, 0, code));
            cache.Enter(ref cache.Lookup(0x40, 0, 0, code));
            cache.Lookup(0x80, 0, 0, code);
            Assert.That(cache.CountsLost, Is.EqualTo(1));
            Assert.That(cache.EntriesLost, Is.EqualTo(2));
            Assert.That(cache.Lookup(0x40, 0, 0, code).Entries, Is.EqualTo(0u), "0x40 counts again from 0");
        }

        [Test]
        public void Enter_TrueOnTheEntryThatReachesTheThreshold()
        {
            JitBlockCache cache = new JitBlockCache(16) { Threshold = 3 };
            ref JitBlock b = ref cache.Slot(0x40);
            JitBlockCache.Start(ref b, 0x40, 0, 0);
            Assert.That(cache.Enter(ref b), Is.False);
            Assert.That(cache.Enter(ref b), Is.False);
            Assert.That(cache.Enter(ref b), Is.True, "the third entry reaches a threshold of 3");
            Assert.That(b.Entries, Is.EqualTo(3u));
        }

        [Test]
        public void Start_ForgetsCodeAndEntries()
        {
            JitBlockCache cache = new JitBlockCache(16) { Threshold = 1 };
            ref JitBlock b = ref cache.Slot(0x40);
            JitBlockCache.Start(ref b, 0x40, 0, 0);
            cache.Enter(ref b);
            b.Code = 0x1234;
            b.ChainEntry = 0x1250;
            JitBlockCache.Start(ref b, 0x40 + 32, 0, 0);
            Assert.That(b.Code, Is.EqualTo((nint)0));
            Assert.That(b.ChainEntry, Is.EqualTo((nint)0), "no other block may jump into the old code");
            Assert.That(b.Entries, Is.EqualTo(0u));
        }

        [Test]
        public unsafe void SlotAddress_IsTheEntry_AndTheOffsetsReachItsFields()
        {
            JitBlockCache cache = new JitBlockCache(64);
            ref JitBlock b = ref cache.Slot(0x8000_0040);
            JitBlockCache.Start(ref b, 0x8000_0040, 0x1F, 0x8000_0000_0000_1234);
            b.ChainEntry = 0x7777;
            byte* entry = (byte*)cache.SlotAddress(0x8000_0040);

            Assert.That(*(ulong*)(entry + JitBlockCache.PcOffset), Is.EqualTo(0x8000_0040ul));
            Assert.That(*(ulong*)(entry + JitBlockCache.ContextOffset), Is.EqualTo(0x1Ful));
            Assert.That(*(ulong*)(entry + JitBlockCache.AddressSpaceOffset), Is.EqualTo(0x8000_0000_0000_1234ul));
            Assert.That(*(nint*)(entry + JitBlockCache.ChainEntryOffset), Is.EqualTo((nint)0x7777));
            Assert.That(cache.SlotAddress(0x8000_0042) - cache.SlotAddress(0x8000_0040), Is.EqualTo((nint)sizeof(JitBlock)), "the next 2-byte PC is the next entry");
        }

        [Test]
        public void SlotAddress_StaysTheSame_AfterTheGarbageCollectorRuns()
        {
            JitBlockCache cache = new JitBlockCache(4096);
            nint before = cache.SlotAddress(0x100);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Assert.That(cache.SlotAddress(0x100), Is.EqualTo(before), "generated code holds the address");
        }

        [Test]
        public void Clear_EmptiesEveryEntryAndCounts()
        {
            JitBlockCache cache = new JitBlockCache(16);
            JitBlockCache.Start(ref cache.Slot(0x10), 0x10, 0, 0);
            JitBlockCache.Start(ref cache.Slot(0x20), 0x20, 0, 0);
            cache.Clear();
            Assert.That(cache.Clears, Is.EqualTo(1));
            Assert.That(cache.Slot(0x10).Used, Is.False);
            Assert.That(cache.Slot(0x20).Used, Is.False);
        }

        // Looks pc up and gives the block code at the made-up address code, made from guest.
        private static void MakeCode(JitBlockCache cache, ulong pc, byte[] guest, nint code)
        {
            ref JitBlock b = ref cache.Lookup(pc, 0, 0, guest);
            Assert.That(b.Code, Is.EqualTo((nint)0), "a new block has no code yet");
            Assert.That(cache.Keep(ref b, guest), Is.True);
            b.Code = code;
        }
    }
}
