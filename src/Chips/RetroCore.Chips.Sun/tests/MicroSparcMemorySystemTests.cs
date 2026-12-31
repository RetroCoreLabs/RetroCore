//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparcMemorySystem"/> checked against the TMS390S10 guide: the cache lookups and
    /// fills of chapters 5 and 6, and the memory operations of Table 7.1.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparcMemorySystemTests
    {
        // Bank 0 is 8 MB; bank 1 (PA 0x02000000) is empty.
        private const uint EmptyBank = 0x0200_0000u;

        private byte[] _bank0 = null!;
        private MicroSparcCacheArrays _caches = null!;
        private MicroSparcMemoryDataBus _dataBus = null!;
        private MicroSparcMemorySystem _memory = null!;

        [SetUp]
        public void SetUp()
        {
            _bank0 = new byte[8 * 1024 * 1024];
            _caches = new MicroSparcCacheArrays();
            _dataBus = new MicroSparcMemoryDataBus();
            _memory = new MicroSparcMemorySystem(new byte[]?[] { _bank0, null, null, null }, _caches, _dataBus);
        }

        [Test]
        public void CachedLoad_MissFillsTheLine_ThenHitsTheCache()
        {
            PutWord(0x1000u, 0x1122_3344u);
            PutWord(0x100Cu, 0x5566_7788u);

            Assert.That(ReadDataWord(0x1000u, cached: true), Is.EqualTo(0x1122_3344u));
            Assert.That(_caches.DataHit(0x100Cu), Is.True, "5.0.1: a miss fills the whole 16-byte line");

            // Memory changes behind the cache; a hit still returns the line.
            PutWord(0x100Cu, 0xDEAD_BEEFu);
            Assert.That(ReadDataWord(0x100Cu, cached: true), Is.EqualTo(0x5566_7788u));
            Assert.That(ReadDataWord(0x100Cu, cached: false), Is.EqualTo(0xDEAD_BEEFu), "an uncached load reads memory");
        }

        [Test]
        public void Store_WritesThrough_AndUpdatesTheCacheOnlyOnAHit()
        {
            ReadDataWord(0x2000u, cached: true);                // fill the line at 0x2000
            WriteDataWord(0x2004u, 0xCAFE_F00Du, cached: true);  // hit
            WriteDataWord(0x3000u, 0x0BAD_F00Du, cached: true);  // miss

            Assert.That(Word(0x2004u), Is.EqualTo(0xCAFE_F00Du), "5.0.2: the hit goes to memory too");
            Assert.That(ReadDataWord(0x2004u, cached: true), Is.EqualTo(0xCAFE_F00Du), "and to the cache");
            Assert.That(Word(0x3000u), Is.EqualTo(0x0BAD_F00Du));
            Assert.That(_caches.DataHit(0x3000u), Is.False, "5.0.2: no write allocate");
        }

        [Test]
        public void CachedFetch_FillsThe32ByteLine_LastDoublewordBeforeTheFirstWrapping()
        {
            for (uint i = 0; i < 32; i++)
            {
                _bank0[0x4000 + i] = (byte)(0x40 + i);
            }

            // Requested word 3 (doubleword 1): Table 6.1 fills doublewords 1, 2, 3, 0.
            Assert.That(ReadInstructionWord(0x400Cu), Is.EqualTo(0x4C4D_4E4Fu));
            Assert.That(_caches.InstructionHit(0x401Cu), Is.True);

            // The last doubleword on the bus was 0, so its bytes are what the lanes hold.
            for (uint lane = 0; lane < 8; lane++)
            {
                Assert.That(_dataBus.TryReadHeld(lane, out byte held), Is.True);
                Assert.That(held, Is.EqualTo((byte)(0x40 + lane)), $"lane {lane}");
            }
        }

        [Test]
        public void DataFill_LastDoublewordIsTheOtherOneOfTheLine()
        {
            for (uint i = 0; i < 16; i++)
            {
                _bank0[0x5000 + i] = (byte)(0x80 + i);
            }

            ReadDataWord(0x5008u, cached: true);   // Table 5.1: requested word 2 fills 2, 3, then 0, 1

            Assert.That(_dataBus.TryReadHeld(0u, out byte held), Is.True);
            Assert.That(held, Is.EqualTo((byte)0x80));
        }

        [Test]
        public void EmptyBank_ReadsBackTheStoreIfNothingElseUsedTheBus()
        {
            WriteDataWord(EmptyBank, 0x1234_5678u, cached: false);

            Assert.That(ReadDataWord(EmptyBank, cached: false), Is.EqualTo(0x1234_5678u));
        }

        [Test]
        public void EmptyBank_ReadsTheLastWordOnItsLanes_FromAnotherAddress()
        {
            WriteDataWord(EmptyBank, 0x1234_5678u, cached: false);
            WriteDataWord(0x0000_6000u, 0x9ABC_DEF0u, cached: false);  // same lanes (PA bit 2 clear)

            Assert.That(ReadDataWord(EmptyBank, cached: false), Is.EqualTo(0x9ABC_DEF0u));
        }

        [Test]
        public void EmptyBank_AfterAWordWriteToTheOtherHalfOfTheBus_IsUnknown()
        {
            WriteDataWord(EmptyBank, 0x1234_5678u, cached: false);
            WriteDataWord(0x0000_6004u, 0x9ABC_DEF0u, cached: false);  // the other word of the bus

            Assert.Throws<NotSupportedException>(() => _memory.ReadData(EmptyBank, cached: false));
        }

        [Test]
        public void EmptyBank_StoresNothing()
        {
            WriteDataWord(EmptyBank, 0x1234_5678u, cached: false);

            Assert.That(_bank0[0], Is.EqualTo((byte)0), "7.0.2.2: the write completes and no SIMM keeps it");
        }

        [Test]
        public void ReadTime_IsNotCountedUnlessSwitchedOn()
        {
            _memory.ReadData(0x1000u, 4, cached: false);
            ReadDataWord(0x2000u, cached: true);

            Assert.That(_memory.TakeReadWaitClocks(), Is.Zero);
        }

        [Test]
        public void ReadTime_UncachedRead_Is9Clocks_Then4InTheSamePage()
        {
            // "Memory Access Latencies": a minimum of 4 or 9 cycles, by fast page mode; 4.0.13:
            // page mode when PA bits 26:12 match the last request.
            _memory.CountReadWaits = true;

            _memory.ReadData(0x1000u, 4, cached: false);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(9), "the first request has no page open");
            _memory.ReadInstruction(0x1FF8u, 4, cached: false);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(4), "PA bits 26:12 match");
            _memory.ReadData(0x2000u, cached: false);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(9), "bit 12 differs");
            Assert.That(_memory.TakeReadWaitClocks(), Is.Zero, "taken once");
        }

        [Test]
        public void ReadTime_ACacheFillIsChargedOnce_AndAHitIsFree()
        {
            _memory.CountReadWaits = true;

            ReadDataWord(0x3000u, cached: true);       // one miss, then three hits in the line
            ReadDataWord(0x3004u, cached: true);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(9));

            ReadInstructionWord(0x3010u);              // instruction miss in the same page
            ReadInstructionWord(0x3014u);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(4));
        }

        [Test]
        public void ReadTime_AStoreCostsNothing_ButOpensItsPage()
        {
            _memory.CountReadWaits = true;

            WriteDataWord(0x0004_0000u, 0x1234_5678u, cached: false);
            Assert.That(_memory.TakeReadWaitClocks(), Is.Zero, "data cache write misses take no extra time");
            _memory.ReadData(0x0004_0100u, 4, cached: false);
            Assert.That(_memory.TakeReadWaitClocks(), Is.EqualTo(4), "the store was the last request");
        }

        [Test]
        public void UncachedRead_WithEveryWordWritten_DrivesItsWholeDoubleword()
        {
            // A 64-byte bank, every word written, so no word can fail a parity check and the read
            // takes the one-step doubleword path rather than the byte path.
            _bank0 = new byte[64];
            _memory = new MicroSparcMemorySystem(new byte[]?[] { _bank0, null, null, null }, _caches, _dataBus);
            for (uint w = 0; w < 64; w += 4)
            {
                WriteDataWord(w, 0x1010_1010u * (w / 4), cached: false);
            }
            Assert.That(_memory.BadParityWords, Is.Zero);
            for (uint i = 0; i < 8; i++)
            {
                _bank0[0x18 + i] = (byte)(0xA0 + i);
            }

            // Table 7.1, d.rd.8b: an uncached halfword read moves the whole doubleword.
            Assert.That(_memory.ReadData(0x1Au, 2, cached: false), Is.EqualTo(0xA2A3u));
            Assert.That(_memory.ReadData(0x1Cu, cached: false), Is.EqualTo((byte)0xA4));
            for (uint lane = 0; lane < 8; lane++)
            {
                Assert.That(_memory.ReadData(EmptyBank + lane, cached: false), Is.EqualTo((byte)(0xA0 + lane)), $"lane {lane}");
            }
        }

        [Test]
        public void DmaWrite_ToALineTheDataCacheHolds_LeavesTheLineStale_ByAssumption()
        {
            WriteDataWord(0x7000u, 0x1111_1111u, cached: false);
            ReadDataWord(0x7000u, cached: true);

            _memory.WriteForDma(0x7003u, 0x55);

            Assert.That(_memory.DmaWritesToCachedLines, Is.EqualTo(1L));
            Assert.That(ReadDataWord(0x7000u, cached: true), Is.EqualTo(0x1111_1111u), "the cache still holds its old copy");
            Assert.That(ReadDataWord(0x7000u, cached: false), Is.EqualTo(0x1111_1155u), "memory has the DMA byte");
        }

        [Test]
        public void DmaWrite_ToAnUncachedLine_IsNotCounted()
        {
            WriteDataWord(0x9000u, 0x2222_2222u, cached: false);

            _memory.WriteForDma(0x9003u, 0x55);

            Assert.That(_memory.DmaWritesToCachedLines, Is.EqualTo(0L));
        }

        [Test]
        public void TableWalk_ReadsMemory_AndNeverTouchesTheCache()
        {
            PutWord(0x8000u, 0x0000_0123u);

            Assert.That(_memory.ReadWordForTableWalk(0x8000u), Is.EqualTo(0x0000_0123u));
            Assert.That(_caches.DataHit(0x8000u), Is.False, "5.0.11: table walks are not cached");
        }

        /// <summary>
        /// The table walk writes the R and M bits into memory only; a cache line that holds the same
        /// entry stays as it was.
        /// </summary>
        /// <remarks>
        /// TMS390S10 guide 5.0.10: "the following operations are not cached: ... Accesses by the MMU
        /// during tablewalks". OpenWindows on the LX comes here: SunOS has read a page table entry
        /// through the data cache, and an entire probe then sets its R bit. The machine stopped with a
        /// fault of the emulator.
        /// </remarks>
        [Test]
        public void TableWalk_WritesMemory_AndLeavesACachedLineAsItWas()
        {
            WriteDataWord(0x7000u, 0x0123_451Eu, cached: false);
            ReadDataWord(0x7000u, cached: true);

            _memory.WriteWordForTableWalk(0x7000u, 0x0123_453Eu);

            Assert.That(ReadDataWord(0x7000u, cached: false), Is.EqualTo(0x0123_453Eu), "memory has the R bit");
            Assert.That(ReadDataWord(0x7000u, cached: true), Is.EqualTo(0x0123_451Eu), "the cache holds its old copy");
        }

        [Test]
        public void Flush_ClearsTheInstructionLineAtVa11To5()
        {
            ReadInstructionWord(0x9020u);
            Assert.That(_caches.InstructionHit(0x9020u), Is.True);

            _caches.FlushInstructionLine(0x0012_3020u);   // another page, same VA 11:5

            Assert.That(_caches.InstructionHit(0x9020u), Is.False, "6.0.7: regardless of the tag");
        }

        // Parity, TMS390S10 guide: one bit per 32-bit word (7.0.4), generated on every write in the
        // sense PC selects (Table 4.11), checked while PE is set on data read from memory (4.0.5.1)
        // and on the read half of a byte or halfword store (7.0.4). DRAM powers up undefined.
        [Test]
        public void Parity_AtPowerOn_NoWordHasBeenWritten()
        {
            Assert.That(_memory.UnwrittenWords, Is.EqualTo(_bank0.Length / 4));
            Assert.That(_memory.BadParityWords, Is.EqualTo(_bank0.Length / 4));
        }

        [Test]
        public void Parity_WithPeClear_AReadOfAWordNeverWrittenIsTaken()
        {
            Assert.DoesNotThrow(() => ReadDataWord(0x4000u, cached: false));
        }

        [Test]
        public void Parity_WithPeSet_AReadOfAWordNeverWrittenFailsLoudly()
        {
            _memory.SetParityControl(checkParity: true, oddParity: false);

            Assert.Throws<NotSupportedException>(() => ReadDataWord(0x4000u, cached: false));
        }

        [Test]
        public void Parity_AWrittenDoublewordReadsBackWithPeSet()
        {
            // An uncached load reads the whole doubleword (d.rd.8b), so both words are checked.
            WriteDataWord(0x4000u, 0x1111_2222u, cached: false);
            WriteDataWord(0x4004u, 0x3333_4444u, cached: false);
            _memory.SetParityControl(checkParity: true, oddParity: false);

            Assert.That(ReadDataWord(0x4000u, cached: false), Is.EqualTo(0x1111_2222u));
            Assert.That(_memory.UnwrittenWords, Is.EqualTo(_bank0.Length / 4 - 2));
        }

        [Test]
        public void Parity_AWordWrittenEven_FailsWhenPcSelectsOdd()
        {
            WriteDataWord(0x4000u, 0x1111_2222u, cached: false);
            WriteDataWord(0x4004u, 0x3333_4444u, cached: false);
            _memory.SetParityControl(checkParity: true, oddParity: true);

            Assert.Throws<NotSupportedException>(() => ReadDataWord(0x4000u, cached: false));
        }

        [Test]
        public void Parity_AWordStoreToAWordNeverWritten_HasNoReadHalf_AndMakesItGood()
        {
            _memory.SetParityControl(checkParity: true, oddParity: false);
            _memory.CpuStoreBytes = () => 4;

            WriteDataWord(0x4000u, 0x1111_2222u, cached: false);
            WriteDataWord(0x4004u, 0x3333_4444u, cached: false);

            Assert.That(ReadDataWord(0x4004u, cached: false), Is.EqualTo(0x3333_4444u));
        }

        [Test]
        public void Parity_AByteStoreToAWordNeverWritten_WithPeSet_FailsLoudly()
        {
            _memory.SetParityControl(checkParity: true, oddParity: false);
            _memory.CpuStoreBytes = () => 1;

            Assert.Throws<NotSupportedException>(() => _memory.WriteData(0x4001u, 0x55, cached: false));
        }

        [Test]
        public void Parity_WithPeSet_AReadOfAnEmptyBankFailsLoudly()
        {
            // 7.0.2: an access to an empty bank "will complete, but it's result will be unknown and
            // may cause a parity error".
            _memory.SetParityControl(checkParity: true, oddParity: false);

            Assert.Throws<NotSupportedException>(() => _memory.ReadData(EmptyBank, cached: false));
        }

        [Test]
        public void Parity_ADmaReadOfAWordNeverWritten_FailsLoudlyWhateverPeHolds()
        {
            // Whether PE gates the check of an SBus read is not in the guide.
            Assert.Throws<NotSupportedException>(() => _memory.ReadForDma(0x4000u));
        }

        private void PutWord(uint pa, uint value)
        {
            _bank0[pa] = (byte)(value >> 24);
            _bank0[pa + 1] = (byte)(value >> 16);
            _bank0[pa + 2] = (byte)(value >> 8);
            _bank0[pa + 3] = (byte)value;
        }

        private uint Word(uint pa)
            => ((uint)_bank0[pa] << 24) | ((uint)_bank0[pa + 1] << 16) | ((uint)_bank0[pa + 2] << 8) | _bank0[pa + 3];

        private uint ReadDataWord(uint pa, bool cached)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                value = (value << 8) | _memory.ReadData(pa + i, cached);
            }
            return value;
        }

        private uint ReadInstructionWord(uint pa)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                value = (value << 8) | _memory.ReadInstruction(pa + i, cached: true);
            }
            return value;
        }

        private void WriteDataWord(uint pa, uint value, bool cached)
        {
            for (uint i = 0; i < 4; i++)
            {
                _memory.WriteData(pa + i, (byte)(value >> (int)(24 - 8 * i)), cached);
            }
        }

        /// <summary>
        /// The table walks and the SBus masters have a port of their own, which keeps their rules: no cache
        /// answers or is changed, and a walk moves whole words only.
        /// </summary>
        [Test]
        public void ThePortsOfTableWalksAndDma_GoToMemoryPastTheCaches()
        {
            PutWord(0x1000u, 0x1122_3344u);
            ReadDataWord(0x1000u, cached: true);
            RetroCore.Abstractions.Chips.IMemoryDevice walk = new MicroSparcMemoryPort(_memory, MicroSparcMemoryAccess.TableWalk);
            RetroCore.Abstractions.Chips.IMemoryDevice dma = new MicroSparcMemoryPort(_memory, MicroSparcMemoryAccess.Dma);

            walk.Write32(0x1000u, 0x5566_7788u, true);
            Assert.That(walk.Read32(0x1000u, true), Is.EqualTo(0x5566_7788u));
            Assert.That(ReadDataWord(0x1000u, cached: true), Is.EqualTo(0x1122_3344u), "the line in the cache stays");
            Assert.Throws<InvalidOperationException>(() => walk.ReadByte(0x1000u));
            Assert.Throws<InvalidOperationException>(() => walk.Write16(0x1000u, 0, true));

            dma.WriteByte(0x1001u, 0xAA);
            dma.Write16(0x1002u, 0xBBCC, true);
            Assert.That(dma.Read32(0x1000u, true), Is.EqualTo(0x55AA_BBCCu));
            Assert.That(ReadDataWord(0x1000u, cached: true), Is.EqualTo(0x1122_3344u), "the line in the cache stays");
            Assert.That(_memory.DmaWritesToCachedLines, Is.EqualTo(3));
        }

        /// <summary>
        /// A look through the memory port shows the byte the processor would read, and fills no cache
        /// line, drives nothing on the data bus and costs the processor no clocks.
        /// </summary>
        [Test]
        public void ALookThroughThePort_ChangesNothing()
        {
            PutWord(0x1000u, 0x1122_3344u);
            PutWord(0x2000u, 0x5566_7788u);
            ReadDataWord(0x1000u, cached: true);
            PutWord(0x1000u, 0xDEAD_BEEFu);              // memory changes behind the cache
            _memory.CountReadWaits = true;
            int before = _memory.PendingReadWaitClocks;
            byte[] lanes = new byte[8];
            for (uint i = 0; i < 8; i++) _dataBus.TryReadHeld(i, out lanes[i]);
            RetroCore.Abstractions.Chips.IMemoryDevice cached = new MicroSparcMemoryPort(_memory, MicroSparcMemoryAccess.DataCached);
            RetroCore.Abstractions.Chips.IMemoryDevice fetch = new MicroSparcMemoryPort(_memory, MicroSparcMemoryAccess.InstructionFetchCached);
            RetroCore.Abstractions.Chips.IMemoryDevice uncached = new MicroSparcMemoryPort(_memory, MicroSparcMemoryAccess.Data);

            Assert.That(cached.PeekByte(0x1000u), Is.EqualTo(0x11), "the line in the cache");
            Assert.That(uncached.PeekByte(0x1000u), Is.EqualTo(0xDE), "memory");
            Assert.That(cached.PeekByte(0x2001u), Is.EqualTo(0x66), "memory, for a line not in the cache");
            Assert.That(fetch.PeekByte(0x2002u), Is.EqualTo(0x77));
            uncached.PeekByte(EmptyBank);

            Assert.That(_caches.DataHit(0x2000u), Is.False, "a look fills no data line");
            Assert.That(_caches.InstructionHit(0x2000u), Is.False, "a look fills no instruction line");
            Assert.That(_memory.PendingReadWaitClocks, Is.EqualTo(before), "a look costs no clocks");
            for (uint i = 0; i < 8; i++)
            {
                Assert.That(_dataBus.TryReadHeld(i, out byte held), Is.True);
                Assert.That(held, Is.EqualTo(lanes[i]), "lane " + i + " still holds the last access of the processor");
            }
        }
    }
}
