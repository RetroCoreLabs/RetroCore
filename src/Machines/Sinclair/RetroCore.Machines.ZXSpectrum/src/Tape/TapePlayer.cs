//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Pulse-level ZX Spectrum tape CODEC. Turns standard-speed tape blocks
    /// (flag + data + parity) into the EAR-pin square wave the ROM loader
    /// (<c>LD-BYTES</c> at $0556) times — pilot tone, sync, and data bits.
    /// </summary>
    /// <remarks>
    /// <para>The codec sits OUTSIDE the tape character device: it consumes <c>.tap</c>
    /// BYTES and emits EAR pulses. Bytes arrive either up front (the
    /// <see cref="TapePlayer(byte[][])"/> constructor) or streamed in via
    /// <see cref="Feed(ReadOnlySpan{byte})"/> from a character device the host has
    /// attached a transport to (a file, TCP, …). Complete <c>.tap</c> blocks are parsed
    /// out of the byte stream incrementally; if the next block hasn't arrived yet the
    /// codec holds the line (a <see cref="Phase.WaitData"/> idle) until it does.</para>
    /// <para>The level is generated lazily by a small state machine (no multi-megabyte
    /// pulse array): <see cref="Tick(int)"/> counts down the current pulse and asks
    /// for the next one when it expires. Standard 48K timings:</para>
    /// <code>
    ///   pilot pulse   2168 T   (8063 pulses for a header, 3223 for data)
    ///   sync pulses   667 + 735 T
    ///   bit 0         two 855 T pulses
    ///   bit 1         two 1710 T pulses
    ///   block pause   ~1 s (3 500 000 T) at the low level
    /// </code>
    /// </remarks>
    public sealed class TapePlayer
    {
        // Standard ROM-loader pulse lengths, in T-states.
        private const int PilotPulse = 2168;
        private const int SyncFirst = 667;
        private const int SyncSecond = 735;
        private const int ZeroPulse = 855;
        private const int OnePulse = 1710;
        private const int HeaderPilotPulses = 8063;
        private const int DataPilotPulses = 3223;
        private const int PauseTStates = 3_500_000;   // ~1 second at 3.5 MHz
        private const int WaitPollTStates = 3500;     // ~1 ms: re-check for a streamed block while idle

        // Pilot -> SyncA -> SyncB -> DataPulse (all bits) -> Pause (terminating edge
        // + silence) -> BlockGap (advance to the next block) -> Done.
        // WaitData = streamed source hasn't delivered the next block yet (hold the line).
        private enum Phase { Pilot, SyncA, SyncB, DataPulse, Pause, BlockGap, WaitData, Done }

        // Parsed, ready-to-play blocks. A List (not byte[][]) because a streamed source
        // grows it incrementally as more of the .tap arrives.
        private readonly List<byte[]> _blocks = new List<byte[]>();

        // Raw .tap byte accumulator for the streaming source + how far it's been parsed.
        private readonly List<byte> _raw = new List<byte>();
        private int _rawParsed;

        // True once no more bytes will arrive (the whole .tap is in). The byte[][] ctor
        // sets it immediately; a streamed source sets it via MarkSourceComplete().
        private bool _sourceComplete;

        private int _blockIndex;
        private Phase _phase;
        private int _pilotPulsesLeft;
        private int _byteIndex;        // index into the current block
        private int _bitMask;          // current bit being shifted out (0x80..0x01)
        private bool _secondHalf;      // each data bit is two pulses
        private int _pulseRemaining;   // T-states left in the current pulse
        private bool _earLevel;        // current EAR-pin level
        private bool _playing;

        /// <summary>Build a player over a complete set of standard-speed blocks (each = flag byte + data + parity byte). The source is immediately complete — no streaming.</summary>
        /// <param name="blocks">Tape blocks in order. Must not be null; individual blocks must be non-empty.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="blocks"/> is null.</exception>
        public TapePlayer(byte[][] blocks)
        {
            if (blocks == null) throw new ArgumentNullException(nameof(blocks));
            for (int i = 0; i < blocks.Length; i++) _blocks.Add(blocks[i]);
            _sourceComplete = true;
            Rewind();
        }

        /// <summary>
        /// Build an EMPTY streaming player. Raw <c>.tap</c> bytes are pushed in over time
        /// via <see cref="Feed(ReadOnlySpan{byte})"/> (from a character device); call
        /// <see cref="MarkSourceComplete"/> once the whole tape has been fed so the codec
        /// can finish instead of idling at the end.
        /// </summary>
        public TapePlayer()
        {
            _sourceComplete = false;
            Rewind();
        }

        /// <summary>The current EAR-pin level (bit 6 of port $FE as the loader sees it).</summary>
        public bool EarLevel => _earLevel;

        /// <summary>True while the tape is playing and has pulses left to deliver.</summary>
        public bool IsPlaying => _playing && _phase != Phase.Done;

        /// <summary>Number of complete blocks parsed so far.</summary>
        public int BlockCount => _blocks.Count;

        /// <summary>
        /// Push raw <c>.tap</c> bytes from the tape character device into the codec.
        /// Complete blocks are parsed out immediately; a partial trailing block waits for
        /// more bytes. Safe to call repeatedly as bytes stream in.
        /// </summary>
        /// <param name="data">Raw <c>.tap</c> bytes (length-prefixed blocks) in order.</param>
        public void Feed(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) _raw.Add(data[i]);
            ParseAvailableBlocks();
        }

        /// <summary>Signal that the whole tape has been fed — lets the codec finish (go idle->Done) at the end instead of waiting forever for more blocks.</summary>
        public void MarkSourceComplete() => _sourceComplete = true;

        /// <summary>Start (or resume) playback from the current position.</summary>
        public void Play() => _playing = true;

        /// <summary>Pause playback; the EAR level holds.</summary>
        public void Stop() => _playing = false;

        /// <summary>Rewind to the very start of the tape and pause.</summary>
        public void Rewind()
        {
            _blockIndex = 0;
            _earLevel = false;
            _playing = false;
            BeginBlock();
        }

        /// <summary>
        /// Advance the tape by <paramref name="tStates"/> CPU cycles. Call once per
        /// emulated instruction with that instruction's cycle count; the EAR level
        /// then reflects the tape position. Does nothing while stopped or finished.
        /// </summary>
        /// <param name="tStates">CPU T-states elapsed since the previous call.</param>
        public void Tick(int tStates)
        {
            if (!_playing || _phase == Phase.Done) return;

            _pulseRemaining -= tStates;
            // A single Tick can span several short pulses (e.g. a long instruction
            // over data bits), so loop until the budget is spent.
            while (_pulseRemaining <= 0 && _phase != Phase.Done)
            {
                int carry = _pulseRemaining;   // negative overshoot rolls into the next pulse
                int next = NextPulse();
                if (_phase == Phase.Done) { _pulseRemaining = 0; break; }
                _pulseRemaining = next + carry;
            }
        }

        // Parse complete .tap blocks out of the raw byte accumulator (resumable across
        // Feed() calls via _rawParsed). Layout: [lenLow][lenHigh][len bytes], repeated.
        // Mirrors TapImage.Parse's framing but incrementally — a partial trailing block
        // (or a zero length, treated as end) just waits / stops without consuming.
        private void ParseAvailableBlocks()
        {
            while (_rawParsed + 2 <= _raw.Count)
            {
                int len = _raw[_rawParsed] | (_raw[_rawParsed + 1] << 8);
                if (len == 0 || _rawParsed + 2 + len > _raw.Count) break;   // end / not fully arrived
                byte[] block = new byte[len];
                for (int i = 0; i < len; i++) block[i] = _raw[_rawParsed + 2 + i];
                _blocks.Add(block);
                _rawParsed += 2 + len;
            }
        }

        // Begin emitting the block at _blockIndex (or wait / finish the tape).
        private void BeginBlock()
        {
            if (_blockIndex >= _blocks.Count)
            {
                // Out of parsed blocks. If the whole tape is in, finish; otherwise hold the
                // line and wait for the streaming source to deliver the next block.
                if (_sourceComplete)
                {
                    _phase = Phase.Done;
                    _pulseRemaining = 0;
                }
                else
                {
                    _phase = Phase.WaitData;
                    _pulseRemaining = WaitPollTStates;   // re-check after a short idle; level holds
                }
                return;
            }

            byte flag = _blocks[_blockIndex].Length > 0 ? _blocks[_blockIndex][0] : (byte)0;
            _pilotPulsesLeft = flag < 0x80 ? HeaderPilotPulses : DataPilotPulses;
            _byteIndex = 0;
            _bitMask = 0x80;
            _secondHalf = false;
            _phase = Phase.Pilot;
            // Prime the first pulse: the pilot tone starts on a flipped edge.
            _earLevel = !_earLevel;
            _pulseRemaining = PilotPulse;
            _pilotPulsesLeft--;
        }

        // Produce the next pulse: flip the level, return its duration in T-states,
        // and advance the phase state machine. Returns 0 once the tape is done.
        private int NextPulse()
        {
            switch (_phase)
            {
                case Phase.Pilot:
                    if (_pilotPulsesLeft > 0)
                    {
                        _pilotPulsesLeft--;
                        _earLevel = !_earLevel;
                        return PilotPulse;
                    }
                    _phase = Phase.SyncA;
                    _earLevel = !_earLevel;
                    return SyncFirst;

                case Phase.SyncA:
                    _phase = Phase.SyncB;
                    _earLevel = !_earLevel;
                    return SyncSecond;

                case Phase.SyncB:
                    _phase = Phase.DataPulse;
                    return DataPulseLength();

                case Phase.DataPulse:
                    return DataPulseLength();

                case Phase.Pause:
                    // The last data bit's second pulse has just finished (held its full
                    // 855/1710 T length). Emit ONE trailing edge now: this is the edge
                    // that terminates the ROM loader's final LD-EDGE-2 — every earlier
                    // bit got this terminator "for free" from the NEXT bit's leading
                    // edge, but the block's last bit has no following bit, so we must
                    // produce it explicitly or the loader times out reading the parity
                    // byte. The level then holds for the silent inter-block gap.
                    _phase = Phase.BlockGap;
                    _earLevel = !_earLevel;
                    return PauseTStates;

                case Phase.BlockGap:
                    // After the silent gap, move to the next block.
                    _blockIndex++;
                    BeginBlock();
                    return _phase == Phase.Done ? 0 : _pulseRemaining;

                case Phase.WaitData:
                    // A streaming source hasn't delivered the next block yet. Start it once
                    // it arrives, finish when the whole tape is in, else keep holding the line.
                    if (_blockIndex < _blocks.Count)
                    {
                        BeginBlock();
                        return _phase == Phase.Done ? 0 : _pulseRemaining;
                    }
                    if (_sourceComplete)
                    {
                        _phase = Phase.Done;
                        return 0;
                    }
                    return WaitPollTStates;   // still waiting — hold the level, poll again

                default:
                    return 0;
            }
        }

        // Emit one half of the current data bit, then advance the bit/byte cursor.
        // The two halves of a bit are equal-length pulses (855 or 1710 T-states).
        private int DataPulseLength()
        {
            byte[] block = _blocks[_blockIndex];
            bool bitSet = (block[_byteIndex] & _bitMask) != 0;
            int len = bitSet ? OnePulse : ZeroPulse;
            _earLevel = !_earLevel;

            if (_secondHalf)
            {
                _secondHalf = false;
                _bitMask >>= 1;
                if (_bitMask == 0)
                {
                    _bitMask = 0x80;
                    _byteIndex++;
                    if (_byteIndex >= block.Length)
                    {
                        // End of block. The flip above started the parity byte's last
                        // half-pulse; hold it for its FULL normal length (855/1710 T),
                        // exactly like any other pulse — do NOT collapse it into the
                        // pause. The Phase.Pause step then emits the trailing edge that
                        // ends this pulse and terminates the loader's final LD-EDGE-2.
                        //
                        // Returning PauseTStates here (the old bug) made the last pulse
                        // 3.5M T long, so the loader's last edge never arrived in time:
                        // it read every byte perfectly then timed out on the parity byte
                        // and failed the checksum. See Phase.Pause in NextPulse().
                        _phase = Phase.Pause;
                        return len;
                    }
                }
            }
            else
            {
                _secondHalf = true;
            }
            return len;
        }
    }
}
