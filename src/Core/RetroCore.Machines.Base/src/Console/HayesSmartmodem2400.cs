//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Machines.Base.Console
{
    // Notes on the model. They are plain comments, not XML documentation, because the Hayes
    // commands are written with an ampersand (&C, &D) and an XML comment cannot hold one.
    //
    // Source: Hayes V-series Smartmodem 2400 User's Guide (Hayes Microcomputer Products, 1987;
    // scan on the Internet Archive, item hayes-smartmodem-2400-v-series). Page numbers are the
    // guide's own (chapter-page).
    //
    // Time: the modem runs on the machine thread and keeps time in the serial line's clock (the
    // constructor's ticksPerSecond), not the host's, so the escape guard time, the ring timing
    // and every S-register delay follow the guest's sense of time.
    //
    // The telephone line is an IModemPhoneLine; in RetroCore it is TCP (TcpPhoneLine). The far
    // end of a TCP call never negotiates error control, so in error-control mode (&Q5, the
    // factory setting) every call falls back as S36 says (A-12): S36=1 (factory) makes an
    // asynchronous connection, S36=0 hangs up.
    //
    // Command line (1-3 to 1-5): "AT" or "at" (never "At" or "aT") starts it, S3 (carriage
    // return) ends it, S5 (backspace) removes the last character but not the prefix, at most 255
    // characters, several commands on one line, executed left to right. "A/" repeats the last
    // line, without AT or carriage return. Characters before the prefix are not part of a command.
    // Commands are not taken while the phone rings (1-5). Z ends the line: what follows it is
    // ignored (4-2). Sr? reads a register, Sr=n writes it, Sr sets the pointer that ? and =n use
    // (4-3).
    //
    // Escape (1-8, S12 on A-11): three S2 characters, with at least the guard time (S12 x 20 ms)
    // of silence before the first and after the third, and less than the guard time between them.
    // The modem then answers OK in command state and keeps the call.
    //
    // RS-232 lines (5-12 to 5-15): &C0 (factory) DCD always on, &C1 DCD follows the far end's
    // carrier; &S0 (factory) DSR always on, &S1 DSR on while the modem is on a call; &R0 (factory)
    // CTS follows RTS, &R1 CTS always on; &D0 (factory) DTR ignored, &D1 command state, &D2 hang
    // up and no auto-answer, &D3 reset, each on DTR going from on to off. On line, a DTR change
    // shorter than S25 hundredths of a second is ignored (5-13).
    //
    // Profiles (4-2, 4-3): &W0 and &W1 store the active settings, Z0 and Z1 recall one, &Y picks
    // the one recalled at power-up. Only S0, S6 to S12, S18, S25, S26 and S36 to S38 are stored;
    // every other register takes its factory value on a recall.
    //
    // Chosen here, because the guide does not say (each also in Nuget/BUGS.md, row "PC/AT modem"):
    //  - The ring is 2 seconds on and 4 seconds off, the North American ringing pattern; the
    //    guide only says RING is reported "each time the phone rings".
    //  - Command letters after the prefix are read in either case; the guide says it only of the
    //    prefix.
    //  - Hanging up because DTR dropped (&D2) sends no result code; going to command state
    //    because DTR dropped (&D1) sends OK, as the escape does.
    //  - "Sr?" answers the value as three digits (4-3), framed like a result code.
    //  - A new modem's two stored profiles hold the factory settings, and profiles and stored
    //    numbers last only while the machine runs (no nonvolatile memory file yet).
    //  - The telephone exchange: a dial string holding a dot or a colon is a network address
    //    (host, or host:port), passed on as written after an optional T or P; anything else is
    //    read as a telephone number by the Hayes dial rules (2-2 to 2-6).
    //
    // Not modelled, fails loudly (ModemNotModelledException): H1, I0 to I2 (the product code and
    // ROM checksum values are not in the guide), &V, &T1 to &T8, &L1, &M1 to &M4, &Q1 to &Q4, Y1,
    // W1 at connection time, the dial modifiers @ ! R and ;, a character from the computer while
    // the modem dials or waits for carrier, and a computer speed above 2400 bit/s at connection
    // time (an asynchronous call runs the computer and the line at the same speed).
    //
    // Settings that only act on an analogue telephone line (speaker L and M, B, &G, &J, &P, tone
    // or pulse dialling, S11) are kept and answered OK as the modem does; a TCP line has nothing
    // for them to act on.

    /// <summary>
    /// A Hayes V-series Smartmodem 2400 on a serial line: the AT command interpreter, the call
    /// states, and the RS-232 lines it drives (DCD, DSR, CTS, RI) and reads (DTR, RTS).
    /// </summary>
    /// <remarks>
    /// Built from the Hayes V-series Smartmodem 2400 User's Guide (1987). The notes above the
    /// class say which parts of the guide each behaviour comes from, what was chosen where the
    /// guide is silent, and what stops the machine because it is not modelled.
    /// </remarks>
    public sealed class HayesSmartmodem2400
    {
        // ---- Fields ----------------------------------------------------------------------

        private readonly IModemPhoneLine _line;
        private readonly ulong _ticksPerSecond;
        private readonly ulong _ticksPerMs;

        // Bytes waiting to go to the computer (result codes, echo, received data).
        private readonly byte[] _out = new byte[OutBufferSize];
        private int _outHead;
        private int _outCount;

        // The active configuration, the two stored profiles and the stored numbers.
        private Settings _active = Settings.Factory();
        private readonly Settings[] _profiles = new Settings[2] { Settings.Factory(), Settings.Factory() };
        private readonly string[] _storedNumbers = new string[4] { string.Empty, string.Empty, string.Empty, string.Empty };
        private int _powerUpProfile;

        private int _registerPointer;

        // Command line being typed, and the last one executed (for A/).
        private readonly StringBuilder _lineBuffer = new StringBuilder(MaxLineLength + 1);
        private string _lastLine = string.Empty;
        private PrefixState _prefix;
        private bool _lineTooLong;
        private char _prefixCase;

        // The call.
        private ModemMode _mode;
        private IModemCall? _call;
        private bool _answering;
        private ulong _deadline;          // S7 wait for carrier, or the dial delay
        private ulong _carrierSince;      // when the far end's carrier came (S9)
        private ulong _carrierLostAt;     // when it went (S10); 0 while present
        private string _pendingNumber = string.Empty;

        // Escape sequence.
        private int _plusCount;
        private ulong _lastComputerByteAt;
        private ulong _thirdPlusAt;
        private bool _escapePending;

        // Lines from the computer.
        private bool _dtr;
        private bool _rts;
        private ulong _dtrOffSince;
        private bool _dtrDropHandled;

        // Ringing.
        private ulong _ringStartedAt;
        private bool _ringing;
        private ulong _lastRingAt;
        private bool _ringSeen;

        // Speed of the last AT command, in bit/s (S37=0, A-12).
        private int _computerSpeed;

        // Coarse polling of the telephone line, which other threads move along.
        private ulong _nextPoll;

        // ---- Constants -------------------------------------------------------------------

        private const int OutBufferSize = 1024;
        private const int MaxLineLength = 255;
        private const int RingOnMs = 2000;
        private const int RingCycleMs = 6000;
        private const int RingCountResetMs = 8000;
        private const int PollMs = 1;

        // Result codes (5-8).
        private const int ResultOk = 0;
        private const int ResultConnect = 1;
        private const int ResultRing = 2;
        private const int ResultNoCarrier = 3;
        private const int ResultError = 4;
        private const int ResultConnect1200 = 5;
        private const int ResultConnect2400 = 10;

        // ---- Delegates -------------------------------------------------------------------

        /// <summary>
        /// A character crossing between the computer and the modem, for a trace.
        /// </summary>
        /// <param name="value">
        /// The character, all eight bits.
        /// </param>
        public delegate void ModemCharacter(byte value);

        // ---- Events ----------------------------------------------------------------------

        /// <summary>
        /// Raised for every character the computer sends the modem, in command state or online.
        /// </summary>
        /// <remarks>
        /// For traces and tests; raised on the machine thread before the modem acts on it.
        /// </remarks>
        public event ModemCharacter? OnCharacterFromComputer;

        /// <summary>
        /// Raised for every character the modem hands the computer: echo, result codes and data
        /// from the far end.
        /// </summary>
        /// <remarks>
        /// For traces and tests; raised on the machine thread as the character is taken.
        /// </remarks>
        public event ModemCharacter? OnCharacterToComputer;

        // ---- Constructors ----------------------------------------------------------------

        /// <summary>
        /// Builds a modem plugged into <paramref name="line"/>, powered on.
        /// </summary>
        /// <param name="line">
        /// The telephone line.
        /// </param>
        /// <param name="ticksPerSecond">
        /// How many ticks of the serial line's clock make one second; every time given to this
        /// modem is in those ticks.
        /// </param>
        public HayesSmartmodem2400(IModemPhoneLine line, ulong ticksPerSecond)
        {
            _line = line ?? throw new ArgumentNullException(nameof(line));
            if (ticksPerSecond < 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(ticksPerSecond), "the line clock must tick at least 1000 times a second");
            }
            _ticksPerSecond = ticksPerSecond;
            _ticksPerMs = ticksPerSecond / 1000;
            PowerOn();
        }

        // ---- Properties ------------------------------------------------------------------

        /// <summary>
        /// Gets whether the modem drives DCD (data carrier detect) on.
        /// </summary>
        public bool Dcd => _active.C == 0 || (CallUp && _carrierLostAt == 0);

        /// <summary>
        /// Gets whether the modem drives DSR (data set ready) on.
        /// </summary>
        public bool Dsr => _active.S == 0 || CallUp || _mode == ModemMode.Carrier;

        /// <summary>
        /// Gets whether the modem drives CTS (clear to send) on.
        /// </summary>
        public bool Cts => _active.R == 1 || _rts;

        /// <summary>
        /// Gets whether the modem drives RI (ring indicator) on: while the phone rings.
        /// </summary>
        public bool Ri => _ringing;

        /// <summary>
        /// Gets whether the modem is in command state (not passing data to a call).
        /// </summary>
        public bool InCommandState => _mode != ModemMode.Online;

        /// <summary>
        /// Gets whether the modem is on line with a call: data flows to and from the far end.
        /// </summary>
        public bool Online => _mode == ModemMode.Online;

        /// <summary>
        /// Gets the value of S-register <paramref name="index"/>.
        /// </summary>
        /// <param name="index">
        /// The register number, 0 to 38.
        /// </param>
        /// <returns>
        /// Its value.
        /// </returns>
        public int Register(int index) => _active.Regs[index];

        // A call that has reached the far end's carrier and is not over.
        private bool CallUp => _mode == ModemMode.Online || _mode == ModemMode.OnlineCommand;

        // ---- Public methods --------------------------------------------------------------

        /// <summary>
        /// Powers the modem on (a hard reset, 4-2): the power-up profile is recalled and every
        /// non-storable setting takes its factory value.
        /// </summary>
        public void PowerOn()
        {
            EndCall();
            _active = _profiles[_powerUpProfile].Recalled();
            ResetCommandLine();
            _outCount = 0;
            _outHead = 0;
            _ringing = false;
            _ringSeen = false;
            _escapePending = false;
            _plusCount = 0;
            _computerSpeed = 0;
        }

        /// <summary>
        /// Sets the level of the computer's DTR output.
        /// </summary>
        /// <param name="on">
        /// True while DTR is on.
        /// </param>
        /// <param name="now">
        /// The line's time.
        /// </param>
        public void SetDtr(bool on, ulong now)
        {
            if (on == _dtr)
            {
                return;
            }
            _dtr = on;
            if (!on)
            {
                _dtrOffSince = now;
                _dtrDropHandled = false;
                // &D3 resets on the transition, whatever S25 says (5-13).
                if (_active.D == 3)
                {
                    _dtrDropHandled = true;
                    Reset(_powerUpProfile);
                }
                else if (!CallUp)
                {
                    // Not on line: S25 does not apply (it filters changes "while it is on-line").
                    HandleDtrDrop();
                }
            }
        }

        /// <summary>
        /// Sets the level of the computer's RTS output.
        /// </summary>
        /// <param name="on">
        /// True while RTS is on.
        /// </param>
        public void SetRts(bool on)
        {
            _rts = on;
        }

        /// <summary>
        /// Takes one character the computer sent.
        /// </summary>
        /// <param name="value">
        /// The character.
        /// </param>
        /// <param name="bitsPerSecond">
        /// The speed the computer sent it at.
        /// </param>
        /// <param name="now">
        /// The line's time when the character finished.
        /// </param>
        public void ReceiveFromComputer(byte value, int bitsPerSecond, ulong now)
        {
            OnCharacterFromComputer?.Invoke(value);
            if (_mode == ModemMode.Online)
            {
                ReceiveOnline(value, now);
                return;
            }

            // Not taken while the phone rings (1-5).
            if (_ringing)
            {
                return;
            }
            // A character while dialling or waiting for carrier stops the call (not in the guide
            // pages read; every Hayes modem does it). Not modelled: fail loudly.
            if (_mode == ModemMode.Dialling || _mode == ModemMode.Carrier)
            {
                throw new ModemNotModelledException("a character from the computer while the modem dials or waits for carrier");
            }

            if (_active.E == 1)
            {
                Echo(value);
            }
            ReceiveCommandCharacter((char)(value & 0x7F), bitsPerSecond, now);
        }

        /// <summary>
        /// Takes the next character the modem sends to the computer.
        /// </summary>
        /// <param name="value">
        /// The character, when one is waiting.
        /// </param>
        /// <returns>
        /// True when a character was waiting.
        /// </returns>
        public bool TryTakeByteForComputer(out byte value)
        {
            if (_outCount == 0 && _mode == ModemMode.Online && _call != null && _call.TryReceive(out byte b))
            {
                value = b;
                OnCharacterToComputer?.Invoke(value);
                return true;
            }
            if (_outCount == 0)
            {
                value = 0;
                return false;
            }
            value = _out[_outHead];
            _outHead = (_outHead + 1) % OutBufferSize;
            _outCount--;
            OnCharacterToComputer?.Invoke(value);
            return true;
        }

        /// <summary>
        /// Moves the modem's timers and the call along.
        /// </summary>
        /// <param name="now">
        /// The line's time.
        /// </param>
        public void Update(ulong now)
        {
            if (now < _nextPoll)
            {
                return;
            }
            _nextPoll = now + _ticksPerMs * PollMs;

            UpdateEscape(now);
            UpdateDtr(now);
            UpdateCall(now);
            UpdateRinging(now);
        }

        // ---- Private methods: command state ----------------------------------------------

        private void ReceiveCommandCharacter(char c, int bitsPerSecond, ulong now)
        {
            switch (_prefix)
            {
                case PrefixState.None:
                    if (c == 'A' || c == 'a')
                    {
                        _prefix = PrefixState.SawA;
                        _prefixCase = c;
                    }
                    return;

                case PrefixState.SawA:
                    if ((c == 'T' && _prefixCase == 'A') || (c == 't' && _prefixCase == 'a'))
                    {
                        _prefix = PrefixState.InLine;
                        _computerSpeed = bitsPerSecond;
                        _lineBuffer.Clear();
                        _lineTooLong = false;
                        return;
                    }
                    if (c == '/')
                    {
                        // A/ repeats the last command line at once (1-5).
                        _prefix = PrefixState.None;
                        _computerSpeed = bitsPerSecond;
                        ExecuteLine(_lastLine, now);
                        return;
                    }
                    if (c == 'A' || c == 'a')
                    {
                        _prefixCase = c;
                        return;
                    }
                    _prefix = PrefixState.None;
                    return;

                default:
                    break;
            }

            if (c == (char)_active.Regs[3])
            {
                string line = _lineBuffer.ToString();
                bool tooLong = _lineTooLong;
                ResetCommandLine();
                if (tooLong)
                {
                    Result(ResultError);
                    return;
                }
                _lastLine = line;
                ExecuteLine(line, now);
                return;
            }
            if (c == (char)_active.Regs[5])
            {
                // Backspace removes the last character, never the AT prefix (1-5); the echo of a
                // backspace is backspace, space, backspace (S5, A-9).
                if (_lineBuffer.Length > 0)
                {
                    _lineBuffer.Length--;
                    if (_active.E == 1)
                    {
                        Echo((byte)' ');
                        Echo((byte)_active.Regs[5]);
                    }
                }
                return;
            }
            if (_lineBuffer.Length >= MaxLineLength)
            {
                _lineTooLong = true;
                return;
            }
            _lineBuffer.Append(c);
        }

        private void ResetCommandLine()
        {
            _prefix = PrefixState.None;
            _lineBuffer.Clear();
            _lineTooLong = false;
        }

        // Runs one command line, left to right; the first bad command ends it with ERROR.
        private void ExecuteLine(string line, ulong now)
        {
            int i = 0;
            while (i < line.Length)
            {
                char c = char.ToUpperInvariant(line[i]);
                i++;
                if (c == ' ')
                {
                    continue;
                }
                switch (c)
                {
                    case 'A':
                        Answer(now);
                        return;
                    case 'D':
                        Dial(line.Substring(i), now);
                        return;
                    case 'O':
                        {
                            int n = Number(line, ref i);
                            if (n > 1)
                            {
                                Result(ResultError);
                                return;
                            }
                            GoOnline();
                            return;
                        }
                    case 'Z':
                        {
                            int n = Number(line, ref i);
                            if (n > 1)
                            {
                                Result(ResultError);
                                return;
                            }
                            // Z ends the line; what follows it is ignored (4-2).
                            Reset(n);
                            Result(ResultOk);
                            return;
                        }
                    case 'H':
                        {
                            int n = Number(line, ref i);
                            if (n == 1)
                            {
                                throw new ModemNotModelledException("H1 (off hook, auxiliary relay)");
                            }
                            if (n != 0)
                            {
                                Result(ResultError);
                                return;
                            }
                            HangUp();
                            break;
                        }
                    case 'I':
                        {
                            int n = Number(line, ref i);
                            if (n > 2)
                            {
                                Result(ResultError);
                                return;
                            }
                            throw new ModemNotModelledException("I" + n + " (product code or ROM checksum; the values are not in the guide)");
                        }
                    case 'S':
                        if (!RegisterCommand(line, ref i))
                        {
                            Result(ResultError);
                            return;
                        }
                        break;
                    case '=':
                        {
                            if (!TryWriteRegister(_registerPointer, line, ref i))
                            {
                                Result(ResultError);
                                return;
                            }
                            break;
                        }
                    case '?':
                        ReadRegister(_registerPointer);
                        break;
                    case '&':
                        if (i >= line.Length || !AmpersandCommand(char.ToUpperInvariant(line[i++]), line, ref i))
                        {
                            Result(ResultError);
                            return;
                        }
                        break;
                    default:
                        if (!LetterCommand(c, Number(line, ref i)))
                        {
                            Result(ResultError);
                            return;
                        }
                        break;
                }
            }
            Result(ResultOk);
        }

        // The single-letter commands that only set an option (A-1 to A-4).
        private bool LetterCommand(char c, int n)
        {
            switch (c)
            {
                case 'B': return Set(ref _active.B, n, 1);
                case 'C': return n == 1;                 // only C1 (A-4)
                case 'E': return Set(ref _active.E, n, 1);
                case 'F': return n == 1;                 // only F1 (A-4)
                case 'L': return Set(ref _active.L, n, 3);
                case 'M': return Set(ref _active.M, n, 3);
                case 'N': return Set(ref _active.N, n, 1);
                case 'P': _active.Tone = false; return n == 0;
                case 'T': _active.Tone = true; return n == 0;
                case 'Q': return Set(ref _active.Q, n, 2);
                case 'V': return Set(ref _active.V, n, 1);
                case 'W': return Set(ref _active.W, n, 1);
                case 'X': return Set(ref _active.X, n, 4);
                case 'Y':
                    if (n == 1)
                    {
                        throw new ModemNotModelledException("Y1 (long space disconnect: a TCP line carries no break)");
                    }
                    return Set(ref _active.Y, n, 0);
                default: return false;
            }
        }

        private bool AmpersandCommand(char c, string line, ref int i)
        {
            if (c == 'Z')
            {
                // &Zn=x stores the rest of the line as number n (2-6).
                int n = Number(line, ref i);
                if (n > 3 || i >= line.Length || line[i] != '=')
                {
                    return false;
                }
                _storedNumbers[n] = line.Substring(i + 1);
                i = line.Length;
                return true;
            }
            if (c == 'F')
            {
                _active = Settings.Factory();
                return true;
            }
            if (c == 'V')
            {
                throw new ModemNotModelledException("&V (the layout of the configuration listing is not in the guide pages read)");
            }

            int v = Number(line, ref i);
            switch (c)
            {
                case 'C': return Set(ref _active.C, v, 1);
                case 'D': return Set(ref _active.D, v, 3);
                case 'G': return Set(ref _active.G, v, 2);
                case 'J': return Set(ref _active.J, v, 1);
                case 'K':
                    if (v == 0 || v == 3 || v == 4 || v == 5)
                    {
                        _active.K = v;
                        return true;
                    }
                    return false;
                case 'L':
                    if (v == 1)
                    {
                        throw new ModemNotModelledException("&L1 (leased line)");
                    }
                    return v == 0;
                case 'M':
                    if (v >= 1 && v <= 4)
                    {
                        throw new ModemNotModelledException("&M" + v + " (synchronous mode)");
                    }
                    if (v != 0)
                    {
                        return false;
                    }
                    _active.Qmode = 0;
                    return true;
                case 'P': return Set(ref _active.P, v, 1);
                case 'Q':
                    if (v >= 1 && v <= 4)
                    {
                        throw new ModemNotModelledException("&Q" + v + " (synchronous mode)");
                    }
                    if (v != 0 && v != 5)
                    {
                        return false;
                    }
                    _active.Qmode = v;
                    return true;
                case 'R': return Set(ref _active.R, v, 1);
                case 'S': return Set(ref _active.S, v, 1);
                case 'T':
                    if (v == 0)
                    {
                        return true;                    // no test is running
                    }
                    if (v <= 8)
                    {
                        throw new ModemNotModelledException("&T" + v + " (test loop)");
                    }
                    return false;
                case 'W':
                    if (v > 1)
                    {
                        return false;
                    }
                    _profiles[v] = _active.Copy();
                    return true;
                case 'X': return Set(ref _active.Xclock, v, 2);
                case 'Y':
                    if (v > 1)
                    {
                        return false;
                    }
                    _powerUpProfile = v;
                    return true;
                default:
                    return false;
            }
        }

        // Sr, Sr=n, Sr? (4-3).
        private bool RegisterCommand(string line, ref int i)
        {
            int start = i;
            int r = Number(line, ref i);
            if (i == start || r >= Settings.RegisterCount)
            {
                return false;
            }
            _registerPointer = r;
            if (i < line.Length && line[i] == '=')
            {
                i++;
                return TryWriteRegister(r, line, ref i);
            }
            if (i < line.Length && line[i] == '?')
            {
                i++;
                ReadRegister(r);
            }
            return true;
        }

        private bool TryWriteRegister(int r, string line, ref int i)
        {
            int start = i;
            int value = Number(line, ref i);
            if (i == start || value > 255)
            {
                return false;
            }
            _active.Regs[r] = (byte)value;
            return true;
        }

        private void ReadRegister(int r)
        {
            string text = _active.Regs[r].ToString("000", CultureInfo.InvariantCulture);
            if (_active.V == 1)
            {
                Send((byte)_active.Regs[3]);
                Send((byte)_active.Regs[4]);
            }
            SendText(text);
            Send((byte)_active.Regs[3]);
            if (_active.V == 1)
            {
                Send((byte)_active.Regs[4]);
            }
        }

        // A soft reset (Z, 4-2): non-storable settings to factory, the profile recalled.
        private void Reset(int profile)
        {
            EndCall();
            _active = _profiles[profile].Recalled();
            ResetCommandLine();
            _escapePending = false;
            _plusCount = 0;
        }

        // ---- Private methods: calls ------------------------------------------------------

        private void Dial(string rest, ulong now)
        {
            if (CallUp)
            {
                throw new ModemNotModelledException("D while a call is held in command state");
            }

            StringBuilder digits = new StringBuilder(rest.Length);
            int pauses = 0;
            string text = rest.Trim();

            // A network address (a dot or a colon in it) is passed to the exchange as it is, after
            // an optional T or P: a host name holds letters that are also dial modifiers.
            int addressStart = 0;
            if (text.Length > 0 && (char.ToUpperInvariant(text[0]) == 'T' || char.ToUpperInvariant(text[0]) == 'P'))
            {
                _active.Tone = char.ToUpperInvariant(text[0]) == 'T';
                addressStart = 1;
            }
            string address = text.Substring(addressStart).Trim();
            if (address.IndexOf('.') >= 0 || address.IndexOf(':') >= 0)
            {
                digits.Append(address);
            }
            else
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = char.ToUpperInvariant(text[i]);
                    if ((c >= '0' && c <= '9') || c == '#' || c == '*' || (c >= 'A' && c <= 'D'))
                    {
                        digits.Append(c);
                    }
                    else if (c == 'T')
                    {
                        _active.Tone = true;
                    }
                    else if (c == 'P')
                    {
                        _active.Tone = false;
                    }
                    else if (c == ',')
                    {
                        pauses++;
                    }
                    else if (c == 'W' || c == ' ' || c == '(' || c == ')' || c == '-')
                    {
                        // W waits for a dial tone, which a TCP line always has; the others are
                        // ignored in a dial string (2-2).
                    }
                    else if (c == 'S')
                    {
                        int j = i + 1;
                        if (j < text.Length && text[j] == '=')
                        {
                            j++;
                        }
                        int n = j < text.Length ? text[j] - '0' : -1;
                        if (n < 0 || n > 3)
                        {
                            Result(ResultError);
                            return;
                        }
                        digits.Append(_storedNumbers[n]);
                        i = j;
                    }
                    else if (c == ';' || c == '@' || c == '!' || c == 'R')
                    {
                        throw new ModemNotModelledException("the dial modifier '" + c + "'");
                    }
                    else
                    {
                        Result(ResultError);
                        return;
                    }
                }
            }

            // Blind dialling (X0, X1, X3) waits S6 seconds first; X2 and X4 wait for the dial tone,
            // which a TCP line gives at once (A-9). Each comma waits S8 seconds (A-10).
            ulong wait = (ulong)pauses * _active.Regs[8] * _ticksPerSecond;
            if (_active.X == 0 || _active.X == 1 || _active.X == 3)
            {
                wait += (ulong)_active.Regs[6] * _ticksPerSecond;
            }

            _answering = false;
            _pendingNumber = digits.ToString();
            _mode = ModemMode.Dialling;
            _deadline = now + wait;
            _line.SetOffHook(true);
        }

        private void Answer(ulong now)
        {
            if (CallUp)
            {
                throw new ModemNotModelledException("A while a call is held in command state");
            }
            IModemCall? call = _line.RingingCall;
            _ringing = false;
            _active.Regs[1] = 0;
            _answering = true;
            _line.SetOffHook(true);
            if (call != null)
            {
                call.Answer();
                _call = call;
            }
            // Waits S7 seconds for the caller's carrier (2-7).
            _mode = ModemMode.Carrier;
            _carrierSince = 0;
            _deadline = now + (ulong)_active.Regs[7] * _ticksPerSecond;
        }

        private void GoOnline()
        {
            if (_mode == ModemMode.OnlineCommand && _call != null && _call.State == ModemCallState.Connected)
            {
                _mode = ModemMode.Online;
                ResetEscape();
                ConnectResult();
                return;
            }
            Result(ResultNoCarrier);
        }

        private void HangUp()
        {
            EndCall();
        }

        private void EndCall()
        {
            IModemCall? call = _call;
            _call = null;
            if (call != null)
            {
                call.HangUp();
            }
            _mode = ModemMode.Command;
            _carrierLostAt = 0;
            _carrierSince = 0;
            _line.SetOffHook(false);
        }

        private void UpdateCall(ulong now)
        {
            switch (_mode)
            {
                case ModemMode.Dialling:
                    if (now >= _deadline)
                    {
                        _call = _line.Dial(_pendingNumber);
                        _mode = ModemMode.Carrier;
                        _carrierSince = 0;
                        _deadline = now + (ulong)_active.Regs[7] * _ticksPerSecond;
                    }
                    break;

                case ModemMode.Carrier:
                    if (_call != null && _call.State == ModemCallState.Connected)
                    {
                        // The carrier must be there for S9 tenths of a second (A-10).
                        if (_carrierSince == 0)
                        {
                            _carrierSince = now;
                        }
                        if (now - _carrierSince >= (ulong)_active.Regs[9] * _ticksPerSecond / 10)
                        {
                            Connect();
                        }
                        break;
                    }
                    _carrierSince = 0;
                    if ((_call != null && _call.State == ModemCallState.Ended) || now >= _deadline)
                    {
                        bool answering = _answering;
                        EndCall();
                        Result(ResultNoCarrier, answering);
                    }
                    break;

                case ModemMode.Online:
                case ModemMode.OnlineCommand:
                    if (_call == null || _call.State != ModemCallState.Ended)
                    {
                        _carrierLostAt = 0;
                        break;
                    }
                    // S10=255: the carrier is assumed always present (A-10).
                    if (_active.Regs[10] == 255)
                    {
                        break;
                    }
                    if (_carrierLostAt == 0)
                    {
                        _carrierLostAt = now;
                    }
                    if (now - _carrierLostAt >= (ulong)_active.Regs[10] * _ticksPerSecond / 10)
                    {
                        bool answering = _answering;
                        EndCall();
                        Result(ResultNoCarrier, answering);
                    }
                    break;

                default:
                    break;
            }
        }

        // The carrier is up: error-control negotiation, then on line (A-12, 5-8).
        private void Connect()
        {
            if (_active.Qmode == 5 && _active.Regs[36] == 0)
            {
                // The far end of a TCP call never negotiates error control, and S36=0 hangs up.
                bool answering = _answering;
                EndCall();
                Result(ResultNoCarrier, answering);
                return;
            }
            if (_active.W == 1)
            {
                throw new ModemNotModelledException("W1 (negotiation progress result codes)");
            }
            if (_computerSpeed > 2400)
            {
                throw new ModemNotModelledException("an asynchronous call with the computer at " + _computerSpeed + " bit/s (above the line's 2400)");
            }
            _mode = ModemMode.Online;
            _carrierLostAt = 0;
            ResetEscape();
            ConnectResult();
        }

        private void ConnectResult()
        {
            int code = ResultConnect;
            if (_active.X >= 1)
            {
                if (_computerSpeed >= 2400)
                {
                    code = ResultConnect2400;
                }
                else if (_computerSpeed >= 1200)
                {
                    code = ResultConnect1200;
                }
            }
            Result(code, _answering);
        }

        // ---- Private methods: on line ----------------------------------------------------

        private void ReceiveOnline(byte value, ulong now)
        {
            // The escape: S2 three times, with the guard time S12 x 20 ms before, between (less
            // than) and after (1-8, A-11). S2 above 127 switches it off. S12=0: no timing.
            int s2 = _active.Regs[2];
            ulong guard = (ulong)_active.Regs[12] * 20 * _ticksPerMs;
            if (s2 <= 127 && value == s2)
            {
                if (_plusCount == 0)
                {
                    if (guard == 0 || now - _lastComputerByteAt >= guard)
                    {
                        _plusCount = 1;
                    }
                }
                else if (guard == 0 || now - _lastComputerByteAt < guard)
                {
                    _plusCount++;
                }
                else
                {
                    _plusCount = 0;
                }
                if (_plusCount == 3)
                {
                    _plusCount = 0;
                    _escapePending = true;
                    _thirdPlusAt = now;
                }
            }
            else
            {
                _plusCount = 0;
                _escapePending = false;
            }
            _lastComputerByteAt = now;

            // The escape characters go to the far end like any others.
            if (_call != null && !_call.TrySend(value))
            {
                throw new InvalidOperationException("Hayes modem: the telephone line's send buffer is full.");
            }

            if (_escapePending && guard == 0)
            {
                Escape();
            }
        }

        private void UpdateEscape(ulong now)
        {
            if (!_escapePending || _mode != ModemMode.Online)
            {
                return;
            }
            ulong guard = (ulong)_active.Regs[12] * 20 * _ticksPerMs;
            if (now - _thirdPlusAt >= guard)
            {
                Escape();
            }
        }

        private void Escape()
        {
            ResetEscape();
            _mode = ModemMode.OnlineCommand;
            ResetCommandLine();
            Result(ResultOk);
        }

        private void ResetEscape()
        {
            _escapePending = false;
            _plusCount = 0;
        }

        // ---- Private methods: DTR and ringing --------------------------------------------

        private void UpdateDtr(ulong now)
        {
            if (_dtr || _dtrDropHandled || !CallUp)
            {
                return;
            }
            // On line, a DTR change shorter than S25 hundredths of a second is ignored (5-13).
            if (now - _dtrOffSince >= (ulong)_active.Regs[25] * _ticksPerSecond / 100)
            {
                HandleDtrDrop();
            }
        }

        private void HandleDtrDrop()
        {
            _dtrDropHandled = true;
            switch (_active.D)
            {
                case 1:
                    if (_mode == ModemMode.Online)
                    {
                        Escape();
                    }
                    break;
                case 2:
                    if (_mode != ModemMode.Command)
                    {
                        EndCall();
                    }
                    break;
                default:
                    break;
            }
        }

        private void UpdateRinging(ulong now)
        {
            IModemCall? call = _mode == ModemMode.Command ? _line.RingingCall : null;
            if (call == null || call.State != ModemCallState.Ringing)
            {
                _ringing = false;
                _ringSeen = false;
                // S1 goes back to 0 after 8 seconds without a ring (A-8).
                if (_active.Regs[1] != 0 && now - _lastRingAt >= (ulong)RingCountResetMs * _ticksPerMs)
                {
                    _active.Regs[1] = 0;
                }
                return;
            }

            ulong cycle = (ulong)RingCycleMs * _ticksPerMs;
            if (!_ringSeen || now - _ringStartedAt >= cycle)
            {
                // A ring starts.
                _ringSeen = true;
                _ringStartedAt = now;
                _lastRingAt = now;
                _ringing = true;
                if (_active.Regs[1] < 255)
                {
                    _active.Regs[1]++;
                }
                Result(ResultRing, answering: true);

                // Auto-answer on ring S0 (2-7), but not with DTR off under &D2 (5-13).
                int s0 = _active.Regs[0];
                if (s0 > 0 && _active.Regs[1] >= s0 && !(_active.D == 2 && !_dtr))
                {
                    _ringing = false;
                    Answer(now);
                }
                return;
            }
            _ringing = now - _ringStartedAt < (ulong)RingOnMs * _ticksPerMs;
        }

        // ---- Private methods: output -----------------------------------------------------

        // A result code (5-8): Q1 none, Q2 none for an answered call, V0 numeric, V1 words.
        private void Result(int code, bool answering = false)
        {
            if (_active.Q == 1 || (_active.Q == 2 && answering))
            {
                return;
            }
            byte cr = (byte)_active.Regs[3];
            byte lf = (byte)_active.Regs[4];
            if (_active.V == 0)
            {
                SendText(code.ToString(CultureInfo.InvariantCulture));
                Send(cr);
                return;
            }
            Send(cr);
            Send(lf);
            SendText(Words(code));
            Send(cr);
            Send(lf);
        }

        private static string Words(int code)
        {
            switch (code)
            {
                case ResultOk: return "OK";
                case ResultConnect: return "CONNECT";
                case ResultRing: return "RING";
                case ResultNoCarrier: return "NO CARRIER";
                case ResultError: return "ERROR";
                case ResultConnect1200: return "CONNECT 1200";
                case ResultConnect2400: return "CONNECT 2400";
                default: throw new ArgumentOutOfRangeException(nameof(code));
            }
        }

        private void Echo(byte value)
        {
            Send(value);
        }

        private void SendText(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Send((byte)text[i]);
            }
        }

        private void Send(byte value)
        {
            if (_outCount == OutBufferSize)
            {
                throw new InvalidOperationException("Hayes modem: the buffer to the computer is full (the computer reads nothing).");
            }
            _out[(_outHead + _outCount) % OutBufferSize] = value;
            _outCount++;
        }

        // ---- Private methods: parsing ----------------------------------------------------

        // A decimal parameter; none means 0 (1-3).
        private static int Number(string line, ref int i)
        {
            int n = 0;
            int digits = 0;
            while (i < line.Length && line[i] >= '0' && line[i] <= '9' && digits < 4)
            {
                n = n * 10 + (line[i] - '0');
                i++;
                digits++;
            }
            return n;
        }

        private static bool Set(ref int field, int value, int max)
        {
            if (value < 0 || value > max)
            {
                return false;
            }
            field = value;
            return true;
        }

        // ---- Nested types ----------------------------------------------------------------

        private enum PrefixState
        {
            None,
            SawA,
            InLine,
        }

        private enum ModemMode
        {
            // On hook, taking commands.
            Command,
            // Off hook, waiting the blind-dial or comma time before the call is placed.
            Dialling,
            // Off hook, waiting for the far end's carrier (S7, S9).
            Carrier,
            // On line: data flows.
            Online,
            // On line, but taking commands (after the escape or &D1).
            OnlineCommand,
        }

        // The settings a profile stores, and the S-registers (A-8 to A-13; 4-3 lists which
        // registers are stored with &W: S0, S6 to S12, S18, S25, S26, S36 to S38).
        private sealed class Settings
        {
            public const int RegisterCount = 39;

            public readonly byte[] Regs = new byte[RegisterCount];
            public int B = 1, E = 1, L = 2, M = 1, N = 1, Q, V = 1, W, X = 4, Y;
            public int C, D, G, J, K = 3, P, Qmode = 5, R, S, Xclock;
            public bool Tone;

            // Factory configuration (4-2, "Storable Parameters").
            public static Settings Factory()
            {
                Settings s = new Settings();
                s.Regs[2] = 43;
                s.Regs[3] = 13;
                s.Regs[4] = 10;
                s.Regs[5] = 8;
                s.Regs[6] = 2;
                s.Regs[7] = 30;
                s.Regs[8] = 2;
                s.Regs[9] = 6;
                s.Regs[10] = 14;
                s.Regs[11] = 95;
                s.Regs[12] = 50;
                s.Regs[25] = 5;
                s.Regs[26] = 1;
                s.Regs[36] = 1;
                s.Regs[38] = 20;
                return s;
            }

            public Settings Copy()
            {
                Settings fresh = new Settings();
                Array.Copy(Regs, fresh.Regs, RegisterCount);
                fresh.B = B; fresh.E = E; fresh.L = L; fresh.M = M; fresh.N = N; fresh.Q = Q; fresh.V = V;
                fresh.W = W; fresh.X = X; fresh.Y = Y; fresh.C = C; fresh.D = D; fresh.G = G; fresh.J = J;
                fresh.K = K; fresh.P = P; fresh.Qmode = Qmode; fresh.R = R; fresh.S = S; fresh.Xclock = Xclock;
                fresh.Tone = Tone;
                return fresh;
            }

            // A recalled profile: the stored settings, and every register that is not stored
            // (all but S0, S6 to S12, S18, S25, S26, S36 to S38) at its factory value.
            public Settings Recalled()
            {
                Settings fresh = Copy();
                Settings factory = Factory();
                for (int r = 0; r < RegisterCount; r++)
                {
                    bool stored = r == 0 || (r >= 6 && r <= 12) || r == 18 || r == 25 || r == 26 || (r >= 36 && r <= 38);
                    if (!stored)
                    {
                        fresh.Regs[r] = factory.Regs[r];
                    }
                }
                return fresh;
            }
        }
    }
}
