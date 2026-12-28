//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Buffers.Binary;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The microSPARC path from the CPU to main memory: the instruction and data caches, the memory
    /// controller's operations, and the memory data bus they drive.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// TI TMS390S10 microSPARC Reference Guide, Revision 02 (15 December 1992):
    ///  - data cache, chapter 5: write-through, no write allocate (5.0.1, 5.0.2); a miss fills the
    ///    16-byte line, requested doubleword first (Table 5.1).
    ///  - instruction cache, chapter 6: a miss fills the 32-byte line, requested doubleword first,
    ///    then the following ones, wrapping (Table 6.1).
    ///  - memory controller, Table 7.1: 32-byte and 16-byte line reads, 8-byte reads for uncached
    ///    IU and SBus reads, 8-byte and 4-byte writes, and read-modify-write for halfwords and bytes.
    ///  - DRAM banks, section 7.0.2.2 and Table 13: PA bits 26:25 pick the bank, a smaller bank
    ///    repeats through its 32 MB window, the upper 128 MB repeats the lower 128 MB.
    /// <para><b>What decides cacheability</b></para>
    /// The MMU does (5.0.10, 6.0.8), and says so by the bus space it gives each access; see
    /// <see cref="MicroSparcMemoryPort"/>.
    /// <para><b>Byte at a time</b></para>
    /// The bus hands this class one byte at a time, so it cannot tell a word store from four byte
    /// stores. Every store is therefore treated as a read-modify-write of its word: the result in
    /// memory and in the cache is the same, and the data bus ends up knowing the stored word and not
    /// the other word of the bus. For a doubleword store that forgets the first word, so the model
    /// may later throw where the hardware has a value; it never returns a wrong one.
    /// <para><b>Parity</b></para>
    /// From the guide: one parity bit per 32-bit word of DRAM (7.0.4), generated on every write in
    /// the sense PC selects (Table 4.11, Table 7.3), and checked while PE is set on data read from
    /// memory (4.0.5.1) and on the read half of a byte or halfword store (7.0.4). So a word gives a
    /// parity error only when it was never written since power-on (DRAM powers up with no defined
    /// contents), or was written while PC selected the other sense. This class keeps, for every
    /// word, whether it has been written and in which sense, and while PE is set an access that
    /// would check such a word throws: the parity error itself (MFSR PERR, the trap) is not
    /// modelled. A read of an empty bank "may cause a parity error" (7.0.2), so with PE set it
    /// throws too. Once every word has been written in the current sense, the only cost is one
    /// counter test per byte.
    /// <para><b>Read time</b></para>
    /// With <see cref="CountReadWaits"/> set, every read the CPU waits for adds wait clocks for
    /// the machine to take with <see cref="TakeReadWaitClocks"/>. The guide's "Memory Access
    /// Latencies" section: "Data cache read and instruction caches misses suffer a minimum of a 4
    /// or 9 cycles latency depending on whether fast page mode was used", and "Data cache write
    /// misses take no extra time". 4.0.13 decides page mode: PA bits 26:12 match those of the
    /// last memory request. The missed word comes first and the pipeline goes on as the rest of
    /// the line arrives (2.0.8, 2.0.9), so a fill is charged once, for its first doubleword.
    /// The clocks are MCLK periods, and MCLK runs at the processor clock (7.0.3.3).
    /// ASSUMPTION: an uncached read costs what a miss costs; it is the same 8-byte read (Table
    /// 7.1, d.rd.8b) as the first read of a fill, and the guide gives no figure of its own.
    /// ASSUMPTION: an uncached store costs nothing, as a data cache write miss does.
    /// Not counted (BUGS.md, "microSPARC memory read time"): the guide's "typically there is more
    /// of a penalty than those noted above due to interlock conditions", which it gives no
    /// number for; the table walk's own formula; waits for a refresh or a DMA transfer using
    /// the memory bus.
    /// <para><b>Not documented, so it throws</b></para>
    /// The guide does not say whether a DMA write or a table walk write updates or invalidates a
    /// cache line holding the address. Both throw when a line is valid there. It also does not say
    /// whether PE gates the parity check of an SBus DMA read, or what size of write a DMA byte
    /// belongs to, so a DMA access that would check a word with bad parity throws whatever PE holds.
    /// </remarks>
    public sealed class MicroSparcMemorySystem
    {
        private readonly byte[]?[] _banks;
        private readonly MicroSparcCacheArrays _caches;
        private readonly MicroSparcMemoryDataBus _dataBus;
        // Per bank, one bit per 32-bit word: written since power-on, and written in odd sense.
        private readonly ulong[]?[] _written;
        private readonly ulong[]?[] _writtenOdd;
        private long _unwrittenWords;
        private long _oddWords;
        private long _evenWords;
        // The words a check would find in error now: never written, or written in the other sense.
        private long _badWords;
        // PE (check) and PC (odd) of the PCR, as last given by SetParityControl.
        private bool _parityCheck;
        private bool _parityOdd;
        // True while an SBus DMA transfer is being served.
        private bool _dmaInProgress;
        // PA bits 26:12 of the last memory request (4.0.13), or NoRequestPage before the first.
        private uint _lastRequestPage = NoRequestPage;
        // Read wait clocks not yet taken by the machine.
        private int _pendingReadWaitClocks;

        private const int BankShift = 25;            // Table 13: PA bits 26:25 pick the bank
        private const uint BankOffsetMask = 0x01FF_FFFFu;
        private const int BankCount = 4;
        private const uint DataLineBytes = 16;        // 5.0.1
        private const uint InstructionLineBytes = 32; // 6.0.1
        private const uint RequestPageMask = 0x07FF_F000u;  // 4.0.13: PA bits 26:12
        private const uint NoRequestPage = 0xFFFF_FFFFu;
        private const int PageModeReadWaitClocks = 4;       // "Memory Access Latencies"
        private const int NonPageModeReadWaitClocks = 9;

        /// <summary>
        /// The end of the memory space, PA space 0 (7.0.1: 256 MB).
        /// </summary>
        public const uint MemorySpaceEnd = 0x1000_0000u;

        /// <summary>
        /// The size of the CPU store in progress, from its instruction.
        /// </summary>
        /// <returns>
        /// 1, 2, 4 or 8 bytes; it throws when the instruction is not a store it can size.
        /// </returns>
        public delegate int CpuStoreBytesProvider();

        /// <summary>
        /// Creates the memory path over the banks the machine fitted.
        /// </summary>
        /// <param name="banks">
        /// Four entries, one per bank the processor decodes; null for a bank with no SIMMs. Each
        /// fitted bank's length is a power of two.
        /// </param>
        /// <param name="caches">
        /// The cache tag and data arrays, shared with the diagnostic ASIs.
        /// </param>
        /// <param name="dataBus">
        /// The memory data bus.
        /// </param>
        /// <exception cref="ArgumentException">
        /// <paramref name="banks"/> does not have four entries, or a bank's length is not a power of two.
        /// </exception>
        public MicroSparcMemorySystem(byte[]?[] banks, MicroSparcCacheArrays caches, MicroSparcMemoryDataBus dataBus)
        {
            if (banks.Length != BankCount)
            {
                throw new ArgumentException("The microSPARC decodes four DRAM banks.", nameof(banks));
            }
            for (int i = 0; i < BankCount; i++)
            {
                byte[]? bank = banks[i];
                if (bank != null && (bank.Length == 0 || (bank.Length & (bank.Length - 1)) != 0))
                {
                    throw new ArgumentException($"DRAM bank {i} is {bank.Length} bytes, not a power of two.", nameof(banks));
                }
            }
            _banks = banks;
            _caches = caches;
            _dataBus = dataBus;
            _written = new ulong[]?[BankCount];
            _writtenOdd = new ulong[]?[BankCount];
            for (int i = 0; i < BankCount; i++)
            {
                byte[]? bank = banks[i];
                if (bank != null)
                {
                    int words = bank.Length / 4;
                    _written[i] = new ulong[(words + 63) / 64];
                    _writtenOdd[i] = new ulong[(words + 63) / 64];
                    _unwrittenWords += words;
                }
            }
            RecountBadWords();
        }

        /// <summary>
        /// The memory data bus.
        /// </summary>
        public MicroSparcMemoryDataBus DataBus => _dataBus;

        /// <summary>
        /// Whether reads the CPU waits for are counted as wait clocks (see the class remarks).
        /// </summary>
        /// <remarks>
        /// The figures are the TMS390S10's; a machine with another processor leaves this off.
        /// </remarks>
        public bool CountReadWaits { get; set; }

        /// <summary>
        /// The read wait clocks counted and not yet taken.
        /// </summary>
        public int PendingReadWaitClocks => _pendingReadWaitClocks;

        /// <summary>
        /// Sizes the CPU store in progress. It is asked only when a store meets a word with bad
        /// parity while PE is set, since a byte or halfword store checks the word and a word store
        /// does not.
        /// </summary>
        public CpuStoreBytesProvider? CpuStoreBytes { get; set; }

        /// <summary>
        /// The number of DRAM words not written since power-on.
        /// </summary>
        public long UnwrittenWords => _unwrittenWords;

        /// <summary>
        /// The number of DRAM words a parity check would find in error with the current PC.
        /// </summary>
        public long BadParityWords => _badWords;

        /// <summary>
        /// The number of SBus DMA byte writes that hit a line a CPU cache holds and left that line
        /// as it was.
        /// </summary>
        public long DmaWritesToCachedLines { get; private set; }

        /// <summary>
        /// Takes the PCR's PE and PC bits.
        /// </summary>
        /// <param name="checkParity">
        /// PE: parity is checked on data read from memory.
        /// </param>
        /// <param name="oddParity">
        /// PC: parity is generated and checked odd; even when false.
        /// </param>
        public void SetParityControl(bool checkParity, bool oddParity)
        {
            _parityCheck = checkParity;
            _parityOdd = oddParity;
            RecountBadWords();
        }

        /// <summary>
        /// Takes the read wait clocks counted since the last call.
        /// </summary>
        /// <returns>
        /// Processor clocks.
        /// </returns>
        public int TakeReadWaitClocks()
        {
            int clocks = _pendingReadWaitClocks;
            _pendingReadWaitClocks = 0;
            return clocks;
        }

        /// <summary>
        /// Reads one byte of an instruction fetch.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the fetch cacheable (6.0.8).
        /// </param>
        /// <returns>
        /// The byte, from the cache on a hit or after the fill, from memory otherwise.
        /// </returns>
        public byte ReadInstruction(uint physicalAddress, bool cached)
        {
            if (!cached)
            {
                return ReadUncached(physicalAddress);
            }
            if (!_caches.InstructionHit(physicalAddress))
            {
                FillInstructionLine(physicalAddress);
            }
            uint word = _caches.ReadInstructionWord(physicalAddress);
            return (byte)(word >> (int)(24 - 8 * (physicalAddress & 3)));
        }

        /// <summary>
        /// Reads one byte of a load.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the load cacheable (5.0.10).
        /// </param>
        /// <returns>
        /// The byte, from the cache on a hit or after the fill, from memory otherwise.
        /// </returns>
        public byte ReadData(uint physicalAddress, bool cached)
        {
            if (!cached)
            {
                return ReadUncached(physicalAddress);
            }
            if (!_caches.DataHit(physicalAddress))
            {
                FillDataLine(physicalAddress);
            }
            return _caches.ReadDataByte(physicalAddress);
        }

        /// <summary>
        /// Reads a halfword or word of an instruction fetch as one access.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>, aligned to <paramref name="widthBytes"/>.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the fetch cacheable (6.0.8).
        /// </param>
        /// <returns>
        /// The value, big-endian, from the cache on a hit or after the fill, from memory otherwise.
        /// </returns>
        public uint ReadInstruction(uint physicalAddress, int widthBytes, bool cached)
        {
            if (!cached)
            {
                return ReadUncached(physicalAddress, widthBytes);
            }
            if (!_caches.InstructionHit(physicalAddress))
            {
                FillInstructionLine(physicalAddress);
            }
            uint word = _caches.ReadInstructionWord(physicalAddress);
            return widthBytes == 4 ? word : (word >> (int)(16 - 8 * (physicalAddress & 2))) & 0xFFFFu;
        }

        /// <summary>
        /// Reads an instruction the cache holds. A hit asks no memory, so it adds no wait clocks.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>, aligned to <paramref name="widthBytes"/>.
        /// </param>
        /// <param name="widthBytes">
        /// The width of the access; only a whole word is answered here.
        /// </param>
        /// <param name="word">
        /// The instruction word.
        /// </param>
        /// <returns>
        /// <c>false</c> when <see cref="ReadInstruction(uint, int, bool)"/> must answer.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadCachedInstruction(uint physicalAddress, int widthBytes, out uint word)
        {
            if (widthBytes != 4 || !_caches.InstructionHit(physicalAddress))
            {
                word = 0;
                return false;
            }
            word = _caches.ReadInstructionWord(physicalAddress);
            return true;
        }

        /// <summary>
        /// Opens the CPU's fetch window on the instruction cache line of a fetch that hit.
        /// </summary>
        /// <param name="mmu">
        /// The MMU that translated the fetch.
        /// </param>
        /// <param name="virtualAddress">
        /// The virtual address of the fetch.
        /// </param>
        /// <param name="asi">
        /// Its ASI.
        /// </param>
        /// <param name="physicalAddress">
        /// The physical address it was translated to.
        /// </param>
        public void OpenFetchWindow(MicroSparcMmu mmu, uint virtualAddress, int asi, uint physicalAddress)
        {
            uint[] words = _caches.InstructionWords;
            mmu.OpenFetchWindow(virtualAddress, asi, words, (int)((physicalAddress >> 2) & (uint)(words.Length - 1) & ~7u));
        }

        /// <summary>
        /// Reads a halfword or word of a load as one access.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>, aligned to <paramref name="widthBytes"/>.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the load cacheable (5.0.10).
        /// </param>
        /// <returns>
        /// The value, big-endian, from the cache on a hit or after the fill, from memory otherwise.
        /// </returns>
        public uint ReadData(uint physicalAddress, int widthBytes, bool cached)
        {
            if (!cached)
            {
                return ReadUncached(physicalAddress, widthBytes);
            }
            if (!_caches.DataHit(physicalAddress))
            {
                FillDataLine(physicalAddress);
            }
            return _caches.ReadDataWide(physicalAddress, widthBytes);
        }

        /// <summary>
        /// Writes one byte of a store: through to memory, and into the data cache on a hit.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <param name="value">
        /// The byte stored.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the store cacheable (5.0.10).
        /// </param>
        /// <remarks>
        /// 5.0.2: on a write hit both the cache and memory are updated; a miss does no fill.
        /// </remarks>
        public void WriteData(uint physicalAddress, byte value, bool cached)
        {
            NoteRequest(physicalAddress);
            if (cached && _caches.DataHit(physicalAddress))
            {
                _caches.WriteDataByte(physicalAddress, value);
            }
            WriteByteReadModifyWrite(physicalAddress, value);
        }

        /// <summary>
        /// Writes a halfword or word of a store: through to memory, and into the data cache on a hit.
        /// </summary>
        /// <remarks>
        /// Ends exactly as the store handed over byte by byte: every byte's read-modify-write puts
        /// the whole word on the bus, so after the last one the lanes hold the word as it now is.
        /// An empty bank, and a word a parity check would refuse, go byte by byte.
        /// </remarks>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>, aligned to the access.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <param name="cached">
        /// Whether the MMU found the store cacheable (5.0.10).
        /// </param>
        public void WriteData(uint physicalAddress, int widthBytes, uint value, bool cached)
        {
            byte[]? bank = _banks[(physicalAddress >> BankShift) & (BankCount - 1)];
            if (bank == null || MayFailCheck(physicalAddress))
            {
                for (int i = 0; i < widthBytes; i++)
                {
                    WriteData(physicalAddress + (uint)i, (byte)(value >> (8 * (widthBytes - 1 - i))), cached);
                }
                return;
            }
            NoteRequest(physicalAddress);
            if (cached && _caches.DataHit(physicalAddress))
            {
                for (int i = 0; i < widthBytes; i++)
                {
                    _caches.WriteDataByte(physicalAddress + (uint)i, (byte)(value >> (8 * (widthBytes - 1 - i))));
                }
            }
            uint offset = (physicalAddress & BankOffsetMask) & (uint)(bank.Length - 1);
            Span<byte> word = bank.AsSpan((int)(offset & ~3u), 4);
            if (widthBytes == 4)
            {
                BinaryPrimitives.WriteUInt32BigEndian(word, value);
            }
            else
            {
                BinaryPrimitives.WriteUInt16BigEndian(word.Slice((int)(offset & 2u), 2), (ushort)value);
            }
            MarkWritten(physicalAddress);
            _dataBus.DriveOnlyWord(physicalAddress, word);
        }

        /// <summary>
        /// Reads a word for the MMU table walk, which is never cached (5.0.10).
        /// </summary>
        /// <param name="physicalAddress">
        /// The word-aligned physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        /// <remarks>
        /// Table 7.1 does not list the walk among the users of its operations. The bus carries the
        /// word read; the other word is taken as unknown.
        /// </remarks>
        public uint ReadWordForTableWalk(uint physicalAddress)
        {
            NoteRequest(physicalAddress);
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                value = (value << 8) | ReadMemoryByte(physicalAddress + i);
            }
            _dataBus.ForgetOtherWord(physicalAddress);
            return value;
        }

        /// <summary>
        /// Writes a word for the MMU table walk's R and M update (4.0.9), which is never cached.
        /// </summary>
        /// <param name="physicalAddress">
        /// The word-aligned physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The data cache holds the line.
        /// </exception>
        public void WriteWordForTableWalk(uint physicalAddress, uint value)
        {
            ThrowIfCached(physicalAddress, "MMU table walk write");
            NoteRequest(physicalAddress);
            // A whole word (wr.4b): no read half, so no parity check.
            for (uint i = 0; i < 4; i++)
            {
                WriteMemoryByte(physicalAddress + i, (byte)(value >> (int)(24 - 8 * i)));
            }
            _dataBus.ForgetOtherWord(physicalAddress);
        }

        /// <summary>
        /// Reads one byte for an SBus DMA transfer.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <returns>
        /// The byte from memory.
        /// </returns>
        /// <remarks>
        /// Table 7.1 gives SBus reads as 8-byte or 16-byte operations; which one a DMA byte belongs
        /// to is not seen here, so only the word of the byte is taken as known.
        /// </remarks>
        public byte ReadForDma(uint physicalAddress)
        {
            NoteRequest(physicalAddress);
            _dmaInProgress = true;
            try
            {
                if (IsEmptyBank(physicalAddress))
                {
                    // Nothing drives the lines; only the byte asked for matters.
                    return ReadHeld(physicalAddress);
                }
                byte value = 0;
                uint word = physicalAddress & ~3u;
                for (uint i = 0; i < 4; i++)
                {
                    byte b = ReadMemoryByte(word + i);
                    if (word + i == physicalAddress)
                    {
                        value = b;
                    }
                }
                _dataBus.ForgetOtherWord(physicalAddress);
                return value;
            }
            finally
            {
                _dmaInProgress = false;
            }
        }

        /// <summary>
        /// Writes one byte for an SBus DMA transfer.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <remarks>
        /// ASSUMPTION (BUGS.md, "Sun-4m LX: an SBus DMA write to a cached line"): the TMS390S10
        /// guide does not say whether a DMA write updates or drops a line a CPU cache holds. This
        /// model leaves the line as it was, so the CPU keeps reading its old copy until software
        /// clears the data cache (ASI 0x37, 5.0.10) or the instruction cache. The guide gives
        /// software that flash clear, which is the reason for the choice. Every such write is
        /// counted in <see cref="DmaWritesToCachedLines"/>.
        /// </remarks>
        public void WriteForDma(uint physicalAddress, byte value)
        {
            NoteRequest(physicalAddress);
            if (_caches.DataHit(physicalAddress) || _caches.InstructionHit(physicalAddress))
            {
                DmaWritesToCachedLines++;
            }
            _dmaInProgress = true;
            try
            {
                WriteByteReadModifyWrite(physicalAddress, value);
            }
            finally
            {
                _dmaInProgress = false;
            }
        }

        /// <summary>
        /// Says whether a physical address falls in a bank with no SIMMs.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <returns>
        /// True for an empty bank.
        /// </returns>
        public bool IsEmptyBank(uint physicalAddress) => _banks[(physicalAddress >> BankShift) & (BankCount - 1)] == null;

        /// <summary>
        /// Reads an instruction byte for a debugger, from the cache when it holds the line.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The byte a cached fetch would return.
        /// </returns>
        public byte PeekInstruction(uint physicalAddress)
        {
            if (!_caches.InstructionHit(physicalAddress)) return PeekMemory(physicalAddress);
            return (byte)(_caches.ReadInstructionWord(physicalAddress) >> (int)(24 - 8 * (physicalAddress & 3)));
        }

        /// <summary>
        /// Reads a data byte for a debugger, from the cache when it holds the line.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The byte a cached load would return.
        /// </returns>
        public byte PeekData(uint physicalAddress)
            => _caches.DataHit(physicalAddress) ? _caches.ReadDataByte(physicalAddress) : PeekMemory(physicalAddress);

        /// <summary>
        /// Reads a byte of memory for a debugger, past the caches: no line is filled, the data bus is
        /// not driven, no parity is checked and the processor is charged no clocks.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, below <see cref="MemorySpaceEnd"/>.
        /// </param>
        /// <returns>
        /// The byte. In an empty bank it is what the data bus holds, or 0xFF when that is not known.
        /// </returns>
        public byte PeekMemory(uint physicalAddress)
        {
            byte[]? bank = _banks[(physicalAddress >> BankShift) & (BankCount - 1)];
            if (bank != null) return bank[(physicalAddress & BankOffsetMask) & (uint)(bank.Length - 1)];
            return _dataBus.TryReadHeld(physicalAddress, out byte held) ? held : (byte)0xFF;
        }

        /// <summary>
        /// An uncached IU read: an 8-byte read of the doubleword (Table 7.1, d.rd.8b).
        /// </summary>
        private byte ReadUncached(uint physicalAddress)
        {
            ChargeRead(physicalAddress);
            if (IsEmptyBank(physicalAddress))
            {
                // Nothing drives the lines; only the byte asked for matters.
                return ReadHeld(physicalAddress);
            }
            ulong doubleword = ReadMemoryDoubleword(physicalAddress & ~7u);
            return (byte)(doubleword >> (int)((7 - (physicalAddress & 7)) * 8));
        }

        /// <summary>
        /// An uncached IU read of a halfword or word: one 8-byte read of the doubleword (Table 7.1,
        /// d.rd.8b) for the whole access, where the byte path above makes one for each byte.
        /// </summary>
        private uint ReadUncached(uint physicalAddress, int widthBytes)
        {
            ChargeRead(physicalAddress);
            uint value = 0;
            if (IsEmptyBank(physicalAddress))
            {
                // Nothing drives the lines; only the bytes asked for matter.
                for (uint i = 0; i < (uint)widthBytes; i++)
                {
                    value = (value << 8) | ReadHeld(physicalAddress + i);
                }
                return value;
            }
            ulong doubleword = ReadMemoryDoubleword(physicalAddress & ~7u);
            int shift = (int)(8 - (physicalAddress & 7) - (uint)widthBytes) * 8;
            uint mask = widthBytes == 4 ? 0xFFFFFFFFu : 0xFFFFu;
            return (uint)(doubleword >> shift) & mask;
        }

        /// <summary>
        /// One doubleword of a populated bank read from DRAM, all eight lanes driven, big-endian.
        /// </summary>
        /// <remarks>
        /// The same eight byte reads <see cref="ReadMemoryByte"/> makes, in one step: the bank of a
        /// doubleword is one bank, and a doubleword that a parity check would refuse still goes
        /// through the byte path and its check, in order.
        /// </remarks>
        private ulong ReadMemoryDoubleword(uint doubleword)
        {
            if (MayFailCheck(doubleword) || MayFailCheck(doubleword + 4))
            {
                ulong slow = 0;
                for (uint i = 0; i < 8; i++)
                {
                    slow = (slow << 8) | ReadMemoryByte(doubleword + i);
                }
                return slow;
            }
            byte[] bank = _banks[(doubleword >> BankShift) & (BankCount - 1)]!;
            ReadOnlySpan<byte> bytes = new ReadOnlySpan<byte>(bank, (int)((doubleword & BankOffsetMask) & (uint)(bank.Length - 1)), 8);
            _dataBus.DriveDoubleword(bytes);
            return BinaryPrimitives.ReadUInt64BigEndian(bytes);
        }

        /// <summary>
        /// A data cache miss: the 16-byte line, requested doubleword first (Table 5.1, d.rd.16b).
        /// </summary>
        private void FillDataLine(uint physicalAddress)
        {
            ChargeRead(physicalAddress);
            uint line = physicalAddress & ~(DataLineBytes - 1);
            uint first = physicalAddress & 8u;
            bool empty = IsEmptyBank(physicalAddress);
            for (uint d = 0; d < 2; d++)
            {
                uint doubleword = line + ((first + 8 * d) & (DataLineBytes - 1));
                if (!empty)
                {
                    _caches.WriteDataDoubleword(doubleword, ReadMemoryDoubleword(doubleword));
                    continue;
                }
                for (uint i = 0; i < 8; i++)
                {
                    _caches.WriteDataByte(doubleword + i, ReadHeld(doubleword + i));
                }
            }
            _caches.SetDataLineValid(physicalAddress);
        }

        /// <summary>
        /// An instruction cache miss: the 32-byte line, requested doubleword first, then the next
        /// ones, wrapping (Table 6.1, d.rd.32b).
        /// </summary>
        private void FillInstructionLine(uint physicalAddress)
        {
            ChargeRead(physicalAddress);
            uint line = physicalAddress & ~(InstructionLineBytes - 1);
            uint first = physicalAddress & 0x18u;
            bool empty = IsEmptyBank(physicalAddress);
            for (uint d = 0; d < 4; d++)
            {
                uint doubleword = line + ((first + 8 * d) & (InstructionLineBytes - 1));
                if (!empty)
                {
                    ulong both = ReadMemoryDoubleword(doubleword);
                    _caches.WriteInstructionWord(doubleword, (uint)(both >> 32));
                    _caches.WriteInstructionWord(doubleword + 4, (uint)both);
                    continue;
                }
                for (uint w = 0; w < 8; w += 4)
                {
                    uint word = 0;
                    for (uint i = 0; i < 4; i++)
                    {
                        word = (word << 8) | ReadHeld(doubleword + w + i);
                    }
                    _caches.WriteInstructionWord(doubleword + w, word);
                }
            }
            _caches.SetInstructionLineValid(physicalAddress);
        }

        /// <summary>
        /// A byte store as Table 7.1's d.rmw.b: the word is read, the byte merged, the word written back.
        /// </summary>
        private void WriteByteReadModifyWrite(uint physicalAddress, byte value)
        {
            if ((_badWords != 0 || IsEmptyBank(physicalAddress)) && (_parityCheck || _dmaInProgress))
            {
                CheckStore(physicalAddress);
            }
            uint word = physicalAddress & ~3u;
            for (uint i = 0; i < 4; i++)
            {
                uint address = word + i;
                if (address == physicalAddress)
                {
                    WriteMemoryByte(address, value);
                }
                else if (!IsEmptyBank(address))
                {
                    // The read half of the cycle: the populated byte goes out again unchanged.
                    _dataBus.Drive(address, ReadBankByte(address));
                }
                // In an empty bank the read drives nothing, so the other lanes keep what they held.
            }
            _dataBus.ForgetOtherWord(physicalAddress);
        }

        /// <summary>
        /// One byte read from DRAM, driven onto its lane; for an empty bank, the lane's held byte.
        /// </summary>
        private byte ReadMemoryByte(uint physicalAddress)
        {
            if (IsEmptyBank(physicalAddress))
            {
                return ReadHeld(physicalAddress);
            }
            if (_badWords != 0)
            {
                CheckRead(physicalAddress);
            }
            byte value = ReadBankByte(physicalAddress);
            _dataBus.Drive(physicalAddress, value);
            return value;
        }

        /// <summary>
        /// One byte written to DRAM and driven onto its lane; an empty bank stores nothing (7.0.2.2).
        /// </summary>
        private void WriteMemoryByte(uint physicalAddress, byte value)
        {
            byte[]? bank = _banks[(physicalAddress >> BankShift) & (BankCount - 1)];
            if (bank != null)
            {
                bank[(physicalAddress & BankOffsetMask) & (uint)(bank.Length - 1)] = value;
                MarkWritten(physicalAddress);
            }
            _dataBus.Drive(physicalAddress, value);
        }

        // An empty bank: "it's result will be unknown and may cause a parity error" (7.0.2).
        private byte ReadHeld(uint physicalAddress)
        {
            if (_parityCheck || _dmaInProgress)
            {
                throw new NotSupportedException(
                    $"{Who()} read of PA 0x{physicalAddress:X8} in empty DRAM bank {(physicalAddress >> BankShift) & (BankCount - 1)} " +
                    "with parity checking on: the guide says such a read may cause a parity error (7.0.2), and whether it does is not known.");
            }
            return _dataBus.ReadHeld(physicalAddress, $"DRAM bank {(physicalAddress >> BankShift) & (BankCount - 1)} (empty)");
        }

        // The word of a byte just written: written since power-on, in the sense PC selects.
        private void MarkWritten(uint physicalAddress)
        {
            int b = (int)((physicalAddress >> BankShift) & (BankCount - 1));
            uint word = WordIndex(physicalAddress, b);
            int slot = (int)(word >> 6);
            ulong bit = 1UL << (int)(word & 63);
            ulong[] written = _written[b]!;
            ulong[] odd = _writtenOdd[b]!;
            bool wasWritten = (written[slot] & bit) != 0;
            bool wasOdd = (odd[slot] & bit) != 0;
            if (wasWritten && wasOdd == _parityOdd)
            {
                return;
            }
            if (!wasWritten)
            {
                written[slot] |= bit;
                _unwrittenWords--;
            }
            else if (wasOdd)
            {
                _oddWords--;
            }
            else
            {
                _evenWords--;
            }
            if (_parityOdd)
            {
                odd[slot] |= bit;
                _oddWords++;
            }
            else
            {
                odd[slot] &= ~bit;
                _evenWords++;
            }
            RecountBadWords();
        }

        // A word read: with PE set (or by DMA, see the class remarks) a word with bad parity throws.
        private void CheckRead(uint physicalAddress)
        {
            if (!_parityCheck && !_dmaInProgress)
            {
                return;
            }
            string? why = BadParity(physicalAddress);
            if (why != null)
            {
                throw new NotSupportedException(
                    $"{Who()} read of PA 0x{physicalAddress:X8} with parity checking on, and the word {why}: " +
                    "the hardware reports a parity error (MFSR PERR and a trap) or, for a word never written, may; neither is modelled.");
            }
        }

        // The read half of a store's read-modify-write checks the word; a word or doubleword store
        // has no read half (Table 7.1: wr.4b, wr.8b).
        private void CheckStore(uint physicalAddress)
        {
            string? why = IsEmptyBank(physicalAddress) ? "is in an empty bank (7.0.2)" : BadParity(physicalAddress);
            if (why == null)
            {
                return;
            }
            if (!_dmaInProgress)
            {
                CpuStoreBytesProvider sizer = CpuStoreBytes
                    ?? throw new NotSupportedException($"CPU store to PA 0x{physicalAddress:X8}: the word {why}, and no store sizer is set.");
                if (sizer() >= 4)
                {
                    return;
                }
                throw new NotSupportedException(
                    $"CPU byte or halfword store to PA 0x{physicalAddress:X8} with parity checking on, and the word {why}: " +
                    "the read half of the read-modify-write checks it (7.0.4); the parity error is not modelled.");
            }
            throw new NotSupportedException(
                $"SBus DMA write of PA 0x{physicalAddress:X8}, and the word {why}: the guide does not say what size of write " +
                "a DMA byte belongs to, or whether PE gates its check.");
        }

        // True when a parity check is made now and the word of this address (in a populated bank)
        // would fail it. While no word is bad, which is the usual state once the PROM has written
        // all memory, this is one test.
        private bool MayFailCheck(uint physicalAddress)
            => _badWords != 0 && (_parityCheck || _dmaInProgress) && BadParity(physicalAddress) != null;

        // Why the word of this address would fail a parity check now, or null when it would not.
        private string? BadParity(uint physicalAddress)
        {
            int b = (int)((physicalAddress >> BankShift) & (BankCount - 1));
            uint word = WordIndex(physicalAddress, b);
            int slot = (int)(word >> 6);
            ulong bit = 1UL << (int)(word & 63);
            if ((_written[b]![slot] & bit) == 0)
            {
                return "has not been written since power-on";
            }
            bool odd = (_writtenOdd[b]![slot] & bit) != 0;
            if (odd != _parityOdd)
            {
                return odd ? "was written with odd parity and PC now selects even" : "was written with even parity and PC now selects odd";
            }
            return null;
        }

        private uint WordIndex(uint physicalAddress, int bank)
            => ((physicalAddress & BankOffsetMask) & (uint)(_banks[bank]!.Length - 1)) >> 2;

        // A memory read the CPU waits for: 4 clocks in page mode, 9 otherwise.
        private void ChargeRead(uint physicalAddress)
        {
            if (CountReadWaits)
            {
                _pendingReadWaitClocks += (physicalAddress & RequestPageMask) == _lastRequestPage
                    ? PageModeReadWaitClocks
                    : NonPageModeReadWaitClocks;
            }
            NoteRequest(physicalAddress);
        }

        // Any memory request: the page the next one is compared with (4.0.13).
        private void NoteRequest(uint physicalAddress)
        {
            _lastRequestPage = physicalAddress & RequestPageMask;
        }

        private void RecountBadWords()
        {
            _badWords = _unwrittenWords + (_parityOdd ? _evenWords : _oddWords);
        }

        private string Who() => _dmaInProgress ? "SBus DMA" : "CPU";

        private byte ReadBankByte(uint physicalAddress)
        {
            byte[] bank = _banks[(physicalAddress >> BankShift) & (BankCount - 1)]!;
            return bank[(physicalAddress & BankOffsetMask) & (uint)(bank.Length - 1)];
        }

        private void ThrowIfCached(uint physicalAddress, string who)
        {
            if (_caches.DataHit(physicalAddress) || _caches.InstructionHit(physicalAddress))
            {
                throw new NotSupportedException(
                    $"{who} to PA 0x{physicalAddress:X8}, which a cache line holds. " +
                    "The TMS390S10 guide does not say whether this updates or invalidates the line.");
            }
        }
    }
}
