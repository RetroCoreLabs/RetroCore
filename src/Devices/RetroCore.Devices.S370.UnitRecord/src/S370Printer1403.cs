//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The 1403 models that attach to a 2821 (GA24-3312-9 page 31).
    /// </summary>
    public enum S370Printer1403Model
    {
        /// <summary>
        /// 1403-2: 132 positions, 600 lines per minute.
        /// </summary>
        Model2 = 2,

        /// <summary>
        /// 1403-3: 132 positions, 1100 lines per minute.
        /// </summary>
        Model3 = 3,

        /// <summary>
        /// 1403-N1: 132 positions, 1100 lines per minute, acoustic covers.
        /// </summary>
        ModelN1 = 1,

        /// <summary>
        /// 1403-7: 120 positions, 600 lines per minute, single-speed carriage.
        /// </summary>
        Model7 = 7,
    }

    /// <summary>
    /// The IBM 1403 Printer on a 2821 Control Unit, without the Universal Character Set feature:
    /// write with or without spacing or skipping after printing, immediate space and skip, sense.
    /// </summary>
    /// <remarks>
    /// <para>Source: GA24-3312-9 "Printers", pages 30-41 and 58.1-58.2 (timing), and the 1403
    /// component description GA24-3073-8 for the carriage tape.</para>
    /// <para><b>Commands</b> (page 35): write 0000 0001 (no space), modifier bits 0-4 give space
    /// 1-3 lines (0000 1001, 0001 0001, 0001 1001) or skip to channel 1-12 (1000 1001 to 1110 0001)
    /// after printing; control 0000 0011 is the no-op, the same modifiers give space or skip
    /// immediately (0000 1011 to 1110 0011); 0000 0100 sense. Any other code, and the UCS commands
    /// of the uninstalled feature, give command reject (page 36 sense bit 0).</para>
    /// <para><b>Ending</b>: a write gives channel end when the buffer is loaded and device end at
    /// the mechanical end of printing and carriage motion (page 34). A control command gives
    /// channel end at initial selection and device end after the carriage motion. A carriage space
    /// that senses channel 12 adds unit exception; one that senses channel 9 adds unit check with
    /// sense bit 7 (pages 36-37). Neither is set by a skip.</para>
    /// <para><b>Diagnostics</b> (page 42): the diagnostic read (0000 0010) sends the print buffer as
    /// it was written. Without the UCS feature the manual returns it in the six-bit print code
    /// (C B A 8 4 2 1); no book has the table from EBCDIC to that code, so the bytes come back as
    /// with the UCS feature, "identical to that transmitted on the write command" (reference
    /// behaviour, no IBM source found for the table). The diagnostic write (---- -101) loads the
    /// buffer, prints nothing and gives device end after one print scan.</para>
    /// <para><b>Runaway carriage</b>: a skip to a channel with no hole in the tape never finds one.
    /// The printer goes not ready and the device end carries unit check (sense: intervention
    /// required) (reference behaviour, no IBM source found). The operator presses start to go on.</para>
    /// <para><b>Not built</b>: the UCS and selective tape listing features,
    /// bus-out parity, hammer and sync checks, end of forms.</para>
    /// </remarks>
    public sealed class S370Printer1403 : S370UnitRecordDevice, IDisposable
    {
        private readonly S370Printer1403Model _model;
        private readonly S370PrinterOutput _output = new S370PrinterOutput();
        private readonly byte[] _buffer = new byte[BufferSize];

        private S370FormsControl _tape = S370FormsControl.Standard66();
        private bool _ready;
        private byte _sense;

        // Page 35: a skip immediate to the channel the tape is already at moves only when a write
        // without spacing was accepted since the last command that moved the carriage.
        private bool _writeWithoutSpaceSinceMotion;

        // The carriage settles for 15.7 ms after device end (page 58.1); printing and carriage
        // motion cannot begin before this time.
        private long _settledAt = long.MinValue;

        /// <summary>
        /// Print buffer size: 132 positions on every model, the 1403-7 included (page 35).
        /// </summary>
        public const int BufferSize = 132;

        /// <summary>
        /// Sense bit 0: command reject.
        /// </summary>
        public const byte SenseCommandReject = 0x80;

        /// <summary>
        /// Sense bit 1: intervention required.
        /// </summary>
        public const byte SenseInterventionRequired = 0x40;

        /// <summary>
        /// Sense bit 2: bus-out check.
        /// </summary>
        public const byte SenseBusOutCheck = 0x20;

        /// <summary>
        /// Sense bit 3: equipment check.
        /// </summary>
        public const byte SenseEquipmentCheck = 0x10;

        /// <summary>
        /// Sense bit 4: data check.
        /// </summary>
        public const byte SenseDataCheck = 0x08;

        /// <summary>
        /// Sense bit 7: channel 9 sensed during the previous carriage space.
        /// </summary>
        public const byte SenseChannel9 = 0x01;

        /// <summary>
        /// Sense command.
        /// </summary>
        public const byte CommandSense = 0x04;

        /// <summary>
        /// No-op (a control command with no modifier).
        /// </summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>
        /// Write without spacing.
        /// </summary>
        public const byte CommandWrite = 0x01;

        /// <summary>
        /// Write and space 1 line after printing.
        /// </summary>
        public const byte CommandWriteSpace1 = 0x09;

        /// <summary>
        /// Write and skip to channel 1 after printing.
        /// </summary>
        public const byte CommandWriteSkip1 = 0x89;

        /// <summary>
        /// Skip to channel 1 immediately.
        /// </summary>
        public const byte CommandSkip1Immediate = 0x8B;

        /// <summary>
        /// Space 1 line immediately.
        /// </summary>
        public const byte CommandSpace1Immediate = 0x0B;

        /// <summary>
        /// Carriage settling time after device end (page 58.1: 15.7 ms).
        /// </summary>
        public const long SettlingNanoseconds = 15_700_000;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370Printer1403"/> class: not ready, the
        /// standard 66-line tape, paper at line 1.
        /// </summary>
        /// <param name="model">
        /// The 1403 model.
        /// </param>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370Printer1403(S370Printer1403Model model, S370UnitRecordClock clock)
            : base(clock)
        {
            _model = model;
        }

        /// <inheritdoc/>
        public override ushort DeviceType => 0x1403;

        /// <summary>
        /// Gets the model.
        /// </summary>
        public S370Printer1403Model Model => _model;

        /// <summary>
        /// Gets the host side of the paper.
        /// </summary>
        public S370PrinterOutput Output => _output;

        /// <summary>
        /// Gets or sets the carriage control tape. Setting it puts the paper at line 1 of the new
        /// form.
        /// </summary>
        public S370FormsControl Tape
        {
            get => _tape;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _tape = value;
                _tape.Line = 1;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the printer is ready.
        /// </summary>
        public bool Ready => _ready;

        /// <summary>
        /// Gets the sense byte as the next sense command would send it.
        /// </summary>
        public byte Sense => (byte)(_sense | (_ready ? 0 : SenseInterventionRequired));

        /// <inheritdoc/>
        protected override string SenseForLog() => Sense.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Gets the print positions of this model (120 on the 1403-7, 132 on the others).
        /// </summary>
        public int PrintPositions => _model == S370Printer1403Model.Model7 ? 120 : 132;

        /// <summary>
        /// Gets the rated speed in lines per minute (page 31, without the UCS feature).
        /// </summary>
        public int LinesPerMinute => _model == S370Printer1403Model.Model2 || _model == S370Printer1403Model.Model7 ? 600 : 1100;

        /// <summary>
        /// Gets the minimum print time (page 58.1 table: 600 lpm 81.6 ms, 1100 lpm 35.7 ms).
        /// </summary>
        public long PrintNanoseconds => LinesPerMinute == 600 ? 81_600_000 : 35_700_000;

        /// <summary>
        /// Gets the pre-energize time X overlapped with printing before carriage motion (page
        /// 58.1: 3.3 ms for the 1403-2 and 1403-7, 2.9 ms for the 1403-3 and 1403-N1).
        /// </summary>
        public long PreEnergizeNanoseconds => _model == S370Printer1403Model.Model2 || _model == S370Printer1403Model.Model7 ? 3_300_000 : 2_900_000;

        /// <summary>
        /// The start key: the printer becomes ready and gives device end (page 37, combination 2).
        /// </summary>
        public void PressStart()
        {
            if (_ready)
            {
                return;
            }

            _ready = true;
            RaiseReadyDeviceEnd();
        }

        /// <summary>
        /// The stop key: the printer is not ready (intervention required, page 37).
        /// </summary>
        public void PressStop() => _ready = false;

        /// <summary>
        /// Send the paper to a TCP port as well (<see cref="S370PrinterSocket"/>): from now on the
        /// printer is ready only while a client is connected, as a Hercules sockdev printer.
        /// </summary>
        /// <param name="socket">
        /// The port, started or not.
        /// </param>
        public void AttachSocket(S370PrinterSocket socket)
        {
            ArgumentNullException.ThrowIfNull(socket);
            _output.Socket = socket;
            socket.Wake = WakeFromHost;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A client connecting presses the start key, one leaving presses stop (see
        /// <see cref="S370PrinterSocket"/> for what Hercules does).
        /// </remarks>
        protected override void OnClock()
        {
            S370PrinterSocket? socket = _output.Socket;
            if (socket == null)
            {
                return;
            }

            while (socket.TryTakeChange(out bool connected))
            {
                if (connected)
                {
                    PressStart();
                }
                else
                {
                    PressStop();
                }
            }
        }

        /// <inheritdoc/>
        protected override long NextOwnWork(long now)
            => _output.Socket != null && _output.Socket.HasChange ? now : long.MaxValue;

        /// <summary>
        /// Close the host file.
        /// </summary>
        public void Dispose() => _output.Dispose();

        /// <summary>
        /// Carriage motion time for a move of <paramref name="lines"/> lines (page 58.1): 6 ms for
        /// the first line, 5.0 ms for each further line up to 8, 2.3 ms for each line beyond 8
        /// (5 ms on the 1403-7, whose carriage has one speed).
        /// </summary>
        /// <param name="lines">
        /// Lines moved, 1 or more.
        /// </param>
        /// <returns>
        /// The time, nanoseconds.
        /// </returns>
        public long CarriageMotionNanoseconds(int lines)
        {
            if (lines <= 0)
            {
                return 0;
            }

            long t = 6_000_000;
            int upTo8 = lines < 8 ? lines : 8;
            t += (upTo8 - 1) * 5_000_000L;
            if (lines > 8)
            {
                long beyond = _model == S370Printer1403Model.Model7 ? 5_000_000L : 2_300_000L;
                t += (lines - 8) * beyond;
            }

            return t;
        }

        /// <summary>
        /// Gets the time of one print scan. GA24-3312-9 (the universal character set pages): "48
        /// scan-times are required to present each character of the 48-character set to each print
        /// position", so one scan is a 48th of the print time (derived; page 42 gives no time).
        /// </summary>
        public long ScanNanoseconds => PrintNanoseconds / 48;

        /// <inheritdoc/>
        protected override S370UnitStatus RejectCommand()
        {
            _sense = SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus SelectCommand(byte command)
        {
            if (command == CommandSense)
            {
                // Sense is accepted when not ready (page 38, combination 3: IR for "any command
                // other than sense").
                return S370UnitStatus.None;
            }

            if (!_ready)
            {
                return S370UnitStatus.UnitCheck;
            }

            if (command == CommandNoOp)
            {
                // "When this command is accepted, the 2821 immediately returns device-end and
                // channel-end status" (page 35).
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            // Page 36: sense bits other than intervention required are reset by acceptance of any
            // new command other than sense, Test I/O or no-op.
            _sense = 0;
            int low3 = command & 0x07;
            int modifier = command >> 3;
            if (low3 == 0x01 && IsValidModifier(modifier))
            {
                return S370UnitStatus.None;
            }

            if (low3 == 0x03 && IsValidModifier(modifier))
            {
                // Immediate carriage control: channel end at initial selection, device end after
                // the motion (page 34).
                StartCarriage(modifier, true, false);
                return S370UnitStatus.ChannelEnd;
            }

            if (command == 0x02)
            {
                // GA24-3312-9 page 42, diagnostic read. Without the UCS feature the buffer comes back
                // in the six-bit print code (C B A 8 4 2 1 in bits 1-7); the print translator from
                // EBCDIC to that code is not given in GA24-3312-9, A24-3312-7, GA24-3073-8 or
                // SY24-3395-3, and the 2821 maintenance diagrams Y24-3503-0 (UDC-6 "Printer Data
                // Flow", PDF page 50) show the translator as one box, "PRINT TRANSLATE", logic
                // pages 33.33.26-27, which are not in that book. See the class remarks for what
                // is sent.
                return S370UnitStatus.None;
            }

            if (low3 == 0x05 && IsValidModifier(modifier))
            {
                // Page 42: diagnostic write (---- -101), one print scan, no printing or carriage
                // movement. Its device end comes after that scan; see ScanNanoseconds.
                return S370UnitStatus.None;
            }

            _sense = SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            if (command == CommandSense)
            {
                data.TryPutByte(Sense);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            if (command == 0x02)
            {
                for (int i = 0; i < BufferSize; i++)
                {
                    if (!data.TryPutByte(_buffer[i]))
                    {
                        break;
                    }
                }

                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            bool diagnosticWrite = (command & 0x07) == 0x05;
            if ((command & 0x07) != 0x01 && !diagnosticWrite)
            {
                throw new InvalidOperationException("1403 command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            // Load the buffer: ends at the channel's stop or when 132 bytes are in (page 34).
            // Positions not loaded stay blank.
            int n = 0;
            while (n < BufferSize && data.TryTakeByte(out byte b))
            {
                _buffer[n] = b;
                n++;
            }

            for (int i = n; i < BufferSize; i++)
            {
                _buffer[i] = 0x40;
            }

            if (diagnosticWrite)
            {
                ScheduleDeviceEnd(Now + ScanNanoseconds, S370UnitStatus.None);
                return S370UnitStatus.ChannelEnd;
            }

            _output.PrintLine(new ReadOnlySpan<byte>(_buffer, 0, PrintPositions));
            int modifier = command >> 3;
            if (modifier == 0)
            {
                _writeWithoutSpaceSinceMotion = true;
            }

            StartCarriage(modifier, false, true);
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// True for the modifier values of page 35: 0 none, 1-3 space, 0x11-0x1C skip to
        /// channel 1-12.
        /// </summary>
        /// <param name="modifier">
        /// Command bits 0-4.
        /// </param>
        /// <returns>
        /// True when defined.
        /// </returns>
        private static bool IsValidModifier(int modifier) => modifier <= 3 || (modifier >= 0x11 && modifier <= 0x1C);

        /// <summary>
        /// Move the carriage as the modifier says, write the motion to the host paper, and
        /// schedule device end.
        /// </summary>
        /// <param name="modifier">
        /// Command bits 0-4.
        /// </param>
        /// <param name="immediate">
        /// True for a control command, false for a write.
        /// </param>
        /// <param name="printed">
        /// True when a line was printed first.
        /// </param>
        private void StartCarriage(int modifier, bool immediate, bool printed)
        {
            long now = Now;
            long start = now > _settledAt ? now : _settledAt;
            int lines = 0;
            bool runaway = false;
            bool space = modifier >= 1 && modifier <= 3;
            if (space)
            {
                lines = modifier;
            }
            else if (modifier >= 0x11)
            {
                int channel = modifier - 0x10;
                bool atChannel = _tape.HasChannel(_tape.Line, channel);
                if (immediate && atChannel && !_writeWithoutSpaceSinceMotion)
                {
                    // Page 35: "Carriage movement for the skip-immediate command occurs only if a
                    // write (with no automatic spacing) ... is accepted between the last command
                    // that caused carriage operation and the skip-immediate command."
                    lines = 0;
                }
                else
                {
                    lines = _tape.LinesToChannel(channel);
                    if (lines == 0)
                    {
                        // A runaway carriage: GA24-3312-9 pages 35-37 and 42-43 and GA24-3073-8 do
                        // not give what the control unit reports. See the class remarks.
                        runaway = true;
                    }
                }
            }

            S370UnitStatus extra = S370UnitStatus.None;
            if (runaway)
            {
                _ready = false;
                extra = S370UnitStatus.UnitCheck;
            }

            for (int i = 0; i < lines; i++)
            {
                bool newForm = _tape.Step();
                _output.LineMoved(newForm);
                if (space)
                {
                    // Pages 36-37: channel 12 gives unit exception, channel 9 unit check with sense
                    // bit 7, "set only on a carriage space operation (not on a carriage skip)".
                    if (_tape.HasChannel(_tape.Line, 12))
                    {
                        extra |= S370UnitStatus.UnitException;
                    }

                    if (_tape.HasChannel(_tape.Line, 9))
                    {
                        extra |= S370UnitStatus.UnitCheck;
                        _sense |= SenseChannel9;
                    }
                }
            }

            if (lines > 0)
            {
                _writeWithoutSpaceSinceMotion = false;
            }

            // Page 58.1: channel end to device end = print time + carriage motion time - X, plus
            // 3 ms for double or triple spacing; a write without motion takes the print time.
            long duration = 0;
            if (printed)
            {
                duration = PrintNanoseconds;
                if (lines > 0)
                {
                    duration += CarriageMotionNanoseconds(lines) - PreEnergizeNanoseconds;
                }
            }
            else
            {
                duration = CarriageMotionNanoseconds(lines);
            }

            if (printed && space && lines >= 2)
            {
                duration += 3_000_000;
            }

            long deviceEnd = start + duration;
            _settledAt = lines > 0 ? deviceEnd + SettlingNanoseconds : deviceEnd;
            ScheduleDeviceEnd(deviceEnd, extra);
        }
    }
}
