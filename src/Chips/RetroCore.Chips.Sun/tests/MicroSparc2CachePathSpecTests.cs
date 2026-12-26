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

        [Test]
        public void HitOnALineOfAnotherContext_Throws()
        {
            MapAndEnable(cacheable: true, acc: 3);
            _caches.WriteDataTag(Va, (Va & 0xFFFF_E000u) | (7u << 4) | (3u << 1) | 1u);

            Assert.Throws<NotSupportedException>(() => Load(Va, 4), "whether the context takes part in a hit is not given");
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
