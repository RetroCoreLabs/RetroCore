//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Tests for <see cref="Sun4cCacheArrays"/>, from the SPARCstation 1 Programmer's Model 7.3:
    /// 4K lines of 16 bytes, VA15:4 picks the line, VA3:2 the word, and a tag holds 0x01F8FFFC.
    /// </summary>
    [TestFixture]
    public class Sun4cCacheArraysTests
    {
        private const uint TagBase = 0x8000_0000;
        private const uint DataBase = 0x9000_0000;

        [Test]
        public void Tag_WriteThenRead_KeepsOnlyTheBitsThatExist()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0x10, 4, 0xFFFF_FFFF);

            Assert.That(c.ReadTag(TagBase + 0x10, 4), Is.EqualTo(Sun4cCacheArrays.TagMask));
        }

        [Test]
        public void Tag_With16Contexts_HoldsCid3()
        {
            // "Only CID2:0 are present" on 8 contexts; 16 contexts need CID3 in bit 25. The SS2
            // OpenBoot 2.9 cache tag test wants 0x03F8FFFC back from an all-ones write.
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16);
            c.WriteTag(TagBase + 0xFFE0, 4, 0xFFFF_FFFF);

            Assert.That(c.ReadTag(TagBase + 0xFFE0, 4), Is.EqualTo(0x03F8_FFFCu));
            Assert.That(c.TagBits, Is.EqualTo(0x03F8_FFFCu));
            Assert.That(new Sun4cCacheArrays().TagBits, Is.EqualTo(0x01F8_FFFCu), "8 contexts unchanged");
        }

        [Test]
        public void ContextFlush_With16Contexts_MatchesOnAllFourCidBits()
        {
            // Context 9 and context 1 differ only in CID3: a flush of context 1 must leave a
            // context 9 line alone.
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16);
            c.WriteTag(TagBase + 0x0100, 4, (9u << 22) | (1u << 19));
            c.Flush(Sun4cCacheFlushKind.Context, 0x0100, 4, context: 1);

            Assert.That(c.ReadTag(TagBase + 0x0100, 4), Is.EqualTo((9u << 22) | (1u << 19)), "context 9 line kept");
            c.Flush(Sun4cCacheFlushKind.Context, 0x0100, 4, context: 9);
            Assert.That(c.ReadTag(TagBase + 0x0100, 4) & Sun4cCacheArrays.TagValid, Is.Zero, "context 9 line flushed");
        }

        [Test]
        public void Tag_LineIsPickedByA15To4()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0xFFF0, 4, 0x0000_1234);
            c.WriteTag(TagBase + 0x0010, 4, 0x0000_5678);

            Assert.That(c.ReadTag(TagBase + 0xFFF0, 4), Is.EqualTo(0x0000_1234u));
            Assert.That(c.ReadTag(TagBase + 0xFFF4, 4), Is.EqualTo(0x0000_1234u), "A3:2 do not pick a tag");
            Assert.That(c.ReadTag(TagBase + 0x1_0010, 4), Is.EqualTo(0x0000_5678u), "A16 and up do not pick a tag");
        }

        [Test]
        public void Data_EveryWordIsSeparate()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            for (uint offset = 0; offset < 0x1_0000; offset += 4)
            {
                c.WriteData(DataBase + offset, 4, offset);
            }
            for (uint offset = 0; offset < 0x1_0000; offset += 4)
            {
                Assert.That(c.ReadData(DataBase + offset, 4), Is.EqualTo(offset));
            }
        }

        [Test]
        public void Read_BeforeWrite_Throws()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();

            Assert.Throws<InvalidOperationException>(() => c.ReadTag(TagBase, 4));
            Assert.Throws<InvalidOperationException>(() => c.ReadData(DataBase, 4));
        }

        [Test]
        public void Read_WhileTheCacheIsOn_ReturnsWhatWasStored()
        {
            // The arrays are the cache's own RAMs; turning the cache on does not change them.
            // Only line fills and CPU writes do, and those are modelled.
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.SetCacheEnabled(true);
            c.WriteTag(TagBase, 4, 0);
            c.WriteData(DataBase, 4, 0x1234);

            Assert.That(c.ReadTag(TagBase, 4), Is.EqualTo(0u));
            Assert.That(c.ReadData(DataBase, 4), Is.EqualTo(0x1234u));
        }

        [Test]
        public void SwitchingTheCacheOnAndOff_KeepsTheArrays()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteData(DataBase, 4, 0x1234);
            c.SetCacheEnabled(true);
            c.SetCacheEnabled(false);

            Assert.That(c.ReadData(DataBase, 4), Is.EqualTo(0x1234u));
        }

        [Test]
        public void StoreWhileOn_IsReadBackAfterSwitchingOff()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.SetCacheEnabled(true);
            c.WriteData(DataBase, 4, 0x1234);
            c.SetCacheEnabled(false);

            Assert.That(c.ReadData(DataBase, 4), Is.EqualTo(0x1234u));
        }

        // ── CPU accesses: hits, fills, writes ──────────────────────────

        private static readonly uint[] Line16 = { 0x1011_1213, 0x2021_2223, 0x3031_3233, 0x4041_4243 };

        [Test]
        public void Lookup_OfALineNeverWritten_Throws()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.SetCacheEnabled(true);

            Assert.Throws<InvalidOperationException>(() => c.TryReadHit(0x5000, true, 0, 4, out _));
        }

        [Test]
        public void Lookup_OfAClearedTag_Misses()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0x5670, 4, 0);

            Assert.That(c.TryReadHit(0x5670, true, 0, 4, out _), Is.False);
        }

        [Test]
        public void Fill_SetsTagFromContextAndPage()
        {
            // SS2 OpenBoot 2.9 cache test 1 (0xFFE8B8F8): ld [0x50000] through PTE 0xE0000000
            // (V, W, S) in context 0, then the tag at 0x80000000 must hold V, W and S.
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16, lineBytes: 32);
            uint[] line = new uint[8];
            c.Fill(0x0005_0000, 0, writable: true, supervisorOnly: true, line, 0, 0);

            uint tag = c.ReadTag(TagBase, 4);
            Assert.That(tag & Sun4cCacheArrays.TagValid, Is.Not.Zero, "V");
            Assert.That(tag & Sun4cCacheArrays.TagWritable, Is.Not.Zero, "W");
            Assert.That(tag & Sun4cCacheArrays.TagSupervisor, Is.Not.Zero, "S");
            Assert.That(tag, Is.EqualTo(0x0038_0014u), "V W S, CID 0, tag id 0x0005");
        }

        [Test]
        public void Fill_TagCarriesTheContext()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16);
            c.Fill(0x1234_5670, 9, writable: false, supervisorOnly: false, Line16, 0x0010_0670, 0);

            Assert.That(c.ReadTag(TagBase + 0x5670, 4), Is.EqualTo((9u << 22) | Sun4cCacheArrays.TagValid | (0x1234u << 2)));
        }

        [Test]
        public void ReadHit_ReturnsTheFilledWordsAndBytes()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.SetCacheEnabled(true);
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.TryReadHit(0x5674, true, 0, 4, out uint w), Is.True);
            Assert.That(w, Is.EqualTo(0x2021_2223u));
            Assert.That(c.TryReadHit(0x5679, true, 0, 1, out uint b), Is.True);
            Assert.That(b, Is.EqualTo(0x31u));
            Assert.That(c.TryReadHit(0x567E, true, 0, 2, out uint h), Is.True);
            Assert.That(h, Is.EqualTo(0x4243u));
            Assert.That(c.ReadData(DataBase + 0x5678, 4), Is.EqualTo(0x3031_3233u), "the data RAM holds the line");
        }

        [Test]
        public void ReadHit_OtherTagId_Misses()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.TryReadHit(0x0001_5670, true, 0, 4, out _), Is.False, "VA16 differs");
        }

        [Test]
        public void ReadHit_SupervisorLine_UserCycleMisses()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, true, supervisorOnly: true, Line16, 0x0000_5670, 0);

            Assert.That(c.TryReadHit(0x5670, false, 0, 4, out _), Is.False);
            Assert.That(c.TryReadHit(0x5670, true, 5, 4, out _), Is.True, "a supervisor line hits in any context");
        }

        [Test]
        public void ReadHit_UserLine_NeedsTheSameContext()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 3, true, supervisorOnly: false, Line16, 0x0000_5670, 0);

            Assert.That(c.TryReadHit(0x5670, false, 3, 4, out _), Is.True);
            Assert.That(c.TryReadHit(0x5670, false, 2, 4, out _), Is.False);
        }

        [Test]
        public void ReadHit_InTheVaHole_Misses()
        {
            // VA31:29 must be all equal for a hit; 0x40005670 has the same VA29:16 as 0x00005670.
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.TryReadHit(0x4000_5670, true, 0, 4, out _), Is.False);
        }

        [Test]
        public void WriteHit_UpdatesTheCachedBytes()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, writable: true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.WriteThrough(0x5671, true, 0, 1, 0xAA, storeDouble: false, cacheable: true), Is.True);
            Assert.That(c.WriteThrough(0x5676, true, 0, 2, 0xBBCC, storeDouble: false, cacheable: true), Is.True);
            Assert.That(c.WriteThrough(0x5678, true, 0, 4, 0xDEAD_BEEF, storeDouble: false, cacheable: true), Is.True);

            Assert.That(c.ReadData(DataBase + 0x5670, 4), Is.EqualTo(0x10AA_1213u));
            Assert.That(c.ReadData(DataBase + 0x5674, 4), Is.EqualTo(0x2021_BBCCu));
            Assert.That(c.ReadData(DataBase + 0x5678, 4), Is.EqualTo(0xDEAD_BEEFu));
        }

        [Test]
        public void WriteMiss_InvalidatesTheLine()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.WriteThrough(0x0001_5670, true, 0, 4, 1, storeDouble: false, cacheable: true), Is.False);
            Assert.That(c.TryReadHit(0x5670, true, 0, 4, out _), Is.False, "the line is gone");
            Assert.That(c.ReadTag(TagBase + 0x5670, 4) & Sun4cCacheArrays.TagValid, Is.Zero, "V reads back clear");
        }

        [Test]
        public void StoreDouble_NeverHits()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.WriteThrough(0x5670, true, 0, 4, 1, storeDouble: true, cacheable: true), Is.False);
            Assert.That(c.TryReadHit(0x5670, true, 0, 4, out _), Is.False);
        }

        [Test]
        public void StoreDouble_OnTheSparcStation2_UpdatesBothWords()
        {
            // What the SPARCstation 2 PROM's "Cache Doubleword-Alignment Write Hit Test" asks for
            // (ss2-29.rom at 0xFFE8DB3C): a valid writable line, STD through it with the cache on,
            // then both words are read back from the data RAM.
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16, lineBytes: 32, Sun4cCacheRules.SparcStation2);
            uint[] line = new uint[8];
            c.Fill(0x0004_0000, 0, true, true, line, 0x0004_0000, 0);

            Assert.That(c.WriteThrough(0x4_0000, true, 0, 4, 0x0004_0000, storeDouble: true, cacheable: true), Is.True);
            Assert.That(c.WriteThrough(0x4_0004, true, 0, 4, 0x0004_0004, storeDouble: true, cacheable: true), Is.True);

            Assert.That(c.ReadData(DataBase + 0x0000, 4), Is.EqualTo(0x0004_0000u));
            Assert.That(c.ReadData(DataBase + 0x0004, 4), Is.EqualTo(0x0004_0004u));
        }

        // The SPARCstation 2 PROM stores to a page that is not cacheable, at an address whose line
        // holds another page, and wants that line still valid (ss2-29.rom 0xFFE8E3A4).
        [TestCase(Sun4cCacheRules.SparcStation1, false)]
        [TestCase(Sun4cCacheRules.SparcStation2, true)]
        public void WriteMiss_ToAPageThatIsNotCacheable(Sun4cCacheRules rules, bool lineKept)
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays(rules: rules);
            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0000_5670, 0);

            Assert.That(c.WriteThrough(0x0001_5670, true, 0, 4, 1, storeDouble: false, cacheable: false), Is.False);

            Assert.That(c.TryReadHit(0x5670, true, 0, 4, out uint word), Is.EqualTo(lineKept));
            if (lineKept) Assert.That(word, Is.EqualTo(Line16[0]), "the data is unchanged");
        }

        [Test]
        public void WriteToALineWithoutW_Misses()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.Fill(0x0000_5670, 0, writable: false, true, Line16, 0x0000_5670, 0);

            Assert.That(c.WriteThrough(0x5670, true, 0, 4, 1, storeDouble: false, cacheable: true), Is.False);
            Assert.That(c.TryReadHit(0x5670, true, 0, 4, out _), Is.False);
        }

        [Test]
        public void LineOf32Bytes_IsPickedByA15To5()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays(contexts: 16, lineBytes: 32);
            c.WriteTag(TagBase + 0x0020, 4, 0x0000_1234);
            c.WriteTag(TagBase + 0x0040, 4, 0x0000_5678);

            Assert.That(c.LineCount, Is.EqualTo(2048));
            Assert.That(c.ReadTag(TagBase + 0x0030, 4), Is.EqualTo(0x0000_1234u), "A4 does not pick a 32-byte line");
            Assert.That(c.ReadTag(TagBase + 0x0040, 4), Is.EqualTo(0x0000_5678u));
        }

        [Test]
        public void MayHold_FollowsTheFilledLines()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            Assert.That(c.MayHold(0x0010_0670, 0), Is.False, "nothing valid");

            c.Fill(0x0000_5670, 0, true, true, Line16, 0x0010_0670, 0);
            Assert.That(c.MayHold(0x0010_067C, 0), Is.True, "same physical line");
            Assert.That(c.MayHold(0x0010_0680, 0), Is.False, "next physical line");
            Assert.That(c.MayHold(0x0010_0670, 1), Is.False, "other space");

            c.WriteThrough(0x0001_5670, true, 0, 4, 1, false, cacheable: true);
            Assert.That(c.MayHold(0x0010_0670, 0), Is.False, "invalidated by a write miss");

            c.WriteTag(TagBase, 4, Sun4cCacheArrays.TagValid);
            Assert.That(c.MayHold(0x0020_0000, 0), Is.True, "a valid tag software wrote may hold anything");
        }

        [Test]
        public void AfterSwitchingOff_AStoreIsReadBack()
        {
            // The SS1+ PROM's cache tests: cache off (system enable 0xA0), fill, read back.
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.SetCacheEnabled(true);
            c.SetCacheEnabled(false);
            c.WriteTag(TagBase + 0x20, 4, 0x0108_0004);

            Assert.That(c.ReadTag(TagBase + 0x20, 4), Is.EqualTo(0x0108_0004u));
        }

        // Tag for VA 0x12345670 in context 3, user page: CID 3, V, tag id = VA29:16 = 0x1234.
        private const uint UserTag = (3u << 22) | (1u << 19) | (0x1234u << 2);

        // As the SPARCstation 2 PROM tests it (ss2-29.rom 0xFFE845B0 on): one store takes the
        // matching lines of its 4 KB, first and last, and no line of the next 4 KB.
        [TestCase(Sun4cCacheFlushKind.Context, 0x0000_E000u, false)]
        [TestCase(Sun4cCacheFlushKind.Page, 0x000C_E000u, false)]
        [TestCase(Sun4cCacheFlushKind.Segment, 0x000C_E000u, false)]
        [TestCase(Sun4cCacheFlushKind.Any, 0x0000_E000u, true)]
        public void HardwareFlush_TakesTheMatchingLinesOf4KB(Sun4cCacheFlushKind kind, uint store, bool otherContextToo)
        {
            const uint Tag = Sun4cCacheArrays.TagValid | (0xCu << 2);   // VA 0x000Cxxxx, context 0
            Sun4cCacheArrays c = new Sun4cCacheArrays(16, 32, Sun4cCacheRules.SparcStation2);
            c.WriteTag(TagBase + 0xE000, 4, Tag);
            c.WriteTag(TagBase + 0xE020, 4, Tag | (1u << 22));
            c.WriteTag(TagBase + 0xEFE0, 4, Tag);
            c.WriteTag(TagBase + 0xF000, 4, Tag);
            c.WriteTag(TagBase + 0xDFE0, 4, Tag);

            c.FlushPageOfLines(kind, store, 4, context: 0);

            Assert.That(c.ReadTag(TagBase + 0xE000, 4) & Sun4cCacheArrays.TagValid, Is.Zero, "first line");
            Assert.That(c.ReadTag(TagBase + 0xEFE0, 4) & Sun4cCacheArrays.TagValid, Is.Zero, "last line");
            Assert.That((c.ReadTag(TagBase + 0xE020, 4) & Sun4cCacheArrays.TagValid) == 0, Is.EqualTo(otherContextToo), "a line of context 1");
            Assert.That(c.ReadTag(TagBase + 0xF000, 4), Is.EqualTo(Tag), "the next 4 KB");
            Assert.That(c.ReadTag(TagBase + 0xDFE0, 4), Is.EqualTo(Tag), "the 4 KB before");
        }

        [Test]
        public void ContextFlush_MatchingUserLine_BecomesInvalid()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0x5670, 4, UserTag);
            c.Flush(Sun4cCacheFlushKind.Context, 0x5670, 4, context: 3);

            Assert.That(c.ReadTag(TagBase + 0x5670, 4) & Sun4cCacheArrays.TagValid, Is.Zero);
        }

        [Test]
        public void ContextFlush_OtherContextOrSupervisorLine_IsKept()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0x5670, 4, UserTag);
            c.WriteTag(TagBase + 0x5680, 4, UserTag | Sun4cCacheArrays.TagSupervisor);
            c.Flush(Sun4cCacheFlushKind.Context, 0x5670, 4, context: 2);
            c.Flush(Sun4cCacheFlushKind.Context, 0x5680, 4, context: 3);

            Assert.That(c.ReadTag(TagBase + 0x5670, 4), Is.EqualTo(UserTag));
            Assert.That(c.ReadTag(TagBase + 0x5680, 4), Is.EqualTo(UserTag | Sun4cCacheArrays.TagSupervisor));
        }

        [Test]
        public void PageFlush_ComparesA29To16()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteTag(TagBase + 0x5670, 4, UserTag);
            c.Flush(Sun4cCacheFlushKind.Page, 0x1235_5670, 4, context: 3);
            Assert.That(c.ReadTag(TagBase + 0x5670, 4), Is.EqualTo(UserTag), "other page: kept");

            c.Flush(Sun4cCacheFlushKind.Page, 0x1234_5670, 4, context: 3);
            Assert.That(c.ReadTag(TagBase + 0x5670, 4) & Sun4cCacheArrays.TagValid, Is.Zero);
        }

        [Test]
        public void SegmentFlush_ComparesA29To18_SupervisorLineAnyContext()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            uint tag = UserTag | Sun4cCacheArrays.TagSupervisor;
            c.WriteTag(TagBase + 0x5670, 4, tag);
            c.Flush(Sun4cCacheFlushKind.Segment, 0x1238_5670, 4, context: 0);
            Assert.That(c.ReadTag(TagBase + 0x5670, 4), Is.EqualTo(tag), "other segment: kept");

            // 0x1237 has the same A29:18 as 0x1234.
            c.Flush(Sun4cCacheFlushKind.Segment, 0x1237_5670, 4, context: 0);
            Assert.That(c.ReadTag(TagBase + 0x5670, 4) & Sun4cCacheArrays.TagValid, Is.Zero);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void SubWordTagAccess_Throws(int size)
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();

            Assert.Throws<InvalidOperationException>(() => c.WriteTag(TagBase, size, 0));
        }

        [Test]
        public void SubWordDataStore_WritesOnlyItsBytes()
        {
            // The data RAMs have one write enable per byte, set from the size and A1:0
            // (S4-Cache, "Cache Write Hits"). The SS2 OpenBoot 2.9 PROM stores bytes there.
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteData(DataBase + 4, 4, 0x1122_3344);
            c.WriteData(DataBase + 5, 1, 0xAA);
            c.WriteData(DataBase + 6, 2, 0xBBCC);

            Assert.That(c.ReadData(DataBase + 4, 4), Is.EqualTo(0x11AA_BBCCu));
            Assert.That(c.ReadData(DataBase + 5, 1), Is.EqualTo(0xAAu));
            Assert.That(c.ReadData(DataBase + 6, 2), Is.EqualTo(0xBBCCu));
        }

        [Test]
        public void SubWordDataStore_LeavesTheOtherBytesUnknown()
        {
            Sun4cCacheArrays c = new Sun4cCacheArrays();
            c.WriteData(DataBase + 3, 1, 0x55);

            Assert.That(c.ReadData(DataBase + 3, 1), Is.EqualTo(0x55u));
            Assert.Throws<InvalidOperationException>(() => c.ReadData(DataBase, 4), "bytes 0-2 never written");
            Assert.Throws<InvalidOperationException>(() => c.ReadData(DataBase + 2, 1));
        }
    }
}
