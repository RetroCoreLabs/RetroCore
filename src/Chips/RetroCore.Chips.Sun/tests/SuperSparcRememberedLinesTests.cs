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

        private sealed class Processor
        {
            public readonly uint[] Memory = new uint[256 * 1024];
            public readonly Srmmu Walker = new Srmmu();
            public readonly SuperSparcMmu Mmu;
            public readonly SuperSparcCaches Caches = new SuperSparcCaches();
            public readonly SuperSparcCachePath Path;

            public Processor(bool remembers)
            {
                Walker.PhysicalReadUInt32 = pa => Memory[Word(pa)];
                Walker.PhysicalWriteUInt32 = (pa, v) => Memory[Word(pa)] = v;
                Mmu = new SuperSparcMmu(Walker, mbusMode: true);
                Path = new SuperSparcCachePath(Mmu, Caches, Read, Write) { RemembersLines = remembers };
                for (uint i = 0; i < (uint)Memory.Length; i++)
                {
                    Memory[i] = 0xA000_0000u | i;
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

            // A fetch as the CPU makes it: from the window, or else through the path.
            public uint Fetch(uint address, int supervisor)
            {
                if (Path.FetchWindow.TryFetch(address, (uint)supervisor, out uint instruction))
                {
                    return instruction;
                }
                return Answer(Path.Read(address, AccessKind.InstructionFetch, 0x08 + supervisor, 4, out uint v, out TranslationFault f), v, f);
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
            Processor remembering = new Processor(remembers: true);
            Processor lookingUp = new Processor(remembers: false);
            remembering.BuildTables(new Random(seed));
            lookingUp.BuildTables(new Random(seed));
            Random random = new Random(seed + 100);
            Both(remembering, lookingUp, 0, p => { p.Mmu.WriteRegister(0x100, ContextTable >> 4); return 0; });
            Both(remembering, lookingUp, 0, p => { p.Mmu.WriteRegister(0x000, CachesOn); return 0; });

            uint block = 0;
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
                if ((step & 15) == 0)
                {
                    CompareState(remembering, lookingUp, step);
                }
            }
            Assert.That(remembering.Memory, Is.EqualTo(lookingUp.Memory));
            Assert.That(remembering.Path.FetchWindow.Fetches, Is.GreaterThan(3_000), "fetches from the window");
            Assert.That(lookingUp.Path.FetchWindow.Fetches, Is.Zero);
            Assert.That(lookingUp.Walker.TlbHits, Is.GreaterThan(20_000), "the accesses hit often enough to be remembered");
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
            Both(remembering, lookingUp, 0, p => Answer(p.Path.Read(0x40, AccessKind.Read, 0x0B, 4, out uint v, out TranslationFault f), v, f));
            LoadOtherLines(remembering, lookingUp);
            CompareState(remembering, lookingUp, 0);
            Both(remembering, lookingUp, 4, p => Answer(p.Path.Read(0x40, AccessKind.Read, 0x0B, 4, out uint v, out TranslationFault f), v, f));
            CompareState(remembering, lookingUp, 1);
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
            Both(remembering, lookingUp, (int)(address >> 12), p => Answer(p.Path.Write(address, 0x0B, 4, address, out TranslationFault f), 0, f));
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
                return p => Answer(p.Path.Read(address, AccessKind.Read, 0x0A + user, size, out uint v, out TranslationFault f), v, f);
            }
            if (choice < 940)
            {
                return p => Answer(p.Path.Write(address, 0x0A + user, size, value, out TranslationFault f), 0, f);
            }
            uint line = (uint)random.Next(4) << 26;
            switch (choice % 15)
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
            Assert.That(a.Walker.TlbHits, Is.EqualTo(b.Walker.TlbHits), $"hits counted, step {step}");
            Assert.That(a.Walker.TlbMisses, Is.EqualTo(b.Walker.TlbMisses), $"misses counted, step {step}");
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
