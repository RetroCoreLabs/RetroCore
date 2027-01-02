//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// The cassette recorder of the Apple I and the Apple II. Both turn an output over with each access and
    /// look at one input bit, on the same CPU clock (the Apple I through its cassette interface card).
    /// The rest of this text names the Apple II's addresses: the motherboard's tape I/O at <c>$C020</c>
    /// (TAPEOUT) and <c>$C060</c> (TAPEIN). The Apple II has no tape controller
    /// chip: data is encoded as an audio square wave whose half-cycle PERIOD
    /// carries the bit value, and the Monitor's READ/WRITE routines bit-bang it.
    ///
    /// <para><b>Input</b> (<c>$C060</c> bit 7): a cycle-timed half-cycle player.
    /// The mounted tape is reduced to a list of half-cycle durations (in CPU
    /// cycles); the line level toggles at each boundary, and a read returns the
    /// level for the current CPU cycle. The Monitor counts loop iterations
    /// between transitions to recover each bit.</para>
    ///
    /// <para><b>Output</b> (<c>$C020</c>): each access toggles the output line,
    /// exactly like the speaker. The toggle cycle times are captured so a SAVE
    /// can be written back out later.</para>
    ///
    /// <para><b>Tape encoding</b> (Apple II Monitor):</para>
    /// <list type="bullet">
    ///   <item><description>Header: a long ~770 Hz leader tone the reader syncs on.</description></item>
    ///   <item><description>Sync bit: one short half-cycle (~2500 Hz) + one ~2000 Hz half-cycle.</description></item>
    ///   <item><description>Data: each byte MSB-first; a '1' bit is one full ~1000 Hz cycle, a '0' bit one full ~2000 Hz cycle.</description></item>
    ///   <item><description>Trailer: a checksum byte = XOR of all data bytes (seed $FF).</description></item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// <para><b>The keys</b></para>
    /// The recorder is an <see cref="ITapeTransport"/>. The computer has no line to the motor of this recorder, so the tape runs in the time of the computer from the
    /// moment its play key is down, whether or not a program listens. A tape that is put in has its key down, as
    /// every tape here played from the moment it was put in before the deck had keys.
    /// <para>
    /// A tape with something on it is only played: its <see cref="RecordMode"/> is <see cref="TapeRecordMode.None"/>.
    /// A blank tape (<see cref="RecordTo"/>) is only recorded on, its record key is down from the moment it is put
    /// in, and <see cref="Stop"/> and <see cref="Record"/> hold the recording and take it up again.
    /// </para>
    /// <para><b>Time</b></para>
    /// The place and the length are the CPU cycles of the half-cycles, divided by the CPU clock. The tape has no
    /// names: <see cref="BlockCount"/> is 0.
    /// </remarks>
    public sealed class AppleCassette : ITapeTransport
    {
        // Half-cycle durations in CPU cycles at about 1.02 MHz.
        // period(µs) = 1e6 / freq;  half(µs) = period/2;  cycles = half * 1.02.
        private const int HeaderHalfCycles = 665;   // ~770 Hz leader
        private const int SyncShortHalf = 205;      // ~2500 Hz
        private const int SyncLongHalf = 256;       // ~2000 Hz
        private const int ZeroHalf = 256;           // '0' bit: ~2000 Hz half-cycle
        private const int OneHalf = 512;            // '1' bit: ~1000 Hz half-cycle
        private const int HeaderHalfCount = 4000;   // leader length (≈2.6 s) — plenty for sync

        // The starts of no tape: only the length, 0.
        private static readonly long[] s_noTape = { 0 };

        // ── Input (playback) state ────────────────────────────────────────────
        private int[] _half = Array.Empty<int>();   // half-cycle durations, in CPU cycles
        private int _idx;                            // current half-cycle index
        private long _idxStartCycle;                 // CPU cycle at which _idx began
        private bool _inputLevel;                    // current TAPEIN line level
        private bool _playing;

        // The CPU cycle at which each half-cycle starts, counted from the start of the tape, with the length of the
        // whole tape as one more entry at the end. For the time counter and for moving the tape.
        private long[] _startOf = s_noTape;

        // The stop key was pressed: the tape stands still, _heldCycles into the half-cycle _idx, and a blank tape
        // takes nothing.
        private bool _keyUp;
        private long _heldCycles;
        private Func<long>? _cpuCycles;
        private readonly int _clockHz;               // of _cpuCycles, for sound files

        // ── Output (record) state ─────────────────────────────────────────────
        private bool _outputLevel;
        private long _lastOutputCycle;
        private readonly List<int> _recordedHalfCycles = new List<int>();

        // The sum of _recordedHalfCycles, kept beside the list so the time counter never walks it.
        private long _recordedCycles;

        // The file a blank tape is recorded into, and how much of the recording is in it.
        private const int WavRate = 44_100;
        private string? _recordPath;
        private int _savedHalfCycles;

        /// <summary>Makes the recorder, with no tape in it.</summary>
        /// <param name="clockHz">The rate of the clock given to <see cref="SetCpuCycleSource"/>, in hertz.</param>
        public AppleCassette(double clockHz)
        {
            if (!(clockHz >= 1)) throw new ArgumentOutOfRangeException(nameof(clockHz));
            _clockHz = (int)Math.Round(clockHz);
        }

        /// <summary>True when a tape is in: one to play, or a blank one to record on.</summary>
        public bool IsMounted => _half.Length > 0 || _recordPath != null;

        /// <summary>True once playback has been started and not yet run off the end.</summary>
        public bool IsPlaying => _playing && _idx < _half.Length;

        /// <summary>Current TAPEOUT line level — flips on every <c>$C020</c> access.</summary>
        public bool OutputLevel => _outputLevel;

        /// <summary>Half-cycle durations (CPU cycles) captured from TAPEOUT toggles since the last <see cref="Reset"/> — the raw material for a SAVE.</summary>
        public IReadOnlyList<int> RecordedHalfCycles => _recordedHalfCycles;

        /// <summary>Wire the CPU cycle source (<c>() =&gt; cpu.TotalCycles</c>) used to time playback.</summary>
        /// <param name="cycles">Delegate returning the CPU's running total cycle count.</param>
        public void SetCpuCycleSource(Func<long> cycles) => _cpuCycles = cycles;

        /// <summary>Reset — eject the tape, stop playback, and clear the record buffer.</summary>
        public void Reset()
        {
            _half = Array.Empty<int>();
            _startOf = s_noTape;
            _keyUp = false;
            _heldCycles = 0;
            _idx = 0;
            _idxStartCycle = 0;
            _inputLevel = false;
            _playing = false;
            _outputLevel = false;
            _lastOutputCycle = 0;
            _recordedHalfCycles.Clear();
            _recordedCycles = 0;
        }

        /// <summary>
        /// Mount a tape from a raw program/data payload by SYNTHESISING the
        /// standard Apple II cassette waveform (leader + sync + MSB-first data +
        /// XOR checksum). The Monitor's <c>READ</c> (or <c>LOAD</c> in cassette
        /// BASIC) decodes it. Playback starts immediately.
        /// </summary>
        /// <param name="payload">The bytes to lay down on tape.</param>
        public void MountPayload(byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            List<int> half = new List<int>(HeaderHalfCount + payload.Length * 18 + 8);

            // Leader.
            for (int i = 0; i < HeaderHalfCount; i++) half.Add(HeaderHalfCycles);
            // Sync bit.
            half.Add(SyncShortHalf);
            half.Add(SyncLongHalf);

            // Data + checksum, each byte MSB-first; each bit = one full cycle
            // (two half-cycles) whose period encodes the bit.
            byte checksum = 0xFF;
            for (int i = 0; i < payload.Length; i++)
            {
                EmitByte(half, payload[i]);
                checksum ^= payload[i];
            }
            EmitByte(half, checksum);

            StartPlayback(half.ToArray());
        }

        /// <summary>
        /// Mount a tape from a PCM <c>.wav</c> recording (mono, 8- or 16-bit).
        /// Zero-crossings become half-cycle boundaries timed in CPU cycles, so the
        /// real recorded audio drives TAPEIN. Returns false for an unsupported /
        /// malformed file (the tape stays empty).
        /// </summary>
        /// <param name="wav">Raw <c>.wav</c> file bytes.</param>
        /// <returns><c>true</c> when the WAV parsed and a tape was built.</returns>
        public bool MountWav(byte[] wav)
        {
            if (!TryParseWav(wav, out int sampleRate, out int bits, out int channels, out int dataOffset, out int dataLen) || sampleRate <= 0)
            {
                return false;
            }

            List<int> half = new List<int>();
            bool level = false;
            bool haveLevel = false;
            long sampleIndex = 0;
            long lastTransitionSample = 0;
            int frameBytes = (bits / 8) * channels;
            if (frameBytes <= 0) return false;

            for (int off = dataOffset; off + frameBytes <= dataOffset + dataLen; off += frameBytes)
            {
                // Read channel 0 only, as a signed level.
                int sample;
                if (bits == 8) sample = wav[off] - 128;             // 8-bit WAV is unsigned
                else sample = (short)(wav[off] | (wav[off + 1] << 8)); // 16-bit little-endian signed
                bool s = sample >= 0;

                if (!haveLevel) { level = s; haveLevel = true; lastTransitionSample = sampleIndex; }
                else if (s != level)
                {
                    long samples = sampleIndex - lastTransitionSample;
                    int cycles = (int)(samples * _clockHz / sampleRate);
                    if (cycles < 1) cycles = 1;
                    half.Add(cycles);
                    level = s;
                    lastTransitionSample = sampleIndex;
                }
                sampleIndex++;
            }

            if (half.Count == 0) return false;
            StartPlayback(half.ToArray());
            return true;
        }

        /// <summary>
        /// Take the tape out: playback stops and TAPEIN goes low. Unlike <see cref="Reset"/> this
        /// keeps what the guest has recorded on TAPEOUT, because ejecting a tape does not touch the
        /// record side.
        /// </summary>
        /// <returns>True when a tape was in.</returns>
        public bool Eject()
        {
            bool had = IsMounted;
            StopRecording();
            _half = Array.Empty<int>();
            _startOf = s_noTape;
            _keyUp = false;
            _heldCycles = 0;
            _idx = 0;
            _idxStartCycle = 0;
            _inputLevel = false;
            _playing = false;
            return had;
        }

        /// <summary>
        /// Winds the tape back to its start. It plays from there, unless the stop key was pressed: then it stands
        /// still at the start. A blank tape that is being recorded on is not wound.
        /// </summary>
        public void Rewind()
        {
            _idx = 0;
            _idxStartCycle = _cpuCycles?.Invoke() ?? 0;
            _inputLevel = false;
            _heldCycles = 0;
            _playing = _half.Length > 0 && !_keyUp;
        }

        /// <summary>
        /// TAPEIN read (<c>$C060</c>): advance the half-cycle player to the current
        /// CPU cycle and return the line level in bit 7.
        /// </summary>
        /// <returns>Bit 7 = current TAPEIN level; other bits 0.</returns>
        public byte ReadInput()
        {
            MoveToNow();
            return (byte)(_inputLevel ? 0x80 : 0x00);
        }

        // Moves a playing tape on to the CPU cycle of now.
        private void MoveToNow()
        {
            if (_playing && _idx < _half.Length)
            {
                long now = _cpuCycles?.Invoke() ?? 0;
                while (_idx < _half.Length && now - _idxStartCycle >= _half[_idx])
                {
                    _idxStartCycle += _half[_idx];
                    _idx++;
                    _inputLevel = !_inputLevel;
                }
                if (_idx >= _half.Length) _playing = false;
            }
        }

        /// <summary>
        /// TAPEOUT access (<c>$C020</c>): toggle the output line and record the
        /// elapsed half-cycle length (for a future SAVE-to-WAV).
        /// </summary>
        public void ToggleOutput()
        {
            long now = _cpuCycles?.Invoke() ?? 0;

            // A blank tape whose recording is held by the stop key takes nothing.
            if (_lastOutputCycle != 0 && !(_recordPath != null && _keyUp))
            {
                int delta = (int)(now - _lastOutputCycle);
                if (delta > 0 && delta < 1_000_000)
                {
                    _recordedHalfCycles.Add(delta);
                    _recordedCycles += delta;
                }
            }
            _lastOutputCycle = now;
            _outputLevel = !_outputLevel;
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Puts in a blank tape: all that the guest sends to the tape from now on goes into a <c>.wav</c>
        /// file, which <see cref="MountWav"/> can play.
        /// </summary>
        /// <param name="path">The file; it is made, and is empty until something is recorded.</param>
        /// <returns>False when the file cannot be written.</returns>
        public bool RecordTo(string path)
        {
            try
            {
                using FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Log("Cassette: cannot write " + path + ": " + ex.Message, Logger.LogLevel.Warning);
                return false;
            }
            Eject();
            _recordedHalfCycles.Clear();
            _recordedCycles = 0;
            _savedHalfCycles = 0;
            _lastOutputCycle = 0;
            _recordPath = path;
            return true;
        }

        #region ITapeTransport

        /// <summary>
        /// Gets what the recorder is doing. A blank tape is recording until the stop key is pressed; a tape with
        /// something on it plays until its end or the stop key.
        /// </summary>
        public TapeDeckState State
        {
            get
            {
                if (_recordPath != null) return _keyUp ? TapeDeckState.Stopped : TapeDeckState.Recording;
                long[] starts = _startOf;
                long length = starts[starts.Length - 1];
                if (length == 0) return TapeDeckState.NoTape;
                if (PlaceInCycles(starts) >= length) return TapeDeckState.AtEnd;
                return _keyUp ? TapeDeckState.Stopped : TapeDeckState.Playing;
            }
        }

        /// <summary>
        /// Gets false: the computer has no line to the motor of this recorder.
        /// </summary>
        public bool MotorControlled => false;

        /// <summary>
        /// Gets where the tape stands, in seconds. On a blank tape: how much has been recorded.
        /// </summary>
        public double PositionSeconds
        {
            get
            {
                if (_recordPath != null) return LengthSeconds;
                return PlaceInCycles(_startOf) / (double)_clockHz;
            }
        }

        /// <summary>
        /// Gets how long the tape is, in seconds. On a blank tape: the time between the first and the last time the
        /// computer turned its tape output over since the tape was put in.
        /// </summary>
        public double LengthSeconds
        {
            get
            {
                if (_recordPath != null) return _recordedCycles / (double)_clockHz;
                long[] starts = _startOf;
                return starts[starts.Length - 1] / (double)_clockHz;
            }
        }

        /// <summary>
        /// Gets an empty text: the tape has no names.
        /// </summary>
        public string CurrentBlockName => string.Empty;

        /// <summary>
        /// Gets <see cref="TapeRecordMode.Key"/> for a blank tape, and <see cref="TapeRecordMode.None"/> otherwise: a
        /// tape with something on it is never recorded over.
        /// </summary>
        public TapeRecordMode RecordMode => _recordPath != null ? TapeRecordMode.Key : TapeRecordMode.None;

        /// <summary>
        /// Gets where the recording goes, or how to get a tape to record on.
        /// </summary>
        public string Note
        {
            get
            {
                string? path = _recordPath;
                if (path != null)
                {
                    return "Blank tape: what the computer sends is recorded into " + Path.GetFileName(path)
                        + ", written when the computer has sent nothing for a second.";
                }
                return _startOf.Length > 1 ? "This tape is only played. To record, put in a new tape file." : string.Empty;
            }
        }

        /// <summary>
        /// Gets 0: the tape has no names.
        /// </summary>
        public int BlockCount => 0;

        /// <summary>
        /// Presses the play key: a tape that was stopped runs on from where it stands. Nothing happens with no tape,
        /// on a tape that plays, and on a blank tape, which has nothing to play.
        /// </summary>
        public void Play()
        {
            if (_recordPath != null || !_keyUp || _half.Length == 0) return;
            _keyUp = false;
            if (_idx < _half.Length)
            {
                _idxStartCycle = (_cpuCycles?.Invoke() ?? 0) - _heldCycles;
                _playing = true;
            }
        }

        /// <summary>
        /// Presses the stop key: the tape stands still where it is and the input keeps its level. On a blank tape
        /// what was recorded so far is written to the file, and nothing more is taken until <see cref="Record"/>.
        /// </summary>
        public void Stop()
        {
            if (_keyUp) return;
            if (_recordPath != null)
            {
                SaveRecording();
                _keyUp = true;
                return;
            }
            if (_half.Length == 0) return;
            MoveToNow();
            _heldCycles = _playing ? Math.Max(0, (_cpuCycles?.Invoke() ?? 0) - _idxStartCycle) : 0;
            _playing = false;
            _keyUp = true;
        }

        /// <summary>
        /// Presses the record key on a blank tape whose recording was held with <see cref="Stop"/>: what the computer
        /// sends is taken again. The time the recording was held is not on the tape. Nothing happens on a tape with
        /// something on it.
        /// </summary>
        public void Record()
        {
            if (_recordPath == null || !_keyUp) return;
            _keyUp = false;

            // The next turn of the output starts a new stretch: the time held is not recorded as one long half-cycle.
            _lastOutputCycle = 0;
        }

        /// <summary>
        /// Winds the tape to its end, where it stands still. A blank tape is not wound.
        /// </summary>
        public void WindToEnd()
        {
            long[] starts = _startOf;
            MoveToCycle(starts[starts.Length - 1]);
        }

        /// <summary>
        /// Moves the tape to a time. It goes to that very place, inside a half-cycle too. A blank tape is not moved.
        /// </summary>
        /// <param name="seconds">
        /// Seconds of tape from the start; below 0 is the start, past the end is the end.
        /// </param>
        public void SeekSeconds(double seconds)
        {
            MoveToCycle(seconds > 0 ? (long)(seconds * _clockHz) : 0);
        }

        /// <summary>
        /// Not used: the tape has no names.
        /// </summary>
        /// <param name="index">
        /// The number of a named place.
        /// </param>
        /// <returns>
        /// Nothing: it always throws.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Always: <see cref="BlockCount"/> is 0.
        /// </exception>
        public TapeBlockInfo GetBlock(int index)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "This tape has no names.");
        }

        /// <summary>
        /// Not used: the tape has no names.
        /// </summary>
        /// <param name="index">
        /// The number of a named place.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Always: <see cref="BlockCount"/> is 0.
        /// </exception>
        public void SeekBlock(int index)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "This tape has no names.");
        }

        #endregion

        // Where the tape stands, in CPU cycles from its start. Nothing is changed: the window asks from its own
        // thread, and a playing tape is only moved on by the computer's next look at the input.
        private long PlaceInCycles(long[] starts)
        {
            int index = _idx;
            long length = starts[starts.Length - 1];
            if (index >= starts.Length - 1) return length;
            long into = _playing ? (_cpuCycles?.Invoke() ?? 0) - _idxStartCycle : _heldCycles;
            if (into < 0) into = 0;
            long place = starts[index] + into;
            return place < length ? place : length;
        }

        // Puts the tape at a CPU cycle counted from its start. The level of the input is the one the tape has there:
        // low in the first half-cycle and turned over at each one after it.
        private void MoveToCycle(long cycle)
        {
            if (_recordPath != null || _half.Length == 0) return;
            long[] starts = _startOf;
            long length = starts[starts.Length - 1];
            if (cycle < 0) cycle = 0;
            if (cycle > length) cycle = length;

            // The last half-cycle that starts at or before the place.
            int low = 0;
            int high = _half.Length;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (starts[middle] <= cycle) low = middle;
                else high = middle - 1;
            }

            _idx = low;
            _inputLevel = (low & 1) != 0;
            _heldCycles = cycle - starts[low];
            _idxStartCycle = (_cpuCycles?.Invoke() ?? 0) - _heldCycles;
            _playing = !_keyUp && low < _half.Length;
        }

        /// <summary>
        /// Writes the recording to its file once the guest has sent nothing for a second. There is no motor
        /// line that tells the end of a recording, so the machine calls this now and then.
        /// </summary>
        public void SaveWhenSilent()
        {
            if (_recordPath == null || _recordedHalfCycles.Count == _savedHalfCycles) return;
            if ((_cpuCycles?.Invoke() ?? 0) - _lastOutputCycle >= _clockHz) SaveRecording();
        }

        private void StopRecording()
        {
            SaveRecording();
            _recordPath = null;
        }

        private void SaveRecording()
        {
            if (_recordPath == null || _recordedHalfCycles.Count == _savedHalfCycles) return;
            try
            {
                File.WriteAllBytes(_recordPath, RecordingToWav());
                _savedHalfCycles = _recordedHalfCycles.Count;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Log("Cassette: cannot write " + _recordPath + ": " + ex.Message, Logger.LogLevel.Warning);
            }
        }

        // The recording as 8-bit mono sound. A tenth of a second stands before and after it, so that the
        // first and the last time the output turned over are in the sound too.
        private byte[] RecordingToWav()
        {
            const int HeaderBytes = 44;
            int margin = _clockHz / 10;
            const byte Low = 64;
            const byte High = 192;
            long cycles = 2L * margin;
            for (int i = 0; i < _recordedHalfCycles.Count; i++) cycles += _recordedHalfCycles[i];
            int samples = (int)(cycles * WavRate / _clockHz);

            byte[] wav = new byte[HeaderBytes + samples + (samples & 1)];
            "RIFF"u8.CopyTo(wav);
            BitConverter.TryWriteBytes(wav.AsSpan(4), wav.Length - 8);
            "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
            BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
            BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);
            BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);
            BitConverter.TryWriteBytes(wav.AsSpan(24), WavRate);
            BitConverter.TryWriteBytes(wav.AsSpan(28), WavRate);
            BitConverter.TryWriteBytes(wav.AsSpan(32), (short)1);
            BitConverter.TryWriteBytes(wav.AsSpan(34), (short)8);
            "data"u8.CopyTo(wav.AsSpan(36));
            BitConverter.TryWriteBytes(wav.AsSpan(40), samples);

            long end = 0;
            int at = 0;
            bool high = false;
            for (int i = -1; i <= _recordedHalfCycles.Count; i++)
            {
                end += i < 0 || i == _recordedHalfCycles.Count ? margin : _recordedHalfCycles[i];
                int until = (int)(end * WavRate / _clockHz);
                wav.AsSpan(HeaderBytes + at, until - at).Fill(high ? High : Low);
                at = until;
                high = !high;
            }
            return wav;
        }

        private void StartPlayback(int[] half)
        {
            StopRecording();
            long[] starts = new long[half.Length + 1];
            for (int i = 0; i < half.Length; i++) starts[i + 1] = starts[i] + half[i];
            _half = half;
            _startOf = starts;

            // A tape that is put in plays at once.
            _keyUp = false;
            Rewind();
        }

        private static void EmitByte(List<int> half, byte value)
        {
            // MSB first; '1' = one full ~1000 Hz cycle, '0' = one full ~2000 Hz cycle.
            for (int bit = 7; bit >= 0; bit--)
            {
                int h = ((value >> bit) & 1) != 0 ? OneHalf : ZeroHalf;
                half.Add(h);   // first half-cycle
                half.Add(h);   // second half-cycle (completes the full cycle)
            }
        }

        // Minimal RIFF/WAVE parser: finds "fmt " (sampleRate/bits/channels) and "data".
        private static bool TryParseWav(byte[] w, out int sampleRate, out int bits, out int channels, out int dataOffset, out int dataLen)
        {
            sampleRate = 0; bits = 0; channels = 0; dataOffset = 0; dataLen = 0;
            if (w == null || w.Length < 44) return false;
            if (w[0] != 'R' || w[1] != 'I' || w[2] != 'F' || w[3] != 'F') return false;
            if (w[8] != 'W' || w[9] != 'A' || w[10] != 'V' || w[11] != 'E') return false;

            int p = 12;
            while (p + 8 <= w.Length)
            {
                int id = w[p] | (w[p + 1] << 8) | (w[p + 2] << 16) | (w[p + 3] << 24);
                int size = w[p + 4] | (w[p + 5] << 8) | (w[p + 6] << 16) | (w[p + 7] << 24);
                int body = p + 8;
                if (id == 0x20746d66 /* "fmt " */ && body + 16 <= w.Length)
                {
                    channels = w[body + 2] | (w[body + 3] << 8);
                    sampleRate = w[body + 4] | (w[body + 5] << 8) | (w[body + 6] << 16) | (w[body + 7] << 24);
                    bits = w[body + 14] | (w[body + 15] << 8);
                }
                else if (id == 0x61746164 /* "data" */)
                {
                    dataOffset = body;
                    dataLen = Math.Min(size, w.Length - body);
                }
                if (size < 0) break;
                p = body + size + (size & 1);   // chunks are word-aligned
            }
            return sampleRate > 0 && bits > 0 && channels > 0 && dataLen > 0;
        }
    }
}
