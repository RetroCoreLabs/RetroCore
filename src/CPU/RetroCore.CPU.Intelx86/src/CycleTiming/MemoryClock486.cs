//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// The clocks the 486 waits for memory: reads and code that are not in its cache, and writes that find
    /// the write buffers full.
    /// </summary>
    /// <remarks>
    /// <para>Sources: EPD, Intel's "Embedded Intel486 Processor Family Developer's Manual" (273021-001,
    /// 1997), sections 3.1.4 and 9.4 (write buffers), 7.2 and 7.3 (cache control and line fills), 10.3.4
    /// (order of a burst) and 12.3.1 (what the clock counts take as given). How long a bus cycle takes
    /// comes from the board (<see cref="IMemoryBusTiming"/>).</para>
    /// <para>Taken, not read in a manual:</para>
    /// <list type="bullet">
    /// <item><description>an access starts at the instruction's first clock plus what it already waited, since
    /// the core sums an instruction's clocks instead of counting them one by one;</description></item>
    /// <item><description>the 16-byte code block after the one being executed is asked for when the block
    /// before it was entered, as the 32-byte prefetch queue then has room for it;</description></item>
    /// <item><description>after a jump only the first word of a block is waited for, not a later word an
    /// instruction needs before the burst has brought it.</description></item>
    /// </list>
    /// <para>Not charged: a page translation that misses the TLB (EPD 12.3.1, item 10), the reads of
    /// descriptors, page tables and interrupt vectors, locked reads that go past the cache, and pages
    /// marked not cacheable in the page table (PCD).</para>
    /// </remarks>
    internal sealed class MemoryClock486
    {
        private const uint CacheDisable = 0x40000000u;
        private const uint NotWriteThrough = 0x20000000u;
        private const int WriteBuffers = 4;
        private const uint NoLine = uint.MaxValue;

        private readonly Cpu8086 _cpu;
        private readonly IMemoryBusTiming _board;
        private readonly InternalCache486 _cache = new InternalCache486();

        // All times are CPU clocks as CpuBase.TotalCycles counts them.
        private long _busFree;
        private int _waited;

        // The buffered writes, a ring: when each starts on the bus and when it ends.
        private readonly long[] _writeStarts = new long[WriteBuffers];
        private readonly long[] _writeEnds = new long[WriteBuffers];
        private int _firstWrite;
        private int _writes;
        private bool _writesAreHits;

        // The burst last started: its line, the first word asked for, and when the words arrive.
        private uint _burstLine;
        private uint _burstAddress;
        private long _burstFirst;
        private int _burstNext;
        private long _burstEnd;

        private long _codeBlockEntered;

        /// <summary>
        /// Makes the memory clock of a 486.
        /// </summary>
        /// <param name="cpu">The processor, for its clock count.</param>
        /// <param name="board">The clocks of the board's memory.</param>
        internal MemoryClock486(Cpu8086 cpu, IMemoryBusTiming board)
        {
            _cpu = cpu;
            _board = board;
            Reset();
        }

        /// <summary>
        /// Processor reset: the cache and the write buffers are empty and the clock count starts at 0.
        /// </summary>
        internal void Reset()
        {
            FlushCache();
            _busFree = 0;
            _waited = 0;
            _writes = 0;
            _writesAreHits = true;
            _codeBlockEntered = 0;
        }

        /// <summary>
        /// Empties the cache: INVD and WBINVD.
        /// </summary>
        internal void FlushCache()
        {
            _cache.Flush();
            _burstLine = NoLine;
            _writesAreHits = false;
        }

        /// <summary>
        /// Drops the cache line another bus master writes to.
        /// </summary>
        /// <remarks>
        /// "Invalidation of data in the internal cache also causes all pending writes to be flagged as cache
        /// misses" (EPD 3.1.4).
        /// </remarks>
        /// <param name="address">Physical address written.</param>
        internal void InvalidateLine(uint address)
        {
            _cache.Invalidate(address >> 4);
            _writesAreHits = false;
        }

        /// <summary>
        /// The clocks waited since the last call, to be added to the instruction's own.
        /// </summary>
        /// <returns>Clocks, 0 or more.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int TakeWaits()
        {
            int waited = _waited;
            _waited = 0;
            return waited;
        }

        /// <summary>
        /// A data read of 1, 2 or 4 bytes.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">Physical address.</param>
        /// <param name="bytes">Width.</param>
        internal void Read(ref CpuState8086 s, uint address, uint bytes)
        {
            ReadWord(ref s, address);
            if ((address & 3u) + bytes > 4u) ReadWord(ref s, (address | 3u) + 1u);
        }

        /// <summary>
        /// A data write of 1, 2 or 4 bytes. Every write goes to memory; one in the cache updates the line too.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">Physical address.</param>
        /// <param name="bytes">Width.</param>
        internal void Write(ref CpuState8086 s, uint address, uint bytes)
        {
            WriteWord(ref s, address);
            if ((address & 3u) + bytes > 4u) WriteWord(ref s, (address | 3u) + 1u);
        }

        /// <summary>
        /// The first fetch from a 16-byte code block.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">Physical address of the byte fetched.</param>
        /// <param name="inSequence">True when the block follows the one before it, false after a jump.</param>
        internal void EnterCodeBlock(ref CpuState8086 s, uint address, bool inSequence)
        {
            uint line = address >> 4;
            long now = Now(ref s);
            if (_cache.Contains(line))
            {
                if (line == _burstLine)
                {
                    WaitUntil(now, WordArrives(address));
                }
            }
            else
            {
                MemoryReadCycle cycle = _board.ReadCycle(address);
                // Prefetching "has the lowest priority for processor bus access" (EPD 3.3): a block in
                // sequence goes behind all that is waiting.
                long start = inSequence ? Math.Max(_codeBlockEntered, _busFree) : StartOfRead(now, cycle.First + 3 * cycle.Next);
                StartBurst(ref s, address, start, in cycle);
                WaitUntil(now, _burstFirst);
            }
            _codeBlockEntered = Now(ref s);
        }

        /// <summary>
        /// Waits until every write is out: "I/O reads are never reordered in front of buffered memory writes"
        /// and an OUT stops the processor until its bus cycle ends (EPD 9.4.1).
        /// </summary>
        /// <param name="s">CPU state.</param>
        internal void FinishWrites(ref CpuState8086 s)
        {
            if (_writes != 0) WaitUntil(Now(ref s), _writeEnds[(_firstWrite + _writes - 1) & (WriteBuffers - 1)]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private long Now(ref CpuState8086 s) => _cpu.TotalCycles + s.Cycles + _waited;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WaitUntil(long now, long time)
        {
            if (time > now) _waited += (int)(time - now);
        }

        // When the burst last started brings the word at the address. The order of the words is that of
        // EPD Table 10-8: 0-4-8-C, 4-0-C-8, 8-C-0-4 or C-8-4-0, which is the exclusive or of the addresses.
        private long WordArrives(uint address)
        {
            return _burstFirst + (((address ^ _burstAddress) >> 2) & 3) * _burstNext;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ReadWord(ref CpuState8086 s, uint address)
        {
            uint line = address >> 4;
            if (_cache.Contains(line))
            {
                // "When a read or write accesses a cache line still being filled, it must wait for the fill
                // to complete" (EPD 12.3.1, item 3)
                if (line == _burstLine) WaitUntil(Now(ref s), _burstEnd);
                return;
            }
            ReadFromBus(ref s, address);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReadFromBus(ref CpuState8086 s, uint address)
        {
            MemoryReadCycle cycle = _board.ReadCycle(address);
            long now = Now(ref s);
            if (cycle.Cacheable && (s.CR0 & CacheDisable) == 0)
            {
                StartBurst(ref s, address, StartOfRead(now, cycle.First + 3 * cycle.Next), in cycle);
                WaitUntil(now, _burstFirst);
                return;
            }
            long arrives = StartOfRead(now, cycle.First) + cycle.First;
            _busFree = Math.Max(_busFree, arrives);
            WaitUntil(now, arrives);
        }

        // Four words from the start given. They become a cache line when the board and CR0 allow it.
        private void StartBurst(ref CpuState8086 s, uint address, long start, in MemoryReadCycle cycle)
        {
            _burstLine = NoLine;
            if (cycle.Cacheable && (s.CR0 & CacheDisable) == 0)
            {
                _burstLine = address >> 4;
                _cache.Allocate(_burstLine);
            }
            _burstAddress = address;
            _burstFirst = start + cycle.First;
            _burstNext = cycle.Next;
            _burstEnd = _burstFirst + 3 * cycle.Next;
            _busFree = Math.Max(_busFree, _burstEnd);
        }

        // When a read of the given length can start. It goes ahead of the buffered writes that have not
        // started, once, when all of them are cache hits; "all buffered writes are re-flagged as cache
        // misses" by that (EPD 3.1.4). Else it goes behind them.
        private long StartOfRead(long now, int clocks)
        {
            RetireWrites(now);
            if (_writes == 0 || !_writesAreHits) return Math.Max(now, _busFree);

            _writesAreHits = false;
            int moved = _writeStarts[_firstWrite] < now ? 1 : 0;
            long start = moved != 0 ? _writeEnds[_firstWrite] : _writeStarts[_firstWrite];
            for (int i = moved; i < _writes; i++)
            {
                int entry = (_firstWrite + i) & (WriteBuffers - 1);
                _writeStarts[entry] += clocks;
                _writeEnds[entry] += clocks;
            }
            if (moved < _writes) _busFree += clocks;
            return start;
        }

        private void WriteWord(ref CpuState8086 s, uint address)
        {
            uint line = address >> 4;
            long now = Now(ref s);
            bool hit = _cache.Contains(line);
            uint control = s.CR0 & (CacheDisable | NotWriteThrough);
            if (hit)
            {
                if (line == _burstLine && _burstEnd > now)
                {
                    WaitUntil(now, _burstEnd);
                    now = _burstEnd;
                }
                // CD and NW both set: a write in the cache does not go to memory (EPD Table 7-3). Only the
                // clocks follow that; the core still writes memory, where all data is kept.
                if (control == (CacheDisable | NotWriteThrough)) return;
            }

            RetireWrites(now);
            int clocks = _board.WriteClocks(address);
            if (_writes == 0 && _busFree <= now)
            {
                // "When all four buffers are empty and the bus is idle, a write request propagates directly to
                // the external bus, bypassing the write buffers" (EPD 9.4)
                _busFree = now + clocks;
            }
            else
            {
                if (_writes == WriteBuffers)
                {
                    WaitUntil(now, _writeEnds[_firstWrite]);
                    now = _writeEnds[_firstWrite];
                    RetireWrites(now);
                }
                int entry = (_firstWrite + _writes) & (WriteBuffers - 1);
                _writeStarts[entry] = _busFree;
                _busFree += clocks;
                _writeEnds[entry] = _busFree;
                _writes++;
                if (!hit) _writesAreHits = false;
            }
            // "Disabling the cache unit disables the write buffers" (EPD 3.1.4)
            if ((control & CacheDisable) != 0) WaitUntil(now, _busFree);
        }

        // Takes the writes that have ended out of the buffers.
        private void RetireWrites(long now)
        {
            while (_writes != 0 && _writeEnds[_firstWrite] <= now)
            {
                _firstWrite = (_firstWrite + 1) & (WriteBuffers - 1);
                _writes--;
            }
            if (_writes == 0) _writesAreHits = true;
        }
    }
}
