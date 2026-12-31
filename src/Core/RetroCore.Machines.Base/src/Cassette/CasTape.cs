//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based in part on Dragon32-RPi-Bare-Metal:
//   https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal
//   Copyright (c) 2018 Eyal Abraham, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// The cassette recorder of the Dragon and the Color Computer: plays CAS tape images in machine time, and keeps what is recorded.
    /// </summary>
    /// <remarks>
    /// <b>Playing.</b> While the motor runs, the tape moves with the CPU clock, whether or not the program looks at it.
    /// <see cref="MoveTo"/> takes it to a CPU cycle; the PIA read, the motor relay and the sound output call it with the
    /// cycle they happen at. The signal is one cycle of a 1200 Hz sine for a 0 bit and one of 2400 Hz for a 1 bit (the
    /// format page below). It goes two ways: <see cref="ReadBit"/> gives the ROM the signal as the input comparator
    /// makes it, low or high; <see cref="LevelChanged"/> gives the sound output the wave itself.
    ///
    /// The first half of each bit is the low one here. Which half is low on a real Dragon is not known to this code; the
    /// ROM finds out for itself while it reads the leader and keeps the answer in CasPhaseFlag ($84), so both work.
    ///
    /// <b>Motor start.</b> The tape gives no signal for the first half second. The ROM turns the motor on and then waits
    /// the count in $95:$96 before it looks at the tape: 55900 ($DA5C, set at start-up) times LEAX -1,X ; BNE at 8 cycles
    /// is 447200 cycles, half a second. On a real tape that wait passes over blank tape or leader. A CAS file has no blank
    /// tape in it, and its leaders are often cut short, so the wait must not eat into the file.
    ///
    /// <b>End of the tape.</b> Past the last byte <see cref="ReadBit"/> goes on giving leader ($55) for ever, so the ROM can
    /// finish the last bit, while the sound output gets silence. A real tape is blank there.
    ///
    /// Ported from the <c>pia.c</c> code in the "Dragon32-RPi-Bare-Metal" emulator
    /// (https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal, MIT-licensed);
    /// the playing in machine time, the recording and the tape counter are not from there.
    ///
    /// CAS file format reference:
    /// https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation
    ///
    /// CAS comes in two flavours: the default format mirrors how the Dragon stores data
    /// on cassettes (optionally with truncated leader bytes to shrink the file); the alternate
    /// format is a raw bit stream used by games that did not conform to the standard
    /// tape format (an early form of copy protection).
    ///
    /// Standard Dragon tape format:
    /// 1. Leader block of $55 bytes (count from the 16-bit value at $90:91, default 128).
    /// 2. Namefile block.
    /// 3. Blank section for namefile processing.
    /// 4. Another leader block of $55 bytes.
    /// 5. One or more data blocks.
    /// 6. End-of-file block.
    ///
    /// The Color Computer's tape is the same: one cycle of 1200 Hz for a 0, one of 2400 Hz for a 1, and these six parts
    /// (Radio Shack, TRS-80 Color Computer Technical Reference Manual, 26-3193, page 32).
    /// </remarks>
    public sealed class CasTape : ITapeDeck
    {
        // The wave is played in steps, 32 to one cycle of the tone. Time is counted in 1/76800 of a CPU cycle, so a step of
        // either tone is a whole number of units and the tape never drifts from the CPU clock: a step of the 2400 Hz tone is
        // 1/76800 second, so its length in units is the CPU clock itself, and a step of the 1200 Hz tone twice that.
        private const int StepsPerBit = 32;
        private const long UnitsPerCycle = 2400 * StepsPerBit;

        // The level of a tape that gives no signal: the middle of the wave.
        private const float SilenceLevel = 0.5f;

        // One cycle of the wave, 0 to 1, going down first (see the remarks on which half is low).
        private static readonly float[] Wave = BuildWave();

        private readonly long _oneStepUnits;
        private readonly long _zeroStepUnits;
        private readonly long _motorStartUnits;

        // The CPU cycle the tape has been moved to, and what is left of the running step at that cycle.
        private long _cycle;
        private long _unitsLeft;

        // The running step of the running bit. While _starting, the tape is still in its half second without signal.
        private int _step;
        private bool _starting;
        private bool _bitIsOne;
        private bool _pastEnd;
        private bool _input;
        private float _level = SilenceLevel;

        // Bits of the running byte that have not started yet, the next one in bit 0. No bit running: the next step starts a
        // new byte.
        private byte _bits;
        private int _bitsLeft;
        private bool _bitRunning;

        // A recording is being made: the tape is moved by the bytes recorded on it, not by playing.
        private bool _recording;

        private int data_offset = 0;
        private byte[]? cassette_data;
        // Bytes of cassette_data in use: the tape length. The array can be longer, so recording at the end does not
        // copy the whole tape for every byte.
        private int data_length = 0;

        // The file the tape was attached from, written back when recorded bytes are waiting (motor off, eject, reset).
        // Null for a tape attached from a stream: recording then stays in memory.
        private string? tape_path;
        private bool tape_read_only;
        private bool tape_dirty;

        private string cas_file = string.Empty;
        private bool casetteStarted = false;

        /// <summary>
        /// True when a tape image is currently mounted (via <see cref="MountCasFile"/> or <see cref="LoadFromBytes"/>).
        /// </summary>
        public bool IsMounted => cassette_data != null;

        /// <summary>
        /// True when the guest has enabled the cassette motor via PIA1 CA2 high.
        /// </summary>
        public bool MotorRunning => casetteStarted;

        /// <summary>
        /// Current byte offset into the mounted <c>.cas</c> image — useful for debugging / save-state hooks.
        /// </summary>
        public int DataOffset => data_offset;

        /// <summary>
        /// Size of the currently mounted image in bytes, or 0 when none is mounted.
        /// </summary>
        public int Length => cassette_data == null ? 0 : data_length;

        /// <summary>
        /// The tape counter as a byte offset, shared by play and record. Setting it clamps to 0 through
        /// <see cref="Length"/> and starts the next read at the start of that byte.
        /// </summary>
        public long Position
        {
            get => data_offset;
            set
            {
                long clamped = value < 0 ? 0 : value;
                if (clamped > Length)
                {
                    clamped = Length;
                }

                data_offset = (int)clamped;
                StartAtByte();
            }
        }

        /// <inheritdoc/>
        long ITapeDeck.Length => Length;

        /// <summary>
        /// The tape speed used to show a position as playing time: 1200 bits per second.
        /// </summary>
        /// <remarks>
        /// A '0' bit is one cycle of 1200 Hz and a '1' bit one cycle of 2400 Hz, so a real tape runs between 1200 and
        /// 2400 bits per second depending on the data; 1200 is the rate the format is named by.
        /// </remarks>
        public int BitsPerSecond => 1200;

        /// <summary>
        /// Winds the tape back to position 0 (the tape counter's Rewind).
        /// </summary>
        public void Rewind() => RewindCasette();

        /// <summary>
        /// True when recorded bytes have not been written to the attached file yet.
        /// </summary>
        public bool HasUnsavedRecording => tape_dirty;

        /// <summary>
        /// Construct an empty cassette reader. The tape image is attached later via <see cref="MountCasFile"/> or <see cref="LoadFromBytes"/>.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The CPU clock in Hz; every cycle time given to the cassette counts cycles of this clock.
        /// </param>
        public CasTape(long cpuClockHz)
        {
            if (cpuClockHz <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cpuClockHz), cpuClockHz, "The CPU clock must be above zero.");
            }

            _oneStepUnits = cpuClockHz;
            _zeroStepUnits = 2 * cpuClockHz;
            _motorStartUnits = cpuClockHz / 2 * UnitsPerCycle;
        }

        /// <summary>
        /// Called when the signal of a playing tape changes: the new level, 0 to 1 with silence at 0.5, and the CPU cycle
        /// it changes at. For the sound output, which can put the tape on the sound line.
        /// </summary>
        public Action<float, long>? LevelChanged { get; set; }

        /// <summary>
        /// The level of the tape signal now, 0 to 1; 0.5 is silence.
        /// </summary>
        public float Level => _level;

        /// <summary>
        /// True while the tape plays: attached, the motor on and nothing being recorded.
        /// </summary>
        public bool IsPlaying => casetteStarted && cassette_data != null && !_recording;

        /// <summary>
        /// Mount a <c>.cas</c> file from a path. The file is not read until the
        /// guest enables the cassette motor (real tape-drive semantics — the
        /// tape doesn't spin until power is applied).
        /// </summary>
        /// <param name="fname">
        /// Absolute or relative path to the <c>.cas</c> image.
        /// </param>
        public void MountCasFile(string fname)
        {
            cas_file = fname;
        }

        /// <summary>
        /// Load a pre-read <c>.cas</c> payload directly from a byte buffer.
        /// </summary>
        /// <remarks>
        /// Used by <see cref="RetroCore.Machines.Base.StorageSlotRegistry"/>
        /// mount handlers that already have the image as a stream.
        /// </remarks>
        /// <param name="data">
        /// Raw <c>.cas</c> bytes. May be empty — the reader then behaves as a blank tape.
        /// </param>
        public void LoadFromBytes(byte[] data)
        {
            cassette_data = data ?? throw new ArgumentNullException(nameof(data));
            data_length = data.Length;
            data_offset = 0;
            _recording = false;
            StartAtByte();
            tape_path = null;
            tape_read_only = false;
            tape_dirty = false;
        }

        /// <summary>
        /// Attaches a tape file for play and record. The file may not exist yet: the tape is then blank and the file is
        /// created when recorded bytes are first written back.
        /// </summary>
        /// <param name="path">
        /// The tape file.
        /// </param>
        /// <param name="readOnly">
        /// True to play only: recording is then ignored.
        /// </param>
        /// <returns>
        /// True when attached; false when an existing file could not be read.
        /// </returns>
        public bool AttachFile(string path, bool readOnly)
        {
            byte[] data;
            if (File.Exists(path))
            {
                try
                {
                    data = File.ReadAllBytes(path);
                }
                catch (IOException ex)
                {
                    Logger.Log("Cassette: cannot read " + path + ": " + ex.Message, Logger.LogLevel.Warning);
                    return false;
                }
            }
            else
            {
                data = Array.Empty<byte>();
            }

            LoadFromBytes(data);
            tape_path = path;
            tape_read_only = readOnly;
            return true;
        }

        /// <summary>
        /// Records one byte at the tape position and moves the position on: over an existing byte it replaces it, at
        /// the end it makes the tape longer.
        /// </summary>
        /// <param name="value">
        /// The byte recorded.
        /// </param>
        public void RecordByte(byte value)
        {
            if (cassette_data == null || tape_read_only)
            {
                return;
            }

            if (data_offset >= cassette_data.Length)
            {
                int capacity = cassette_data.Length < 1024 ? 1024 : cassette_data.Length * 2;
                byte[] grown = new byte[capacity];
                Array.Copy(cassette_data, grown, data_length);
                cassette_data = grown;
            }

            cassette_data[data_offset] = value;
            data_offset++;
            if (data_offset > data_length)
            {
                data_length = data_offset;
            }

            StartAtByte();
            tape_dirty = true;
        }

        /// <summary>
        /// True when recording is possible: a tape is attached and it is not read-only.
        /// </summary>
        public bool CanRecord => cassette_data != null && !tape_read_only;

        /// <summary>
        /// Writes recorded bytes back to the attached file. Called when the motor stops, on eject and on reset.
        /// </summary>
        /// <returns>
        /// True when nothing was waiting or the file was written; false when the write failed (the bytes stay waiting
        /// and the failure is logged).
        /// </returns>
        public bool SaveRecording()
        {
            if (!tape_dirty || tape_path == null || cassette_data == null)
            {
                return true;
            }

            try
            {
                using (FileStream file = new FileStream(tape_path, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    file.Write(cassette_data, 0, data_length);
                }

                tape_dirty = false;
                return true;
            }
            catch (IOException ex)
            {
                Logger.Log("Cassette: cannot write " + tape_path + ": " + ex.Message, Logger.LogLevel.Warning);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                Logger.Log("Cassette: cannot write " + tape_path + ": " + ex.Message, Logger.LogLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// Start the cassette motor (PIA1 CA2 high). Does nothing when it already runs.
        /// </summary>
        /// <remarks>
        /// On the first start after a fresh <see cref="MountCasFile"/>, the file is read from
        /// disk — tapes are lazy-loaded. A bit that was cut off when the motor stopped is played again from its start.
        /// </remarks>
        /// <param name="cycle">
        /// The CPU cycle the relay changes at.
        /// </param>
        /// <returns>
        /// <c>true</c> if the tape became ready (or was already loaded); <c>false</c> on read failure.
        /// </returns>
        public bool StartCasetteMotor(long cycle)
        {
            MoveTo(cycle);
            if (!casetteStarted)
            {
                casetteStarted = true;
                _starting = true;
                _unitsLeft = _motorStartUnits;
            }

            // First time we start the motor we also need to load the file from disk
            if (cassette_data is null)
            {
                return LoadCasette();
            }

            return true;
        }

        /// <summary>
        /// Stop the cassette motor (PIA1 CA2 low).
        /// </summary>
        /// <remarks>
        /// The tape image stays loaded; a subsequent <see cref="StartCasetteMotor"/> continues from where the tape stopped.
        /// </remarks>
        /// <param name="cycle">
        /// The CPU cycle the relay changes at.
        /// </param>
        public bool StopCasetteMotor(long cycle)
        {
            MoveTo(cycle);
            casetteStarted = false;
            _recording = false;
            Silence();
            SaveRecording();
            return true;
        }

        /// <summary>
        /// Reset the reader — motor off, image discarded.
        /// </summary>
        /// <remarks>
        /// Called by the machine's <c>Reset()</c> so a soft-reset doesn't leave the tape spinning mid-block.
        /// </remarks>
        public void Reset()
        {
            SaveRecording();
            casetteStarted = false;
            _recording = false;
            Silence();
            cassette_data = null;
            data_length = 0;
            tape_path = null;
        }

        /// <summary>
        /// Read the mounted cassette file from disk into memory.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the file loaded; <c>false</c> on I/O failure.
        /// </returns>
        public bool LoadCasette()
        {
            if (cassette_data is not null) return true;

            data_offset = 0;
            StartAtByte();
            try
            {
                cassette_data = File.ReadAllBytes(cas_file);
                data_length = cassette_data.Length;
                return true;
            }
            catch (Exception)
            {
                cassette_data = null;
            }
            return false;
        }

        /// <summary>
        /// Rewind cassette — seek back to the start of the image.
        /// </summary>
        /// <returns>
        /// <c>true</c> when a tape was loaded and got rewound; <c>false</c> when no tape is mounted.
        /// </returns>
        public bool RewindCasette()
        {
            if (cassette_data is null) return false;
            data_offset = 0;
            StartAtByte();
            return true;
        }

        /// <summary>
        /// Unload the current cassette image — equivalent to ejecting the tape.
        /// </summary>
        public bool UnloadCasette()
        {
            SaveRecording();
            _recording = false;
            Silence();
            cassette_data = null;
            data_length = 0;
            tape_path = null;
            return true;
        }

        /// <summary>
        /// The cassette input as the program reads it (PIA1 PA0).
        /// </summary>
        /// <remarks>
        /// The ROM counts how many times it has to read before the input has gone through one low and one high, and takes
        /// a count over $92 (18) as a 0 bit. One read there takes 28 CPU cycles, so a 0 bit is about 27 reads and a 1 bit 13.
        /// </remarks>
        /// <param name="cycle">
        /// The CPU cycle of the read.
        /// </param>
        /// <returns>
        /// True while the signal is in the high half of a bit; false otherwise, and always with no tape playing.
        /// </returns>
        public bool ReadBit(long cycle)
        {
            MoveTo(cycle);
            return _input;
        }

        /// <summary>
        /// The cassette input as it was when the tape was last moved. For the chip tools: asking does not move the tape.
        /// </summary>
        public bool InputLevel => _input;

        /// <summary>
        /// Moves the tape on to a CPU cycle, when it plays.
        /// </summary>
        /// <param name="cycle">
        /// The CPU cycle. One before the last (the machine started its count again) only sets the time.
        /// </param>
        public void MoveTo(long cycle)
        {
            long elapsed = cycle - _cycle;
            if (elapsed > 0 && IsPlaying)
            {
                Play(elapsed, true);
            }

            _cycle = cycle;
        }

        /// <summary>
        /// Moves the tape on without machine time passing: quick load, which leaves out the ROM's waiting loops.
        /// </summary>
        /// <param name="cycles">
        /// The CPU cycles the left out instructions take.
        /// </param>
        public void SkipAhead(int cycles)
        {
            if (IsPlaying)
            {
                Play(cycles, false);
            }
        }

        /// <summary>
        /// The recorder has seen that the program is writing a tape: the tape goes back to where that started, and from
        /// now until the motor stops it is moved by the recorded bytes only.
        /// </summary>
        /// <param name="position">
        /// The tape position when the first recorded bit began.
        /// </param>
        public void BeginRecording(long position)
        {
            _recording = true;
            Position = position;
            Silence();
        }

        /// <summary>
        /// Plays the tape for a number of CPU cycles.
        /// </summary>
        /// <param name="cycles">
        /// The cycles to play.
        /// </param>
        /// <param name="inMachineTime">
        /// True when they are the cycles after <see cref="_cycle"/>, so a level change has its own cycle; false when no
        /// machine time passes and every change is now.
        /// </param>
        private void Play(long cycles, bool inMachineTime)
        {
            long units = cycles * UnitsPerCycle;
            long done = 0;
            while (_unitsLeft <= units - done)
            {
                done += _unitsLeft;
                NextStep();
                _unitsLeft = _bitIsOne ? _oneStepUnits : _zeroStepUnits;
                SetLevel(_pastEnd ? SilenceLevel : Wave[_step], inMachineTime ? _cycle + (done / UnitsPerCycle) : _cycle);
            }

            _unitsLeft -= units - done;
        }

        /// <summary>
        /// Goes to the next step of the wave, and at the end of a bit to the next bit.
        /// </summary>
        private void NextStep()
        {
            if (_starting)
            {
                _starting = false;
                _step = 0;
            }
            else
            {
                _step++;
            }

            if (!_bitRunning || _step == StepsPerBit)
            {
                NextBit();
                _step = 0;
            }

            _input = _step >= StepsPerBit / 2;
        }

        /// <summary>
        /// Takes the next bit, least significant first, from the running byte or the next one on the tape.
        /// </summary>
        private void NextBit()
        {
            if (_bitsLeft == 0)
            {
                _pastEnd = data_offset >= data_length;
                _bits = _pastEnd ? (byte)0x55 : cassette_data![data_offset++];
                _bitsLeft = 8;
            }

            _bitIsOne = (_bits & 1) != 0;
            _bits >>= 1;
            _bitsLeft--;
            _bitRunning = true;
        }

        /// <summary>
        /// The tape was moved by hand or changed: the next step starts the byte at the tape position.
        /// </summary>
        private void StartAtByte()
        {
            _bitsLeft = 0;
            _bitRunning = false;
        }

        /// <summary>
        /// The signal stops: motor off, tape out, or recording.
        /// </summary>
        private void Silence()
        {
            _input = false;
            SetLevel(SilenceLevel, _cycle);
        }

        private void SetLevel(float level, long cycle)
        {
            if (level != _level)
            {
                _level = level;
                LevelChanged?.Invoke(level, cycle);
            }
        }

        private static float[] BuildWave()
        {
            float[] wave = new float[StepsPerBit];
            for (int i = 0; i < wave.Length; i++)
            {
                // The value half way through the step, so the 32 steps are the same up and down.
                wave[i] = 0.5f - (0.5f * MathF.Sin((i + 0.5f) * 2.0f * MathF.PI / StepsPerBit));
            }

            return wave;
        }
    }
}
