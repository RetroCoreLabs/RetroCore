//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SuperSPARC (TI TMS390Z50) cached fetch, load and store path in MBus mode, against "The
    /// Viking Microprocessor (TI TMS390Z50) User Documentation", Nov 1990 (Sun 800-4510-02) and its
    /// errata of 2/20/91: Tables 4-6 and 4-7 (cacheability), 4.7.2 / 4.8.3 (replacement), 4.8.1
    /// (copy-back, write allocate), Figures 8-1 / 8-2 and Table 4-8 (consistency). Manual page N is
    /// PDF page N + 18.
    /// </summary>
    [TestFixture]
    public class SuperSparcCachePathSpecTests
    {
        // MCNTL bits (page 96).
        private const uint En = 1u << 0;
        private const uint Nf = 1u << 1;
        private const uint De = 1u << 8;
        private const uint Ie = 1u << 9;
        private const uint Sb = 1u << 10;
        private const uint Bt = 1u << 13;
        private const uint Se = 1u << 14;
        private const uint Ac = 1u << 15;

        // Diagnostic tag addresses (pages 72 and 78).
        private const uint Ptag = 0x8000_0000u;
        private const uint Stag = 0x4000_0000u;
        private const uint Low = 4u;

        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;

        // A 1 MB memory, counting reads and writes; it repeats through every 1 MB and answers every
        // physical space (boot mode fetches from the PROM at PA 0xF_F0000000), and the space of
        // the last read is kept.
        private sealed class Memory
        {
            public readonly uint[] Words = new uint[256 * 1024];
            public int Reads;
            public int Writes;
            public int LastReadSpace = -1;

            // Set to answer every read with the MBus time-out (ERROR2).
            public SuperSparcCachePath? TimesOutOn;

            public uint Read(uint pa, int space, int sizeBytes)
            {
                TimesOutOn?.SignalReadTimeout();
                LastReadSpace = space;
                Reads++;
                uint word = Words[(pa >> 2) & (Words.Length - 1)];
                if (sizeBytes == 4)
                {
                    return word;
                }
                int shift = (4 - sizeBytes - (int)(pa & 3u)) * 8;
                return (word >> shift) & ((1u << (sizeBytes * 8)) - 1u);
            }

            public void Write(uint pa, int space, int sizeBytes, uint value)
            {
                Assert.That(space, Is.EqualTo(0));
                Writes++;
                if (sizeBytes == 4)
                {
                    Words[pa >> 2] = value;
                    return;
                }
                int shift = (4 - sizeBytes - (int)(pa & 3u)) * 8;
                uint mask = ((1u << (sizeBytes * 8)) - 1u) << shift;
                Words[pa >> 2] = (Words[pa >> 2] & ~mask) | ((value << shift) & mask);
            }
        }

        private Memory _memory = null!;
        private Srmmu _walker = null!;
        private SuperSparcMmu _mmu = null!;
        private SuperSparcCaches _caches = null!;
        private SuperSparcCachePath _path = null!;

        [SetUp]
        public void SetUp()
        {
            _memory = new Memory();
            _walker = new Srmmu();
            _walker.PhysicalReadUInt32 = pa => _memory.Words[pa >> 2];
            _walker.PhysicalWriteUInt32 = (pa, v) => _memory.Words[pa >> 2] = v;
            _mmu = new SuperSparcMmu(_walker, mbusMode: true);
            _caches = new SuperSparcCaches();
            _path = new SuperSparcCachePath(_mmu, _caches, _memory.Read, _memory.Write);
            for (uint i = 0; i < (uint)_memory.Words.Length; i++)
            {
                _memory.Words[i] = 0xA000_0000u | i;
            }
            // The power-on clear the PROM does before it turns the caches on (pages 72, 77).
            _caches.FlashClearInstruction(0);
            _caches.FlashClearInstruction(0x8000_0000u);
            _caches.FlashClearData(0);
            _caches.FlashClearData(0x8000_0000u);
        }

        // Page 199: ERROR2 sets MFSR.TO (bit 11). Pages 102 to 105: AT 1 (load from supervisor
        // data), FT 5 (access bus error), FAV, and the address in the MFAR; OW on a second one.
        [Test]
        public void ALoadThatTimesOut_IsABusError_WithTheAddressInTheMfar()
        {
            _memory.TimesOutOn = _path;

            Assert.That(_path.Read(0x1235u, AccessKind.Read, AsiSupervisorData, 1, out _, out TranslationFault fault), Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.BusError));
            Assert.That(_mmu.ReadRegister(0x400), Is.EqualTo(0x1235u));

            Assert.That(_path.Read(0x1236u, AccessKind.Read, AsiSupervisorData, 1, out _, out fault), Is.False);
            Assert.That(_mmu.ReadRegister(0x300), Is.EqualTo(0x837u), "a second one before the MFSR is read: OW");

            Assert.That(_path.Read(0x1236u, AccessKind.Read, AsiSupervisorData, 1, out _, out fault), Is.False);
            Assert.That(_mmu.ReadRegister(0x300), Is.EqualTo(0x836u), "the read cleared the MFSR");

            // The error is gone with the access: the next read that is answered is a normal one.
            _memory.TimesOutOn = null;
            Assert.That(Load(0x1234u), Is.EqualTo(0xA000_048Du));
        }

        // Page 105: "Viking will never place instruction fault addresses in the FAR", and page 104:
        // the FAR is not valid then. AT 3 is an access to supervisor instruction space.
        [Test]
        public void AFetchThatTimesOut_LeavesTheMfarAlone()
        {
            _memory.TimesOutOn = _path;

            Assert.That(_path.Read(0x1234u, AccessKind.InstructionFetch, AsiSupervisorInstruction, 4, out _, out TranslationFault fault), Is.False);

            Assert.That(fault, Is.EqualTo(TranslationFault.BusError));
            Assert.That(_mmu.ReadRegister(0x400), Is.EqualTo(0u));
            Assert.That(_mmu.ReadRegister(0x300), Is.EqualTo(0x874u));
        }

        // A bypass load that times out is recorded too (PROM offset 0xF9B0: MFSR 0x836). With NF set
        // the error is recorded and the load goes on (pages 65, 94 and 95). Both stopped the run
        // before they were built.
        [Test]
        public void ATimeoutInABypassLoad_IsRecorded_AndWithNoFaultTheLoadGoesOn()
        {
            _memory.TimesOutOn = _path;
            Assert.That(_path.TryReadPhysical(0x1234u, 0, 4, out _), Is.False);
            Assert.That(_mmu.ReadRegister(0x400), Is.EqualTo(0x1234u));
            Assert.That(_mmu.ReadRegister(0x300) & 0x83Eu, Is.EqualTo(0x836u));

            Mcntl(Nf);
            Assert.That(_path.Read(0x1238u, AccessKind.Read, AsiSupervisorData, 4, out _, out TranslationFault fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(_mmu.ReadRegister(0x300) & 0x83Eu, Is.EqualTo(0x836u));
        }

        // Pages 94 and 95: with NF set a load or store whose page is not there completes without a
        // trap, and the MFSR and MFAR tell of it. A fetch and ASI 9 trap all the same. SunOS fills
        // the user's register windows this way, with traps off.
        [Test]
        public void APageThatIsNotThere_WithNoFault_IsRecordedAndDoesNotTrap()
        {
            _memory.Words[0] = 0;               // context 0 has no table
            Mcntl(En | Nf);

            Assert.That(_path.Read(0xEFFF_FEA0u, AccessKind.Read, AsiSupervisorData, 4, out _, out TranslationFault fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(_mmu.ReadRegister(0x400), Is.EqualTo(0xEFFF_FEA0u));
            Assert.That(_mmu.ReadRegister(0x300) & 0x1Cu, Is.EqualTo(0x04u), "FT 1, invalid address");

            Assert.That(_path.Write(0xEFFF_FEA0u, AsiSupervisorData, 4, 1, out fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(_memory.Writes, Is.EqualTo(0), "a store changes nothing");

            Assert.That(_path.Read(0xEFFF_FEA0u, AccessKind.Read, AsiSupervisorInstruction, 4, out _, out _), Is.False, "ASI 9");
            Assert.That(_path.Read(0xEFFF_FEA0u, AccessKind.InstructionFetch, AsiSupervisorInstruction, 4, out _, out _), Is.False, "a fetch");

            Mcntl(En);
            Assert.That(_path.Read(0xEFFF_FEA0u, AccessKind.Read, AsiSupervisorData, 4, out _, out _), Is.False, "NF off");
            Assert.That(_path.Write(0xEFFF_FEA0u, AsiSupervisorData, 4, 1, out _), Is.False, "NF off");
        }

        // Page 198: "the internal cache will not be validated": a line whose transfer times out is not
        // kept, and the next load reads memory again.
        [Test]
        public void ALineThatTimesOut_IsNotKept()
        {
            Mcntl(De | Se | Ac);
            _memory.TimesOutOn = _path;
            Assert.That(_path.TryReadPhysical(0x9000u, 0, 4, out _), Is.False);

            _memory.TimesOutOn = null;
            int reads = _memory.Reads;
            Assert.That(_path.TryReadPhysical(0x9000u, 0, 4, out uint value), Is.True);
            Assert.That(value, Is.EqualTo(0xA000_2400u));
            Assert.That(_memory.Reads, Is.GreaterThan(reads));
        }

        // The line that made room for it is gone too: of the four lines of the set, one must be read
        // from memory again.
        [Test]
        public void ALineThatTimesOut_HasStillPushedOutAnother()
        {
            const uint Set = 0x1000;                              // 128 sets of 32 bytes
            Mcntl(De | Se | Ac);
            for (uint i = 0; i < 4; i++)
            {
                Assert.That(_path.TryReadPhysical(0x9000u + (i * Set), 0, 4, out _), Is.True);
            }
            _memory.TimesOutOn = _path;
            Assert.That(_path.TryReadPhysical(0x9000u + (4 * Set), 0, 4, out _), Is.False);

            _memory.TimesOutOn = null;
            int linesRead = 0;
            for (uint i = 0; i < 4; i++)
            {
                int before = _memory.Reads;
                Assert.That(_path.TryReadPhysical(0x9000u + (i * Set), 0, 4, out uint value), Is.True);
                Assert.That(value, Is.EqualTo(0xA000_2400u + (i * (Set >> 2))));
                linesRead += _memory.Reads > before ? 1 : 0;
            }
            Assert.That(linesRead, Is.GreaterThanOrEqualTo(1));
        }

        private void Mcntl(uint value)
        {
            _mmu.WriteRegister(0, value);
        }

        private uint Fetch(uint va)
        {
            Assert.That(_path.Read(va, AccessKind.InstructionFetch, AsiSupervisorInstruction, 4, out uint value, out TranslationFault fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            return value;
        }

        private uint Load(uint va, int size = 4)
        {
            Assert.That(_path.Read(va, AccessKind.Read, AsiSupervisorData, size, out uint value, out TranslationFault fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            return value;
        }

        private void Store(uint va, uint value, int size = 4)
        {
            Assert.That(_path.Write(va, AsiSupervisorData, size, value, out TranslationFault fault), Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        // The high half of a D-cache Ptag: Valid 24, Dirty 16, Shared 8 (page 78).
        private uint DataPtagHigh(int line, uint pa)
        {
            return _caches.ReadDataTag(Ptag | ((uint)line << 26) | (((pa >> 5) & 0x7F) << 5));
        }

        private uint DataPtagLow(int line, uint pa)
        {
            return _caches.ReadDataTag(Ptag | ((uint)line << 26) | (((pa >> 5) & 0x7F) << 5) | Low);
        }

        private uint InstructionPtagHigh(int line, uint pa)
        {
            return _caches.ReadInstructionTag(Ptag | ((uint)line << 26) | (((pa >> 6) & 0x3F) << 6));
        }

        private uint DataStag(uint pa)
        {
            return _caches.ReadDataTag(Stag | (((pa >> 5) & 0x7F) << 5) | Low);
        }

        // Table 4-6: MMU off (BT = 0, EN = 0), IE = 1, AC = 1: cached. The second fetch of the line
        // reads nothing from memory.
        [Test]
        public void Fetch_MmuOffWithAc_IsCached()
        {
            Mcntl(Ie | Ac | Se);
            Assert.That(Fetch(0x1000), Is.EqualTo(0xA000_0400u));
            int reads = _memory.Reads;
            Assert.That(Fetch(0x1004), Is.EqualTo(0xA000_0401u));
            Assert.That(_memory.Reads, Is.EqualTo(reads));
        }

        // Table 4-6: MMU off, IE = 1, AC = 0: not cached; every fetch reads memory.
        [Test]
        public void Fetch_MmuOffWithoutAc_IsNotCached()
        {
            Mcntl(Ie | Se);
            Fetch(0x1000);
            int reads = _memory.Reads;
            Fetch(0x1000);
            Assert.That(_memory.Reads, Is.EqualTo(reads + 1));
        }

        // Table 4-7, MMU enabled: the PTE C bit decides. A level-1 PTE maps VA 0 to 16 MB at PA 0;
        // with C = 1 the second load of the line is a hit, with C = 0 it reads memory again.
        [TestCase(true)]
        [TestCase(false)]
        public void Load_MmuOn_FollowsPteCBit(bool c)
        {
            // Context table at 0x40000 (pointer register = PA >> 4); context 0 entry is a PTD to a
            // level-1 table at 0x40400 whose entry 0 is a PTE: PPN 0, ACC 3, C as given, ET 2.
            _memory.Words[0x40000 >> 2] = (0x40400u >> 4) | 1u;
            _memory.Words[0x40400 >> 2] = (3u << 2) | (c ? 0x80u : 0u) | 2u;
            _walker.WriteControlRegister(0x100, 0x40000u >> 4);
            Mcntl(De | Se | En);
            Load(0x2000);
            int reads = _memory.Reads;
            Load(0x2004);
            Assert.That(_memory.Reads, Is.EqualTo(c ? reads : reads + 1));
        }

        // Table 4-6: a fetch in boot mode is never cached, AC or not (page 96: "the instruction
        // fetches in boot mode ... are always non-cacheable").
        [Test]
        public void Fetch_BootMode_IsNeverCached()
        {
            Mcntl(Bt | Ie | Ac | Se);
            int reads = _memory.Reads;
            Fetch(0x1000);
            Assert.That(_memory.LastReadSpace, Is.EqualTo(0xF));      // boot mode fetches from space 0xF
            Fetch(0x1000);
            Assert.That(_memory.Reads, Is.EqualTo(reads + 2));
            Assert.That(InstructionPtagHigh(4, 0x1000), Is.EqualTo(0u));
        }

        // 4.8.1: in MBus mode a store miss allocates the line (CRI) and writes the cache only:
        // memory is unchanged, the line is valid and dirty (Owned Exclusive).
        [Test]
        public void StoreMiss_AllocatesAndDoesNotWriteMemory()
        {
            Mcntl(De | Ac | Se);
            Store(0x3008, 0x1234_5678u);
            Assert.That(_memory.Words[0x3008 >> 2], Is.EqualTo(0xA000_0C02u));
            Assert.That(_memory.Writes, Is.EqualTo(0));
            Assert.That(_memory.Reads, Is.EqualTo(8));
            // After a flash clear the first fill goes to line 3 (4.8.3: "starting line 3, 2, 1, then 0").
            Assert.That(DataPtagHigh(3, 0x3008), Is.EqualTo(0x0101_0000u));
            Assert.That(DataPtagLow(3, 0x3008), Is.EqualTo(0x3u));
            Assert.That(Load(0x3008), Is.EqualTo(0x1234_5678u));
            Assert.That(Load(0x300A, 2), Is.EqualTo(0x5678u));
        }

        // A byte store merges into the line's word, big endian.
        [Test]
        public void ByteStore_MergesIntoTheLine()
        {
            Mcntl(De | Ac | Se);
            Store(0x3001, 0xEE, 1);
            Assert.That(Load(0x3000), Is.EqualTo(0xA0EE_0C00u));
        }

        // 4.8.3: loads fill "starting line 3, 2, 1, then 0"; Figure 8-1: replacing an owned line
        // writes it back (WRITE, "Copyback"). Four loads fill one set, each line then dirtied by a
        // store hit; the fifth load replaces line 3, whose 8 words go back to memory.
        [Test]
        public void Replacement_LoadsFillLines3To0_ThenWriteBackTheDirtyVictim()
        {
            Mcntl(De | Ac | Se);
            // Set 0 of the data cache: PA multiples of 4 KB.
            uint[] lines = { 0x1000, 0x2000, 0x3000, 0x4000 };
            for (int i = 0; i < lines.Length; i++)
            {
                Load(lines[i]);
                Store(lines[i], 0x10u + (uint)i);
                Assert.That(DataPtagLow(3 - i, lines[i]), Is.EqualTo(lines[i] >> 12));
            }
            Assert.That(_memory.Writes, Is.EqualTo(0));
            // Line 0's load found lines 1-3 with history set: they were cleared, only line 0
            // stays set, so line 3 (0x1000) is the victim.
            Load(0x5000);
            Assert.That(_memory.Writes, Is.EqualTo(8));
            Assert.That(_memory.Words[0x1000 >> 2], Is.EqualTo(0x10u));
            Assert.That(DataPtagLow(3, 0x5000), Is.EqualTo(0x5u));
        }

        // Errata of 2/20/91: only a load hit sets a history bit, and a store miss is a fill plus a
        // store that then hits (page 18), so store misses alone keep taking line 3.
        [Test]
        public void StoreMisses_DoNotSetHistory()
        {
            Mcntl(De | Ac | Se);
            Store(0x1000, 0x11u);
            Store(0x2000, 0x22u);
            Assert.That(DataStag(0x1000), Is.EqualTo(0u));
            Assert.That(DataPtagLow(3, 0x2000), Is.EqualTo(0x2u));
            Assert.That(_memory.Writes, Is.EqualTo(8));
            Assert.That(_memory.Words[0x1000 >> 2], Is.EqualTo(0x11u));
        }

        // 4.8.3 with the errata: a load (miss or hit) sets the line's history bit; once every
        // other line has its history or lock bit set, the others are cleared. A store hit sets none.
        [Test]
        public void Load_SetsMru_StoreHitDoesNot()
        {
            Mcntl(De | Ac | Se);
            Load(0x1000);                      // fills line 3 and hits it
            Assert.That(DataStag(0x1000), Is.EqualTo(0x8u << 8));
            Store(0x1004, 1);                  // store hit
            Assert.That(DataStag(0x1000), Is.EqualTo(0x8u << 8));
            Load(0x2000);                      // line 2
            Load(0x3000);                      // line 1
            Assert.That(DataStag(0x1000), Is.EqualTo(0xEu << 8));
            Load(0x4000);                      // line 0: all others set, cleared, only line 0 stays
            Assert.That(DataStag(0x1000), Is.EqualTo(0x1u << 8));
        }

        // 4.7.2: instruction fetches fill "starting line 4, 3, 2, 1, then 0".
        [Test]
        public void InstructionMisses_FillLines4Down()
        {
            Mcntl(Ie | Ac | Se);
            Fetch(0x1000);
            Fetch(0x2000);
            Assert.That(InstructionPtagHigh(4, 0x1000), Is.EqualTo(0x0100_0000u));
            Assert.That(InstructionPtagHigh(3, 0x2000), Is.EqualTo(0x0100_0000u));
        }

        // 4.8.3: a locked line is never replaced; with lines 1 to 3 locked, line 0 always is.
        [Test]
        public void LockedLines_AreNotReplaced()
        {
            Mcntl(De | Ac | Se);
            _caches.WriteDataTag(Stag | Low, 0xEu);   // set 0: lock lines 1-3, no history
            Load(0x1000);
            Assert.That(DataPtagLow(0, 0x1000), Is.EqualTo(0x1u));
            Load(0x2000);
            Assert.That(DataPtagLow(0, 0x2000), Is.EqualTo(0x2u));
        }

        // 4.7.2: the instruction cache fills line 4 first, and each 64-byte line has two 32-byte
        // half-lines with a valid bit each (page 73: bit 56 the low half, 57 the high half).
        [Test]
        public void InstructionFill_IsPerHalfLine()
        {
            Mcntl(Ie | Ac | Se);
            Fetch(0x1000);
            Assert.That(InstructionPtagHigh(4, 0x1000), Is.EqualTo(0x0100_0000u));
            Fetch(0x1020);                     // the other half goes into the same line
            Assert.That(InstructionPtagHigh(4, 0x1000), Is.EqualTo(0x0300_0000u));
        }

        // Figure 8-2 and Table 4-8: an instruction fill is a CR the data cache snoops. An owned
        // line supplies its data (memory is not written) and becomes Owned Shared.
        [Test]
        public void InstructionFill_TakesTheDataCachesModifiedLine()
        {
            Mcntl(Ie | De | Ac | Se);
            Store(0x6000, 0x0100_0000u);       // a NOP written as data, line Owned Exclusive
            Assert.That(Fetch(0x6000), Is.EqualTo(0x0100_0000u));
            Assert.That(_memory.Words[0x6000 >> 2], Is.EqualTo(0xA000_1800u));
            Assert.That(DataPtagHigh(3, 0x6000), Is.EqualTo(0x0101_0100u));
        }

        // Figure 8-2: a CR from the data cache that hits the instruction cache gets MSH_, so the
        // line comes in Clean Shared; a store to it issues a CI that invalidates the instruction
        // cache's half-line, and the next fetch reads the new value.
        [Test]
        public void StoreToCodeTheInstructionCacheHolds_InvalidatesIt()
        {
            Mcntl(Ie | De | Ac | Se);
            Fetch(0x7000);
            Load(0x7000);
            Assert.That(DataPtagHigh(3, 0x7000), Is.EqualTo(0x0100_0100u));   // Clean Shared
            Store(0x7000, 0x8000_0000u);
            Assert.That(DataPtagHigh(3, 0x7000), Is.EqualTo(0x0101_0000u));   // Owned Exclusive
            Assert.That(InstructionPtagHigh(4, 0x7000), Is.EqualTo(0u));
            Assert.That(Fetch(0x7000), Is.EqualTo(0x8000_0000u));
        }

        // A store miss is a CRI: the instruction cache invalidates its copy (Figure 8-2).
        [Test]
        public void StoreMiss_InvalidatesTheInstructionCachesCopy()
        {
            Mcntl(Ie | De | Ac | Se);
            Fetch(0x7020);
            Store(0x7024, 5);
            Assert.That(InstructionPtagHigh(4, 0x7020), Is.EqualTo(0u));
            Assert.That(Fetch(0x7024), Is.EqualTo(5u));
        }

        // Page 97: SE enables snooping. With SE = 0 the instruction fill reads memory, not the
        // data cache's modified line.
        [Test]
        public void WithoutSnoopEnable_InstructionFillReadsMemory()
        {
            Mcntl(Ie | De | Ac);
            Store(0x6000, 0x0100_0000u);
            Assert.That(Fetch(0x6000), Is.EqualTo(0xA000_1800u));
            Assert.That(DataPtagHigh(3, 0x6000), Is.EqualTo(0x0101_0000u));
        }

        // Table 4-7 "MMU Transparent" and 4.5.3: a bypass access is cached when AC and DE are set,
        // and not otherwise.
        [Test]
        public void Bypass_FollowsAc()
        {
            Mcntl(De | Se);
            Assert.That(_path.TryWritePhysical(0x8000, 0, 4, 0x77u), Is.True);
            Assert.That(_memory.Words[0x8000 >> 2], Is.EqualTo(0x77u));
            Mcntl(De | Se | Ac);
            Assert.That(_path.TryWritePhysical(0x8000, 0, 4, 0x88u), Is.True);
            Assert.That(_memory.Words[0x8000 >> 2], Is.EqualTo(0x77u));
            Assert.That(_path.TryReadPhysical(0x8000, 0, 4, out uint cached), Is.True);
            Assert.That(cached, Is.EqualTo(0x88u));
        }

        // A disabled data cache caches nothing (Table 4-7, DE = 0).
        [Test]
        public void DataCacheOff_StoresGoToMemory()
        {
            Mcntl(Ac | Se);
            Store(0x3000, 0x99u);
            Assert.That(_memory.Words[0x3000 >> 2], Is.EqualTo(0x99u));
        }

        // Table 4-8, CR on a line the data cache owns: the cache supplies the data and sets the
        // Shared bit; memory is not written. A clean line gets the bit too, and memory answers.
        [Test]
        public void DvmaRead_GetsTheDataTheCacheOwns()
        {
            Mcntl(De | Ac | Se);
            Store(0x3004, 0x1234_5678u);
            uint before = _memory.Words[0x3004 >> 2];
            Assert.That(_path.TrySnoopDvmaRead(0x3006, 0, out uint word), Is.True);
            Assert.That(word, Is.EqualTo(0x1234_5678u));
            Assert.That(_memory.Words[0x3004 >> 2], Is.EqualTo(before), "memory is not written");
            Assert.That(DataPtagHigh(3, 0x3000), Is.EqualTo(0x0101_0100u), "valid, dirty, shared");

            Assert.That(_path.TryReadPhysical(0x5000, 0, 4, out _), Is.True);
            Assert.That(_path.TrySnoopDvmaRead(0x5000, 0, out _), Is.False, "a clean line");
            Assert.That(_path.TrySnoopDvmaRead(0x9000, 0, out _), Is.False, "a line in no cache");
        }

        // A write by a device: the owned line goes to memory first, so the bytes the device leaves
        // alone keep the processor's data, and the cache gives the line up (Table 4-8, CRI).
        [Test]
        public void DvmaWrite_TakesTheLineOutOfTheCache()
        {
            Mcntl(De | Ac | Se);
            Store(0x3000, 0x1111_1111u);
            Store(0x3004, 0x2222_2222u);
            _path.SnoopDvmaWrite(0x3000, 0);
            Assert.That(_memory.Words[0x3000 >> 2], Is.EqualTo(0x1111_1111u));
            Assert.That(_memory.Words[0x3004 >> 2], Is.EqualTo(0x2222_2222u));
            _memory.Words[0x3000 >> 2] = 0x3333_3333u;
            Assert.That(_path.TryReadPhysical(0x3000, 0, 4, out uint read), Is.True);
            Assert.That(read, Is.EqualTo(0x3333_3333u), "the processor reads what the device wrote");
        }

        // With SE = 0 nothing snoops (4.7.5): memory answers and the cache keeps its line.
        [Test]
        public void Dvma_WithSnoopingOff_LeavesTheCacheAlone()
        {
            Mcntl(De | Ac | Se);
            Store(0x3000, 0x4444_4444u);
            Mcntl(De | Ac);
            Assert.That(_path.TrySnoopDvmaRead(0x3000, 0, out _), Is.False);
            _path.SnoopDvmaWrite(0x3000, 0);
            _memory.Words[0x3000 >> 2] = 0x5555_5555u;
            Assert.That(_path.TryReadPhysical(0x3000, 0, 4, out uint read), Is.True);
            Assert.That(read, Is.EqualTo(0x4444_4444u));
        }

        // Pages 68 and 74: at power-on the tags are undefined. A lookup before a flash clear
        // stops the run.
        [Test]
        public void LookupBeforeFlashClear_Throws()
        {
            SuperSparcCaches fresh = new SuperSparcCaches();
            SuperSparcCachePath path = new SuperSparcCachePath(_mmu, fresh, _memory.Read, _memory.Write);
            Mcntl(De | Ac | Se);
            Assert.Throws<NotSupportedException>(() => path.Read(0x1000, AccessKind.Read, AsiSupervisorData, 4, out _, out _));
        }

        // 4.8.1: CC mode needs the MXCC, which is not built.
        [Test]
        public void CcMode_Throws()
        {
            SuperSparcMmu ccMode = new SuperSparcMmu(new Srmmu(), mbusMode: false);
            Assert.Throws<NotSupportedException>(() => new SuperSparcCachePath(ccMode, _caches, _memory.Read, _memory.Write));
        }

        // The store buffer bit does not change the cached path (8.7: in MBus mode only
        // non-cacheable stores and copy-back data go into the buffer).
        [Test]
        public void StoreBufferOn_CachedStoreStillAllocates()
        {
            Mcntl(De | Ac | Se | Sb);
            Store(0x3000, 0x42u);
            Assert.That(_memory.Words[0x3000 >> 2], Is.EqualTo(0xA000_0C00u));
            Assert.That(Load(0x3000), Is.EqualTo(0x42u));
        }
    }
}
