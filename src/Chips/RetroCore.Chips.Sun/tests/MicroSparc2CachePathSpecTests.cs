//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparc2CachePath"/> against chapters 6 and 7 of the microSPARC-II User's
    /// Manual (Rev 1.1, July 1994).
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2CachePathSpecTests
    {
        private const uint ContextTable = 0x0000_1000u;
        private const uint Level1Table = 0x0000_2000u;
        private const uint Level2Table = 0x0000_3000u;
        private const uint Level3Table = 0x0000_4000u;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;
        private const uint StoreAllocate = 1u << 7;   // PCR SA, Table 22
        private const uint Va = 0x0012_3450u;      // data line index 0x145, instruction line 0x1A2
        private const uint Pa = 0x0045_6450u;

        private readonly Dictionary<uint, uint> _mem = new Dictionary<uint, uint>();
        private readonly List<uint> _reads = new List<uint>();
        private MicroSparc2Mmu _mmu = null!;
        private MicroSparc2Caches _caches = null!;
        private MicroSparc2CachePath _path = null!;

        [SetUp]
        public void SetUp()
        {
            _mem.Clear();
            _reads.Clear();
            _mmu = new MicroSparc2Mmu
            {
                PhysicalReadUInt32 = pa => _mem.TryGetValue(pa, out uint v) ? v : 0u,
                PhysicalWriteUInt32 = (pa, v) => _mem[pa] = v,
                ClockRead = () => 0,
            };
            _mmu.Reset();
            _caches = new MicroSparc2Caches();
            _path = new MicroSparc2CachePath(_mmu, _caches, ReadPhysical, WritePhysical);
            for (uint i = 0; i < 32; i += 4)
            {
                _mem[(Pa & ~31u) + i] = 0x1000_0000u + i;
            }
        }

        [Test]
        public void LoadMiss_FillsTheLine_AndTheNextLoadHitsWithoutMemory()
        {
            MapAndEnable(cacheable: true, acc: 3);

            Assert.That(Load(Va + 4u, 4), Is.EqualTo(0x1000_0014u));
            Assert.That(_reads.Count, Is.EqualTo(4), "6.5: a miss fills 16 bytes");
            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(1u));

            _reads.Clear();
            Assert.That(Load(Va + 0xCu, 4), Is.EqualTo(0x1000_001Cu));
            Assert.That(Load(Va + 0xEu, 2), Is.EqualTo(0x001Cu), "big endian halfword");
            Assert.That(_reads, Is.Empty, "a hit comes from the cache");
        }

        [Test]
        public void DataFill_RequestedDoublewordFirst_EvenWordFirst()
        {
            MapAndEnable(cacheable: true, acc: 3);

            Load(Va + 0xCu, 4);   // word 3: Table 44, (2, 3) then (0, 1)

            Assert.That(_reads, Is.EqualTo(new uint[] { Pa + 8u, Pa + 0xCu, Pa, Pa + 4u }));
        }

        [Test]
        public void InstructionFill_FollowsTable45()
        {
            MapAndEnable(cacheable: true, acc: 3);
            uint lineVa = Va & ~31u;
            uint linePa = Pa & ~31u;

            Assert.That(_path.Read(lineVa + 0x14u, AccessKind.InstructionFetch, AsiSupervisorInstruction, 4, out uint word, out _), Is.True);

            Assert.That(word, Is.EqualTo(0x1000_0014u));
            // Requested word 5: 5, 4, 6, 7, 0, 1, 2, 3.
            uint[] order = { 5, 4, 6, 7, 0, 1, 2, 3 };
            uint[] expected = new uint[8];
            for (int i = 0; i < 8; i++)
            {
                expected[i] = linePa + (order[i] << 2);
            }
            Assert.That(_reads, Is.EqualTo(expected));
        }

        // Table 46, page 142: a line comes in 64-bit read cycles; the machine is told which reads
        // belong to one. A read past the cache is a cycle of its own size.
        [Test]
        public void OnlyTheReadsOfALineFill_AreLongwordCycles()
        {
            int fillReads = 0;
            _path = new MicroSparc2CachePath(_mmu, _caches, ReadPhysical, WritePhysical,
                (pa, size) => { fillReads++; return ReadPhysical(pa, size); });
            MapAndEnable(cacheable: true, acc: 3);

            Load(Va, 4);
            Assert.That(fillReads, Is.EqualTo(4), "16 bytes of the data cache");
            Assert.That(_path.Read(Va, AccessKind.InstructionFetch, AsiSupervisorInstruction, 4, out _, out _), Is.True);
            Assert.That(fillReads, Is.EqualTo(12), "32 bytes of the instruction cache");

            MapAndEnable(cacheable: false, acc: 3);
            _reads.Clear();
            _mmu.Flush(0x400u);   // the whole TLB
            Load(Va + 0x100u, 4);
            Assert.That(_reads.Count, Is.EqualTo(1));
            Assert.That(fillReads, Is.EqualTo(12));
        }

        [Test]
        public void StoreHit_WritesThroughAndUpdatesTheLine()
        {
            MapAndEnable(cacheable: true, acc: 3);
            Load(Va, 4);

            Assert.That(_path.Write(Va + 1u, AsiSupervisorData, 1, 0xAB, out _), Is.True);

            Assert.That(_mem[Pa], Is.EqualTo(0x10AB_0010u), "6.2: write-through");
            _reads.Clear();
            Assert.That(Load(Va, 4), Is.EqualTo(0x10AB_0010u));
            Assert.That(_reads, Is.Empty);
        }

        [Test]
        public void UserStoreMiss_WithStoreAllocate_FillsTheLine()
        {
            MapAndEnable(cacheable: true, acc: 3);
            _mmu.WriteRegister(0x000u, StoreAllocate | (1u << 9) | (1u << 8) | 1u);

            Assert.That(_path.Write(Va + 8u, AsiUserData, 4, 0xCAFE_F00Du, out _), Is.True);

            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(1u), "Table 22: SA = 1, user store miss allocates");
            _reads.Clear();
            Assert.That(Load(Va + 8u, 4), Is.EqualTo(0xCAFE_F00Du));
            Assert.That(_reads, Is.Empty);
        }

        [Test]
        public void SupervisorStoreMiss_NeverFills_EvenWithStoreAllocate()
        {
            MapAndEnable(cacheable: true, acc: 3);
            _mmu.WriteRegister(0x000u, StoreAllocate | (1u << 9) | (1u << 8) | 1u);

            Assert.That(_path.Write(Va + 8u, AsiSupervisorData, 4, 0xCAFE_F00Du, out _), Is.True);

            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(0u), "Table 22: a supervisor store miss is no-allocate");
            Assert.That(_reads, Is.Empty, "no fill");
            Assert.That(_mem[Pa + 8u], Is.EqualTo(0xCAFE_F00Du), "the store still goes to memory");
        }

        [Test]
        public void UserStoreMiss_WithoutStoreAllocate_DoesNotFill()
        {
            MapAndEnable(cacheable: true, acc: 3);

            Assert.That(_path.Write(Va + 8u, AsiUserData, 4, 0xCAFE_F00Du, out _), Is.True);

            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(0u), "Table 22: SA = 0 is no-allocate");
            Assert.That(_reads, Is.Empty);
        }

        [Test]
        public void NonCachedPage_IsReadFromMemory_AndAStoreInvalidatesTheIndexedLine()
        {
            MapAndEnable(cacheable: false, acc: 3);
            _caches.WriteDataTag(Va, 0x0FFF_E000u | (3u << 1) | 1u);   // another page, same index

            Assert.That(Load(Va, 4), Is.EqualTo(0x1000_0010u));
            Assert.That(Load(Va, 4), Is.EqualTo(0x1000_0010u));
            Assert.That(_reads.Count, Is.EqualTo(2), "6.11: C = 0 is not cached");
            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(1u), "a load leaves the line");

            _path.Write(Va, AsiSupervisorData, 4, 5u, out _);

            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(0u), "6.11: a store to a non-cached address invalidates the line");
        }

        [Test]
        public void BootMode_CachesNothing()
        {
            MapAndEnable(cacheable: true, acc: 3);
            _mmu.WriteRegister(0x000u, (1u << 14) | (1u << 9) | (1u << 8) | 1u);

            Load(Va, 4);

            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(0u), "6.11: no access is cached in boot mode");
        }

        // A user page's line belongs to its context; a supervisor page's line to all (the TLB's rule,
        // page 75, and the flush criteria of Table 55). The line holds another value than memory.
        [TestCase(3u, 0x1000_0010u, Description = "user page: a miss, filled from memory")]
        [TestCase(5u, 0x1000_0010u, Description = "user page, read only")]
        [TestCase(6u, 0xAAAA_AAAAu, Description = "supervisor page: a hit")]
        [TestCase(7u, 0xAAAA_AAAAu, Description = "supervisor page: a hit")]
        public void ALineOfAnotherContext_HitsOnlyForASupervisorPage(uint acc, uint expected)
        {
            MapAndEnable(cacheable: true, acc: acc);
            _caches.WriteDataTag(Va, (Va & 0xFFFF_E000u) | (7u << 4) | (acc << 1) | 1u);
            _caches.WriteDataWord(Va, 0xAAAA_AAAAu);

            Assert.That(Load(Va, 4), Is.EqualTo(expected));
        }

        // 6.10: the tag's ACC is checked on a hit; page 75: a user reference to a supervisor page
        // is an exception. The emulator used to stop here.
        [Test]
        public void AUserLoad_ThatHitsASupervisorLine_IsRefused()
        {
            MapAndEnable(cacheable: true, acc: 7);
            Assert.That(Load(Va, 4), Is.EqualTo(0x1000_0010u), "the kernel fills the line");

            Assert.That(_path.Read(Va, AccessKind.Read, AsiUserData, 4, out uint value, out TranslationFault fault), Is.False);
            Assert.That(fault, Is.Not.EqualTo(TranslationFault.None));
            Assert.That(value, Is.EqualTo(0u));
            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(1u), "only a store invalidates the line");
        }

        // 6.10 for a protection violation; the same for a page that is gone, DERIVED in the class.
        [TestCase(5u, 0x2u, Description = "ACC 5: a user may only read")]
        [TestCase(3u, 0x0u, Description = "the PTE is invalid now")]
        public void AStoreThatFaults_InvalidatesItsLine_AndWritesNothing(uint acc, uint entryType)
        {
            MapAndEnable(cacheable: true, acc: acc);
            Load(Va, 4);
            uint pte = Level3Table + (((Va >> 12) & 0x3Fu) << 2);
            _mem[pte] = (_mem[pte] & ~3u) | entryType;
            _mmu.Flush(0x400u);   // the entire TLB (Table 17)

            Assert.That(_path.Write(Va, AsiUserData, 4, 0xCAFE_F00Du, out TranslationFault fault), Is.False);

            Assert.That(fault, Is.Not.EqualTo(TranslationFault.None));
            Assert.That(_caches.ReadDataTag(Va) & 1u, Is.EqualTo(0u));
            Assert.That(_mem[Pa], Is.EqualTo(0x1000_0010u));
        }

        // Page 81: with NF set the fault is in the SFSR and SFAR and the processor is not told,
        // but for ASI 8 and 9. SunOS saves a user's register window this way.
        [TestCase(AsiSupervisorData, 1u << 8, true)]
        [TestCase(AsiUserData, 1u << 8, true)]
        [TestCase(AsiSupervisorData, 0u, true, Description = "data cache off")]
        [TestCase(0x09, 1u << 8, false)]
        public void WithNoFaultSet_AFaultIsRecordedAndNotSignalled(int asi, uint dataCacheEnable, bool suppressed)
        {
            MapAndEnable(cacheable: true, acc: 3);
            const uint Unmapped = Va + 0x1000u;
            _mmu.WriteRegister(0x000u, dataCacheEnable | 2u | 1u);

            Assert.That(_path.Read(Unmapped, AccessKind.Read, asi, 4, out uint value, out TranslationFault fault), Is.EqualTo(suppressed));
            Assert.That(fault == TranslationFault.None, Is.EqualTo(suppressed));
            Assert.That(value, Is.EqualTo(0u));
            Assert.That(_mmu.FaultAddress, Is.EqualTo(Unmapped));

            Dictionary<uint, uint> before = new Dictionary<uint, uint>(_mem);
            Assert.That(_path.Write(Unmapped, asi, 4, 0xCAFE_F00Du, out fault), Is.EqualTo(suppressed));
            Assert.That(_mem, Is.EqualTo(before), "the store goes nowhere");
        }

        [Test]
        public void Flush_ClearsTheInstructionLineOnlyWhenTheTagMatches()
        {
            _caches.WriteInstructionTag(Va, (Va & 0xFFFF_C000u) | 1u);

            _path.FlushInstruction(Va + 0x0010_0000u);
            Assert.That(_caches.ReadInstructionTag(Va) & 1u, Is.EqualTo(1u), "page 135: another address leaves the line");

            _path.FlushInstruction(Va);
            Assert.That(_caches.ReadInstructionTag(Va) & 1u, Is.EqualTo(0u));
        }

        private uint Load(uint va, int size)
        {
            Assert.That(_path.Read(va, AccessKind.Read, AsiSupervisorData, size, out uint value, out TranslationFault fault), Is.True, $"fault {fault}");
            return value;
        }

        // Maps the 4 KB page of Va to Pa in context 0 and turns on the MMU and both caches.
        private void MapAndEnable(bool cacheable, uint acc)
        {
            _mem[ContextTable] = (Level1Table >> 4) | 1u;
            _mem[Level1Table + ((Va >> 24) << 2)] = (Level2Table >> 4) | 1u;
            _mem[Level2Table + (((Va >> 18) & 0x3Fu) << 2)] = (Level3Table >> 4) | 1u;
            _mem[Level3Table + (((Va >> 12) & 0x3Fu) << 2)] = ((Pa >> 12) << 8) | (cacheable ? 0x80u : 0u) | (acc << 2) | 2u;
            _mmu.WriteRegister(0x100u, ContextTable >> 4);
            _mmu.WriteRegister(0x1000u, 63u << 7);
            _mmu.WriteRegister(0x000u, (1u << 9) | (1u << 8) | 1u);   // IE, DE, EN
        }

        private uint ReadPhysical(uint pa, int size)
        {
            _reads.Add(pa);
            uint word = _mem.TryGetValue(pa & ~3u, out uint v) ? v : 0u;
            int shift = (4 - size - (int)(pa & 3u)) * 8;
            return size == 4 ? word : (word >> shift) & ((1u << (size * 8)) - 1u);
        }

        private void WritePhysical(uint pa, int size, uint value)
        {
            uint word = _mem.TryGetValue(pa & ~3u, out uint v) ? v : 0u;
            int shift = (4 - size - (int)(pa & 3u)) * 8;
            uint mask = size == 4 ? 0xFFFF_FFFFu : ((1u << (size * 8)) - 1u) << shift;
            _mem[pa & ~3u] = (word & ~mask) | ((value << shift) & mask);
        }
    }
}
