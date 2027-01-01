//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Storage;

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
    /// <para><b>The tape counter</b></para>
    /// The counter that the storage window shows (<see cref="ITapeDeck"/>) counts in bytes of the tape file, because
    /// that is what the shared interface counts in. A Spectrum tape is a row of pulses, not of bytes, so this is what the numbers mean here:
    ///  - <see cref="FileLength"/>: the place in the file where the last block ends. For a whole file that is its size.
    ///  - <see cref="FilePosition"/>: the place in the file of the block the deck is at, plus the share of that block
    ///    that has played, counted by time. In a <c>.tap</c> file a block is its two length bytes and its bytes; in a
    ///    <c>.tzx</c> file its ID byte and all that belongs to it; in a <c>.pzx</c> file its tag, its size and its
    ///    body; a <c>.csw</c> file is one block from its first byte to its last.
    ///  - <see cref="MoveTo"/>: the tape goes to the START of the block that holds the place, because a block with a
    ///    pilot tone loads only from its start. Only in a recording (a <c>.csw</c> file, or a recording block that
    ///    stands alone) it goes to the pulse at that share of the block's time.
    ///  - <see cref="BitsPerSecond"/>: the bits of the whole file divided by the time the whole tape plays, so the
    ///    time shown for the end of the tape is right. In between it is not: a pilot tone and a pause take seconds
    ///    and no bytes. Measured for a <c>.tap</c> with a header and a block of 6912 bytes: 1119 bits per second;
    ///    end of the tape 49.62 seconds real and 49.59 shown; start of the second block 6.08 seconds real and
    ///    0.15 shown (test
    ///    <c>TapeCounter_StandardTap_TimeIsRightAtTheEndAndSixSecondsOffAfterTheHeader</c>).
    /// Blocks that are played more than once (a loop, a call) are counted once, so for such a tape the time is too
    /// short. What <c>SAVE</c> records does not go onto this tape at the counter: it goes to a new file.
    /// </remarks>
    public sealed class TapeDeck : ITapeDeck
    {
        // Blocks that may be passed in a row without any time going by, before the deck takes the tape for one that
        // goes round for ever (a jump back over blocks with no pulses) and stops.
        private const int MaxBlocksWithoutTime = 1_000_000;

        // Average T-states of one bit at the ROM's speed: two pulses of 855 for a 0, two of 1710 for a 1.
        private const int TStatesPerAverageBit = TapeTiming.ZeroBitPulse + TapeTiming.OneBitPulse;

        private readonly List<TapeBlock> _blocks = new List<TapeBlock>();
        private readonly List<long> _blockTimes = new List<long>();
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

        // The tape counter. The place of the block the deck is at is kept in these plain numbers, so the window can
        // read the counter from its own thread while the machine plays: it never looks into the list of blocks.
        private long _fileLength;
        private long _totalTime;
        private long _streamOffset;
        private long _placeOffset;
        private long _placeLength;
        private long _placeTime;
        private long _blockPlayed;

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
        /// Gets the length of the tape in bytes of its file: where the last block ends.
        /// </summary>
        public long FileLength => _fileLength;

        /// <summary>
        /// Gets the time the whole tape plays, in T-states, each block counted once.
        /// </summary>
        public long PlayingTime => _totalTime;

        /// <summary>
        /// Gets the place of the tape in bytes of its file: the start of the block the deck is at, plus the share of
        /// the block that has played, counted by time.
        /// </summary>
        public long FilePosition
        {
            get
            {
                long time = _placeTime;
                long length = _placeLength;
                if (time <= 0 || length <= 0) return _placeOffset;
                long played = _blockPlayed - Math.Max(_remaining, 0);
                if (played <= 0) return _placeOffset;
                if (played >= time) return _placeOffset + length;
                return _placeOffset + (long)((double)length * played / time);
            }
        }

        /// <summary>
        /// Gets or sets the T-states in one second of the machine that plays the tape. It turns the playing time into
        /// seconds for <see cref="BitsPerSecond"/>.
        /// </summary>
        public int TStatesPerSecond { get; set; } = TapeTiming.TStatesPerSecond;

        /// <summary>
        /// Gets the bits of the tape file that pass in one second, over the whole tape with its pilot tones and pauses.
        /// With this number the time shown for the end of the tape is right. Without a tape it is the speed of the
        /// ROM's own blocks, 1364 at 3.5 MHz.
        /// </summary>
        public int BitsPerSecond
        {
            get
            {
                long time = _totalTime;
                long length = _fileLength;
                if (time <= 0 || length <= 0) return TStatesPerSecond / TStatesPerAverageBit;
                return (int)Math.Clamp(Math.Round(length * 8.0 * TStatesPerSecond / time), 1.0, int.MaxValue);
            }
        }

        /// <summary>
        /// Gets or sets the place of the tape for the shared tape row: <see cref="FilePosition"/> and
        /// <see cref="MoveTo"/>.
        /// </summary>
        long ITapeDeck.Position
        {
            get => FilePosition;
            set => MoveTo(value);
        }

        /// <summary>
        /// Gets the length of the tape for the shared tape row: <see cref="FileLength"/>.
        /// </summary>
        long ITapeDeck.Length => _fileLength;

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
            _blockTimes.Clear();
            _fileLength = 0;
            _totalTime = 0;
            _streamOffset = 0;
            for (int i = 0; i < blocks.Length; i++) AddBlock(blocks[i]);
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
        /// Winds the tape back to its start, for the rewind key of the shared tape row. The tape then plays from
        /// there, as a tape does that is put in; only a tape that was stopped by hand stays stopped.
        /// </summary>
        void ITapeDeck.Rewind()
        {
            MoveTo(0);
        }

        /// <summary>
        /// Moves the tape to a place counted in bytes of its file.
        /// </summary>
        /// <remarks>
        /// The tape goes to the start of the block that holds the place; in a recording it goes to the pulse at that
        /// share of the block's time. At the length of the tape, or past it, the tape is at its end and stops. At any
        /// other place it plays on from there, also when it had run to its end or a block had stopped it: the tape
        /// row has no play key. Only a tape that was stopped by hand (<see cref="Stop"/>) stays stopped.
        /// </remarks>
        /// <param name="position">
        /// The place. A value below 0 is taken as 0, a value above <see cref="FileLength"/> as the length.
        /// </param>
        public void MoveTo(long position)
        {
            bool stoppedByHand = _cause == TapeStopCause.Stopped;
            _loopStart = -1;
            _loopLeft = 0;
            _callBlock = -1;
            _callNext = 0;
            _remaining = 0;
            _needPulse = true;

            int target = FindBlock(Math.Max(position, 0));
            if (target >= _blocks.Count)
            {
                GoTo(_blocks.Count);
                if (!_streamOpen && !stoppedByHand)
                {
                    _playing = false;
                    _cause = TapeStopCause.EndOfTape;
                }
                return;
            }

            if (target == 0)
            {
                ToStart();
            }
            else
            {
                GoTo(target);
            }

            TapeBlock block = _blocks[target];
            if (block.CanStartInside && block.FileLength > 0 && position > block.FileOffset)
            {
                StartInside(block, (long)((double)_blockTimes[target] * (position - block.FileOffset) / block.FileLength));
            }
            if (!stoppedByHand) Play();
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
                bool atEnd = _index >= _blocks.Count;
                AddBlock(TapeGroupBlock.RomBlock(data, TapeTiming.PauseMilliseconds).PlaceInFile(_streamOffset, 2 + length));
                _streamOffset += 2 + length;
                if (atEnd) MarkPlace();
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
            _streamOffset = _fileLength;
        }

        // Puts a block at the end of the tape and measures how long it plays: the counter needs the time of each
        // block and of the whole tape. The block is played once into a signal nobody listens to; the time of a block
        // does not depend on the level it starts at.
        private void AddBlock(TapeBlock block)
        {
            long time = 0;
            if (block.Control == TapeControl.None)
            {
                TapeSignal unheard = default;
                block.Restart();
                while (block.NextPulse(ref unheard, out int duration)) time += duration;
                block.Restart();
            }
            _blocks.Add(block);
            _blockTimes.Add(time);
            _totalTime += time;
            long end = block.FileOffset + block.FileLength;
            if (end > _fileLength) _fileLength = end;
        }

        // The first block that ends after the place; the number of blocks when the place is at the end of the tape
        // or after it.
        private int FindBlock(long position)
        {
            if (position >= _fileLength) return _blocks.Count;
            for (int i = 0; i < _blocks.Count; i++)
            {
                TapeBlock block = _blocks[i];
                if (block.FileLength > 0 && position < block.FileOffset + block.FileLength) return i;
            }
            return _blocks.Count;
        }

        // Plays a recording from its start, unheard, up to the pulse that holds the time asked for. That pulse is
        // then played whole.
        private void StartInside(TapeBlock block, long time)
        {
            block.Restart();
            _entered = true;
            long played = 0;
            while (block.NextPulse(ref _signal, out int duration))
            {
                played += duration;
                if (played > time && duration > 0)
                {
                    _remaining = duration;
                    _needPulse = false;
                    _blockPlayed = played;
                    return;
                }
            }

            // The time is the very end of the block: the next block follows.
            GoTo(_index + 1);
        }

        // Keeps the place of the block the deck is at for the counter.
        private void MarkPlace()
        {
            _blockPlayed = 0;
            if (_index >= 0 && _index < _blocks.Count)
            {
                TapeBlock block = _blocks[_index];
                _placeTime = _blockTimes[_index];
                _placeLength = block.FileLength;
                _placeOffset = block.FileOffset;
            }
            else
            {
                _placeTime = 0;
                _placeLength = 0;
                _placeOffset = _fileLength;
            }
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
            MarkPlace();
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
                    if (_index != _blocks.Count)
                    {
                        _index = _blocks.Count;
                        MarkPlace();
                    }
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
                        GoTo(_blocks.Count);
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
                    _blockPlayed += duration;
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
            MarkPlace();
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
