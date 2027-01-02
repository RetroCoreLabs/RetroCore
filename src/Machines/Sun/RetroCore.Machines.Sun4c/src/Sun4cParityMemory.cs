//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun4c
{
    /// <summary>
    /// Main RAM seen through its parity bits: the path every CPU access to main RAM takes while
    /// a parity test is running or a byte holds inverse parity.
    /// </summary>
    /// <remarks>
    /// <para><b>What the hardware does</b></para>
    /// Each byte of main RAM has a parity bit (SPARCstation 1 Programmer's Model 4.2.1.5: lanes
    /// A-D per byte). While T is set in the parity register "inverse parity is generated", so a
    /// store writes a parity bit that does not match its data. While N is set a read checks the
    /// parity bits: a mismatch sets E (and M if E was set), the lane bit of each byte in error,
    /// and is a synchronous memory error: SER MEMERR, SEVAR the virtual address, and a data
    /// access exception (instruction access for a fetch). The SS2 OpenBoot 2.9 parity test
    /// (PROM 0xFFE88E18 on) checks exactly that: after a byte stored with T and read back with
    /// N it wants the trap (tt 9), PAR = E, N and the lane, SER = 0x08 and SEVAR = the byte VA.
    /// <para><b>What is kept</b></para>
    /// Good parity is what any store with T clear writes, so a parity bit is either right for
    /// its data or inverted; only the inverted ones are kept, one lane mask per word address.
    /// A store with T clear writes good parity again. In 33-bit SIMM mode (MER bit 0, SS2 and
    /// IPX) a word has one parity bit: a word stored with T marks the whole word, and a word read
    /// of it sets all four lanes (the PROM's "33-bit SIMM Parity Test" wants PAR = 0x9F).
    /// <para><b>When this path is used</b></para>
    /// <see cref="Sun4cMachine"/> keeps main RAM as fast memory and routes it through this device
    /// only while <see cref="NeedsRouting"/> is true, so a machine that never runs a parity test
    /// pays nothing.
    /// <para><b>What throws, because no source says what the hardware does</b></para>
    ///  - a sub-word store or read in 33-bit SIMM mode (the PROM only uses words there).
    ///  - a sub-word read of a word whose inverse-parity byte lies outside the bytes read
    ///    (whether the memory checks all four lanes on a byte read is not documented).
    ///  - a read, or a partial store, of a word whose parity was written in the other SIMM
    ///    mode (the PROM switches the mode back with such a word still in RAM, then rewrites the
    ///    whole word, which is well defined: a full store writes every parity bit).
    ///  - any access while MER bit 1 is set (its function is not known).
    ///  - a DVMA access, or a CPU access while the cache is on, while this path is in use.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // The parity control register: "T Parity Test. When set, inverse parity is generated." and "N Parity Check. Enables
    // parity checking." (SPARCstation 1 S4 Chip Set, 960-1043-03, January 1990, programmer's model, memory error registers).
    [Chip(0,
        Name = "Main memory parity",
        Description = "Main RAM with its parity bits: the path an access takes while a parity test runs or a byte holds inverse parity.")]
    public sealed class Sun4cParityMemory : IMemoryDevice
    {
        private readonly byte[] _data;
        private readonly uint _end;
        private readonly Sun4cParityRegister _parity;
        private readonly AccessBytesProvider _accessBytes;
        private readonly ParityErrorSink _onError;

        // Word address -> lane mask (bit i = byte at offset i) of bytes that hold inverse parity,
        // plus WrittenInSimm33 when the word's parity was written in 33-bit SIMM mode.
        private readonly Dictionary<uint, byte> _inverse = new Dictionary<uint, byte>();

        // Marks a kept word whose one parity bit was written in 33-bit SIMM mode.
        private const byte WrittenInSimm33 = 0x10;
        private const byte LaneBits = 0x0F;

        /// <summary>
        /// The size of a debugger's write into a word whose parity follows 33-bit SIMM mode: the byte changes, and the
        /// parity stays as it is. No store was made that could write it.
        /// </summary>
        public const int DebuggerWrite = 0;

        /// <summary>
        /// The size in bytes of the CPU access now in progress: 1, 2 or 4 (a doubleword is two
        /// word accesses), or <see cref="DebuggerWrite"/>.
        /// </summary>
        /// <returns>
        /// The access size; it throws when the access is not a CPU access it can size.
        /// </returns>
        public delegate int AccessBytesProvider();

        /// <summary>
        /// A parity error was found on the CPU access in progress; the machine latches SER and
        /// SEVAR and makes the CPU take the trap.
        /// </summary>
        public delegate void ParityErrorSink();

        /// <summary>
        /// Wraps the main RAM array.
        /// </summary>
        /// <param name="data">
        /// The main RAM bytes, the same array the fast path uses.
        /// </param>
        /// <param name="parity">
        /// The parity register: T, N, the SIMM mode, and where errors are recorded.
        /// </param>
        /// <param name="accessBytes">
        /// Sizes the CPU access in progress.
        /// </param>
        /// <param name="onError">
        /// Called once for each access that finds a parity error.
        /// </param>
        public Sun4cParityMemory(byte[] data, Sun4cParityRegister parity, AccessBytesProvider accessBytes, ParityErrorSink onError)
        {
            _data = data;
            _end = (uint)data.Length - 1;
            _parity = parity;
            _accessBytes = accessBytes;
            _onError = onError;
        }

        /// <summary>
        /// Name shown by the chip browser.
        /// </summary>
        public string Name => "Main RAM (parity path)";

        /// <summary>
        /// Chip type shown by the chip browser.
        /// </summary>
        public string ChipType => nameof(Sun4cParityMemory);

        /// <summary>
        /// Gate used by the bus: a disabled device is not matched.
        /// </summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// Main RAM starts at physical address 0.
        /// </summary>
        public uint StartAddress => 0;

        /// <summary>
        /// Last byte of main RAM.
        /// </summary>
        public uint EndAddress => _end;

        /// <summary>
        /// Size of main RAM in bytes.
        /// </summary>
        public uint Size => (uint)_data.Length;

        /// <summary>
        /// Memory type code; 0, as no Sun-4c code classifies memory by it.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Number of words that hold at least one byte with inverse parity.
        /// </summary>
        public int InverseParityWords => _inverse.Count;

        /// <summary>
        /// <c>true</c> while main RAM must go through this device: T is set, a byte holds
        /// inverse parity, or MER bit 1 is set.
        /// </summary>
        public bool NeedsRouting =>
            (_parity.Register & Sun4cParityRegister.PAR_TEST) != 0
            || _inverse.Count != 0
            || (_parity.MemoryErrorRegister & Sun4cParityRegister.MER_BIT1) != 0;

        /// <summary>
        /// Lane mask of the bytes that hold inverse parity in the word at <paramref name="wordAddress"/>.
        /// </summary>
        /// <param name="wordAddress">
        /// Physical address of the word (bits 1:0 ignored).
        /// </param>
        /// <returns>
        /// Bit i set when the byte at offset i holds inverse parity.
        /// </returns>
        public byte InverseLanes(uint wordAddress)
        {
            return (byte)(Entry(wordAddress) & LaneBits);
        }

        /// <summary>
        /// Forgets every kept inverse-parity byte.
        /// </summary>
        /// <remarks>
        /// NOT FROM A SOURCE: a word never written since power-on is treated as good parity. DRAM
        /// powers up undefined, so a real read of such a word with N set may report an error. The
        /// SS2 PROM tests seen so far write each word before reading it with N set, so they never
        /// meet this; a guest that does would see no error where the hardware might (BUGS.md).
        /// </remarks>
        public void Reset()
        {
            _inverse.Clear();
        }

        /// <summary>
        /// True when <paramref name="address"/> is inside main RAM.
        /// </summary>
        /// <param name="address">
        /// Physical address.
        /// </param>
        /// <returns>
        /// True inside main RAM.
        /// </returns>
        public bool IsMappedAddress(uint address)
        {
            return address <= _end;
        }

        /// <summary>
        /// A CPU read of one byte; at the first byte of an access with N set, the parity of the
        /// bytes the access reads is checked.
        /// </summary>
        /// <param name="address">
        /// Physical address inside main RAM.
        /// </param>
        /// <returns>
        /// The RAM byte. A parity error does not change the data returned.
        /// </returns>
        public byte ReadByte(uint address)
        {
            ThrowIfBit1();
            if ((_parity.Register & Sun4cParityRegister.PAR_CHECK) != 0 && _inverse.Count != 0)
            {
                CheckRead(address);
            }
            return _data[address];
        }

        /// <summary>
        /// The byte at <paramref name="address"/>, for a debugger; parity is not checked.
        /// </summary>
        /// <param name="address">
        /// Physical address inside main RAM.
        /// </param>
        /// <returns>
        /// The RAM byte.
        /// </returns>
        public byte PeekByte(uint address)
        {
            return _data[address];
        }

        /// <summary>
        /// A CPU store of one byte: the data, and a parity bit that is inverse while T is set.
        /// </summary>
        /// <param name="address">
        /// Physical address inside main RAM.
        /// </param>
        /// <param name="value">
        /// The byte stored.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            ThrowIfBit1();
            _data[address] = value;
            bool inverse = (_parity.Register & Sun4cParityRegister.PAR_TEST) != 0;
            if (!inverse && _inverse.Count == 0) return;

            uint word = address & ~3u;
            byte entry = Entry(word);
            bool simm33 = Simm33;
            if (simm33 || (entry & WrittenInSimm33) != 0)
            {
                int size = _accessBytes();
                if (size == DebuggerWrite) return;
                if (size != 4)
                {
                    throw new NotSupportedException(
                        $"Sun-4c parity: a {size}-byte store at 0x{address:X8} "
                        + (simm33 ? "in 33-bit SIMM mode" : "to a word whose parity was written in 33-bit SIMM mode")
                        + "; how a partial store writes that parity is not documented.");
                }
                // A full word store writes every parity bit of the word. Do it once, at the
                // first byte; in 36-bit mode the per-byte lanes below then apply to a clean word.
                if ((address & 3u) == 0)
                {
                    entry = simm33 && inverse ? (byte)(WrittenInSimm33 | LaneBits) : (byte)0;
                    SetEntry(word, entry);
                }
                if (simm33) return;
            }

            byte lane = (byte)(1 << (int)(address & 3u));
            SetEntry(word, inverse ? (byte)(entry | lane) : (byte)(entry & ~lane));
        }

        /// <summary>
        /// <c>true</c> while MER bit 0 selects 33-bit SIMM mode.
        /// </summary>
        private bool Simm33 => (_parity.MemoryErrorRegister & Sun4cParityRegister.MER_SIMM33) != 0;

        /// <summary>
        /// Checks the parity of the access that starts at <paramref name="address"/>.
        /// </summary>
        /// <param name="address">
        /// Physical address of the byte being read.
        /// </param>
        private void CheckRead(uint address)
        {
            int size = _accessBytes();
            uint start = address & ~(uint)(size - 1);

            // The bus hands an access over as byte reads in address order; check once, at the first.
            if (address != start) return;

            byte entry = Entry(address);
            byte lanes = (byte)(entry & LaneBits);
            if (lanes == 0) return;

            bool simm33 = Simm33;
            if (simm33 != ((entry & WrittenInSimm33) != 0))
            {
                throw new NotSupportedException(
                    $"Sun-4c parity: a read at 0x{address:X8} in "
                    + (simm33 ? "33-bit" : "36-bit") + " SIMM mode of a word whose inverse parity was written in the other "
                    + "mode; what the other mode reads from those parity bits is not documented.");
            }

            byte accessLanes = (byte)(((1 << size) - 1) << (int)(start & 3u));
            if (simm33)
            {
                if (size != 4)
                {
                    throw new NotSupportedException(
                        $"Sun-4c parity: a {size}-byte read at 0x{address:X8} of a word with inverse parity in 33-bit "
                        + "SIMM mode; what a partial read of the word checks is not documented.");
                }
                _parity.RecordParityError(0x0F);
                _onError();
                return;
            }

            if ((lanes & ~accessLanes) != 0)
            {
                throw new NotSupportedException(
                    $"Sun-4c parity: a {size}-byte read at 0x{address:X8}, and a byte of the same word outside it "
                    + $"holds inverse parity (lanes 0x{lanes:X}); whether the memory checks that byte too is not documented.");
            }
            _parity.RecordParityError(lanes);
            _onError();
        }

        private byte Entry(uint address)
        {
            return _inverse.TryGetValue(address & ~3u, out byte entry) ? entry : (byte)0;
        }

        private void SetEntry(uint word, byte entry)
        {
            if ((entry & LaneBits) == 0)
            {
                _inverse.Remove(word);
            }
            else
            {
                _inverse[word] = entry;
            }
        }

        private void ThrowIfBit1()
        {
            if ((_parity.MemoryErrorRegister & Sun4cParityRegister.MER_BIT1) != 0)
            {
                throw new NotSupportedException(
                    "Sun-4c MER bit 1 is set during a main RAM access; what the bit does is not known.");
            }
        }
    }
}
