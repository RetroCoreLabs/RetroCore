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
    /// The IBM 3211 Printer on a 3811 Control Unit: 132 print positions, 2000 lines per minute
    /// with a 48-graphic train, the forms control buffer (FCB) instead of a carriage tape, and the
    /// universal character set buffer (UCSB).
    /// </summary>
    /// <remarks>
    /// <para>Source: IBM 3211 Printer and 3811 Control Unit Component Description GA24-3543-0
    /// (June 1970), "Programming Information", pages 10-23, and "Carriage Performance", page 8.</para>
    /// <para><b>Commands</b> (Figures 6-8): the write and carriage control codes are those of the
    /// 1403; also load UCSB (FB), fold (43), unfold (23), load FCB (63), block data check (73),
    /// allow data check (7B), read PLB (02), read UCSB (0A), read FCB (12), raise cover (6B), sense
    /// (04, six bytes), no-op (03). Any other code gives command reject.</para>
    /// <para><b>FCB</b> (pages 10-11, 14): one byte per line, channel code 1-12 in bits 4-7, the
    /// flag bit (bit 3) on position 1 for 8 lines per inch and on the last line for the end of the
    /// form. An invalid code, or a load that ends without the end-of-form flag, gives unit check
    /// with load check (sense byte 0 bit 6); the FCB then keeps its old contents (a chosen value,
    /// the manual does not say what it holds).</para>
    /// <para><b>UCSB</b> (page 10): 432 positions loaded in train order. Once loaded, a print
    /// position whose code is not in the UCSB is not printed and, unless block data check is on,
    /// gives data check with print check (sense byte 0 bit 4, byte 1 bit 1). With fold on, bits 0
    /// and 1 are ignored in the compare (page 14). Before the first load UCSB no compare is made: a
    /// chosen value, the manual gives no power-on contents.</para>
    /// <para><b>Diagnostic commands</b> (page 16): check read (06) sends one check byte per PLB
    /// position: bit 5 (print line complete) where a print compare was completed or the PLB held
    /// a blank or null code; bits 6 and 7 (print error, parity) are never set here, there being no
    /// parity or hammer to fail. Diagnostic write (05) loads the PLB like a write without spacing
    /// and does not print. Diagnostic gate (0E) is immediate; a check read right after it sends
    /// the forms control address register (one byte).</para>
    /// <para>A carriage control, a write or a diagnostic write right after a diagnostic gate runs as
    /// the ordinary command: what page 16 adds (carriage scan signals on the sense lines, time
    /// measurements) has no values in GA24-3543-0 (reference behaviour, no IBM source found). Skip
    /// to channel 0 (83) releases a carriage operation that command retry suppressed (pages 13 and
    /// 23-24); command retry never happens here, so there is nothing to release and it ends with
    /// channel end and device end (reference behaviour, no IBM source found).</para>
    /// <para><b>Not built</b>: command retry, the 150-position feature,
    /// bus-out parity, hammer, sync, platen and ribbon checks.</para>
    /// </remarks>
    public sealed class S370Printer3211 : S370UnitRecordDevice, IDisposable
    {
        // GA24-3543-0 page 8, 6 lines per inch, index = lines moved (1..10), nanoseconds.
        // The table is a poor scan; the column alignment is our reading of it: the 6 lpi values
        // step 5.6 ms per line (8.75, 14.4, 20.0 ...) and the 8 lpi values 4.2 ms.
        private static readonly long[] s_carriage6 =
        {
            0, 8_750_000, 14_400_000, 20_000_000, 25_600_000, 31_200_000, 36_800_000, 42_400_000, 44_500_000, 44_500_000, 45_600_000,
        };

        // The same table, 8 lines per inch.
        private static readonly long[] s_carriage8 =
        {
            0, 8_750_000, 11_800_000, 16_000_000, 20_200_000, 24_400_000, 28_600_000, 32_800_000, 35_000_000, 35_000_000, 34_000_000,
        };

        private readonly S370PrinterOutput _output = new S370PrinterOutput();
        private readonly byte[] _plb = new byte[BufferSize];
        private readonly byte[] _ucsb = new byte[UcsbSize];
        private readonly byte[] _sense = new byte[6];

        /// <inheritdoc/>
        protected override string SenseForLog() => S370ChannelLog.Bytes(_sense, 0, _sense.Length, _sense.Length);

        private S370FormsControl _fcb = S370FormsControl.Standard66();
        private bool _ready;
        private bool _ucsbLoaded;
        private bool _folded;
        private bool _blockDataCheck;

        // Page 16: one check byte per PLB position, as the check read sends it. CHOSEN: all
        // zero before the first write (the manual gives no power-on contents).
        private readonly byte[] _checkPlanes = new byte[BufferSize];

        // Page 16: a diagnostic gate modifies the command after it. CHOSEN: only the next
        // command other than sense and no-op; the manual does not say how long it lasts.
        private bool _gate;

        // The check read now accepted came right after a diagnostic gate.
        private bool _checkReadGated;

        // Earliest start of the next carriage immediate command (page 8 note: "The time between
        // consecutive carriage immediate commands is carriage time plus 11.5 ms").
        private long _nextImmediateAt = long.MinValue;

        /// <summary>
        /// Print line buffer positions (page 10).
        /// </summary>
        public const int BufferSize = 132;

        /// <summary>
        /// Universal character set buffer positions (page 10).
        /// </summary>
        public const int UcsbSize = 432;

        /// <summary>
        /// Sense byte 0 bit 0: command reject.
        /// </summary>
        public const byte Sense0CommandReject = 0x80;

        /// <summary>
        /// Sense byte 0 bit 1: intervention required.
        /// </summary>
        public const byte Sense0InterventionRequired = 0x40;

        /// <summary>
        /// Sense byte 0 bit 4: data check.
        /// </summary>
        public const byte Sense0DataCheck = 0x08;

        /// <summary>
        /// Sense byte 0 bit 6: load check.
        /// </summary>
        public const byte Sense0LoadCheck = 0x02;

        /// <summary>
        /// Sense byte 0 bit 7: channel 9 sensed during a carriage space.
        /// </summary>
        public const byte Sense0Channel9 = 0x01;

        /// <summary>
        /// Sense byte 1 bit 1: print check.
        /// </summary>
        public const byte Sense1PrintCheck = 0x40;

        /// <summary>
        /// Sense byte 1 bit 3: line position (a skip found no matching channel code).
        /// </summary>
        public const byte Sense1LinePosition = 0x10;

        /// <summary>
        /// Load FCB command.
        /// </summary>
        public const byte CommandLoadFcb = 0x63;

        /// <summary>
        /// Load UCSB command.
        /// </summary>
        public const byte CommandLoadUcsb = 0xFB;

        /// <summary>
        /// Read FCB command.
        /// </summary>
        public const byte CommandReadFcb = 0x12;

        /// <summary>
        /// Read PLB command.
        /// </summary>
        public const byte CommandReadPlb = 0x02;

        /// <summary>
        /// Read UCSB command.
        /// </summary>
        public const byte CommandReadUcsb = 0x0A;

        /// <summary>
        /// Sense command (six bytes).
        /// </summary>
        public const byte CommandSense = 0x04;

        /// <summary>
        /// No-op.
        /// </summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>
        /// Check read (page 16).
        /// </summary>
        public const byte CommandCheckRead = 0x06;

        /// <summary>
        /// Diagnostic write (page 16).
        /// </summary>
        public const byte CommandDiagnosticWrite = 0x05;

        /// <summary>
        /// Diagnostic gate (page 16), immediate.
        /// </summary>
        public const byte CommandDiagnosticGate = 0x0E;

        /// <summary>
        /// Check read bit 5: print line complete (page 16).
        /// </summary>
        public const byte CheckPrintLineComplete = 0x04;

        /// <summary>
        /// The FCB flag bit (bit 3).
        /// </summary>
        public const byte FcbFlag = 0x10;

        /// <summary>
        /// Print time with a 48-graphic train: GA24-3543-0 page 8 gives "Expected lpm = 60 000 /
        /// (0.4427 A + 8.75 ms)" with 8.75 ms the single-space carriage time, and 2000 lines per
        /// minute single spaced for the 48-graphic trains; 30 ms - 8.75 ms = 21.25 ms (A = 48).
        /// </summary>
        public const long PrintNanoseconds = 21_250_000;

        /// <summary>
        /// Gap after a carriage immediate command before the next one (page 8: 11.5 ms).
        /// </summary>
        public const long ImmediateGapNanoseconds = 11_500_000;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370Printer3211"/> class: not ready, the
        /// standard 66-line FCB, paper at line 1, no UCSB loaded.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370Printer3211(S370UnitRecordClock clock)
            : base(clock)
        {
        }

        /// <inheritdoc/>
        public override ushort DeviceType => 0x3211;

        /// <inheritdoc/>
        /// <remarks>
        /// GA24-3543-0 page 17: "The contents of the status byte, except bit 6, are reset by ...
        /// a system reset": unit check (bit 6) stays pending. What a reset does to a print or
        /// skip cycle under way is not said, so that case stays not modeled.
        /// </remarks>
        protected override S370UnitStatus StatusKeptOnSystemReset => S370UnitStatus.UnitCheck;

        /// <summary>
        /// Gets the host side of the paper.
        /// </summary>
        public S370PrinterOutput Output => _output;

        /// <summary>
        /// Gets the forms control buffer as loaded.
        /// </summary>
        public S370FormsControl Fcb => _fcb;

        /// <summary>
        /// Gets a value indicating whether the printer is ready.
        /// </summary>
        public bool Ready => _ready;

        /// <summary>
        /// Gets a value indicating whether a load UCSB has been done.
        /// </summary>
        public bool UcsbLoaded => _ucsbLoaded;

        /// <summary>
        /// Gets the six sense bytes as the next sense command would send them.
        /// </summary>
        public byte[] SenseBytes
        {
            get
            {
                byte[] copy = (byte[])_sense.Clone();
                if (!_ready)
                {
                    copy[0] |= Sense0InterventionRequired;
                }

                return copy;
            }
        }

        /// <summary>
        /// The start key: ready, device end (page 17 "Bit 5 Device End").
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
        /// The stop key: not ready.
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
        /// Carriage time for a move of <paramref name="lines"/> lines at the FCB's line spacing
        /// (page 8 table and its formulas for more than 10 lines).
        /// </summary>
        /// <param name="lines">
        /// Lines moved.
        /// </param>
        /// <returns>
        /// The time, nanoseconds.
        /// </returns>
        public long CarriageNanoseconds(int lines)
        {
            if (lines <= 0)
            {
                return 0;
            }

            bool eight = _fcb.EightLinesPerInch;
            if (lines <= 10)
            {
                return eight ? s_carriage8[lines] : s_carriage6[lines];
            }

            // "Over 10: 45.6 + 1.86 ms (N-10)" at 6 lpi, "34 + 1.39 ms (N-10)" at 8 lpi.
            return eight ? 34_000_000 + ((lines - 10) * 1_390_000L) : 45_600_000 + ((lines - 10) * 1_860_000L);
        }

        /// <inheritdoc/>
        protected override S370UnitStatus SelectCommand(byte command)
        {
            if (command == CommandSense)
            {
                return S370UnitStatus.None;
            }

            if (!_ready)
            {
                return S370UnitStatus.UnitCheck;
            }

            if (command == CommandNoOp)
            {
                // Page 14: "treated as a command immediate".
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            // Page 18 "Sense Byte Reset": reset by any command except Test I/O, sense or no-op.
            Array.Clear(_sense);
            bool gated = _gate;
            _gate = false;
            int low3 = command & 0x07;
            int modifier = command >> 3;
            if (low3 == 0x01 && IsValidModifier(modifier))
            {
                return S370UnitStatus.None;
            }

            if (low3 == 0x03 && IsValidModifier(modifier))
            {
                StartCarriage(modifier, true, false);
                return S370UnitStatus.ChannelEnd;
            }

            switch (command)
            {
                case 0x43:
                    _folded = true;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case 0x23:
                    _folded = false;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case 0x73:
                    _blockDataCheck = true;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case 0x7B:
                    _blockDataCheck = false;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case 0x6B:
                    // Raise cover: an immediate command; the cover itself is not shown to the host.
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandLoadFcb:
                case CommandLoadUcsb:
                case CommandReadFcb:
                case CommandReadPlb:
                case CommandReadUcsb:
                    return S370UnitStatus.None;
                case 0x83:
                    // Pages 13, 23-24: releases a carriage operation that command retry
                    // suppressed; command retry never happens here, and what 83 does with nothing
                    // suppressed is not given (see the class remarks).
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandCheckRead:
                    _checkReadGated = gated;
                    return S370UnitStatus.None;
                case CommandDiagnosticWrite:
                    return S370UnitStatus.None;
                case CommandDiagnosticGate:
                    // Page 12: "Immediate"; channel end and device end at initial selection.
                    _gate = true;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            _sense[0] = Sense0CommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            switch (command)
            {
                case CommandSense:
                    // "six bytes of sense information ... (Transfer time is 32 microseconds.)"
                    byte[] s = SenseBytes;
                    for (int i = 0; i < s.Length; i++)
                    {
                        if (!data.TryPutByte(s[i]))
                        {
                            break;
                        }
                    }

                    nanoseconds = 32_000;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandLoadFcb:
                    return LoadFcb(data);
                case CommandLoadUcsb:
                    return LoadUcsb(data);
                case CommandReadFcb:
                    return ReadFcb(data);
                case CommandReadPlb:
                    SendAll(data, _plb);
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandReadUcsb:
                    SendAll(data, _ucsb);
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandCheckRead:
                    if (_checkReadGated)
                    {
                        // Page 16 item 1: "the 8 bits of the forms control address register".
                        // INTERPRETATION: the FCB address as a binary number, address one being
                        // the first line of the form.
                        data.TryPutByte((byte)_fcb.Line);
                    }
                    else
                    {
                        SendAll(data, _checkPlanes);
                    }

                    // Page 12: these commands "cause no printing or carriage motion"; page 24
                    // item 2 gives a read ending with channel end and device end together.
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandDiagnosticWrite:
                {
                    // Page 16: like a write without spacing, but no printing occurs.
                    LoadPlb(data);
                    for (int i = 0; i < BufferSize; i++)
                    {
                        // No print compare was made: only blank and null positions show
                        // print line complete (page 16, check read).
                        byte c = _plb[i];
                        _checkPlanes[i] = c == 0x00 || c == 0x40 ? CheckPrintLineComplete : (byte)0;
                    }

                    // INTERPRETATION: no mechanical motion, so device end with channel end
                    // (page 12, "no printing or carriage motion").
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                }
            }

            if ((command & 0x07) != 0x01)
            {
                throw new InvalidOperationException("3211 command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            LoadPlb(data);

            // Compare each position with the UCSB (see the class remarks).
            Span<byte> printed = stackalloc byte[BufferSize];
            bool printCheck = false;
            for (int i = 0; i < BufferSize; i++)
            {
                byte c = _plb[i];
                if (c == 0x00 || c == 0x40 || !_ucsbLoaded || OnTrain(c))
                {
                    printed[i] = c;

                    // Page 16: print line complete, a print compare was completed.
                    _checkPlanes[i] = CheckPrintLineComplete;
                    continue;
                }

                printed[i] = 0x40;
                _checkPlanes[i] = 0;
                if (!_blockDataCheck)
                {
                    printCheck = true;
                }
            }

            if (printCheck)
            {
                _sense[0] |= Sense0DataCheck;
                _sense[1] |= Sense1PrintCheck;
            }

            _output.PrintLine(printed);
            StartCarriage(command >> 3, false, true);
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// Fill the PLB from the channel; positions not loaded are blank.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        private void LoadPlb(IS370DataPath data)
        {
            int n = 0;
            while (n < BufferSize && data.TryTakeByte(out byte b))
            {
                _plb[n] = b;
                n++;
            }

            for (int i = n; i < BufferSize; i++)
            {
                _plb[i] = 0x40;
            }
        }

        /// <summary>
        /// Send a whole buffer until the channel stops taking.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <param name="buffer">
        /// The buffer.
        /// </param>
        private static void SendAll(IS370DataPath data, byte[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                if (!data.TryPutByte(buffer[i]))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// True for the modifier values of Figures 6 and 7: 0 none, 1-3 space, 0x11-0x1C skip to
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
        /// True when <paramref name="code"/> is in the UCSB (bits 0 and 1 ignored when folded).
        /// </summary>
        /// <param name="code">
        /// The print code.
        /// </param>
        /// <returns>
        /// True when the train can print it.
        /// </returns>
        private bool OnTrain(byte code)
        {
            for (int i = 0; i < UcsbSize; i++)
            {
                byte u = _ucsb[i];
                if (_folded ? (u & 0x3F) == (code & 0x3F) : u == code)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Load FCB (page 14).
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// Channel end and device end, with unit check on a load check.
        /// </returns>
        private S370UnitStatus LoadFcb(IS370DataPath data)
        {
            Span<byte> codes = stackalloc byte[S370FormsControl.MaximumLines];
            int n = 0;
            bool invalid = false;
            bool ended = false;
            while (n < S370FormsControl.MaximumLines && data.TryTakeByte(out byte b))
            {
                codes[n] = b;
                n++;
                if ((b & 0xE0) != 0 || (b & 0x0F) > 12)
                {
                    invalid = true;
                }

                // "After position 1 has been loaded, detecting a flag bit sets channel end and
                // device end in the status byte and terminates the operation."
                if (n > 1 && (b & FcbFlag) != 0)
                {
                    ended = true;
                    break;
                }
            }

            if (invalid || !ended)
            {
                _sense[0] |= Sense0LoadCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            var fcb = new S370FormsControl(n, (codes[0] & FcbFlag) != 0);
            for (int line = 1; line <= n; line++)
            {
                int channel = codes[line - 1] & 0x0F;
                if (channel != 0)
                {
                    fcb.SetChannel(line, channel);
                }
            }

            // "After the load FCB command has been executed, the forms control address register is
            // set to the first address position."
            _fcb = fcb;
            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>
        /// Read FCB (page 16): the codes from position 1, as many as the count asks; the FCB then
        /// returns to position 1.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// Channel end and device end.
        /// </returns>
        private S370UnitStatus ReadFcb(IS370DataPath data)
        {
            for (int line = 1; line <= _fcb.Length; line++)
            {
                byte b = (byte)_fcb.ChannelCode(line);
                if ((line == 1 && _fcb.EightLinesPerInch) || line == _fcb.Length)
                {
                    b |= FcbFlag;
                }

                if (!data.TryPutByte(b))
                {
                    break;
                }
            }

            _fcb.Line = 1;
            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>
        /// Load UCSB (page 14): 432 codes; fewer gives load check.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// Channel end and device end, with unit check on a load check.
        /// </returns>
        private S370UnitStatus LoadUcsb(IS370DataPath data)
        {
            int n = 0;
            while (n < UcsbSize && data.TryTakeByte(out byte b))
            {
                _ucsb[n] = b;
                n++;
            }

            _ucsbLoaded = true;
            if (n < UcsbSize)
            {
                _sense[0] |= Sense0LoadCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>
        /// Move the carriage as the modifier says and schedule device end.
        /// </summary>
        /// <param name="modifier">
        /// Command bits 0-4.
        /// </param>
        /// <param name="immediate">
        /// True for a carriage control command.
        /// </param>
        /// <param name="printed">
        /// True when a line was printed first.
        /// </param>
        private void StartCarriage(int modifier, bool immediate, bool printed)
        {
            long now = Now;
            long start = now;
            if (immediate && _nextImmediateAt > start)
            {
                start = _nextImmediateAt;
            }

            bool space = modifier >= 1 && modifier <= 3;
            int lines = 0;
            S370UnitStatus extra = S370UnitStatus.None;
            if (space)
            {
                lines = modifier;
            }
            else if (modifier >= 0x11)
            {
                // ASSUMPTION: a skip starts looking at the next line, so a skip to the channel the
                // paper is already at moves a whole form; the 3211 manual does not say.
                int channel = modifier - 0x10;
                lines = _fcb.LinesToChannel(channel);
                if (lines == 0)
                {
                    // Page 19 "Line position": the FCB holds no such channel code; the skip halts
                    // "at the second occurrence of the FCB address one", with data check.
                    int line = _fcb.Line;
                    int ones = 0;
                    while (ones < 2)
                    {
                        line = line == _fcb.Length ? 1 : line + 1;
                        lines++;
                        if (line == 1)
                        {
                            ones++;
                        }
                    }

                    _sense[0] |= Sense0DataCheck;
                    _sense[1] |= Sense1LinePosition;
                    extra |= S370UnitStatus.UnitCheck;
                }
            }

            for (int i = 0; i < lines; i++)
            {
                bool newForm = _fcb.Step();
                _output.LineMoved(newForm);
                if (space)
                {
                    // Page 17 bit 7 and page 19 byte 0 bit 7: channel 12 gives unit exception and
                    // channel 9 unit check, during a carriage space only.
                    if (_fcb.HasChannel(_fcb.Line, 12))
                    {
                        extra |= S370UnitStatus.UnitException;
                    }

                    if (_fcb.HasChannel(_fcb.Line, 9))
                    {
                        _sense[0] |= Sense0Channel9;
                        extra |= S370UnitStatus.UnitCheck;
                    }
                }
            }

            if ((_sense[0] & Sense0DataCheck) != 0)
            {
                extra |= S370UnitStatus.UnitCheck;
            }

            // ASSUMPTION: device end comes when the carriage motion ends (the manual's timing
            // only gives the print and carriage times, not where device end falls).
            long duration = (printed ? PrintNanoseconds : 0) + CarriageNanoseconds(lines);
            long deviceEnd = start + duration;
            if (immediate)
            {
                _nextImmediateAt = deviceEnd + ImmediateGapNanoseconds;
            }

            ScheduleDeviceEnd(deviceEnd, extra);
        }
    }
}
