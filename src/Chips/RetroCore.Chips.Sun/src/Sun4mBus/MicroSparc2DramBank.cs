//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// One 32 MB DRAM bank of the microSPARC-II memory controller: fitted with 8, 16 or 32 MB, or
    /// empty.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// microSPARC-II User's Manual (Sun Microsystems, Rev 1.1, July 1994): section 8.2 (pages 139
    /// to 141), Figure 8.1 (page 147), the write buffer of section 6.4 (page 128) and the store
    /// stage of the pipeline (page 38).
    /// <para><b>Banks</b></para>
    /// Physical space 0 is 256 MB in 8 banks of up to 32 MB, one RAS line each, so bank n starts at
    /// n times 0x02000000 (8.2.1). A bank holds 8, 16 or 32 MB (page 140). "if a bank contains less
    /// than the defined maximum of 32MB, the real memory will be mirrored on the higher unused
    /// portions ... and no errors will be" reported (8.2.2), so a fitted bank repeats through its
    /// 32 MB window.
    /// <para><b>An empty bank</b></para>
    /// "an access ... will complete, but its result will be unknown and may cause a parity error"
    /// (8.2.2). No DRAM drives the data lines on such a read, so this model returns what the lines
    /// last carried, the rule Ronny set for the microSPARC-I on 2026-10-29 (see
    /// <see cref="MicroSparcMemoryDataBus"/>). The SS5 boot PROM agrees with it: its sizing code
    /// (ss5.bin 0x700075E0) stores a pattern word at the bank base and at base + 4 and reads both
    /// back through ASI 0x20, and takes an empty bank to read the last word it stored in both.
    /// <para><b>What a store puts on the data lines</b></para>
    /// Rules, from the manual:
    ///  - a word store: the IU puts the store data "on both words of the 64-bit bus" (page 38),
    ///    the write buffer holds it "replicated to make a 64bit doubleword" (page 128), and in
    ///    Figure 8.1 the 32-bit misc bus feeds both output registers, out0 for ROD[31:00] and out1
    ///    for ROD[63:32], which drive b_memdata[63:00] through one set of buffers. So all eight
    ///    lanes carry the word. The CAS lines pick which word the DRAM stores (page 140).
    ///  - a doubleword store: each word on its own half (page 38), so each byte on its own lane.
    ///  - a byte or halfword store: a read-modify-write of its word (page 146). The read half
    ///    returns the word the lines hold, the merge changes the stored bytes, and the write
    ///    drives the word back. What the other word of the bus carries during that write is not
    ///    stated, so those four lanes become unknown.
    /// <para><b>What a read puts on the data lines</b></para>
    /// A fitted bank's DRAM drives the word read; the other word's CAS line is not asserted for a
    /// word access, and what the other four lanes carry is not stated, so they become unknown.
    /// Losing a lane this way can only make a later empty-bank read throw; it never returns a
    /// wrong value.
    /// <para><b>Parity</b></para>
    /// One parity bit per 32-bit word (8.4, page 146). PC (PCR bit 17) "controls the generation of
    /// parity (and checking on memory reads)" and selects even or odd (Tables 21 and 48); PE (PCR
    /// bit 18) "enables word parity checking for all data entering the processor over the memory
    /// bus" (page 80). So every write generates the word's parity by PC, whatever PE is, and a
    /// read checks it only while PE is set. A byte or halfword store is a read-modify-write whose
    /// read half checks the word's parity before the write updates it (page 148).
    /// The data in this model never changes behind the memory's back, so the stored bit is wrong
    /// for its word only when PC has changed since the word was written: the bit was made with
    /// one sense and is checked with the other (DERIVED). The model keeps, for each word, whether
    /// it has been written and the PC it was written with; which PC value is even does not matter.
    /// Failing loudly (NotSupportedException):
    ///  - A checked read of a word never written: what the parity bits hold at power-on is not
    ///    given. The SS5 PROM writes all of memory ("Initializing ... megs of memory") before it
    ///    sets PE.
    ///  - A parity error: what it records and the trap it takes (the MFSR PERR bits, Figure 5.22,
    ///    page 97, and the cache rules of page 132) are not built.
    ///  - A checked read when the machine gave no parity sense (the constructor without one).
    /// With PE set the read of an empty bank throws, because "may cause a parity error" does not
    /// say whether it does.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // Eight banks of up to 32 MB: STP1012 microSPARC-II data sheet (Sun Microelectronics, July 1997), page 4 ("The system DRAM
    // is organized as eight banks") and the block diagram on page 2. One parity bit for each 32 bits: the same page.
    // The sizes a bank can have: the data sheet says "2 MBytes, 8 MBytes, or 32 MBytes"; this class takes 8, 16 or 32 MB and
    // names page 140 of the microSPARC-II User's Manual for it. The two do not agree, and no copy of the User's Manual was
    // found to read, so the description names no sizes.
    [Chip(0,
        Name = "DRAM bank (microSPARC-II)",
        Description = "One bank of main memory behind the memory controller of the microSPARC-II: a window of 32 MB, fitted with memory or left empty, with its parity bits.")]
    public sealed class MicroSparc2DramBank : ChipBase, IMemoryDevice
    {
        private readonly uint _baseAddress;
        private readonly byte[]? _memory;
        private readonly uint _memoryMask;
        private readonly MicroSparcMemoryDataBus _dataBus;
        private readonly StoreSizeProvider _storeSize;
        private readonly ParityCheckProvider _parityCheck;
        private readonly ParitySenseProvider? _paritySense;
        // One bit per word of the fitted DRAM: the word has been written since power-on, and the
        // PC it was last written with (see the remarks).
        private readonly ulong[]? _parityWritten;
        private readonly ulong[]? _parityOdd;

        /// <summary>
        /// The window of one bank: 32 MB (8.2.1).
        /// </summary>
        public const uint BankWindow = 0x0200_0000u;

        /// <summary>
        /// The store size of a debugger's write: the byte changes, and nothing else. No store was
        /// made, so the data lines and the word's parity stay as they are, and nothing is checked.
        /// </summary>
        public const int DebuggerWrite = 0;

        /// <summary>
        /// Gives the size in bytes of the store being made: 1, 2, 4 or 8, or
        /// <see cref="DebuggerWrite"/>.
        /// </summary>
        /// <returns>
        /// The store size in bytes.
        /// </returns>
        public delegate int StoreSizeProvider();

        /// <summary>
        /// Tells whether PE (PCR bit 18, parity checking) is set.
        /// </summary>
        /// <returns>
        /// True when parity is checked on data read from memory.
        /// </returns>
        public delegate bool ParityCheckProvider();

        /// <summary>
        /// Tells which parity PC (PCR bit 17) selects.
        /// </summary>
        /// <returns>
        /// True for odd parity (Table 21).
        /// </returns>
        public delegate bool ParitySenseProvider();

        /// <summary>
        /// Creates one bank.
        /// </summary>
        /// <param name="name">
        /// The name shown on the bus map.
        /// </param>
        /// <param name="bankNumber">
        /// The bank, 0 to 7; it starts at <paramref name="bankNumber"/> times 0x02000000.
        /// </param>
        /// <param name="memory">
        /// The DRAM fitted: 8, 16 or 32 MB. Null for an empty bank.
        /// </param>
        /// <param name="dataBus">
        /// The 64-bit memory data bus every bank shares.
        /// </param>
        /// <param name="storeSize">
        /// The size of the store being made, asked on every write.
        /// </param>
        /// <param name="parityCheck">
        /// Whether PE is set, asked on a read of an empty bank.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The bank number is not 0 to 7, or the memory is not 8, 16 or 32 MB.
        /// </exception>
        public MicroSparc2DramBank(string name, int bankNumber, byte[]? memory, MicroSparcMemoryDataBus dataBus,
                                   StoreSizeProvider storeSize, ParityCheckProvider parityCheck)
            : this(name, bankNumber, memory, dataBus, storeSize, parityCheck, null)
        {
        }

        /// <summary>
        /// Creates one bank whose words carry parity.
        /// </summary>
        /// <param name="name">
        /// The name shown on the bus map.
        /// </param>
        /// <param name="bankNumber">
        /// The bank, 0 to 7; it starts at <paramref name="bankNumber"/> times 0x02000000.
        /// </param>
        /// <param name="memory">
        /// The DRAM fitted: 8, 16 or 32 MB. Null for an empty bank.
        /// </param>
        /// <param name="dataBus">
        /// The 64-bit memory data bus every bank shares.
        /// </param>
        /// <param name="storeSize">
        /// The size of the store being made, asked on every write.
        /// </param>
        /// <param name="parityCheck">
        /// Whether PE is set, asked on every read and on every byte or halfword store.
        /// </param>
        /// <param name="paritySense">
        /// The parity PC selects, asked on every write. Null when the machine does not give it: a
        /// read of a fitted bank with PE set then throws.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The bank number is not 0 to 7, or the memory is not 8, 16 or 32 MB.
        /// </exception>
        public MicroSparc2DramBank(string name, int bankNumber, byte[]? memory, MicroSparcMemoryDataBus dataBus,
                                   StoreSizeProvider storeSize, ParityCheckProvider parityCheck,
                                   ParitySenseProvider? paritySense)
        {
            if (bankNumber < 0 || bankNumber > 7)
            {
                throw new ArgumentException($"microSPARC-II DRAM bank {bankNumber}: there are 8 banks, 0 to 7 (8.2.1).", nameof(bankNumber));
            }
            if (memory != null && memory.Length != 8 << 20 && memory.Length != 16 << 20 && memory.Length != 32 << 20)
            {
                throw new ArgumentException(
                    $"microSPARC-II DRAM bank {bankNumber}: {memory.Length} bytes; a bank holds 8, 16 or 32 MB (page 140).", nameof(memory));
            }
            Name = name;
            _baseAddress = (uint)bankNumber * BankWindow;
            _memory = memory;
            _memoryMask = memory == null ? 0 : (uint)memory.Length - 1;
            _dataBus = dataBus;
            _storeSize = storeSize;
            _parityCheck = parityCheck;
            _paritySense = paritySense;
            if (memory != null && paritySense != null)
            {
                int words = memory.Length >> 2;
                _parityWritten = new ulong[words >> 6];
                _parityOdd = new ulong[words >> 6];
            }
        }

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + BankWindow - 1;

        /// <inheritdoc/>
        public uint Size => BankWindow;

        /// <summary>
        /// Memory-type tag.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// True when no DRAM is fitted.
        /// </summary>
        public bool IsEmpty => _memory == null;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _baseAddress < BankWindow;

        /// <summary>
        /// Nothing to reset: DRAM keeps its contents and the data lines are the shared
        /// <see cref="MicroSparcMemoryDataBus"/>, which the machine resets.
        /// </summary>
        public override void Reset() { }

        /// <summary>
        /// A read: the DRAM byte (mirrored through the bank window), or for an empty bank what the
        /// data lines last carried.
        /// </summary>
        /// <param name="address">
        /// The physical address read.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// An empty bank read with PE set, or a lane whose value is not known.
        /// </exception>
        public byte ReadByte(uint address)
        {
            if (_memory == null)
            {
                if (_parityCheck())
                {
                    throw new NotSupportedException(
                        $"{Name}: read from an empty DRAM bank at PA 0x{address:X8} with PE set; the manual says only that it \"may cause a parity error\" (8.2.2).");
                }
                return _dataBus.ReadHeld(address, Name);
            }
            uint word = (address - _baseAddress) & _memoryMask & ~3u;
            if (_parityCheck())
            {
                CheckParity(word, address, "read");
            }
            _dataBus.DriveWord(address, BinaryPrimitives.ReadUInt32BigEndian(_memory.AsSpan((int)word, 4)));
            _dataBus.ForgetOtherWord(address);
            return _memory[word + (address & 3u)];
        }

        /// <summary>
        /// A debugger read: the same byte, without driving the data lines.
        /// </summary>
        /// <param name="address">
        /// The physical address read.
        /// </param>
        /// <returns>
        /// The byte, or 0 for an empty-bank lane whose value is not known.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            if (_memory == null)
            {
                return _dataBus.TryReadHeld(address, out byte held) ? held : (byte)0;
            }
            return _memory[(address - _baseAddress) & _memoryMask];
        }

        /// <summary>
        /// A write: stores the byte (a fitted bank) and drives the data lines by the store size.
        /// </summary>
        /// <param name="address">
        /// The physical address written.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The store size is not 1, 2, 4 or 8.
        /// </exception>
        public void WriteByte(uint address, byte value)
        {
            int size = _storeSize();
            if (size == DebuggerWrite)
            {
                if (_memory != null) _memory[(address - _baseAddress) & _memoryMask] = value;
                return;
            }
            if (_memory != null)
            {
                uint offset = (address - _baseAddress) & _memoryMask;
                // The read half of a byte or halfword store checks the word (page 148).
                if ((size == 1 || size == 2) && _parityCheck())
                {
                    CheckParity(offset & ~3u, address, $"{size}-byte store's read-modify-write");
                }
                _memory[offset] = value;
                RecordParity(offset);
            }
            switch (size)
            {
                case 4:
                    // The word is on both halves of the bus (page 38, page 128, Figure 8.1).
                    _dataBus.DriveOnBothWords(address, value);
                    return;
                case 8:
                    _dataBus.Drive(address, value);
                    return;
                case 1:
                case 2:
                    // Read-modify-write of the word (page 146): the rest of the word goes back as
                    // it was read, the other word of the bus is not stated. A fitted bank's read
                    // half comes from the DRAM; an empty bank's from the lines themselves.
                    if (_memory != null)
                    {
                        uint word = (address - _baseAddress) & _memoryMask & ~3u;
                        _dataBus.DriveWord(address, BinaryPrimitives.ReadUInt32BigEndian(_memory.AsSpan((int)word, 4)));
                    }
                    else
                    {
                        _dataBus.Drive(address, value);
                    }
                    _dataBus.ForgetOtherWord(address);
                    return;
                default:
                    throw new NotSupportedException($"{Name}: a {size}-byte store at PA 0x{address:X8}; stores are 1, 2, 4 or 8 bytes.");
            }
        }

        // The write generates the word's parity by PC (page 80): record that it has been written
        // and with which sense. Every byte of a word store passes here, so the last one leaves the
        // sense of the whole store.
        private void RecordParity(uint offset)
        {
            if (_parityWritten == null || _parityOdd == null || _paritySense == null)
            {
                return;
            }
            uint wordIndex = offset >> 2;
            int slot = (int)(wordIndex >> 6);
            ulong bit = 1UL << (int)(wordIndex & 63u);
            _parityWritten[slot] |= bit;
            if (_paritySense())
            {
                _parityOdd[slot] |= bit;
            }
            else
            {
                _parityOdd[slot] &= ~bit;
            }
        }

        // A checked access of the word at offset (PE set).
        private void CheckParity(uint offset, uint address, string what)
        {
            if (_parityWritten == null || _parityOdd == null || _paritySense == null)
            {
                throw new NotSupportedException(
                    $"{Name}: {what} at PA 0x{address:X8} with PE set, and the machine gives no parity sense (PC) for this bank.");
            }
            uint wordIndex = offset >> 2;
            int slot = (int)(wordIndex >> 6);
            ulong bit = 1UL << (int)(wordIndex & 63u);
            if ((_parityWritten[slot] & bit) == 0)
            {
                throw new NotSupportedException(
                    $"{Name}: {what} at PA 0x{address:X8} with PE set, of a word never written; what the parity bits hold at power-on is not given.");
            }
            bool writtenOdd = (_parityOdd[slot] & bit) != 0;
            if (writtenOdd != _paritySense())
            {
                throw new NotSupportedException(
                    $"{Name}: {what} at PA 0x{address:X8} with PE set finds a parity error (written with {(writtenOdd ? "odd" : "even")} parity, checked as {(writtenOdd ? "even" : "odd")}); " +
                    "the error report and its trap (MFSR PERR, Figure 5.22) are not built.");
            }
        }
    }
}
