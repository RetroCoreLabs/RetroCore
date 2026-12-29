//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The CPU of the SPARCstation LX and Classic takes the next instructions of a cache line from
    /// <see cref="InstructionWindow"/>. Two microSPARC MMUs with their caches run the same random
    /// accesses, one of them without the window, and must agree in every answer, in the record of the
    /// last memory requests and in the fault registers.
    /// </summary>
    [TestFixture]
    public class MicroSparcFetchWindowTests
    {
        private const uint Enable = 1u << 0;
        private const uint InstructionCache = 1u << 9;
        private const uint ParityControl = 1u << 17;
        private const uint ItbrData = 0x800u;
        private const uint ItbrTag = 0x804u;
        private const uint CodeBase = 0x0040_0000u;

        private delegate uint Operation(Processor processor);

        private sealed class Processor
        {
            public readonly Dictionary<uint, uint> Tables = new Dictionary<uint, uint>();
            public readonly MicroSparcMmu Mmu = new MicroSparcMmu();
            public readonly MicroSparcCacheArrays Caches = new MicroSparcCacheArrays();
            private readonly MicroSparcMemorySystem _memory;
            private readonly bool _hasWindow;

            public Processor(bool hasWindow)
            {
                _hasWindow = hasWindow;
                byte[] bank = new byte[8 * 1024 * 1024];
                new Random(7).NextBytes(bank);
                _memory = new MicroSparcMemorySystem(new byte[]?[] { bank, null, null, null }, Caches, new MicroSparcMemoryDataBus());
                Mmu.PhysicalReadUInt32 = pa => Tables.TryGetValue(pa, out uint v) ? v : 0u;
                Mmu.PhysicalWriteUInt32 = (pa, v) => Tables[pa] = v;
                Mmu.ClockRead = () => 0;
                Mmu.SplitMemoryBusSpaces = true;
                Caches.FetchWindow = Mmu.FetchWindow;
                Mmu.Reset();
            }

            // As the CPU and the machine make it: from the window, or translated and then from the
            // cache or memory.
            public uint Fetch(uint address, int supervisor)
            {
                if (_hasWindow && Mmu.FetchWindow.TryFetch(address, (uint)supervisor, out uint instruction))
                {
                    return instruction;
                }
                int asi = 0x08 + supervisor;
                if (!Mmu.Translate(address, AccessKind.InstructionFetch, asi, out uint pa, out int space, out TranslationFault fault))
                {
                    return 0xDEAD_0000u | (uint)fault;
                }
                if (space != MicroSparcMmu.BusSpaceFetchCached)
                {
                    return pa < 0x1000_0000u ? _memory.ReadInstruction(pa, 4, cached: false) : pa;
                }
                if (_memory.TryReadCachedInstruction(pa, 4, out uint word))
                {
                    _memory.OpenFetchWindow(Mmu, address, asi, pa);
                    return word;
                }
                return _memory.ReadInstruction(pa, 4, cached: true);
            }

            public uint Data(uint address, AccessKind kind)
            {
                bool ok = Mmu.Translate(address, kind, 0x0B, out uint pa, out int space, out TranslationFault fault);
                return ok ? pa + (uint)space : 0xDEAD_0000u | (uint)fault;
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        public void RandomAccesses_LeaveTheSameState_AsWithoutTheWindow(int seed)
        {
            Processor windowed = new Processor(hasWindow: true);
            Processor plain = new Processor(hasWindow: false);
            Random random = new Random(seed);
            BuildTables(windowed, new Random(seed));
            BuildTables(plain, new Random(seed));
            Both(windowed, plain, 0, p => { p.Mmu.WriteRegister(0x000u, Enable | InstructionCache); return 0; });

            uint line = CodeBase;
            for (int step = 1; step <= 80_000; step++)
            {
                if (random.Next(6) == 0)
                {
                    line = CodeBase + ((uint)random.Next(random.Next(4) == 0 ? 40 : 3) << 12) + ((uint)random.Next(4) << 5);
                }
                Both(windowed, plain, step, NextOperation(random, line));
                // Not after every step: the record must also be right when many fetches come in at once.
                if (random.Next(7) == 0)
                {
                    CompareState(windowed, plain, step);
                }
            }
            Assert.That(windowed.Mmu.FetchWindow.Fetches, Is.GreaterThan(5_000), "fetches from the window");
            Assert.That(plain.Mmu.FetchWindow.Fetches, Is.Zero);
        }

        private static Operation NextOperation(Random random, uint line)
        {
            uint address = line + ((uint)random.Next(8) << 2);
            uint value = (uint)random.NextInt64(1L << 32);
            int supervisor = random.Next(16) == 0 ? 0 : 1;
            int choice = random.Next(1000);
            if (choice < 750)
            {
                return p => p.Fetch(address, supervisor);
            }
            if (choice < 940)
            {
                AccessKind kind = random.Next(2) == 0 ? AccessKind.Read : AccessKind.Write;
                uint data = CodeBase + ((uint)random.Next(40) << 12) + (value & 0xFFCu);
                return p => p.Data(data, kind);
            }
            switch (choice % 10)
            {
                case 0:
                    return p => { p.Mmu.WriteRegister(0x200u, value & 1u); return 0; };
                case 1:
                    uint control = (random.Next(4) == 0 ? 0u : Enable) | (random.Next(4) == 0 ? 0u : InstructionCache) | (value & ParityControl);
                    return p => { p.Mmu.WriteRegister(0x000u, control); return 0; };
                case 2:
                    return p => { p.Mmu.WriteRegister(0x000u, Enable | InstructionCache); return 0; };
                case 3:
                    return p => { p.Mmu.Flush(address & 0xFFFF_F000u); return 0; };
                case 4:
                    return p => { p.Caches.FlushInstructionLine(address); return 0; };
                case 5:
                    return p => { p.Caches.WriteInstructionTag(address, value); return 0; };
                case 6:
                    return p => { p.Caches.WriteInstructionWord(address, value); return 0; };
                case 7:
                    return p => { p.Mmu.WriteDiagnostic((value & 1u) == 0 ? ItbrData : ItbrTag, value); return 0; };
                case 8:
                    return p => { p.Mmu.RecordBusError((value & 1u) != 0); return p.Mmu.FaultStatus; };
                default:
                    uint page = RandomPage(random);
                    return p => { p.Tables[0x2000u + ((address >> 12) & 0x3Fu) * 4u] = page; return 0; };
            }
        }

        private static void Both(Processor windowed, Processor plain, int step, Operation operation)
        {
            uint got = operation(windowed);
            uint expected = operation(plain);
            if (got != expected)
            {
                Assert.Fail($"step {step}: 0x{got:X8}, without the window 0x{expected:X8}");
            }
        }

        private static void CompareState(Processor a, Processor b, int step)
        {
            for (int back = 0; back < 8; back++)
            {
                bool known = a.Mmu.RecentRequest(back, out MicroSparcMmu.RequestRecord x);
                Assert.That(known, Is.EqualTo(b.Mmu.RecentRequest(back, out MicroSparcMmu.RequestRecord y)), $"record {back}, step {step}");
                Assert.That(x, Is.EqualTo(y), $"record {back}, step {step}");
            }
            Assert.That(a.Mmu.FetchCount, Is.EqualTo(b.Mmu.FetchCount), $"fetches, step {step}");
            Assert.That(a.Mmu.FaultStatus, Is.EqualTo(b.Mmu.FaultStatus), $"SFSR, step {step}");
            Assert.That(a.Mmu.FaultAddress, Is.EqualTo(b.Mmu.FaultAddress), $"SFAR, step {step}");
            for (uint address = 0; address < 32 * 8; address += 4)
            {
                Assert.That(Diagnostic(a, address), Is.EqualTo(Diagnostic(b, address)), $"TLB 0x{address:X}, step {step}");
            }
            Assert.That(Diagnostic(a, ItbrData), Is.EqualTo(Diagnostic(b, ItbrData)), $"ITBR data, step {step}");
            Assert.That(Diagnostic(a, ItbrTag), Is.EqualTo(Diagnostic(b, ItbrTag)), $"ITBR tag, step {step}");
        }

        private static uint Diagnostic(Processor p, uint address)
        {
            p.Mmu.ReadDiagnostic(address, out uint value);
            return value;
        }

        // Context 0 and 1 use the same tables; 40 pages, more than the TLB holds.
        private static void BuildTables(Processor p, Random random)
        {
            p.Mmu.WriteRegister(0x100u, 0x1000u >> 4);
            p.Tables[0x1000u] = p.Tables[0x1004u] = (0x1400u >> 4) | 1u;
            p.Tables[0x1400u + (CodeBase >> 24) * 4u] = (0x1800u >> 4) | 1u;
            p.Tables[0x1800u + ((CodeBase >> 18) & 0x3Fu) * 4u] = (0x2000u >> 4) | 1u;
            for (uint page = 0; page < 40; page++)
            {
                p.Tables[0x2000u + (page * 4u)] = RandomPage(random);
            }
        }

        // Mostly cacheable and open to everybody.
        private static uint RandomPage(Random random)
        {
            uint access = random.Next(5) == 0 ? (uint)random.Next(8) : 3u;
            return ((0x300u + (uint)random.Next(16)) << 8) | (random.Next(6) == 0 ? 0u : 0x80u) | (access << 2) | 2u;
        }
    }
}
