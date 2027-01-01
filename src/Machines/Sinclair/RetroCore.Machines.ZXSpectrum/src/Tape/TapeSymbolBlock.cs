//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// A row of symbols taken from a table: the pilot part or the data part of a generalized data block.
    /// </summary>
    /// <remarks>
    /// "TZX format", revision 1.20, ID 19 "Generalized Data Block". The pilot part names each symbol with a number of
    /// repeats (PRLE); the data part is a stream of symbol numbers, each "a string of NB bits of the block data, where
    /// NB = ceiling(Log2(ASD))", the highest bit first.
    /// </remarks>
    public sealed class TapeSymbolBlock : TapeBlock
    {
        private readonly TapeSymbol[] _table;
        private readonly int[]? _runSymbols;
        private readonly int[]? _runCounts;
        private readonly byte[]? _stream;
        private readonly long _symbolCount;
        private readonly int _bitsPerSymbol;
        private long _at;
        private int _doneInRun;
        private int _pulse;
        private TapeSymbol? _current;

        private TapeSymbolBlock(TapeSymbol[] table, int[]? runSymbols, int[]? runCounts, byte[]? stream, long symbolCount, int bitsPerSymbol, string description)
            : base(description)
        {
            _table = table;
            _runSymbols = runSymbols;
            _runCounts = runCounts;
            _stream = stream;
            _symbolCount = symbolCount;
            _bitsPerSymbol = bitsPerSymbol;
        }

        /// <summary>
        /// Makes the pilot and sync part: symbols with a number of repeats each.
        /// </summary>
        /// <param name="table">
        /// The symbols.
        /// </param>
        /// <param name="symbols">
        /// For each run, the number of its symbol in <paramref name="table"/>.
        /// </param>
        /// <param name="counts">
        /// For each run, how many times the symbol is played.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The two arrays have different lengths, or a symbol number is not in the table.
        /// </exception>
        public static TapeSymbolBlock Runs(TapeSymbol[] table, int[] symbols, int[] counts, string description)
        {
            ArgumentNullException.ThrowIfNull(table);
            ArgumentNullException.ThrowIfNull(symbols);
            ArgumentNullException.ThrowIfNull(counts);
            if (symbols.Length != counts.Length)
            {
                throw new ArgumentException("There must be one count for each symbol.", nameof(counts));
            }
            for (int i = 0; i < symbols.Length; i++)
            {
                if ((uint)symbols[i] >= (uint)table.Length)
                {
                    throw new ArgumentException("Symbol " + symbols[i] + " is not in the table of " + table.Length + " symbols.", nameof(symbols));
                }
            }
            return new TapeSymbolBlock(table, symbols, counts, null, symbols.Length, 0, description);
        }

        /// <summary>
        /// Makes the data part: a stream of symbol numbers.
        /// </summary>
        /// <param name="table">
        /// The symbols.
        /// </param>
        /// <param name="stream">
        /// The symbol numbers, packed with the highest bit first.
        /// </param>
        /// <param name="symbolCount">
        /// How many symbols the stream holds.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The stream is too short for that many symbols.
        /// </exception>
        public static TapeSymbolBlock Stream(TapeSymbol[] table, byte[] stream, long symbolCount, string description)
        {
            ArgumentNullException.ThrowIfNull(table);
            ArgumentNullException.ThrowIfNull(stream);
            int bits = BitsPerSymbol(table.Length);
            if (((symbolCount * bits) + 7) / 8 > stream.Length)
            {
                throw new ArgumentException("The stream is too short for " + symbolCount + " symbols of " + bits + " bits.", nameof(stream));
            }
            return new TapeSymbolBlock(table, null, null, stream, symbolCount, bits, description);
        }

        /// <summary>
        /// Gives the number of bits that one symbol takes in a data stream: the smallest number of bits that can count
        /// all symbols of the table.
        /// </summary>
        /// <param name="tableSize">
        /// Number of symbols in the table, 1 to 256.
        /// </param>
        /// <returns>
        /// 0 for a table of one symbol, up to 8 for a table of 256.
        /// </returns>
        public static int BitsPerSymbol(int tableSize)
        {
            int bits = 0;
            while ((1 << bits) < tableSize) bits++;
            return bits;
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _at = 0;
            _doneInRun = 0;
            _pulse = 0;
            _current = null;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            while (true)
            {
                if (_current != null && _pulse < _current.Pulses.Length)
                {
                    if (_pulse == 0)
                    {
                        switch (_current.Polarity)
                        {
                            case TapeSymbol.NoEdgeAtStart:
                                signal.NextLevel = signal.Level;
                                break;
                            case TapeSymbol.StartLow:
                                signal.NextLevel = false;
                                break;
                            case TapeSymbol.StartHigh:
                                signal.NextLevel = true;
                                break;
                        }
                    }
                    duration = _current.Pulses[_pulse++];
                    signal.Level = signal.NextLevel;
                    signal.NextLevel = !signal.Level;
                    return true;
                }

                if (_current != null)
                {
                    _current = null;
                    if (_runCounts != null)
                    {
                        _doneInRun++;
                    }
                    else
                    {
                        _at++;
                    }
                }

                if (_runCounts != null)
                {
                    while (_at < _symbolCount && _doneInRun >= _runCounts[_at])
                    {
                        _at++;
                        _doneInRun = 0;
                    }
                }
                if (_at >= _symbolCount)
                {
                    duration = 0;
                    return false;
                }

                _current = _table[_runSymbols != null ? _runSymbols[_at] : StreamSymbol(_at)];
                _pulse = 0;
            }
        }

        private int StreamSymbol(long index)
        {
            long bit = index * _bitsPerSymbol;
            int value = 0;
            for (int i = 0; i < _bitsPerSymbol; i++, bit++)
            {
                value = (value << 1) | ((_stream![bit >> 3] >> (7 - (int)(bit & 7))) & 1);
            }
            // A number past the end of the table can only come from a damaged file; it is played as the last symbol.
            return value < _table.Length ? value : _table.Length - 1;
        }
    }
}
