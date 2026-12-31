//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SuperSPARC cache path remembers the last lines it hit. Two processors run the same random
    /// accesses, one of them looking everything up each time, and must agree in every answer and in
    /// the whole state: tags, history bits, data, the TLB with its used marks, fault registers and memory.
    /// </summary>
    [TestFixture]
    public class SuperSparcRememberedLinesTests
    {
        private const uint Enable = 1u << 0;
        private const uint DataCache = 1u << 8;
        private const uint InstructionCache = 1u << 9;
        private const uint Snoop = 1u << 14;
        private const uint AlternateCacheable = 1u << 15;
        private const uint CachesOn = Enable | DataCache | InstructionCache | Snoop;

        private const uint ContextTable = 0x1000;
        private const uint PageTables = 0x4000;
        private const uint TagPtag = 0x8000_0000u;
        private const uint TagStag = 0x4000_0000u;
        private const int SupervisorData = 0x0B;

        private sealed class Processor
        {
            public readonly uint[] Memory = new uint[256 * 1024];
            public readonly Srmmu Walker = new Srmmu();
            public readonly SuperSparcMmu Mmu;
            public readonly SuperSparcCaches Caches = new SuperSparcCaches();
            public readonly SuperSparcCachePath Path;

            public Processor(bool remembers, bool tagsWritten = true)
            {
                Walker.PhysicalReadUInt32 = ReadTable;
                Walker.PhysicalWriteUInt32 = (pa, v) => Memory[Word(pa)] = v;
                Mmu = new SuperSparcMmu(Walker, mbusMode: true);
                Path = new SuperSparcCachePath(Mmu, Caches, Read, Write) { RemembersLines = remembers };
                for (uint i = 0; i < (uint)Memory.Length; i++)
                {
                    Memory[i] = 0xA000_0000u | i;
                }
                if (!tagsWritten)
                {
                    return;
                }
                Caches.FlashClearInstruction(0);
                Caches.FlashClearInstruction(0x8000_0000u);
                Caches.FlashClearData(0);
                Caches.FlashClearData(0x8000_0000u);
                // Every tag has a value, so that all of them can be read back. The data words have
                // none yet: a line made valid over them stops the run in both.
                for (uint set = 0; set < 128; set++)
                {
                    for (uint line = 0; line < 5; line++)
                    {
                        if (set < 64)
                        {
                            Caches.WriteInstructionTag(TagPtag | (line << 26) | (set << 6) | 4u, 0);
                        }
                        if (line < 4)
                        {
                            Caches.WriteDataTag(TagPtag | (line << 26) | (set << 5), 0);
                            Caches.WriteDataTag(TagPtag | (line << 26) | (set << 5) | 4u, 0);
                        }
                    }
                }
            }

            // Whether every other fetch asks for the window first, as generated code does.
            public bool OpensWindow;

            public long Opened;

            private bool _openThisTime;

            public bool WindowHolds(uint address, int supervisor)
            {
                InstructionWindow window = Path.FetchWindow;
                return window.Keys[(address >> 5) % InstructionWindow.BlocksPerPage] == InstructionWindow.Key(address, (uint)supervisor);
            }

            // A fetch as the CPU makes it: from the window, or else through the path.
            public uint Fetch(uint address, int supervisor)
            {
                _openThisTime = !_openThisTime;
                if (OpensWindow && _openThisTime && !WindowHolds(address, supervisor) && Path.TryOpenFetchWindow(address, 0x08 + supervisor))
                {
                    Opened++;
                    Assert.That(WindowHolds(address, supervisor), Is.True, "the window was opened");
                }
                if (Path.FetchWindow.TryFetch(address, (uint)supervisor, out uint instruction))
                {
                    return instruction;
                }
                return Answer(Path.Read(address, AccessKind.InstructionFetch, 0x08 + supervisor, 4, out uint v, out TranslationFault f), v, f);
            }

            // A load as the CPU makes it: from the window, or else through the path.
            public uint Load(uint address, int asi, int size)
            {
                if (Path.DataWindow.TryLoad(address, asi, size, out uint value))
                {
                    return value;
                }
                return Answer(Path.Read(address, AccessKind.Read, asi, size, out uint v, out TranslationFault f), v, f);
            }

            // A store as the CPU makes it.
            public uint Store(uint address, int asi, int size, uint value)
            {
                if (Path.DataWindow.TryStore(address, asi, size, value))
                {
                    return 0;
                }
                return Answer(Path.Write(address, asi, size, value, out TranslationFault f), 0, f);
            }

            // One page of context 0 or 1, all accesses allowed, on one of the frames 0x80 up.
            public void MapPage(uint context, uint page, uint frame)
            {
                uint level3 = PageTables + (context * 0x4000) + 0x800 + ((page >> 8) * 0x100);
                Memory[(level3 >> 2) + (page & 63)] = (frame << 8) | 0x80u | (3u << 2) | 2u;
            }

            // The words of the page tables that went over the bus, and their addresses in order.
            public long TableReads { get; private set; }

            public ulong TableReadSum { get; private set; }

            private uint ReadTable(uint pa)
            {
                TableReads++;
                TableReadSum = (TableReadSum ^ pa) * 0x0000_0100_0000_01B3UL;    // the 64-bit FNV prime
                return Memory[Word(pa)];
            }

            private uint Word(uint pa) => (pa >> 2) & (uint)(Memory.Length - 1);

            private uint Read(uint pa, int space, int sizeBytes)
            {
                int shift = (4 - sizeBytes - (int)(pa & 3u)) * 8;
                uint mask = sizeBytes == 4 ? uint.MaxValue : (1u << (sizeBytes * 8)) - 1u;
                return (Memory[Word(pa)] >> shift) & mask;
            }

            private void Write(uint pa, int space, int sizeBytes, uint value)
            {
                int shift = (4 - sizeBytes - (int)(pa & 3u)) * 8;
                uint mask = (sizeBytes == 4 ? uint.MaxValue : (1u << (sizeBytes * 8)) - 1u) << shift;
                Memory[Word(pa)] = (Memory[Word(pa)] & ~mask) | ((value << shift) & mask);
            }

            // Context 0 and 1 have their own tables. Mapped are the first 64 pages of the segments 0
            // and 4: page n of one and page n of the other share a place in the 256 kept translations.
            public void BuildTables(Random random)
            {
                for (uint context = 0; context < 2; context++)
                {
                    uint level1 = PageTables + (context * 0x4000);
                    uint level2 = level1 + 0x400;
                    Memory[(ContextTable >> 2) + context] = (level1 >> 4) | 1u;
                    Array.Clear(Memory, (int)(level1 >> 2), 256);
                    Array.Clear(Memory, (int)(level2 >> 2), 64);
                    Memory[level1 >> 2] = (level2 >> 4) | 1u;
                    for (uint half = 0; half < 2; half++)
                    {
                        uint level3 = level1 + 0x800 + (half * 0x100);
                        Memory[(level2 >> 2) + (half * 4)] = (level3 >> 4) | 1u;
                        for (uint page = 0; page < 64; page++)
                        {
                            Memory[(level3 >> 2) + page] = RandomPage(random);
                        }
                    }
                }
            }

            // Eight physical pages, so that several virtual pages meet in one line; mostly read,
            // write and execute, sometimes less; mostly cacheable; now and then not valid.
            public static uint RandomPage(Random random)
            {
                uint access = random.Next(4) != 0 ? 3u : (uint)random.Next(8);
                uint cacheable = random.Next(8) != 0 ? 0x80u : 0u;
                uint type = random.Next(40) != 0 ? 2u : 0u;
                return ((0x80u + (uint)random.Next(8)) << 8) | cacheable | (access << 2) | type;
            }
        }

        private delegate uint Operation(Processor processor);

        // What an operation gave: its answer, or that it stopped the run.
        private static string Outcome(Processor processor, Operation operation)
        {
            try
            {
                return operation(processor).ToString("X8");
            }
            catch (NotSupportedException e)
            {
                return e.Message;
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void RandomAccesses_GiveTheSameAnswersAndState_AsLookingEachOneUp(int seed)
        {
            Processor remembering = new Processor(remembers: true) { OpensWindow = true };
            Processor lookingUp = new Processor(remembers: false);
            remembering.BuildTables(new Random(seed));
            lookingUp.BuildTables(new Random(seed));
            Random random = new Random(seed + 100);
            Both(remembering, lookingUp, 0, p => { p.Mmu.WriteRegister(0x100, ContextTable >> 4); return 0; });
            Both(remembering, lookingUp, 0, p => { p.Mmu.WriteRegister(0x000, CachesOn); return 0; });

            uint block = 0;
            uint[] blocks = new uint[InstructionWindow.BlocksPerPage * 8];
            for (int step = 1; step <= 120_000; step++)
            {
                // Mostly the block of the access before, or one of a few near it.
                if (random.Next(4) == 0)
                {
                    // Now and then any of the 128 pages, so that the 64 TLB entries run out and the
                    // used marks decide which one goes.
                    uint page = (uint)random.Next(random.Next(3) == 0 ? 64 : 6) | (random.Next(3) == 0 ? 0x100u : 0u);
                    block = (page << 12) | ((uint)random.Next(6) << 5);
                }
                Both(remembering, lookingUp, step, NextOperation(random, block));
                CheckBlocksOfTheWindow(remembering, blocks, step);
                if ((step & 15) == 0)
                {
                    CompareState(remembering, lookingUp, step);
                }
            }
            Assert.That(remembering.Memory, Is.EqualTo(lookingUp.Memory));
            Assert.That(remembering.Path.FetchWindow.Fetches, Is.GreaterThan(3_000), "fetches from the window");
            Assert.That(remembering.Opened, Is.GreaterThan(1_000), "windows opened for generated code");
            Assert.That(remembering.Path.DataWindow.Loads, Is.GreaterThan(3_000), "loads from the window");
            Assert.That(remembering.Path.DataWindow.Stores, Is.GreaterThan(1_000), "stores through the window");
            Assert.That(lookingUp.Path.FetchWindow.Fetches, Is.Zero);
            Assert.That(lookingUp.Path.DataWindow.Loads, Is.Zero);
            Assert.That(lookingUp.Path.DataWindow.Stores, Is.Zero);
            Assert.That(lookingUp.Walker.TlbHits, Is.GreaterThan(20_000), "the accesses hit often enough to be remembered");
        }

        /// <summary>
        /// The same with a processor that asks its 64-entry TLB on every access, and keeps nothing beside it:
        /// each access reads the same words of the page tables, in the same order, and gives up the same entries.
        /// </summary>
        /// <param name="seed">
        /// The start of the random numbers.
        /// </param>
        /// <param name="segments">
        /// Whether a segment now and then has one entry for all its 64 pages.
        /// </param>
        [Test]
        public void RandomAccesses_WalkTheTables_AsWithOnlyThe64Entries([Values(1, 2, 3)] int seed, [Values] bool segments)
        {
            Processor remembering = new Processor(remembers: true);
            Processor asking = new Processor(remembers: false);
            asking.Walker.TlbEnabled = false;
            remembering.BuildTables(new Random(seed));
            asking.BuildTables(new Random(seed));
            Random random = new Random(seed + 200);
            Both(remembering, asking, 0, p => { p.Mmu.WriteRegister(0x100, ContextTable >> 4); return 0; });
            Both(remembering, asking, 0, p => { p.Mmu.WriteRegister(0x000, CachesOn); return 0; });
            uint block = 0;
            for (int step = 1; step <= 120_000; step++)
            {
                if (random.Next(4) == 0)
                {
                    uint page = (uint)random.Next(random.Next(3) == 0 ? 64 : 6) | (random.Next(3) == 0 ? 0x100u : 0u);
                    block = (page << 12) | ((uint)random.Next(6) << 5);
                }
                Both(remembering, asking, step, NextOperation(random, block));
                if (segments && random.Next(400) == 0)
                {
                    // Segment 4 of context 0 comes and goes as one entry of 256 KB.
                    uint entry = random.Next(2) == 0 ? (0x80u << 8) | 0x80u | (3u << 2) | 2u : ((PageTables + 0x900) >> 4) | 1u;
                    Both(remembering, asking, step, p => p.Memory[((PageTables + 0x400) >> 2) + 4] = entry);
                }
                if (remembering.TableReads != asking.TableReads || remembering.TableReadSum != asking.TableReadSum)
                {
                    Assert.Fail($"step {step}: {remembering.TableReads} words of the tables read, with only the 64 entries {asking.TableReads}");
                }
                if ((step & 15) == 0)
                {
                    CompareTlb(remembering, asking, step);
                }
            }
            Assert.That(remembering.Memory, Is.EqualTo(asking.Memory));
            Assert.That(asking.TableReads, Is.GreaterThan(10_000));
            Assert.That(remembering.Path.DataWindow.Loads, Is.GreaterThan(1_000), "loads from the window");
            Assert.That(remembering.Path.FetchWindow.Fetches, Is.GreaterThan(1_000), "fetches from the window");
        }

        /// <summary>
        /// 100 pages in turn, three times: more than the TLB holds, so the tables are read again.
        /// </summary>
        /// <param name="way">
        /// What the CPU does with each page.
        /// </param>
        [Test]
        public void AHundredPagesInTurn_WalkTheTablesAsOftenAs64EntriesNeed([Values] Way way)
        {
            Processor p = new Processor(remembers: true);
            MapAllPages(p);
            // Segment 1 too, so that no two of the 100 pages share a place in the 256 kept translations.
            p.Memory[((PageTables + 0x400) >> 2) + 1] = ((PageTables + 0x900) >> 4) | 1u;
            EntriesOfTheManual entries = new EntriesOfTheManual();
            for (int round = 0; round < 3; round++)
            {
                long before = p.TableReads;
                int walks = 0;
                for (uint page = 0; page < 100; page++)
                {
                    uint address = (page << 12) | Used;
                    // The second one is answered by what is remembered.
                    for (int i = 0; i < 2; i++)
                    {
                        if (way == Way.Fetch) p.Fetch(address, 1);
                        else if (way == Way.Load) p.Load(address, SupervisorData, 4);
                        else p.Store(address, SupervisorData, 4, Stored);
                    }
                    if (!entries.Holds(page)) walks++;
                }
                Assert.That(walks, Is.GreaterThanOrEqualTo(100 - 64), $"round {round}: walks the 64 entries need");
                Assert.That(p.TableReads - before, Is.EqualTo(walks * 4), $"round {round}: four words of the tables for each walk");
            }
        }

        // The TLB of page 88, written down once more: which of 64 entries is given up. No page is locked.
        private sealed class EntriesOfTheManual
        {
            private readonly long[] _page = new long[64];
            private readonly bool[] _used = new bool[64];

            public EntriesOfTheManual()
            {
                Array.Fill(_page, -1);
            }

            // An access to a page: whether an entry had it. It has one afterwards.
            public bool Holds(uint page)
            {
                int entry = Array.IndexOf(_page, page);
                bool held = entry >= 0;
                if (!held)
                {
                    // "starting its selection from entry '0'": an invalid one, else the first not used.
                    entry = Array.IndexOf(_page, -1L);
                    if (entry < 0) entry = Array.IndexOf(_used, false);
                    _page[entry] = page;
                }
                _used[entry] = true;
                if (Array.IndexOf(_used, false) < 0)
                {
                    // "all used bits, except the last one to be set ... are cleared"
                    Array.Clear(_used);
                    _used[entry] = true;
                }
                return held;
            }
        }

        // The CPU's generated code is made from the eight words a block had when the window was opened on
        // it, and is used until the window closes there: until then no word of it may change.
        private static void CheckBlocksOfTheWindow(Processor p, uint[] blocks, int step)
        {
            InstructionWindow window = p.Path.FetchWindow;
            for (int place = 0; place < InstructionWindow.BlocksPerPage; place++)
            {
                if ((window.Keys[place] & 3) != 0) continue;          // closed
                Span<uint> kept = blocks.AsSpan(place * 8, 8);
                if (window.Translations[place] == window.NoTranslation)
                {
                    window.Translations[place] = window.NoTranslation + 1;
                    window.Block(place).CopyTo(kept);
                }
                else if (!window.Block(place).SequenceEqual(kept))
                {
                    Assert.Fail($"step {step}: the words of place {place} changed while the window held them");
                }
            }
        }

        // When every entry of the TLB is marked used, all marks but the last go (page 88). A store to
        // a page whose mark went in this way must mark it again, or the wrong entry is given up.
        [Test]
        public void AStoreToARememberedLine_MarksItsTlbEntryAgain_WhenTheMarksWereCleared()
        {
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            Both(remembering, lookingUp, 0, p => { MapAllPages(p); return 0; });
            // All 64 pages come in, and the last one clears the marks of the others.
            for (uint page = 0; page < 64; page++)
            {
                StoreBoth(remembering, lookingUp, (page << 12) | 0x20u);
            }
            // One store sets the mark of page 0, the next one is remembered.
            StoreBoth(remembering, lookingUp, 0);
            StoreBoth(remembering, lookingUp, 0);
            // The others get their marks; the last one clears that of page 0.
            for (uint page = 1; page < 63; page++)
            {
                StoreBoth(remembering, lookingUp, (page << 12) | 0x20u);
            }
            StoreBoth(remembering, lookingUp, 0);
            // A page more: page 0, just used, must stay in the TLB.
            StoreBoth(remembering, lookingUp, 0x10_0020u);
            CompareState(remembering, lookingUp, 0);
        }

        // Three loads by physical address of the other lines of a set clear the history bit of the
        // remembered line. The next load of that line sets it again (page 75).
        [Test]
        public void ALoadOfARememberedLine_SetsItsHistoryBitAgain_WhenOtherLinesClearedIt()
        {
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            Both(remembering, lookingUp, 0, p => { MapAllPages(p); p.Mmu.WriteRegister(0x000, CachesOn | AlternateCacheable); return 0; });
            // The other three lines come in first: taking them in would end what is remembered.
            LoadOtherLines(remembering, lookingUp);
            Both(remembering, lookingUp, 0, p => p.Load(0x40, SupervisorData, 4));
            LoadOtherLines(remembering, lookingUp);
            CompareState(remembering, lookingUp, 0);
            Both(remembering, lookingUp, 4, p => p.Load(0x40, SupervisorData, 4));
            CompareState(remembering, lookingUp, 1);
        }

        /// <summary>
        /// The three ways the CPU uses a remembered line.
        /// </summary>
        public enum Way
        {
            /// <summary>
            /// An instruction fetch.
            /// </summary>
            Fetch,

            /// <summary>
            /// A load.
            /// </summary>
            Load,

            /// <summary>
            /// A store.
            /// </summary>
            Store,
        }

        // Address 0x40 of page 0, on frame 0x80, used until the CPU takes it from its window.
        private static Processor WithARememberedLine(Way way)
        {
            Processor p = new Processor(remembers: true);
            MapAllPages(p);
            long before = Windowed(p);
            for (int i = 0; i < 4; i++)
            {
                Use(p, way);
            }
            Assert.That(Windowed(p), Is.GreaterThan(before), "the window answered: without that the test proves nothing");
            return p;
        }

        private static long Windowed(Processor p) => p.Path.FetchWindow.Fetches + p.Path.DataWindow.Loads + p.Path.DataWindow.Stores;

        private const uint Used = 0x40;
        private const uint Stored = 0x1234_5678u;

        private static uint Use(Processor p, Way way)
        {
            return way switch
            {
                Way.Fetch => p.Fetch(Used, 1),
                Way.Load => p.Load(Used, SupervisorData, 4),
                _ => p.Store(Used, SupervisorData, 4, Stored),
            };
        }

        // The next use of address 0x40 has to reach the frame, and no other.
        private static void AssertReaches(Processor p, Way way, uint frame)
        {
            // Nothing else may come in between: another access could end what is remembered by itself.
            uint got = Use(p, way);
            if (way == Way.Store)
            {
                // The frame as another page shows it: page n is on frame 0x80 + n.
                Assert.That(p.Load(((frame - 0x80u) << 12) | Used, SupervisorData, 4), Is.EqualTo(Stored), "the store reached the new frame");
            }
            else
            {
                Assert.That(got, Is.EqualTo(p.Memory[((frame << 12) | Used) >> 2]), "what the new frame holds");
            }
        }

        [Test]
        public void ANewPageTableEntry_AfterADemap_EndsWhatIsRemembered([Values] Way way)
        {
            Processor p = WithARememberedLine(way);
            p.MapPage(0, 0, 0x81);
            p.Mmu.Demap(0);
            AssertReaches(p, way, 0x81);
        }

        [Test]
        public void AnotherContext_EndsWhatIsRemembered([Values] Way way)
        {
            Processor p = WithARememberedLine(way);
            for (uint page = 0; page < 8; page++)
            {
                p.MapPage(1, page, 0x80u + page);
            }
            p.MapPage(1, 0, 0x82);
            p.Mmu.WriteRegister(0x200, 1);
            AssertReaches(p, way, 0x82);
        }

        // No demap: the page falls out of the 64 entries of the TLB, and the walk of a store then
        // finds the new entry in the tables.
        [Test]
        public void AStoreThatWalksToAnotherFrame_EndsWhatLoadsAndFetchesRemember([Values(Way.Fetch, Way.Load)] Way way)
        {
            Processor p = WithARememberedLine(way);
            p.MapPage(0, 0, 0x83);
            for (uint round = 0; round < 2; round++)
            {
                for (uint page = 1; page < 64; page++)
                {
                    p.Load((page << 12) | 0x800u, SupervisorData, 4);
                }
                p.Load(0x10_1800u, SupervisorData, 4);
            }
            p.Store(0x20, SupervisorData, 4, 1);
            AssertReaches(p, way, 0x83);
        }

        // As above, but the last fetch went to the same line through another page: only that page is
        // still remembered for the block, and the window must not go on holding the first one.
        [Test]
        public void AFetchThroughAnotherPageOfTheFrame_ClosesTheWindowOfTheFirst()
        {
            Processor p = WithARememberedLine(Way.Fetch);
            // Both halves of the line are used, so another use of it does not end what is remembered.
            p.Fetch(Used + 0x20, 1);
            for (int i = 0; i < 3; i++) p.Fetch(Used, 1);
            p.Fetch(0x8000 | Used, 1);           // page 8 is on frame 0x80 too
            p.MapPage(0, 0, 0x83);
            for (uint round = 0; round < 2; round++)
            {
                // Not page 8: a new translation of it would close the window at the block by itself.
                for (uint page = 1; page < 64; page++)
                {
                    if (page != 8) p.Load((page << 12) | 0x800u, SupervisorData, 4);
                }
                p.Load(0x10_1800u, SupervisorData, 4);
                p.Load(0x10_2800u, SupervisorData, 4);
            }
            p.Store(0x20, SupervisorData, 4, 1);
            AssertReaches(p, Way.Fetch, 0x83);
        }

        [Test]
        public void TheWindow_IsOpenBehindTheFetchThatFillsTheLine()
        {
            Processor p = new Processor(remembers: true);
            MapAllPages(p);
            p.Fetch(Used, 1);
            p.Fetch(Used, 1);
            Assert.That(p.WindowHolds(Used, 1), Is.True);
        }

        // The first look-up behind a change of the translations closes the window. When that is the one that opens
        // the window for generated code, the next load must not close it again.
        [Test]
        public void TheWindow_OpenedBehindAnotherContext_StaysOpen()
        {
            Processor p = WithARememberedLine(Way.Fetch);
            p.Mmu.WriteRegister(0x200, 1);
            p.Mmu.WriteRegister(0x200, 0);
            // The walk of a store brings the page back, and no fetch or load has been looked up yet.
            p.Store(0x800, SupervisorData, 4, 1);
            Assert.That(p.Path.TryOpenFetchWindow(Used, 0x09), Is.True);
            p.Load(0x2800, SupervisorData, 4);
            Assert.That(p.WindowHolds(Used, 1), Is.True);
        }

        // Generated code asks in the middle of a call, with instructions run that nobody has counted yet: the CPU's own
        // fetch behind it has to be the one that stops the run.
        [Test]
        public void ATagNothingHasSet_StopsTheRunAtTheFetch_NotWhenTheWindowIsAskedFor()
        {
            Processor p = new Processor(remembers: true, tagsWritten: false);
            MapAllPages(p);
            p.Mmu.WriteRegister(0x000, CachesOn & ~DataCache);
            p.Load(Used, SupervisorData, 4);     // past the data cache; the page is held from now on
            Assert.That(p.Path.TryOpenFetchWindow(Used, 0x09), Is.False);
            Assert.Throws<NotSupportedException>(() => p.Fetch(Used, 1));
        }

        /// <summary>
        /// What the instruction cache cannot answer by itself is left to the CPU's own fetch, and nothing goes over
        /// the bus for it.
        /// </summary>
        /// <param name="why">
        /// Why the cache cannot answer.
        /// </param>
        [TestCase("the line is not in the cache")]
        [TestCase("the cache is off")]
        [TestCase("the MMU is off")]
        [TestCase("boot mode")]
        [TestCase("the translation is not held")]
        [TestCase("the page may not be fetched from")]
        [TestCase("the page is not cacheable")]
        public void TheWindow_IsNotOpened_When(string why)
        {
            const uint BootMode = 1u << 13;
            Processor p = new Processor(remembers: true);
            MapAllPages(p);
            uint entry = (PageTables + 0x800) >> 2;
            if (why == "the page may not be fetched from") p.Memory[entry] = (0x80u << 8) | 0x80u | 2u;       // ACC 0: read only
            if (why == "the page is not cacheable") p.Memory[entry] = (0x80u << 8) | (3u << 2) | 2u;
            // Page 8 is on frame 0x80 too: through it the line comes into the cache whatever the entry of page 0 says.
            if (why != "the line is not in the cache") p.Fetch(0x8000 | Used, 1);
            p.Load(Used, SupervisorData, 4);
            switch (why)
            {
                case "the cache is off": p.Mmu.WriteRegister(0x000, CachesOn & ~InstructionCache); break;
                case "the MMU is off": p.Mmu.WriteRegister(0x000, CachesOn & ~Enable); break;
                case "boot mode": p.Mmu.WriteRegister(0x000, CachesOn | BootMode); break;
                case "the translation is not held": p.Mmu.Demap(0); break;
                default: break;
            }
            long tables = p.TableReads;
            long hits = p.Walker.TlbHits;
            long fetches = p.Path.FetchWindow.Fetches;
            Assert.That(p.Path.TryOpenFetchWindow(Used, 0x09), Is.False);
            Assert.That(p.TableReads, Is.EqualTo(tables), "words of the page tables read");
            Assert.That(p.Walker.TlbHits, Is.EqualTo(hits), "hits counted");
            Assert.That(p.Path.FetchWindow.Fetches, Is.EqualTo(fetches));
        }

        [Test]
        public void ADeviceThatWritesTheLine_EndsWhatIsRemembered([Values(Way.Fetch, Way.Load)] Way way)
        {
            Processor p = WithARememberedLine(way);
            p.Path.SnoopDvmaWrite(0x8_0040, 0);
            p.Memory[0x8_0040 >> 2] = 0x5555_AAAA;
            Assert.That(Use(p, way), Is.EqualTo(0x5555_AAAAu));
        }

        [Test]
        public void AFlashClear_EndsWhatIsRemembered([Values(Way.Fetch, Way.Load)] Way way)
        {
            Processor p = WithARememberedLine(way);
            p.Memory[0x8_0040 >> 2] = 0x5555_AAAA;
            p.Caches.FlashClearInstruction(0);
            p.Caches.FlashClearData(0);
            Assert.That(Use(p, way), Is.EqualTo(0x5555_AAAAu));
        }

        [Test]
        public void CodeThatChangesItself_IsFetchedAnew([Values] bool throughTheWindow)
        {
            Processor p = WithARememberedLine(Way.Fetch);
            if (throughTheWindow)
            {
                // The data cache owns the line; the fetch after it takes the line from there, and both
                // caches then share it.
                for (int i = 0; i < 4; i++)
                {
                    p.Store(Used, SupervisorData, 4, 2);
                }
                Assert.That(p.Path.DataWindow.Stores, Is.GreaterThan(0));
                Assert.That(p.Fetch(Used, 1), Is.EqualTo(2u));
                Assert.That(p.Fetch(Used, 1), Is.EqualTo(2u));
            }
            p.Store(Used, SupervisorData, 4, Stored);
            Assert.That(p.Fetch(Used, 1), Is.EqualTo(Stored));
        }

        [Test]
        public void AStoreToALineAnInstructionFetchHasShared_TakesTheLongWay()
        {
            Processor p = WithARememberedLine(Way.Store);
            Assert.That(p.Fetch(Used, 1), Is.EqualTo(Stored));
            p.Store(Used, SupervisorData, 4, 7);
            Assert.That(p.Fetch(Used, 1), Is.EqualTo(7u));
        }

        [Test]
        public void ALineThatIsReplaced_IsNotUsedAnyMore([Values(Way.Load, Way.Store)] Way way)
        {
            Processor p = WithARememberedLine(way);
            // Seven other frames in the same set of four lines.
            for (uint page = 1; page < 8; page++)
            {
                p.Load((page << 12) | Used, SupervisorData, 4);
            }
            uint expected = way == Way.Store ? Stored : 0xA000_0000u | (0x8_0040u >> 2);
            Assert.That(p.Load(Used, SupervisorData, 4), Is.EqualTo(expected));
            p.Store(Used, SupervisorData, 4, 9);
            Assert.That(p.Load((8u << 12) | Used, SupervisorData, 4), Is.EqualTo(9u), "page 8 is on the same frame");
        }

        // Pages 0 and 0x100 share a place in the 256 kept translations. The load of page 0 after page
        // 0x100 looks in the TLB, and sets the mark there again if it has gone.
        [Test]
        public void APageThatLosesItsPlace_IsLookedUpInTheTlbAgain([Values(Way.Load, Way.Store)] Way way)
        {
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            Both(remembering, lookingUp, 0, p => { MapAllPages(p); return 0; });
            for (int i = 0; i < 3; i++)
            {
                Both(remembering, lookingUp, 1, p => Use(p, way));
            }
            Both(remembering, lookingUp, 2, p => p.Load(0x10_0800u, SupervisorData, 4));
            Both(remembering, lookingUp, 3, p => Use(p, way));
            Assert.That(remembering.Walker.TlbHits, Is.EqualTo(lookingUp.Walker.TlbHits), "hits");
            Assert.That(remembering.Walker.TlbMisses, Is.EqualTo(lookingUp.Walker.TlbMisses), "misses");
            // The other pages set their marks; the last one clears the rest, that of page 0 as well.
            for (uint page = 1; page < 63; page++)
            {
                uint address = (page << 12) | 0x800u;
                Both(remembering, lookingUp, 4, p => p.Load(address, SupervisorData, 4));
            }
            Both(remembering, lookingUp, 5, p => p.Load(0x10_0800u, SupervisorData, 4));
            Both(remembering, lookingUp, 6, p => Use(p, way));
            // Two pages more: which entries they take shows the marks.
            Both(remembering, lookingUp, 7, p => p.Load(0x10_1800u, SupervisorData, 4));
            Both(remembering, lookingUp, 8, p => p.Load(0x10_2800u, SupervisorData, 4));
            CompareState(remembering, lookingUp, 9);
        }

        // The TLB remembers what its last searches found. Each change to an entry ends that.
        [Test]
        public void WhatASearchFound_EndsWithEachChangeOfAnEntry()
        {
            const uint Pte = (0x80u << 8) | (3u << 2) | 2u;
            SuperSparcTlb tlb = new SuperSparcTlb();
            tlb.Fill(0x1000, 0, Pte, 3);
            int entry = tlb.Find(0x1000, 0);
            Assert.That(tlb.Find(0x1000, 0), Is.EqualTo(entry).And.GreaterThanOrEqualTo(0));
            Assert.That(tlb.Find(0x1000, 1), Is.EqualTo(-1), "another context");

            tlb.TryWriteDiagnostic(((uint)entry << 12) | 0x000u, 0x5000);
            Assert.That(tlb.Find(0x1000, 0), Is.EqualTo(-1), "the entry got another address");
            Assert.That(tlb.Find(0x5000, 0), Is.EqualTo(entry));

            tlb.Demap(0x5000, 0, 0);
            Assert.That(tlb.Find(0x5000, 0), Is.EqualTo(-1), "demapped");

            tlb.Fill(0x1000, 0, Pte, 3);
            Assert.That(tlb.Find(0x1000, 0), Is.GreaterThanOrEqualTo(0));
            for (uint page = 2; page < 200; page++)
            {
                tlb.Fill(page << 12, 0, Pte, 3);
            }
            Assert.That(tlb.Find(0x1000, 0), Is.EqualTo(-1), "its entry was given to another page");
        }

        // A large page can come in over the page of a remembered store and be the first one a search
        // finds. A store must then look the TLB up, because it has to set the M bit of that page.
        [Test]
        public void ALargerPage_EndsWhatStoresRemember()
        {
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            Both(remembering, lookingUp, 0, p => { MapAllPages(p); return 0; });
            // Page 1 takes entry 0 and leaves it; page 0 has entry 1.
            StoreBoth(remembering, lookingUp, 0x1020);
            StoreBoth(remembering, lookingUp, 0x20);
            Both(remembering, lookingUp, 1, p => p.Mmu.Demap(0x1000) ? 1u : 0u);
            for (int i = 0; i < 3; i++)
            {
                StoreBoth(remembering, lookingUp, 0x20);
            }
            // The segment as one page of 256 KB, brought in by a load from an address no entry maps.
            Both(remembering, lookingUp, 2, p => p.Memory[(PageTables + 0x400) >> 2] = (0x80u << 8) | 0x80u | (3u << 2) | 2u);
            Both(remembering, lookingUp, 3, p => p.Load(0x3_0820u, SupervisorData, 4));
            StoreBoth(remembering, lookingUp, 0x20);
            CompareState(remembering, lookingUp, 4);
            Assert.That(remembering.Memory, Is.EqualTo(lookingUp.Memory));
        }

        // With every entry either used or locked, a page that comes in takes the first entry that is
        // not locked, here that of a remembered store. The next store then has to walk the tables.
        [Test]
        public void AFillOverAUsedEntry_EndsWhatStoresRemember()
        {
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            Both(remembering, lookingUp, 0, p =>
            {
                MapAllPages(p);
                // Entry 63: page 0x13F, locked and never used, so that the marks are never all set.
                const uint Entry = 63u << 12;
                p.Mmu.TryWriteTlb(Entry | 0x000u, 0x13_F000u);
                p.Mmu.TryWriteTlb(Entry | 0x100u, 0);
                p.Mmu.TryWriteTlb(Entry | 0x200u, (0x87u << 8) | 0x80u | (1u << 5) | (3u << 2) | 3u);
                p.Mmu.TryWriteTlb(Entry | 0x300u, 1);
                return 0;
            });
            for (uint page = 0; page < 63; page++)
            {
                StoreBoth(remembering, lookingUp, (page << 12) | 0x20u);
            }
            for (int i = 0; i < 3; i++)
            {
                StoreBoth(remembering, lookingUp, 0x20);
            }
            // Not page 0x100: that one also takes the place of page 0 in the 256 kept translations.
            Both(remembering, lookingUp, 1, p => p.Load(0x10_1820u, SupervisorData, 4));
            StoreBoth(remembering, lookingUp, 0x20);
            CompareState(remembering, lookingUp, 2);
        }

        [Test]
        public void WholeLines_GiveTheSameMemoryAndState_AsWordByWord()
        {
            Processor whole = new Processor(remembers: true);
            Processor words = new Processor(remembers: true);
            int linesRead = 0;
            int linesWritten = 0;
            whole.Path.UseWholeLines(
                (uint pa, int space, Span<uint> line) =>
                {
                    linesRead++;
                    whole.Memory.AsSpan((int)(pa >> 5) * 8, 8).CopyTo(line);
                    return true;
                },
                (uint pa, int space, ReadOnlySpan<uint> line) =>
                {
                    linesWritten++;
                    line.CopyTo(whole.Memory.AsSpan((int)(pa >> 2), 8));
                    return true;
                });
            // This one is asked and says no.
            words.Path.UseWholeLines((uint pa, int space, Span<uint> line) => false, (uint pa, int space, ReadOnlySpan<uint> line) => false);
            Both(whole, words, 0, p => { MapAllPages(p); return 0; });
            Random random = new Random(5);
            for (int step = 1; step <= 20_000; step++)
            {
                uint address = ((uint)random.Next(16) << 12) | ((uint)random.Next(1024) << 2);
                uint value = (uint)random.Next();
                int choice = random.Next(3);
                Both(whole, words, step, p => choice == 0 ? p.Fetch(address, 1)
                    : choice == 1 ? p.Load(address, SupervisorData, 4)
                    : p.Store(address, SupervisorData, 4, value));
            }
            CompareState(whole, words, 20_000);
            Assert.That(whole.Memory, Is.EqualTo(words.Memory));
            Assert.That(linesRead, Is.GreaterThan(1_000));
            Assert.That(linesWritten, Is.GreaterThan(500));
        }

        private static void LoadOtherLines(Processor remembering, Processor lookingUp)
        {
            for (uint line = 1; line < 4; line++)
            {
                uint address = 0x9_0040u + (line << 12);
                Both(remembering, lookingUp, (int)line, p => { p.Path.TryReadPhysical(address, 0, 4, out uint v); return v; });
            }
        }

        // Context 0: every page of both halves cacheable, read, write and execute.
        private static void MapAllPages(Processor p)
        {
            p.BuildTables(new Random(1));
            for (uint page = 0; page < 128; page++)
            {
                p.Memory[((PageTables + 0x800) >> 2) + page] = ((0x80u + (page & 7)) << 8) | 0x80u | (3u << 2) | 2u;
            }
            p.Mmu.WriteRegister(0x100, ContextTable >> 4);
            p.Mmu.WriteRegister(0x000, CachesOn);
        }

        private static void StoreBoth(Processor remembering, Processor lookingUp, uint address)
        {
            Both(remembering, lookingUp, (int)(address >> 12), p => p.Store(address, SupervisorData, 4, address));
        }

        private static Operation NextOperation(Random random, uint block)
        {
            int size = 1 << random.Next(3);
            uint address = block | ((uint)random.Next(32) & ~(uint)(size - 1));
            int user = random.Next(12) == 0 ? 0 : 1;
            uint value = (uint)random.NextInt64(1L << 32);
            int choice = random.Next(1000);
            if (choice < 400)
            {
                return p => p.Fetch(address & ~3u, user);
            }
            if (choice < 700)
            {
                return p => p.Load(address, 0x0A + user, size);
            }
            if (choice < 940)
            {
                return p => p.Store(address, 0x0A + user, size, value);
            }
            uint line = (uint)random.Next(4) << 26;
            switch (random.Next(20))
            {
                case 0:
                    return p => { p.Mmu.WriteRegister(0x200, value & 1); return 0; };
                case 1:
                    return p => p.Mmu.Demap((address & ~0xFFFu) | ((value % 5) << 8)) ? 1u : 0u;
                case 2:
                    // Without a demap: the TLB goes on with the old entry.
                    uint pte = Processor.RandomPage(random);
                    uint place = (PageTables + 0x800) >> 2;
                    return p => p.Memory[place + (value % 6)] = pte;
                case 3:
                    uint control = CachesOn ^ (random.Next(3) == 0 ? InstructionCache : 0u) ^ (random.Next(3) == 0 ? DataCache : 0u)
                        | (random.Next(2) == 0 ? AlternateCacheable : 0u);
                    return p => { p.Mmu.WriteRegister(0x000, control); return 0; };
                case 4:
                    return p => { p.Mmu.WriteRegister(0x000, CachesOn); return 0; };
                case 5:
                    return p => { p.Caches.FlashClearInstruction(value & 0x8000_0000u); return 0; };
                case 6:
                    return p => { p.Caches.WriteInstructionTag(TagPtag | line | (address & 0xFE0u), value & 0x0300_0000u); return 0; };
                case 7:
                    return p => { p.Caches.WriteInstructionTag(TagStag | (address & 0xFC0u) | 4u, value); return 0; };
                case 8:
                    return p => { p.Caches.WriteDataTag(TagStag | (address & 0xFE0u) | 4u, value); return 0; };
                case 9:
                    return p => { p.Caches.WriteDataTag(TagPtag | line | (address & 0xFE0u), value & 0x0101_0100u); return 0; };
                case 10:
                    return p => { p.Caches.WriteDataTag(TagPtag | line | (address & 0xFE0u) | 4u, 0x80u + (value & 7)); return 0; };
                case 11:
                    return p => { p.Mmu.TryWriteTlb(((value & 63) << 12) | 0x300u, value >> 31); return 0; };
                case 12:
                    return p => { p.Path.TryReadPhysical(0x8_0000u | (address & 0x7FFCu), 0, 4, out uint v); return v; };
                case 13:
                    return p => { p.Path.TryWritePhysical(0x8_0000u | (address & 0x7FFCu), 0, 4, value); return 0; };
                case 14:
                    // The first 256 KB as one large page, and back, both without a demap.
                    return p =>
                    {
                        p.Memory[(PageTables + 0x400) >> 2] = (value & 1) != 0
                            ? (0x80u << 8) | 0x80u | (3u << 2) | 2u
                            : ((PageTables + 0x800) >> 4) | 1u;
                        return 0;
                    };
                case 15:
                    // A device writes to memory.
                    return p =>
                    {
                        p.Path.SnoopDvmaWrite(0x8_0000u | (address & 0x7FFCu), 0);
                        p.Memory[(0x8_0000u | (address & 0x7FFCu)) >> 2] = value;
                        return 0;
                    };
                case 16:
                    return p => p.Path.TrySnoopDvmaRead(0x8_0000u | (address & 0x7FFCu), 0, out uint v) ? v : 0u;
                case 18:
                    return p => { p.Caches.WriteInstructionData(line | (address & 0xFFCu), value); return 0; };
                case 17:
                    return p => { p.Path.UpdateByteForDebugger(0x8_0000u | (address & 0x7FFFu), 0, (byte)value); return 0; };
                default:
                    return p => p.Mmu.ReadRegister(0x300);
            }
        }

        private static uint Answer(bool ok, uint value, TranslationFault fault)
        {
            return ok ? value : 0xDEAD_0000u | (uint)fault;
        }

        private static void Both(Processor remembering, Processor lookingUp, int step, Operation operation)
        {
            string got = Outcome(remembering, operation);
            string expected = Outcome(lookingUp, operation);
            if (got != expected)
            {
                Assert.Fail($"step {step}: {got}, looked up each time {expected}");
            }
        }

        private static void CompareState(Processor a, Processor b, int step)
        {
            for (uint set = 0; set < 128; set++)
            {
                for (uint line = 0; line < 5; line++)
                {
                    uint instruction = (line << 26) | (set << 6);
                    uint data = (line << 26) | (set << 5);
                    if (set < 64)
                    {
                        Same(a.Caches.ReadInstructionTag(TagPtag | instruction), b.Caches.ReadInstructionTag(TagPtag | instruction), "instruction tag", instruction, step);
                        Same(a.Caches.ReadInstructionTag(TagPtag | instruction | 4u), b.Caches.ReadInstructionTag(TagPtag | instruction | 4u), "instruction address", instruction, step);
                        Same(a.Caches.ReadInstructionTag(TagStag | instruction | 4u), b.Caches.ReadInstructionTag(TagStag | instruction | 4u), "instruction history", instruction, step);
                    }
                    if (line < 4)
                    {
                        Same(a.Caches.ReadDataTag(TagPtag | data), b.Caches.ReadDataTag(TagPtag | data), "data tag", data, step);
                        Same(a.Caches.ReadDataTag(TagPtag | data | 4u), b.Caches.ReadDataTag(TagPtag | data | 4u), "data address", data, step);
                        Same(a.Caches.ReadDataTag(TagStag | data | 4u), b.Caches.ReadDataTag(TagStag | data | 4u), "data history", data, step);
                    }
                }
            }
            CompareTlb(a, b, step);
            Assert.That(a.Walker.TlbHits, Is.EqualTo(b.Walker.TlbHits), $"hits counted, step {step}");
            Assert.That(a.Walker.TlbMisses, Is.EqualTo(b.Walker.TlbMisses), $"misses counted, step {step}");
        }

        private static void CompareTlb(Processor a, Processor b, int step)
        {
            // The used marks have no diagnostic address; they show in which entry goes next.
            for (uint entry = 0; entry < 64; entry++)
            {
                for (uint part = 0; part < 7; part++)
                {
                    uint address = (entry << 12) | (part << 8);
                    a.Mmu.TryReadTlb(address, out uint x);
                    b.Mmu.TryReadTlb(address, out uint y);
                    Same(x, y, "TLB", address, step);
                }
            }
            Assert.That(a.Walker.FaultStatus, Is.EqualTo(b.Walker.FaultStatus), $"fault status, step {step}");
            Assert.That(a.Walker.FaultAddress, Is.EqualTo(b.Walker.FaultAddress), $"fault address, step {step}");
        }

        private static void Same(uint a, uint b, string what, uint address, int step)
        {
            if (a != b)
            {
                Assert.Fail($"step {step}: {what} at 0x{address:X8} is {a:X8}, looked up each time {b:X8}");
            }
        }
    }
}
