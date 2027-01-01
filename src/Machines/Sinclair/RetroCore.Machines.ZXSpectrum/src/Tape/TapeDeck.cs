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
    /// A cassette player: it holds the blocks of a tape and gives, T-state by T-state, the level that the EAR input of
    /// the Spectrum gets.
    /// </summary>
    /// <remarks>
    /// <para><b>Levels</b></para>
    /// The rules are those of "TZX format", revision 1.20, section 2: the tape starts low, each pulse is played at the
    /// current level and the level changes after it.
    /// <para><b>Time</b></para>
    /// The deck has no clock of its own. The machine calls <see cref="Advance"/> with the T-states that have passed,
    /// so the tape runs only while the machine runs.
    /// <para><b>A tape that is still being sent</b></para>
    /// The bytes of a <c>.tap</c> file may come in pieces (<see cref="BeginStream"/>, <see cref="FeedStream"/>,
    /// <see cref="EndStream"/>). The deck then waits at the end of what it has, with the level low, until the next
    /// whole block is there.
    /// </remarks>
    public sealed class TapeDeck
    {
        // Blocks that may be passed in a row without any time going by, before the deck takes the tape for one that
        // goes round for ever (a jump back over blocks with no pulses) and stops.
        private const int MaxBlocksWithoutTime = 1_000_000;

        private readonly List<TapeBlock> _blocks = new List<TapeBlock>();
        private readonly List<byte> _streamBytes = new List<byte>();
        private TapeSignal _signal;
        private int _index;
        private int _remaining;
        private bool _needPulse = true;
        private bool _entered;
        private bool _playing;
        private bool _streamOpen;
        private TapeStopCause _cause;
        private int _loopStart = -1;
        private int _loopLeft;
        private int _callBlock = -1;
        private int _callNext;

        /// <summary>
        /// Answers whether the machine is a 48K, or a 128K that has locked itself into 48K mode.
        /// </summary>
        /// <returns>
        /// True for 48K mode.
        /// </returns>
        public delegate bool Tape48KModeHandler();

        /// <summary>
        /// Makes a deck with no tape in it.
        /// </summary>
        public TapeDeck()
        {
        }

        /// <summary>
        /// Makes a deck with a tape in it, at its start and not playing.
        /// </summary>
        /// <param name="blocks">
        /// The blocks of the tape.
        /// </param>
        public TapeDeck(TapeBlock[] blocks)
        {
            Load(blocks);
        }

        /// <summary>
        /// Gets a value indicating whether the tape is running.
        /// </summary>
        public bool IsPlaying => _playing;

        /// <summary>
        /// Gets why the deck is not playing, or <see cref="TapeStopCause.Playing"/>.
        /// </summary>
        public TapeStopCause StopCause => _cause;

        /// <summary>
        /// Gets the level on the tape now; true is high.
        /// </summary>
        public bool Level => _signal.Level;

        /// <summary>
        /// Gets the number of blocks on the tape.
        /// </summary>
        public int BlockCount => _blocks.Count;

        /// <summary>
        /// Gets the number of the block the deck is at, 0 for the first; equal to <see cref="BlockCount"/> at the end.
        /// </summary>
        public int Position => _index;

        /// <summary>
        /// Gets a value indicating whether the deck is at the end of the tape.
        /// </summary>
        public bool IsAtEnd => _index >= _blocks.Count && !_streamOpen;

        /// <summary>
        /// Gets a value indicating whether the deck waits for more bytes of a tape that is still being sent.
        /// </summary>
        public bool IsWaitingForStream => _streamOpen && _index >= _blocks.Count;

        /// <summary>
        /// Gets or sets what the deck asks when it comes to a block "stop the tape if in 48K mode": the block stops the
        /// deck only when the answer is true. With nothing set the deck takes the machine for a 48K.
        /// </summary>
        public Tape48KModeHandler? Is48KModeAsked { get; set; }

        /// <summary>
        /// Puts a tape in: the deck is at its start and not playing.
        /// </summary>
        /// <param name="blocks">
        /// The blocks of the tape. The deck plays these very objects, so they must not be in another deck.
        /// </param>
        public void Load(TapeBlock[] blocks)
        {
            ArgumentNullException.ThrowIfNull(blocks);
            _blocks.Clear();
            _blocks.AddRange(blocks);
            _streamBytes.Clear();
            _streamOpen = false;
            _playing = false;
            _cause = TapeStopCause.Stopped;
            ToStart();
        }

        /// <summary>
        /// Takes the tape out.
        /// </summary>
        public void Clear()
        {
            Load(Array.Empty<TapeBlock>());
        }

        /// <summary>
        /// Gives the text that says what a block is.
        /// </summary>
        /// <param name="index">
        /// The number of the block, 0 for the first.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public string DescribeBlock(int index) => _blocks[index].Description;

        /// <summary>
        /// Starts the tape where it stands.
        /// </summary>
        public void Play()
        {
            _playing = true;
            _cause = TapeStopCause.Playing;
        }

        /// <summary>
        /// Stops the tape where it stands.
        /// </summary>
        public void Stop()
        {
            _playing = false;
            _cause = TapeStopCause.Stopped;
        }

        /// <summary>
        /// Winds the tape back to its start. A playing deck goes on playing from there.
        /// </summary>
        public void Rewind()
        {
            ToStart();
            if (_playing) _cause = TapeStopCause.Playing;
        }

        /// <summary>
        /// Takes the tape out and makes the deck ready for the bytes of a <c>.tap</c> file that come in pieces.
        /// </summary>
        public void BeginStream()
        {
            Load(Array.Empty<TapeBlock>());
            _streamOpen = true;
        }

        /// <summary>
        /// Takes more bytes of a <c>.tap</c> file. Each block that is whole now is put at the end of the tape.
        /// </summary>
        /// <param name="bytes">
        /// The next bytes of the file.
        /// </param>
        public void FeedStream(ReadOnlySpan<byte> bytes)
        {
            if (!_streamOpen) BeginStreamKeepingTape();
            for (int i = 0; i < bytes.Length; i++) _streamBytes.Add(bytes[i]);

            // A .tap block is a length of two bytes and then that many bytes.
            while (_streamBytes.Count >= 2)
            {
                int length = _streamBytes[0] | (_streamBytes[1] << 8);
                if (_streamBytes.Count < 2 + length) break;
                byte[] data = new byte[length];
                _streamBytes.CopyTo(2, data, 0, length);
                _streamBytes.RemoveRange(0, 2 + length);
                _blocks.Add(TapeGroupBlock.RomBlock(data, TapeTiming.PauseMilliseconds));
            }
        }

        /// <summary>
        /// Says that no more bytes come. The deck then plays to the end of what it has; bytes of a block that never
        /// became whole are dropped.
        /// </summary>
        public void EndStream()
        {
            _streamOpen = false;
            _streamBytes.Clear();
        }

        /// <summary>
        /// Lets time pass on a playing tape.
        /// </summary>
        /// <param name="tStates">
        /// T-states that have passed since the last call.
        /// </param>
        public void Advance(int tStates)
        {
            if (!_playing) return;
            if (_needPulse && !FetchPulse()) return;

            _remaining -= tStates;
            while (_remaining <= 0)
            {
                // What the machine ran past the end of the pulse is taken off the next one, so no time is lost.
                int over = _remaining;
                if (!FetchPulse()) return;
                _remaining += over;
            }
        }

        private void BeginStreamKeepingTape()
        {
            _streamOpen = true;
            _streamBytes.Clear();
        }

        private void ToStart()
        {
            _index = 0;
            _entered = false;
            _needPulse = true;
            _remaining = 0;
            _loopStart = -1;
            _loopLeft = 0;
            _callBlock = -1;
            _callNext = 0;
            // "An emulator should put the 'current pulse level' to 'low' when starting to play a TZX file".
            _signal.Level = false;
            _signal.NextLevel = false;
        }

        // Finds the next pulse that takes time. False when there is none now: the tape ended, a block stopped it, or
        // the deck waits for more bytes.
        private bool FetchPulse()
        {
            _needPulse = true;
            int passed = 0;
            while (true)
            {
                if (_index < 0 || _index >= _blocks.Count)
                {
                    _index = _blocks.Count;
                    if (_streamOpen)
                    {
                        // Waiting for the next block of a tape that is still being sent: the deck stays on.
                        _remaining = 0;
                        return false;
                    }
                    _playing = false;
                    _cause = TapeStopCause.EndOfTape;
                    return false;
                }

                TapeBlock block = _blocks[_index];
                if (!_entered)
                {
                    if (++passed > MaxBlocksWithoutTime)
                    {
                        _playing = false;
                        _cause = TapeStopCause.EndOfTape;
                        _index = _blocks.Count;
                        return false;
                    }
                    if (block.Control != TapeControl.None)
                    {
                        if (!Steer(block)) return false;
                        continue;
                    }
                    block.Restart();
                    _entered = true;
                }

                if (block.NextPulse(ref _signal, out int duration))
                {
                    if (duration <= 0) continue;
                    _remaining = duration;
                    _needPulse = false;
                    return true;
                }
                GoTo(_index + 1);
            }
        }

        private void GoTo(int index)
        {
            _index = index;
            _entered = false;
        }

        // Does what a steering block asks. False when the block stops the tape.
        private bool Steer(TapeBlock block)
        {
            switch (block.Control)
            {
                case TapeControl.Stop:
                    return StopAtBlock();

                case TapeControl.StopIf48K:
                    if (Is48KModeAsked == null || Is48KModeAsked()) return StopAtBlock();
                    GoTo(_index + 1);
                    return true;

                case TapeControl.Jump:
                    // "Jump 0 = 'Loop Forever' - this should never happen" (TZX 1.20, ID 23). It is taken as a jump to
                    // the next block, so such a tape does not hang the deck.
                    GoTo(_index + (block.ControlValue == 0 ? 1 : block.ControlValue));
                    return true;

                case TapeControl.LoopStart:
                    _loopStart = _index + 1;
                    _loopLeft = block.ControlValue;
                    GoTo(_index + 1);
                    return true;

                case TapeControl.LoopEnd:
                    if (_loopStart >= 0 && --_loopLeft > 0)
                    {
                        GoTo(_loopStart);
                    }
                    else
                    {
                        _loopStart = -1;
                        GoTo(_index + 1);
                    }
                    return true;

                case TapeControl.Call:
                    {
                        int[]? targets = (block as TapeMarkBlock)?.Targets;
                        if (targets == null || targets.Length == 0)
                        {
                            GoTo(_index + 1);
                        }
                        else
                        {
                            _callBlock = _index;
                            _callNext = 1;
                            GoTo(_index + targets[0]);
                        }
                        return true;
                    }

                case TapeControl.Return:
                    {
                        // "The next block played will be the block after the last CALL block (or the next Call, if the
                        // Call block had multiple calls)" (TZX 1.20, ID 27).
                        int[]? targets = _callBlock >= 0 ? (_blocks[_callBlock] as TapeMarkBlock)?.Targets : null;
                        if (targets != null && _callNext < targets.Length)
                        {
                            GoTo(_callBlock + targets[_callNext++]);
                        }
                        else if (_callBlock >= 0)
                        {
                            GoTo(_callBlock + 1);
                            _callBlock = -1;
                        }
                        else
                        {
                            GoTo(_index + 1);
                        }
                        return true;
                    }

                default:
                    GoTo(_index + 1);
                    return true;
            }
        }

        private bool StopAtBlock()
        {
            GoTo(_index + 1);
            _playing = false;
            _cause = TapeStopCause.StopBlock;
            return false;
        }
    }
}
