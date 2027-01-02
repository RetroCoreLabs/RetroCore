//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// The cassette recorder of the Dragon 32, the Dragon 64 and the Tandy Color Computer: it plays a <c>.cas</c>
    /// tape file in the time of the machine, and keeps what the computer records.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Three printed documents, named below by these short names:
    ///  - TRM: Tandy, "TRS-80 Color Computer Technical Reference Manual", 1981, page 32, "Cassette interface" and
    ///    "Detailed tape format information", with figure 12.
    ///  - ITD: Duncan Smeed and Ian Sommerville, "Inside the Dragon", Addison-Wesley, 1983, section 8.4.4
    ///    "Cassette control", pages 213 to 215.
    ///  - CBU: Spectral Associates, "Color BASIC Unravelled II", in the edition revised by Walter K. Zydhek on
    ///    26 December 1999, appendix A page A2 and appendix B pages B9 to B13: the tape routines of Color BASIC 1.2
    ///    with a comment on every line.
    ///  - CCR: Radio Shack, "CCR-81 Computer Cassette Tape Recorder", catalog number 26-1208, the owner's manual,
    ///    page 11, "Specifications".
    /// <para><b>The file</b></para>
    /// A <c>.cas</c> file is the row of bits the computer wrote, eight to a byte, and nothing else: no header and no
    /// timing. The first bit on the tape is bit 0 of the first byte: the computer sends the least significant bit of
    /// a byte first (CBU page B13, the mask that starts at 1 and is shifted left in the routine at LA82A) and puts
    /// each bit it reads into the top of the byte while the earlier ones move down (CBU page B11, LA749).
    /// <para><b>A bit on the tape</b></para>
    /// A 0 is one cycle of 1200 Hz and a 1 is one cycle of 2400 Hz (TRM page 32; ITD page 213). So the time of a tape
    /// follows from its bits: 1/1200 second for each 0 and 1/2400 second for each 1.
    /// <para><b>What the bytes mean</b></para>
    /// The recorder plays any bytes. It reads their meaning only to find the names of the programs
    /// (TRM page 32; ITD pages 214 and 215):
    ///  - A leader of 128 bytes <c>$55</c>, then the name block, then a second leader, the data blocks and an end
    ///    block.
    ///  - Every block: one byte <c>$55</c>, the sync byte <c>$3C</c>, the block type (<c>$00</c> name,
    ///    <c>$01</c> data, <c>$FF</c> end of file), the length (0 to 255), the data, a checksum (the sum of the
    ///    data, the type and the length, its low eight bits), one byte <c>$55</c>.
    ///  - The name block has 15 bytes of data: eight characters of name, the file type (<c>$00</c> BASIC,
    ///    <c>$01</c> data, <c>$02</c> machine language), the ASCII flag, the gap flag, two bytes of start address
    ///    and two bytes of load address. Only the name is used here.
    /// A named place (<see cref="GetBlock"/>) is a name block with a good checksum, and it starts at the first byte
    /// of the leader in front of it, so that a load from there finds the leader. The blocks are looked for bit by
    /// bit and not byte by byte: the file is a row of bits, and nothing says a block starts on a byte of the file.
    /// <para><b>The signal</b></para>
    /// The file holds bits, not the shape of the wave, so the wave here has two levels: each bit is low for its
    /// first half and high for its second half.
    /// UNKNOWN: which half of a cycle is low at the computer's input. On the real machine it depends on the
    /// recorder: TRM figure 12 draws the output of the tape turned over "to indicate possible phase inversion by
    /// the tape recorder", and the ROM finds out by itself which edge it has (CBU page B12, CASON). CHOICE: low
    /// first. That is a recorder that does not turn the signal over: the computer's wave starts each bit going up
    /// (TRM figure 12, "D/A output"), and a positive input makes the input pin low (TRM page 32, the text on the
    /// zero crossing detector). The test <c>ReadBit_GivesTheTone_InCpuTime</c> of the Dragon depends on it.
    /// <para><b>Motor and keys</b></para>
    /// The computer switches the motor (TRM page 32, the relay; CBU page B12, bit 3 of <c>$FF21</c>). The tape
    /// moves while the play key is down and the motor is on. A tape that is put in has the play key down, as a
    /// recorder that stands ready beside the computer has.
    /// After the tape starts to move it gives no signal for a time the machine sets: the wait of its ROM after
    /// motor on. The file holds no silence, and on a real tape the silence in front of a leader is that wait: the
    /// ROM switches the motor on, waits, and only then writes the leader (CBU page B13, WRLDR: the call of LA7CA
    /// runs on into the loop at LA7D1 that counts the X register round once, 65536 turns of 8 CPU cycles, 0.586
    /// second), and it waits the same time before it listens (CBU page B13, CASON, through the same LA7CA). So a
    /// recorder that starts the same way both times gives the first bit of the leader when the ROM starts to
    /// listen. TRM page 32 calls the silence between the name block and the second leader "approximately 0.5
    /// seconds"; CCR page 11 gives 0.4 second as the turn on time of the recorder at record, less than the wait.
    /// UNKNOWN: the time a recorder needs to reach its speed at play; no document seen gives it.
    /// CHOICE: half a second for a machine that gives no time (the Dragon: its ROM waits $DA5C turns of the same
    /// loop, 0.4997 second). The tests with <c>MotorStart</c> in the Dragon and in this package depend on the half
    /// second.
    /// CHOICE: a bit that is cut by a stop is lost, and the tape goes on with the bit after it. No document says
    /// what a real tape gives there.
    /// <para><b>Recording</b></para>
    /// <see cref="CasTapeRecorder"/> turns the computer's output into bytes and hands them to
    /// <see cref="RecordByte"/>. They are kept in two cases: the record key is down, or the play key is down and
    /// the recorder has seen a whole byte come from the computer (<see cref="BeginRecording"/>), which is how a
    /// CSAVE works with no key pressed. A tape that is recorded on gives no signal and is moved by the recorded
    /// bytes only. When the motor stops, a tape with a file is written to its file and the list of named places is
    /// made again.
    /// <para><b>Time</b></para>
    /// Every method that takes a time takes the count of CPU cycles of the machine. Times in the past are not
    /// played again.
    /// <para><b>Threads</b></para>
    /// As <see cref="ITapeTransport"/> says: the state, the times, the name of the place, the record mode and the
    /// note may be read from any thread; everything else belongs to the machine's thread.
    /// </remarks>
    public sealed class CasTape : ITapeDeck, ITapeTransport
    {
        private static readonly NamedPlace[] s_noPlaces = Array.Empty<NamedPlace>();

        private readonly double _clockHz;

        // CPU cycles without signal after the tape starts to move: the wait the machine gave, or half a second
        // (see the class remarks, "Motor and keys").
        private readonly long _startCycles;

        // The tape: the first _length bytes of _bytes. _position is the byte that is fetched next, so while a byte
        // plays it is already counted.
        private byte[] _bytes = Array.Empty<byte>();
        private int _length;
        private int _position;
        private bool _mounted;
        private bool _readOnly;
        private string? _path;
        private string _saveProblem = string.Empty;
        private bool _unsaved;

        // The time before _position and of the whole tape, in TimeUnit parts of a second.
        private long _positionUnits;
        private long _lengthUnits;

        private NamedPlace[] _places = s_noPlaces;

        private bool _motor;
        private DeckKey _key;

        // True while the play key is down and the computer's output is kept (BeginRecording).
        private bool _taking;

        // The clock of the tape: the CPU cycle count of the machine plus the cycles added by SkipAhead.
        private long _now;
        private long _skipped;
        private long _cpuTick;

        // The lowest CPU cycle a level change is reported at; long.MinValue outside SkipAhead.
        private long _reportFloor = long.MinValue;

        // The tape moves and plays. _origin is the tape clock at which its signal starts, _units the time units
        // from there to the next change of level, _edge the tape clock of that change.
        private bool _running;
        private long _origin;
        private long _units;
        private long _edge;

        // The byte that is playing: its bits not yet begun, the next one in bit 0.
        private int _shift;
        private int _bitsLeft;

        // The bit that is playing: the length of each of its halves, and whether its high half comes next.
        private int _halfUnits;
        private bool _highNext;

        private float _level = StillLevel;
        private bool _high;

        // The time unit of the tape: 1/4800 second, half a cycle of 2400 Hz. A 1 bit is two of them, a 0 bit four
        // (TRM page 32: a 0 is one cycle of 1200 Hz, a 1 one cycle of 2400 Hz).
        private const double TimeUnitsPerSecond = 4800.0;
        private const int OneHalfUnits = 1;
        private const int ZeroHalfUnits = 2;

        // A byte of eight 0 bits; each 1 bit in a byte makes it two units shorter.
        private const int UnitsOfZeroByte = 8 * 2 * ZeroHalfUnits;

        // Bits a second of a tape with as many 0 bits as 1 bits: eight bits of $55 take 4/1200 + 4/2400 second.
        private const int MeanBitsPerSecond = 1600;

        // The levels of the signal: the parts of the full swing.
        private const float LowLevel = 0.0f;
        private const float StillLevel = 0.5f;
        private const float HighLevel = 1.0f;

        // The block format (TRM page 32; ITD page 214).
        private const int LeaderByte = 0x55;
        private const int SyncByte = 0x3C;
        private const int NameBlockType = 0x00;
        private const int NameBlockLength = 15;
        private const int NameLength = 8;

        // The 16 bits of a leader byte followed by the sync byte, the older bit lower.
        private const int LeaderThenSync = (SyncByte << 8) | LeaderByte;

        /// <summary>
        /// A change of the tape signal.
        /// </summary>
        /// <param name="level">
        /// The new level: 0 low, 1 high, 0.5 for no signal.
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle of the change.
        /// </param>
        public delegate void LevelChangedHandler(float level, long cpuTick);

        /// <summary>
        /// Makes a recorder with no tape in it.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The CPU clock of the machine in hertz: the times given to the recorder count its cycles.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="cpuClockHz"/> is not above 0.
        /// </exception>
        public CasTape(double cpuClockHz)
        {
            if (!(cpuClockHz > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(cpuClockHz), cpuClockHz, "The CPU clock must be above 0.");
            }

            _clockHz = cpuClockHz;
            _startCycles = (long)(cpuClockHz / 2.0);
        }

        /// <summary>
        /// Makes a recorder with no tape in it, for a machine whose ROM waits a known time after it has switched the
        /// motor on.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The CPU clock of the machine in hertz: the times given to the recorder count its cycles.
        /// </param>
        /// <param name="startSilenceCycles">
        /// The CPU cycles the tape gives no signal for after it starts to move: the wait of the machine's ROM after
        /// motor on (see the class remarks, "Motor and keys").
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="cpuClockHz"/> is not above 0, or <paramref name="startSilenceCycles"/> is below 0.
        /// </exception>
        public CasTape(double cpuClockHz, long startSilenceCycles)
            : this(cpuClockHz)
        {
            if (startSilenceCycles < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(startSilenceCycles), startSilenceCycles, "The silence cannot be below 0.");
            }

            _startCycles = startSilenceCycles;
        }

        /// <summary>
        /// Gets or sets who is told of each change of the signal while the tape is moved on, for the sound of the
        /// tape. Null for nobody.
        /// </summary>
        public LevelChangedHandler? LevelChanged { get; set; }

        /// <summary>
        /// Gets a value indicating whether a tape is in the recorder.
        /// </summary>
        public bool IsMounted => _mounted;

        /// <summary>
        /// Gets a value indicating whether the computer has the motor on.
        /// </summary>
        public bool MotorRunning => _motor;

        /// <summary>
        /// Gets a value indicating whether the tape moves and plays: the play key is down, the motor is on and the
        /// tape is not at its end. True also in the silence before the signal starts.
        /// </summary>
        public bool IsPlaying => _running;

        /// <summary>
        /// Gets a value indicating whether what the computer sends can be kept now: a tape that can be written is
        /// in, and the play key or the record key is down.
        /// </summary>
        public bool CanRecord => _mounted && !_readOnly && _key != DeckKey.None;

        /// <summary>
        /// Gets the level at the computer's input as the tape stands now: true for high. Asking does not move the
        /// tape.
        /// </summary>
        public bool InputLevel => _high;

        /// <summary>
        /// Gets the signal of the tape as it stands now: 0 low, 1 high, 0.5 for no signal.
        /// </summary>
        public float Level => _level;

        /// <summary>
        /// Gets the tape position as a number of bytes, the same as <see cref="Position"/>.
        /// </summary>
        public int DataOffset => _position;

        /// <inheritdoc/>
        public long Position
        {
            get => _position;
            set
            {
                if (!_mounted)
                {
                    return;
                }

                long length = _length;
                MoveTape((int)(value < 0 ? 0 : value > length ? length : value));
            }
        }

        /// <inheritdoc/>
        public long Length => _length;

        /// <summary>
        /// Gets the speed of a tape with as many 0 bits as 1 bits, in bits a second. The true time of a tape is
        /// <see cref="LengthSeconds"/>.
        /// </summary>
        public int BitsPerSecond => MeanBitsPerSecond;

        /// <inheritdoc/>
        public TapeDeckState State
        {
            get
            {
                if (!_mounted)
                {
                    return TapeDeckState.NoTape;
                }

                if (_motor && (_key == DeckKey.Record || _taking))
                {
                    return TapeDeckState.Recording;
                }

                if (_running)
                {
                    return TapeDeckState.Playing;
                }

                // A tape with nothing on it has no end to stand at: it waits for what the computer sends.
                int length = _length;
                if (length > 0 && _position >= length)
                {
                    return TapeDeckState.AtEnd;
                }

                return _key != DeckKey.None ? TapeDeckState.Waiting : TapeDeckState.Stopped;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the computer switches the motor: always true for this recorder.
        /// </summary>
        public bool MotorControlled => true;

        /// <inheritdoc/>
        public double PositionSeconds => _positionUnits / TimeUnitsPerSecond;

        /// <inheritdoc/>
        public double LengthSeconds => _lengthUnits / TimeUnitsPerSecond;

        /// <inheritdoc/>
        public string CurrentBlockName
        {
            get
            {
                NamedPlace[] places = _places;
                int position = _position;
                string name = string.Empty;
                for (int i = 0; i < places.Length && places[i].StartByte <= position; i++)
                {
                    name = places[i].Name;
                }

                return name;
            }
        }

        /// <inheritdoc/>
        public TapeRecordMode RecordMode => _mounted && !_readOnly ? TapeRecordMode.Key : TapeRecordMode.None;

        /// <inheritdoc/>
        public string Note
        {
            get
            {
                if (!_mounted)
                {
                    return string.Empty;
                }

                if (_readOnly)
                {
                    return "This tape is read-only: it is played, and nothing is recorded on it.";
                }

                string? path = _path;
                if (path == null)
                {
                    return "This tape has no file: what the computer records stays in memory.";
                }

                string problem = _saveProblem;
                if (problem.Length > 0)
                {
                    return "The recording could not be written to " + Path.GetFileName(path) + ": " + problem;
                }

                return "What the computer records is written to " + Path.GetFileName(path) + " when the computer stops the motor.";
            }
        }

        /// <inheritdoc/>
        public int BlockCount => _places.Length;

        #region The tape in the recorder

        /// <summary>
        /// Puts in a tape that has no file. What is recorded on it stays in memory.
        /// </summary>
        /// <param name="bytes">
        /// The bytes of the tape. The array is the tape from now on and is not copied: a recording that fits writes
        /// into it.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="bytes"/> is null.
        /// </exception>
        public void LoadFromBytes(byte[] bytes)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            PutIn(bytes, null, false);
        }

        /// <summary>
        /// Puts in the tape of a file. A recording is written back to the file when the motor stops.
        /// </summary>
        /// <param name="path">
        /// The file. It need not be there when the tape may be written: the tape is then empty and the first
        /// recording makes the file.
        /// </param>
        /// <param name="readOnly">
        /// True for a tape that is only played. A file the host marks read-only is only played as well.
        /// </param>
        /// <returns>
        /// True when the tape is in; false when the file could not be read, or is not there for a tape that is only
        /// played. The tape that was in stays then.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="path"/> is null.
        /// </exception>
        public bool AttachFile(string path, bool readOnly)
        {
            ArgumentNullException.ThrowIfNull(path);
            byte[] bytes;
            try
            {
                if (File.Exists(path))
                {
                    bytes = File.ReadAllBytes(path);
                }
                else if (readOnly)
                {
                    return false;
                }
                else
                {
                    bytes = Array.Empty<byte>();
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            PutIn(bytes, path, readOnly || HostImageFile.IsMarkedReadOnly(path));
            return true;
        }

        /// <summary>
        /// Takes the tape out. A recording that is not yet in its file is written first. The motor stays as the
        /// computer has it.
        /// </summary>
        public void UnloadCasette()
        {
            EndRecording();
            _mounted = false;
            _key = DeckKey.None;
            _bytes = Array.Empty<byte>();
            _length = 0;
            _position = 0;
            _positionUnits = 0;
            _lengthUnits = 0;
            _bitsLeft = 0;
            _path = null;
            _readOnly = false;
            _saveProblem = string.Empty;
            _places = s_noPlaces;
            Settle();
        }

        /// <summary>
        /// The reset of the machine: the motor is off and the tape is taken out.
        /// </summary>
        public void Reset()
        {
            UnloadCasette();
            _motor = false;
        }

        #endregion

        #region The computer's side

        /// <summary>
        /// The computer switches the motor on.
        /// </summary>
        /// <param name="cpuTick">
        /// The CPU cycle count now.
        /// </param>
        public void StartCasetteMotor(long cpuTick)
        {
            Sync(cpuTick);
            _motor = true;
            Settle();
        }

        /// <summary>
        /// The computer switches the motor off. A recording ends here: it is written to the file of the tape, and
        /// the named places are listed again.
        /// </summary>
        /// <param name="cpuTick">
        /// The CPU cycle count now.
        /// </param>
        public void StopCasetteMotor(long cpuTick)
        {
            Sync(cpuTick);
            _motor = false;
            EndRecording();
            Settle();
        }

        /// <summary>
        /// Moves the tape on to a time and tells <see cref="LevelChanged"/> of each change of the signal on the
        /// way.
        /// </summary>
        /// <param name="cpuTick">
        /// The CPU cycle count to move to.
        /// </param>
        public void MoveTo(long cpuTick)
        {
            Sync(cpuTick);
        }

        /// <summary>
        /// Moves the tape on to a time and reads the computer's input there.
        /// </summary>
        /// <param name="cpuTick">
        /// The CPU cycle count of the read.
        /// </param>
        /// <returns>
        /// True when the input is high. False when the tape gives no signal.
        /// </returns>
        public bool ReadBit(long cpuTick)
        {
            Sync(cpuTick);
            return _high;
        }

        /// <summary>
        /// Moves the tape on by CPU cycles that the machine does not spend, for a loader that does the work of ROM
        /// instructions without running them. The tape stays that much ahead of the CPU cycle count.
        /// </summary>
        /// <param name="cycles">
        /// The cycles to move on by; 0 or less does nothing.
        /// </param>
        public void SkipAhead(int cycles)
        {
            if (cycles <= 0)
            {
                return;
            }

            _skipped += cycles;

            // The changes inside the skipped stretch have no CPU cycle of their own: they are reported at the cycle
            // the CPU stands at.
            _reportFloor = _cpuTick;
            Advance(_now + cycles);
            _reportFloor = long.MinValue;
        }

        /// <summary>
        /// Says that what the computer sends is a recording, although only the play key is down: the tape goes back
        /// to where the recording began and plays no more until the motor stops.
        /// </summary>
        /// <param name="startPosition">
        /// The tape position, in bytes, at the first bit of the recording.
        /// </param>
        public void BeginRecording(long startPosition)
        {
            if (!CanRecord || !_motor || _taking)
            {
                return;
            }

            if (_key == DeckKey.Play)
            {
                _taking = true;
            }

            long length = _length;
            MoveTape((int)(startPosition < 0 ? 0 : startPosition > length ? length : startPosition));
        }

        /// <summary>
        /// Puts one recorded byte on the tape at the tape position and moves the tape on by it. A byte that was
        /// there is replaced; at the end the tape gets longer. Does nothing unless a recording is going on: the
        /// motor is on, and the record key is down or <see cref="BeginRecording"/> was called.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void RecordByte(byte value)
        {
            if (!_mounted || _readOnly || !_motor || !(_key == DeckKey.Record || _taking))
            {
                return;
            }

            int at = _position;
            if (at == _bytes.Length)
            {
                byte[] longer = new byte[at < 512 ? 1024 : at * 2];
                Array.Copy(_bytes, longer, at);
                _bytes = longer;
            }

            int units = UnitsOf(value);
            if (at < _length)
            {
                _lengthUnits += units - UnitsOf(_bytes[at]);
            }
            else
            {
                _lengthUnits += units;
                _length = at + 1;
            }

            _bytes[at] = value;
            _positionUnits += units;
            _position = at + 1;
            _unsaved = true;
        }

        /// <summary>
        /// Winds the tape back to its start.
        /// </summary>
        /// <returns>
        /// True when a tape is in the recorder.
        /// </returns>
        public bool RewindCasette()
        {
            if (!_mounted)
            {
                return false;
            }

            MoveTape(0);
            return true;
        }

        #endregion

        #region The keys

        /// <inheritdoc/>
        public void Play()
        {
            if (!_mounted)
            {
                return;
            }

            EndRecording();
            _key = DeckKey.Play;
            Settle();
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (!_mounted)
            {
                return;
            }

            EndRecording();
            _key = DeckKey.None;
            Settle();
        }

        /// <inheritdoc/>
        public void Record()
        {
            if (RecordMode != TapeRecordMode.Key)
            {
                return;
            }

            _taking = false;
            _key = DeckKey.Record;
            Settle();
        }

        /// <inheritdoc cref="ITapeTransport.Rewind"/>
        public void Rewind()
        {
            RewindCasette();
        }

        /// <inheritdoc/>
        public void WindToEnd()
        {
            if (_mounted)
            {
                MoveTape(_length);
            }
        }

        /// <summary>
        /// Moves the tape to the start of the byte that plays at a time: the tape is a row of bytes, and a load
        /// can only start at one.
        /// </summary>
        /// <param name="seconds">
        /// Seconds of tape from the start. A value below 0 is taken as 0, a value past the end as the end.
        /// </param>
        public void SeekSeconds(double seconds)
        {
            if (!_mounted)
            {
                return;
            }

            double wanted = seconds > 0 ? seconds * TimeUnitsPerSecond : 0;
            byte[] bytes = _bytes;
            int length = _length;
            long units = 0;
            int at = 0;
            while (at < length)
            {
                long after = units + UnitsOf(bytes[at]);
                if (after > wanted)
                {
                    break;
                }

                units = after;
                at++;
            }

            MoveTape(at);
        }

        /// <inheritdoc/>
        public TapeBlockInfo GetBlock(int index)
        {
            NamedPlace[] places = _places;
            if (index < 0 || index >= places.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The tape has no named place with this number.");
            }

            return new TapeBlockInfo(places[index].Name, places[index].StartUnits / TimeUnitsPerSecond);
        }

        /// <inheritdoc/>
        public void SeekBlock(int index)
        {
            NamedPlace[] places = _places;
            if (index < 0 || index >= places.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The tape has no named place with this number.");
            }

            MoveTape(places[index].StartByte);
        }

        #endregion

        // The time one byte takes on the tape, in time units: each of its 1 bits is half as long as a 0 bit.
        private static int UnitsOf(byte value) => UnitsOfZeroByte - (2 * OneHalfUnits * BitOperations.PopCount(value));

        // One bit of the tape, counted from the first bit of the first byte.
        private static int BitAt(byte[] bytes, long bit) => (bytes[bit >> 3] >> (int)(bit & 7)) & 1;

        // The eight bits from a bit on as the computer reads them into a byte: the first into bit 0.
        private static int ByteAt(byte[] bytes, long bit)
        {
            int index = (int)(bit >> 3);
            int shift = (int)(bit & 7);
            int value = bytes[index] >> shift;
            if (shift != 0)
            {
                value |= bytes[index + 1] << (8 - shift);
            }

            return value & 0xFF;
        }

        // The name of a name block: its first eight bytes, without the spaces that fill it up.
        private static string NameAt(byte[] bytes, long bit)
        {
            Span<char> name = stackalloc char[NameLength];
            int used = 0;
            for (int i = 0; i < NameLength; i++)
            {
                int code = ByteAt(bytes, bit + (8L * i));
                name[i] = code >= 0x20 && code < 0x7F ? (char)code : '?';
                if (code != 0x20)
                {
                    used = i + 1;
                }
            }

            return new string(name.Slice(0, used));
        }

        // Finds the name blocks of a tape. See "What the bytes mean" in the class remarks for the layout.
        private static NamedPlace[] FindPlaces(byte[] bytes, int length)
        {
            List<NamedPlace>? found = null;
            long bits = 8L * length;

            // Header bits: type and length. Then the data and the checksum.
            const int HeaderBits = 16;
            int window = 0;
            long bit = 0;

            // The time before the byte unitsAt, which only moves forward: the places come in the order of the tape.
            long units = 0;
            int unitsAt = 0;
            while (bit < bits)
            {
                window = (window >> 1) | (BitAt(bytes, bit) << 15);
                bit++;
                if (window != LeaderThenSync || bit + HeaderBits > bits)
                {
                    continue;
                }

                int type = ByteAt(bytes, bit);
                int count = ByteAt(bytes, bit + 8);
                long data = bit + HeaderBits;
                long end = data + (8L * count) + 8;
                if (end > bits)
                {
                    continue;
                }

                int sum = type + count;
                for (int i = 0; i < count; i++)
                {
                    sum += ByteAt(bytes, data + (8L * i));
                }

                if ((sum & 0xFF) != ByteAt(bytes, end - 8))
                {
                    continue;
                }

                if (type == NameBlockType && count == NameBlockLength)
                {
                    int start = LeaderStart(bytes, bit - 16);
                    while (unitsAt < start)
                    {
                        units += UnitsOf(bytes[unitsAt]);
                        unitsAt++;
                    }

                    found ??= new List<NamedPlace>();
                    found.Add(new NamedPlace(NameAt(bytes, data), start, units));
                }

                // A whole good block: what is inside it is data, not the start of another block.
                bit = end;
                window = 0;
            }

            return found == null ? s_noPlaces : found.ToArray();
        }

        // The byte a load of a block starts at: the first whole byte of the leader in front of the block. A leader
        // is bits that change every time, so it reaches back as far as each bit differs from the one after it.
        private static int LeaderStart(byte[] bytes, long leaderByteBit)
        {
            long first = leaderByteBit;
            while (first > 0 && BitAt(bytes, first - 1) != BitAt(bytes, first))
            {
                first--;
            }

            long whole = (first + 7) >> 3;
            return (int)((whole << 3) > leaderByteBit ? leaderByteBit >> 3 : whole);
        }

        private void PutIn(byte[] bytes, string? path, bool readOnly)
        {
            EndRecording();
            _bytes = bytes;
            _length = bytes.Length;
            _path = path;
            _readOnly = readOnly;
            _saveProblem = string.Empty;
            _mounted = true;
            _key = DeckKey.Play;
            long units = 0;
            for (int i = 0; i < bytes.Length; i++)
            {
                units += UnitsOf(bytes[i]);
            }

            _lengthUnits = units;
            _places = FindPlaces(bytes, bytes.Length);
            MoveTape(0);
        }

        // Puts the tape at a byte. The keys stay as they are: a tape that played goes on from the new place.
        private void MoveTape(int position)
        {
            byte[] bytes = _bytes;
            long units = 0;
            for (int i = 0; i < position; i++)
            {
                units += UnitsOf(bytes[i]);
            }

            _position = position;
            _positionUnits = units;
            _bitsLeft = 0;
            if (_running && _now >= _origin)
            {
                // The signal goes on from here with a new bit; before its start (the silence) nothing changes.
                _origin = _now;
                _units = 0;
                _edge = _now;
                _highNext = false;
            }

            Settle();
        }

        // Ends a recording: the computer's output is no longer kept without the record key, the tape goes to its
        // file, and the named places are listed again.
        private void EndRecording()
        {
            _taking = false;
            if (!_unsaved)
            {
                return;
            }

            _unsaved = false;
            _places = FindPlaces(_bytes, _length);
            string? path = _path;
            if (path == null || _readOnly)
            {
                return;
            }

            try
            {
                using FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                file.Write(_bytes, 0, _length);
                _saveProblem = string.Empty;
            }
            catch (IOException e)
            {
                _saveProblem = e.Message;
            }
            catch (UnauthorizedAccessException e)
            {
                _saveProblem = e.Message;
            }
        }

        // Starts or stops the run of the tape after a key, the motor or the tape changed.
        private void Settle()
        {
            bool run = _mounted && _motor && _key == DeckKey.Play && !_taking && (_position < _length || _bitsLeft > 0);
            if (run == _running)
            {
                return;
            }

            if (run)
            {
                _running = true;
                _origin = _now + _startCycles;
                _units = 0;
                _edge = _origin;
                _highNext = false;
            }
            else
            {
                EndRun(_now);
            }
        }

        // The tape stands still from a time on. A bit that was playing is lost (CHOICE, see the class remarks).
        private void EndRun(long at)
        {
            _running = false;
            _highNext = false;
            SetLevel(StillLevel, at);
        }

        // Takes a time from the machine. The tape clock only goes forward while the tape runs; a tape that stands
        // still takes any time, so a machine whose cycle count starts again is followed.
        private void Sync(long cpuTick)
        {
            _cpuTick = cpuTick;
            long to = cpuTick + _skipped;
            if (to > _now)
            {
                Advance(to);
            }
            else if (!_running)
            {
                _now = to;
            }
        }

        // Plays the tape up to a time of the tape clock. With no change of level on the way this is one comparison.
        private void Advance(long to)
        {
            while (_running && _edge <= to)
            {
                long at = _edge;
                if (_highNext)
                {
                    _highNext = false;
                    SetLevel(HighLevel, at);
                }
                else
                {
                    if (_bitsLeft == 0)
                    {
                        if (_position >= _length)
                        {
                            EndRun(at);
                            break;
                        }

                        byte next = _bytes[_position];
                        _shift = next;
                        _bitsLeft = 8;
                        _positionUnits += UnitsOf(next);
                        _position++;
                    }

                    _halfUnits = (_shift & 1) != 0 ? OneHalfUnits : ZeroHalfUnits;
                    _shift >>= 1;
                    _bitsLeft--;
                    _highNext = true;
                    SetLevel(LowLevel, at);
                }

                // Counted from the start of the signal each time, so the tones do not drift. A change between two
                // CPU cycles is seen at the cycle after it.
                _units += _halfUnits;
                _edge = _origin + (long)Math.Ceiling(_units * _clockHz / TimeUnitsPerSecond);
            }

            _now = to;
        }

        private void SetLevel(float level, long at)
        {
            if (level == _level)
            {
                return;
            }

            _level = level;
            _high = level > StillLevel;
            LevelChangedHandler? told = LevelChanged;
            if (told != null)
            {
                long cpuTick = at - _skipped;
                told(level, cpuTick < _reportFloor ? _reportFloor : cpuTick);
            }
        }

        // The key of the recorder that is down.
        private enum DeckKey
        {
            None,
            Play,
            Record,
        }

        // One name block of the tape: its name, the byte its leader starts at, and the time before that byte.
        private readonly struct NamedPlace
        {
            public readonly string Name;
            public readonly int StartByte;
            public readonly long StartUnits;

            public NamedPlace(string name, int startByte, long startUnits)
            {
                Name = name;
                StartByte = startByte;
                StartUnits = startUnits;
            }
        }
    }
}
