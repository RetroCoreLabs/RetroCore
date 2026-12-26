//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Tcu2703
{
    /// <summary>
    /// One line of a 2703, start-stop or binary synchronous (the binary synchronous part is in
    /// Tcu2703Line.Bsc.cs). A start-stop line of a 2703: its subchannel address on the channel, its line control word
    /// (the MCW: the command running, the mode, the shift, the sense byte, the 'enable' latch, the
    /// four-byte data word MDW) and its line adapter, which sends and receives bit by bit at the
    /// line's bit times in machine time. Source: IBM 2703 Transmission Control, Component Description
    /// GA27-2703-2 (pages cited at the code) and the 2703 OEM information A27-3012-0.
    /// </summary>
    /// <remarks>
    /// <para>Everything runs on the machine thread: the channel's calls, and <see cref="Run"/> from
    /// <see cref="Ibm2703.Clock"/>. The line steps one bit time at a time while a character can be
    /// on the line (the far end's carrier is on, or a frame is going out); otherwise it sleeps until
    /// the far end's next poll or its own next timer.</para>
    /// <para>Things the manuals leave open, or that are not built, throw
    /// <see cref="NotSupportedException"/>, and this line alone answers it: at initial selection
    /// with Unit Check and Command Reject (GA27-2703-2 page 30, pages 31-34.1); at a command's start
    /// or in the middle of an operation the command ends with Channel End, Device End and Unit
    /// Check, sense Equipment Check (page 31). The other lines of the set go on. Each gap is named
    /// to the machine's problem list once per line. Each has a row in Nuget/BUGS.md under "IBM 2703".</para>
    /// </remarks>
    public sealed partial class Tcu2703Line : IS370Device, IS370SignalingDevice, IS370HaltableDevice, IS370ResettableDevice,
        IS370AddressedDevice, IS370TestStatusDevice
    {
        /// <summary>The 28-second line timeout (GA27-2703-2 pages 27, 28, 33-34).</summary>
        public const long LongTimeout = 28_000_000_000;

        /// <summary>The three-second timeout of an IBM Terminal Control Type I line in control mode (page 33, Timeout).</summary>
        public const long ShortTimeout = 3_000_000_000;

        /// <summary>Time from a command's acceptance to an ending the line decides at once (a chosen value: one 2703 MCW update, the manual gives none).</summary>
        public const long ImmediateNanoseconds = 10_000;

        // TWX special characters as channel bytes (A27-3012-0 Figure 2-37, page 2-53; GA27-2703-2 page 44).
        private const byte TtyWru = 0xA1;
        private const byte TtyXon = 0x89;
        private const byte TtyXoff = 0xC9;
        private const byte TtyEot = 0x21;
        private const byte TtyDelete = 0xFF;

        private readonly Ibm2703 _owner;
        private readonly CommLine _line;
        private readonly Tcu2703Group _group;
        private readonly bool _ibm;
        private readonly int _dataBits;
        private readonly int _stopBits;

        // The gaps this line has named to the problem list already: a program that polls the line
        // meets the same one again and again, and the list names it once.
        private readonly HashSet<string> _gapsReported = new HashSet<string>();

        // The four-byte data word between the channel and the line (MDW-1, page 25: four at a time).
        private readonly byte[] _mdw = new byte[4];
        private int _mdwCount;
        private int _mdwNext;

        private IS370DeviceSignals? _signals;
        private IS370DataPath? _data;
        private Operation _op;
        private S370UnitStatus _pending;
        private byte _sense;
        private bool _enabled;
        private bool _textMode;
        private bool _sendUpper;
        private bool _receiveUpper;
        private long _nextBit;
        private long _ranTo;
        private long _timeoutAt = long.MaxValue;
        private bool _writeHalted;
        private int _writeHaltCharacters;
        private bool _prepareSawStart;
        private bool _prepareHalted;
        private bool _prepareAtSpace;
        private int _breakCharacters;

        // Transmitter: the frame going out (low-order bit first) and its bits left.
        private int _txFrame;
        private int _txBits;
        private int _txPendingCode = -1;

        // Receiver: 0 waiting for a start bit, 1..dataBits data, dataBits+1 the stop bit.
        private int _rxAt;
        private int _rxCode;
        private int _spaceBits;

        internal Tcu2703Line(Ibm2703 owner, Tcu2703Group group, int index, ILineStation? station)
        {
            _owner = owner;
            _group = group;
            Index = index;
            _ibm = group.Kind == Tcu2703LineKind.Ibm2741Correspondence || group.Kind == Tcu2703LineKind.Ibm2741Ebcd;
            _bsc = group.Kind == Tcu2703LineKind.BinarySynchronous;
            _dataBits = _ibm ? 7 : 8;
            _stopBits = _ibm ? 1 : 2;
            _line = new CommLine(
                new CommLineSettings
                {
                    MilliBitsPerSecond = group.Speed,
                    Switched = group.Switched,

                    // A 103A data set is full duplex: its carrier needs no turnaround (a chosen value).
                    // A binary synchronous line is half duplex (page 50) and does wait for clear to
                    // send (see Tcu2703Line.Bsc.cs); its far end is a program over TCP, so the delay
                    // is 0 there too (a chosen value: the manual gives no data set turnaround time).
                    TurnaroundNanoseconds = 0,
                },
                station);
            _line.Woken += OnLineWoken;
        }

        private enum Operation
        {
            None,
            Write,
            Read,
            Inhibit,
            Prepare,
            Enable,
            Break,
            Poll,
        }

        /// <summary>Gets the line's number in its line set, 0 to 7.</summary>
        public int Index { get; }

        /// <summary>Gets the line's subchannel address, once attached.</summary>
        public ushort Address { get; private set; }

        /// <summary>Gets the line to the far end.</summary>
        public CommLine Line => _line;

        /// <summary>Gets the sense byte.</summary>
        public byte SenseByte => _sense;

        /// <summary>Gets a value indicating whether the 'enable' latch is set.</summary>
        public bool Enabled => _enabled;

        /// <summary>Gets a value indicating whether an IBM Terminal Control Type I line is in text mode (else control mode).</summary>
        public bool TextMode => _bsc ? _bscRxText || _bscTxText : _textMode;

        /// <summary>Gets the name of the command running, or "-".</summary>
        public string Command => _op == Operation.None ? "-" : _op.ToString();

        /// <summary>Gets the characters that came in with no receive command running (the 2703 has nowhere to put them: BUGS.md "IBM 2703 characters with no command").</summary>
        public long CharactersWithoutCommand { get; private set; }

        /// <inheritdoc/>
        public ushort DeviceType => 0x2703;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        public bool Busy => _bsc ? _op != Operation.None : _op != Operation.None || _txBits > 0;

        /// <inheritdoc/>
        public S370UnitStatus TestIoStatus => S370UnitStatus.StatusModifier;

        /// <summary>Gets a value indicating whether the line must step bit by bit now.</summary>
        internal bool Stepping => _bsc ? BscStepping : _line.CarrierDetect || _txBits > 0 || _rxAt > 0 || _txPendingCode >= 0 || _op == Operation.Write || _op == Operation.Break;

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals) => _signals = signals;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress) => Address = ioAddress;

        /// <inheritdoc/>
        public void ClearPendingStatus() => _pending = S370UnitStatus.None;

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command)
        {
            _owner.CatchUp();

            // Page 29: Busy, Status Modifier and Control Unit End while the 2703 performs a reset.
            if (_owner.Resetting) return _owner.RefuseWhileResetting(this);

            // Page 31: every sense bit is reset by the next command except No-Op, Halt I/O, Test I/O and Sense.
            if (command != Tcu2703Commands.NoOp && command != Tcu2703Commands.Sense) _sense = 0;
            try
            {
                if (_bsc ? BscRejects(command) : Rejects(command))
                {
                    _sense = Tcu2703Sense.CommandReject;
                    return S370UnitStatus.UnitCheck;
                }
            }
            catch (NotSupportedException ex)
            {
                // Not built, or left open by the manual: Command Reject on this line only. Page 30:
                // a command not acceptable to the 2703 gets Unit Check at initial selection; pages
                // 31-34.1: Command Reject is "a command that is not defined or cannot be executed by
                // the 2703". The problem list names the gap (once for this line).
                ReportGap(ex.Message);
                _sense = Tcu2703Sense.CommandReject;
                return S370UnitStatus.UnitCheck;
            }

            return S370UnitStatus.None;
        }

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            _owner.CatchUp();
            long now = _owner.Now;
            nanoseconds = ImmediateNanoseconds;
            try
            {
                return Start(command, data, now, out nanoseconds);
            }
            catch (NotSupportedException ex)
            {
                // Met at the command's start, after the selection accepted it: this command ends with
                // Channel End, Device End and Unit Check, sense Equipment Check (page 31: a check
                // condition detected within the 2703). The other lines go on.
                nanoseconds = ImmediateNanoseconds;
                return EndOnGapNow(ex.Message);
            }
        }

        /// <summary>Start an accepted command: its ending now, or <see cref="IS370SignalingDevice.NoEndYet"/> work.</summary>
        private S370UnitStatus Start(byte command, IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            if (_bsc) return BscStart(command, data, now, out nanoseconds);
            switch (command)
            {
                case Tcu2703Commands.NoOp:
                case Tcu2703Commands.Sadzer:
                case Tcu2703Commands.Sadone:
                case Tcu2703Commands.Sadtwo:
                case Tcu2703Commands.Sadthree:
                    // Page 29: Channel End and Device End, the unconditional answer to these.
                    return Ends;
                case Tcu2703Commands.Sense:
                    data.TryPutByte(_sense);
                    return Ends;
                case Tcu2703Commands.Disable:
                    // Page 28: the 'enable' latch is reset. Data terminal ready off puts a switched
                    // data set on-hook, which it does at once here (the far end hangs up).
                    _enabled = false;
                    _line.SetControls(false, false, now);
                    return Ends;
                case Tcu2703Commands.Enable:
                    return StartEnable(now, out nanoseconds);
                case Tcu2703Commands.Write:
                    return StartWrite(data, now, out nanoseconds);
                case Tcu2703Commands.Read:
                case Tcu2703Commands.Inhibit:
                    return StartRead(command == Tcu2703Commands.Inhibit ? Operation.Inhibit : Operation.Read, data, now, out nanoseconds);
                case Tcu2703Commands.Prepare:
                    return StartPrepare(now, out nanoseconds);
                case Tcu2703Commands.Break:
                    return StartBreak(data, now, out nanoseconds);
                default:
                    // Select rejected everything else (Wrap too, as not built); a command that gets
                    // here is a fault of this model.
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": command " + command.ToString("X2") + " is not modeled yet.");
            }
        }

        /// <inheritdoc/>
        public bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds)
        {
            _owner.CatchUp();
            ending = S370UnitStatus.None;
            nanoseconds = 0;
            if (!operationTimed) return false;
            if (_bsc) return BscHalt(out ending);
            switch (_op)
            {
                case Operation.Write:
                    // Page 15, Halt I/O: the character being sent and the one buffered go out first,
                    // then Channel End and Device End. The line goes on sending them; this halt
                    // answers nothing now and the line ends the Write when they are out.
                    _writeHalted = true;
                    _writeHaltCharacters = _mdwNext < _mdwCount ? 1 : 0;
                    if (_txBits == 0 && _txPendingCode < 0 && _writeHaltCharacters == 0)
                    {
                        // Nothing on the line and nothing buffered: the Write ends now.
                        ending = Ends;
                        Finish();
                        return true;
                    }

                    return false;
                case Operation.Read:
                case Operation.Inhibit:
                    // The bytes in the MDW go to the channel before the ending, as at any end.
                    Flush();
                    ending = Ends;
                    Finish();
                    return true;
                case Operation.Enable:
                    // Page 30: Halt I/O on Enable before the call is answered (Data Set Ready off)
                    // gives Unit Exception and resets the 'enable' latch; with the call answered,
                    // Channel End and Device End (page 29, "Channel End and Device End", Enable).
                    if (!_line.DataSetReady)
                    {
                        _enabled = false;
                        _line.SetControls(false, false, _owner.Now);
                        ending = Ends | S370UnitStatus.UnitException;
                    }
                    else
                    {
                        ending = Ends;
                    }

                    Finish();
                    return true;
                case Operation.Prepare:
                    // Page 27 note: Halt I/O is ignored while the line is at space; at mark the
                    // Prepare ends at once. Page 30: Unit Exception when the line had started to
                    // receive, none when it never went to space.
                    if (_rxAt > 0 || _prepareAtSpace)
                    {
                        _prepareHalted = true;
                        return false;
                    }

                    ending = Ends | (_prepareSawStart ? S370UnitStatus.UnitException : S370UnitStatus.None);
                    Finish();
                    return true;
                case Operation.Break:
                    // The space character being sent ends the Break.
                    _breakCharacters = 0;
                    _data = null;
                    return false;
                default:
                    return false;
            }
        }

        /// <inheritdoc/>
        public void SystemReset()
        {
            // Page 15: after a reset "the communications line must be enabled by issuing the
            // Enable command where necessary".
            _op = Operation.None;
            _data = null;
            _pending = S370UnitStatus.None;
            _sense = 0;
            _enabled = false;
            _textMode = false;
            _sendUpper = false;
            _receiveUpper = false;
            _txBits = 0;
            _txPendingCode = -1;
            _mdwCount = 0;
            _mdwNext = 0;
            _rxAt = 0;
            _spaceBits = 0;
            _timeoutAt = long.MaxValue;
            if (_bsc) BscReset();
            _line.SetControls(false, false, _owner.Now);
        }

        /// <summary>Raise status on the line's own: control unit end after a refused selection.</summary>
        /// <param name="status">The status.</param>
        internal void RaiseStatus(S370UnitStatus status)
        {
            _pending |= status;
            _signals?.StatusPending();
        }

        /// <summary>When the line next needs to run.</summary>
        /// <param name="now">Machine time.</param>
        /// <returns>Machine time.</returns>
        internal long NextDue(long now)
        {
            long due = _timeoutAt;

            // A Read that has characters waiting from before it began takes them at the next clock.
            if (_bsc && _bscDrain) return now;
            if (Stepping)
            {
                if (_nextBit <= now) _nextBit = _line.NextBit(now);
                return Math.Min(due, _nextBit);
            }

            // The far end changes "now" while it has a frame to send; with no carrier detected the
            // line does not hear it, and the line looks again at its next bit time rather than at
            // once, so a terminal sending into a line that is not answered does not keep the
            // machine thread spinning.
            long change = _line.Station == null ? long.MaxValue : _line.Station.NextChange;
            if (change <= now) change = _line.NextBit(now);
            return Math.Min(due, change);
        }

        /// <summary>Do what is due up to now.</summary>
        /// <param name="now">Machine time.</param>
        internal void Run(long now)
        {
            // Bit times before the last run were not stepped (the line was not stepping then):
            // nothing happened on the line in them that this end heard, so stepping begins after it.
            if (_nextBit <= _ranTo) _nextBit = _line.NextBit(_ranTo);
            try
            {
                if (_bsc && _bscDrain) BscDrain(now);
                RunTo(now);
            }
            finally
            {
                _ranTo = now;
            }
        }

        private void RunTo(long now)
        {
            if (!Stepping)
            {
                _line.Advance(now);
                CheckSignals();
                if (!Stepping)
                {
                    CheckTimeout(now);
                    return;
                }

                _nextBit = _line.NextBit(now);
            }

            while (_nextBit <= now)
            {
                long t = _nextBit;
                Step(t);
                _nextBit = _line.NextBit(t);
                CheckTimeout(t);
                if (!Stepping)
                {
                    _line.Advance(now);
                    CheckSignals();
                    if (!Stepping) break;
                }
            }

            CheckTimeout(now);
        }

        /// <summary>The machine's time went back (a reset): move the line's own times with it.</summary>
        /// <param name="shift">How far back.</param>
        internal void TimeWentBack(long shift)
        {
            if (_timeoutAt != long.MaxValue) _timeoutAt -= shift;
            _nextBit = 0;
            _ranTo = 0;
        }

        private static S370UnitStatus Ends => S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        /// <summary>Command reject at initial selection, by terminal control (pages 26, 32-34.1).</summary>
        private bool Rejects(byte command)
        {
            switch (command)
            {
                case Tcu2703Commands.Write:
                case Tcu2703Commands.Read:
                case Tcu2703Commands.Inhibit:
                case Tcu2703Commands.Prepare:
                case Tcu2703Commands.Enable:
                case Tcu2703Commands.Disable:
                case Tcu2703Commands.Sense:
                case Tcu2703Commands.NoOp:
                case Tcu2703Commands.Sadzer:
                case Tcu2703Commands.Sadone:
                case Tcu2703Commands.Sadtwo:
                case Tcu2703Commands.Sadthree:
                    if (_group.Kind == Tcu2703LineKind.BinarySynchronous && command != Tcu2703Commands.Sense && command != Tcu2703Commands.NoOp)
                    {
                        throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": binary synchronous lines are not modeled yet (GA27-2703-2 pages 47-64); command " + command.ToString("X2") + ".");
                    }

                    return false;
                case Tcu2703Commands.Wrap:
                    // Not built: refused with Command Reject on this line, and named.
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": the Wrap command is not modeled yet (it loops this line's output into the lowest line of the 2703, GA27-2703-2 page 25); refused with Command Reject (BUGS.md \"IBM 2703: Wrap and Poll on IBM Type I not built\").");
                case Tcu2703Commands.Break:
                    // Page 25: valid for the telegraph terminal controls and for IBM Type I with the
                    // Type I Terminal Interrupt feature; "On all other lines this command is rejected".
                    // Page 32 (IBM Type I): Command Reject for Break. Page 34.1 (2741 Break feature)
                    // says Command Reject "is never set for the Read, Write, Break, ..." commands,
                    // which page 25 does not allow: the two disagree for such a line.
                    if (_ibm && _group.Break2741)
                    {
                        throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": Break on a line with the 2741 Break feature - GA27-2703-2 page 25 rejects it, page 34.1 says Command Reject is never set for Break; refused with Command Reject (BUGS.md \"IBM 2703: Break on a line with the 2741 Break feature\").");
                    }

                    return _ibm;
                case Tcu2703Commands.Poll:
                    // Page 25: valid only for IBM Terminal Controls Type I and II. Command Reject for
                    // Poll: page 34 (Telegraph Type II) "For Poll or Search"; page 34.1 (2741 Break)
                    // "by the terminal controls if an associated line has been issued the Poll or
                    // Search command" - "associated" is a line served by that terminal control, which
                    // is the addressed line itself (page 32 says the same of Break and Search on an
                    // IBM Type I line); no other line is meant.
                    if (_ibm && !_group.Break2741)
                    {
                        throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": Poll on an IBM Terminal Control Type I line is not modeled yet (GA27-2703-2 page 25); refused with Command Reject (BUGS.md \"IBM 2703: Wrap and Poll on IBM Type I not built\").");
                    }

                    return true;
                case Tcu2703Commands.Search:
                    // Telegraph Terminal Control Type I only (page 28); rejected here (pages 33, 34.1).
                    return true;
                case Tcu2703Commands.Dial:
                    // No Autocall feature: command reject (page 33, "a Dial command ... to a line not
                    // associated with an installed Autocall Adapter").
                    return true;
                case Tcu2703Commands.Reserve:
                case Tcu2703Commands.Release:
                    // No Two-Processor Switch feature (Figure 7): not a command of this 2703.
                    return true;
                default:
                    // Page 33: "a command that is not defined or cannot be executed by the 2703".
                    return true;
            }
        }

        private S370UnitStatus StartEnable(long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            _enabled = true;

            // A start-stop line keeps request to send on with data terminal ready: the 103A is full duplex.
            _line.SetControls(true, true, now);
            _textMode = false;
            _sendUpper = false;
            _receiveUpper = false;
            if (_line.DataSetReady) return Ends;

            // An automatic-answering data set: no timeout (page 28); the Enable ends when a call comes in.
            _op = Operation.Enable;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        private S370UnitStatus StartWrite(IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;

            // Page 25: ended at once with Channel End, Device End and Unit Exception when the line
            // is receiving data.
            if (_rxAt > 0) return Ends | S370UnitStatus.UnitException;
            if (!Ready()) return InterventionRequired();
            _op = Operation.Write;
            _data = data;
            _mdwCount = 0;
            _mdwNext = 0;
            _writeHalted = false;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        private S370UnitStatus StartRead(Operation op, IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            if (!Ready()) return InterventionRequired();
            _op = op;
            _data = data;
            _mdwCount = 0;
            _spaceBits = 0;
            RestartTimeout(now);
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        private S370UnitStatus StartPrepare(long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            if (!Ready()) return InterventionRequired();
            _op = Operation.Prepare;
            _prepareSawStart = false;
            _prepareHalted = false;
            _prepareAtSpace = false;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        private S370UnitStatus StartBreak(IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            if (!Ready()) return InterventionRequired();
            _op = Operation.Break;
            _data = data;
            _breakCharacters = 0;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        /// <summary>An operation began: the next bit time is after now, and the scheduler hears of the new work.</summary>
        private void Started(long now)
        {
            _nextBit = _line.NextBit(now);
            _owner.Reschedule();
        }

        /// <summary>
        /// The line can carry data: the data set is ready (pages 32-34: intervention required when
        /// the data set is off, on-hook or not in data mode), and a telegraph line has been enabled
        /// (page 34: "the addressed line has not been enabled").
        /// </summary>
        private bool Ready() => _line.DataSetReady && _line.DataTerminalReady && (_ibm || _enabled);

        private S370UnitStatus InterventionRequired()
        {
            _sense |= Tcu2703Sense.InterventionRequired;
            return Ends | S370UnitStatus.UnitCheck;
        }

        /// <summary>The Enable waiting for a call ends when Data Set Ready comes on.</summary>
        private void CheckSignals()
        {
            if (_op == Operation.Enable && _line.DataSetReady) End(Ends);
            else if (_bsc) BscCheckDataSet();
        }

        private void RestartTimeout(long now)
        {
            if (_op == Operation.Read)
            {
                // Pages 33-34.1: 28 seconds without a character; an IBM Type I line in control mode
                // times out after 3 seconds. The receive-control bit that also selects the 3-second
                // timeout on a 2741 Break line is not modeled (BUGS.md "IBM 2703 receive-control bit").
                _timeoutAt = now + (_ibm && !_textMode ? ShortTimeout : LongTimeout);
            }
            else
            {
                _timeoutAt = long.MaxValue;
            }
        }

        private void CheckTimeout(long now)
        {
            if (now < _timeoutAt) return;
            _timeoutAt = long.MaxValue;
            if (_bsc)
            {
                BscTimeoutDue(now);
                return;
            }

            if (_op == Operation.Read || _op == Operation.Prepare)
            {
                Flush();
                _sense |= Tcu2703Sense.Timeout;
                End(Ends | S370UnitStatus.UnitCheck);
            }
        }

        /// <summary>One bit time: a bit out, a bit in.</summary>
        private void Step(long t)
        {
            if (_bsc)
            {
                BscStep(t);
                return;
            }

            bool sending = _txBits > 0;
            bool mark = true;
            if (!sending) sending = LoadNextFrame();
            if (sending)
            {
                mark = (_txFrame & 1) != 0;
                _txFrame >>= 1;
            }

            bool received = _line.Bit(sending, mark, t);
            if (sending && --_txBits == 0) FrameSent();
            Receive(received, t);
        }

        /// <summary>Start the next frame of a Write or a Break, if there is one.</summary>
        private bool LoadNextFrame()
        {
            if (_op == Operation.Break)
            {
                if (_breakCharacters == 0)
                {
                    // Page 25: each byte from the channel is one character of space.
                    if (_data == null || !_data.TryTakeByte(out _))
                    {
                        End(Ends);
                        return false;
                    }

                    _breakCharacters = 1;
                }

                _txFrame = 0;
                _txBits = 1 + _dataBits + _stopBits;
                _breakCharacters--;
                return true;
            }

            if (_op != Operation.Write) return false;
            int code = NextWriteCode();
            if (code < 0) return false;
            int stops = (1 << _stopBits) - 1;
            _txFrame = (code << 1) | (stops << (_dataBits + 1));
            _txBits = 1 + _dataBits + _stopBits;
            return true;
        }

        /// <summary>A frame of a Write or Break is out; a Write whose data is used up ends.</summary>
        private void FrameSent()
        {
            if (_op == Operation.Write)
            {
                if (_writeHalted)
                {
                    if (_writeHaltCharacters == 0 && _txPendingCode < 0) End(Ends);
                    return;
                }

                if (_txPendingCode < 0 && _mdwNext >= _mdwCount && !Fill()) End(Ends);
            }
        }

        /// <summary>Take up to four bytes from the channel into the MDW (page 25).</summary>
        private bool Fill()
        {
            _mdwCount = 0;
            _mdwNext = 0;
            if (_data == null) return false;
            while (_mdwCount < 4 && _data.TryTakeByte(out byte b)) _mdw[_mdwCount++] = b;
            return _mdwCount > 0;
        }

        /// <summary>The line code of the next character of a Write, or -1 when there is none.</summary>
        private int NextWriteCode()
        {
            if (_txPendingCode >= 0)
            {
                int pending = _txPendingCode;
                _txPendingCode = -1;
                return pending;
            }

            if (_writeHalted)
            {
                // After Halt I/O only the character that was buffered still goes out.
                if (_writeHaltCharacters == 0 || _mdwNext >= _mdwCount)
                {
                    End(Ends);
                    return -1;
                }

                _writeHaltCharacters--;
            }
            else if (_mdwNext >= _mdwCount && !Fill())
            {
                End(Ends);
                return -1;
            }

            byte b = _mdw[_mdwNext++];
            if (!_ibm)
            {
                // Page 44: byte bits 0-7 are TWX levels 1-8, level 1 first.
                return Reverse(b);
            }

            return IbmWriteCode(b);
        }

        /// <summary>
        /// IBM Terminal Control Type I transmit (page 39; A27-3012-0 Figure 2-22): byte bits are
        /// S B A 8 4 2 1 C; B goes first. When the shift bit differs from the last case sent, the
        /// 2703 sends upshift or downshift first.
        /// </summary>
        private int IbmWriteCode(byte b)
        {
            int code = ByteToIbmCode(b);
            bool upper = (b & 0x80) != 0;
            if (code == Ibm2741Code.EndOfBlockCode)
            {
                throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": EOB in a Write starts the LRC sequence, whose form GA27-2703-2 page 39 does not give; the Write ends with Equipment Check (BUGS.md \"IBM 2703: LRC after EOB on IBM Terminal Control Type I\").");
            }

            if (code == Ibm2741Code.EndOfTransmission)
            {
                _textMode = false;
                return code;
            }

            if (code == Ibm2741Code.EndOfAddress)
            {
                _textMode = true;
                return code;
            }

            if (code == Ibm2741Code.UpperCase || code == Ibm2741Code.LowerCase)
            {
                _sendUpper = code == Ibm2741Code.UpperCase;
                return code;
            }

            // The shift bit is marked X (either) for EOT, EOA, Y and N in A27-3012-0 Figure 2-22;
            // Y and N are answers, sent in their own case.
            if (upper != _sendUpper && code != Ibm2741Code.Y && code != Ibm2741Code.N)
            {
                _sendUpper = upper;
                _txPendingCode = code;
                return upper ? Ibm2741Code.UpperCase : Ibm2741Code.LowerCase;
            }

            return code;
        }

        /// <summary>One received bit into the receiver.</summary>
        private void Receive(bool mark, long t)
        {
            int charBits = 1 + _dataBits + _stopBits;
            if (mark)
            {
                _spaceBits = 0;
                if (_op == Operation.Prepare && _prepareAtSpace && _rxAt == 0)
                {
                    // Page 27: the line returned to mark after a long space: Channel End and Device End.
                    _prepareAtSpace = false;
                    _timeoutAt = long.MaxValue;
                    End(Ends | (_prepareHalted ? S370UnitStatus.UnitException : S370UnitStatus.None));
                    return;
                }
            }
            else if (++_spaceBits == charBits && (_op == Operation.Read || _op == Operation.Inhibit))
            {
                // Pages 33-34.1: continuous space for one character time during Read or Inhibit:
                // Unit Check with Intervention Required; on an IBM Type I line a break signal
                // also sets Data Check (page 39).
                _rxAt = 0;
                Flush();
                _sense |= (byte)(Tcu2703Sense.InterventionRequired | (_ibm ? Tcu2703Sense.DataCheck : 0));
                End(Ends | S370UnitStatus.UnitCheck);
                return;
            }

            if (_rxAt == 0)
            {
                if (mark) return;
                _rxAt = 1;
                _rxCode = 0;
                if (_op == Operation.Prepare) _prepareSawStart = true;
                return;
            }

            if (_rxAt <= _dataBits)
            {
                if (mark) _rxCode |= 1 << (_rxAt - 1);
                _rxAt++;
                return;
            }

            // The (first) stop bit.
            _rxAt = 0;
            Character(_rxCode, mark, t);
        }

        /// <summary>A whole character has come in.</summary>
        private void Character(int code, bool stopMark, long t)
        {
            if (_op == Operation.Prepare)
            {
                // Page 27: a character is strobed off; at mark at stop-bit time the Prepare ends;
                // at space the 28-second timeout starts and the Prepare waits for mark.
                if (stopMark)
                {
                    if (_ibm) IbmModeOnly(code);
                    End(Ends | (_prepareHalted ? S370UnitStatus.UnitException : S370UnitStatus.None));
                }
                else
                {
                    _prepareAtSpace = true;
                    _timeoutAt = t + LongTimeout;
                }

                return;
            }

            if (_op != Operation.Read && _op != Operation.Inhibit)
            {
                CharactersWithoutCommand++;
                if (_ibm) IbmModeOnly(code);
                return;
            }

            // Pages 33-34.1: space at stop-bit time (the 2703 out of step) is a data check.
            if (!stopMark) _sense |= Tcu2703Sense.DataCheck;
            if (_ibm) IbmCharacter(code, t);
            else TtyCharacter(code, t);
        }

        /// <summary>Telegraph Terminal Control Type II receive (page 44).</summary>
        private void TtyCharacter(int code, long t)
        {
            byte b = (byte)Reverse(code);

            // Delete is not transferred; the special characters end the command after they are
            // transferred (BUGS.md "IBM 2703 ending characters transferred": the manual lists the
            // characters it inhibits and these are not among them).
            if (b == TtyDelete) return;
            if (!Put(b)) return;
            RestartTimeout(t);
            if (b == TtyEot)
            {
                Flush();
                End(Ends | (_sense != 0 ? S370UnitStatus.UnitCheck : S370UnitStatus.None) | S370UnitStatus.UnitException);
            }
            else if (b == TtyWru || b == TtyXon || b == TtyXoff)
            {
                Flush();
                End(Ends | (_sense != 0 ? S370UnitStatus.UnitCheck : S370UnitStatus.None));
            }
        }

        /// <summary>IBM Terminal Control Type I receive (page 39).</summary>
        private void IbmCharacter(int code, long t)
        {
            // Page 39: odd parity over the seven bits; a VRC error is a data check (pages 33-34.1).
            if ((System.Numerics.BitOperations.PopCount((uint)code) & 1) == 0) _sense |= Tcu2703Sense.DataCheck;
            switch (code)
            {
                case Ibm2741Code.UpperCase:
                    _receiveUpper = true;
                    return;
                case Ibm2741Code.LowerCase:
                    _receiveUpper = false;
                    return;
                case Ibm2741Code.Delete:
                case Ibm2741Code.Idle:
                    // Page 27: idle and delete are removed from the incoming message.
                    return;
                case Ibm2741Code.EndOfBlockCode:
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": EOB received - the next character is an LRC check whose handling GA27-2703-2 page 39 does not give; the Read ends with Equipment Check (BUGS.md \"IBM 2703: LRC after EOB on IBM Terminal Control Type I\").");
            }

            byte b = IbmCodeToByte(code, _receiveUpper);
            if (!Put(b)) return;
            RestartTimeout(t);
            S370UnitStatus check = _sense != 0 ? S370UnitStatus.UnitCheck : S370UnitStatus.None;
            if (code == Ibm2741Code.EndOfTransmission)
            {
                // Page 29: EOT ends the Read in control mode, with Unit Exception unless the 2741
                // Break feature is installed (page 46: with it EOT gives only Channel End and Device End).
                _textMode = false;
                Flush();
                End(Ends | check | (_group.Break2741 ? S370UnitStatus.None : S370UnitStatus.UnitException));
            }
            else if (!_textMode && code == Ibm2741Code.EndOfAddress)
            {
                _textMode = true;
                RestartTimeout(t);
            }
            else if (!_textMode && code == Ibm2741Code.N)
            {
                // Page 29: N (negative reply) in control mode: Unit Exception.
                Flush();
                End(Ends | check | S370UnitStatus.UnitException);
            }
        }

        /// <summary>Mode changes of the line-control characters received outside a Read (page 27, Prepare: "line-control characters ... continue to be recognized").</summary>
        private void IbmModeOnly(int code)
        {
            if (code == Ibm2741Code.EndOfTransmission) _textMode = false;
            else if (code == Ibm2741Code.EndOfAddress && !_textMode) _textMode = true;
            else if (code == Ibm2741Code.UpperCase) _receiveUpper = true;
            else if (code == Ibm2741Code.LowerCase) _receiveUpper = false;
        }

        /// <summary>A received byte into the MDW; four bytes go to the channel at once (page 27).</summary>
        private bool Put(byte b)
        {
            _mdw[_mdwCount++] = b;
            if (_mdwCount < 4) return true;
            return Flush();
        }

        /// <summary>The bytes of the MDW to the channel; when the channel takes no more the Read ends (count used up).</summary>
        private bool Flush()
        {
            if (_mdwCount == 0 || _data == null) return true;
            int n = _mdwCount;
            _mdwCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (!_data.TryPutByte(_mdw[i]))
                {
                    End(Ends | (_sense != 0 ? S370UnitStatus.UnitCheck : S370UnitStatus.None));
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// A gap met in the middle of an operation (from <see cref="Ibm2703.Clock"/>): the command
        /// running on this line ends with Channel End, Device End and Unit Check, sense Equipment
        /// Check (page 31: a check condition detected within the 2703). With no command running
        /// (a binary synchronous line holding sync between Writes) there is nothing to carry a
        /// status: the line stops sending and the problem list names it.
        /// </summary>
        /// <param name="message">What, with the manual and page.</param>
        internal void EndOnGap(string message)
        {
            ReportGap(message);
            StopLineWork();
            if (_op == Operation.None) return;
            _sense |= Tcu2703Sense.EquipmentCheck;
            Finish();
            _signals?.EndOperation(Ends | S370UnitStatus.UnitCheck);
        }

        /// <summary>A gap met inside a channel call at a command's start: the ending for the channel, sense Equipment Check (page 31).</summary>
        /// <param name="message">What, with the manual and page.</param>
        /// <returns>Channel End, Device End and Unit Check.</returns>
        private S370UnitStatus EndOnGapNow(string message)
        {
            ReportGap(message);
            StopLineWork();
            Finish();
            _sense |= Tcu2703Sense.EquipmentCheck;
            return Ends | S370UnitStatus.UnitCheck;
        }

        /// <summary>What the line was doing for the command stops: no frame half sent, no character half received, a binary synchronous transmitter off.</summary>
        private void StopLineWork()
        {
            _txBits = 0;
            _txPendingCode = -1;
            _rxAt = 0;
            if (!_bsc) return;
            BscTransmitterOff(_owner.Now);
            BscLosePhase();
            _bscTimer = BscTimer.None;
            _bscPollReceiving = false;
            _bscPollAwaitPad = false;
            _bscDrain = false;
            _timeoutAt = long.MaxValue;
        }

        /// <summary>Name a gap to the machine's problem list, once for this line (a polling program meets it again and again).</summary>
        /// <param name="message">What, with the manual and page.</param>
        private void ReportGap(string message)
        {
            if (!_gapsReported.Add(message)) return;
            _owner.Report(message);
        }

        /// <summary>End the running command with this status (outside Execute).</summary>
        private void End(S370UnitStatus status)
        {
            if (_op == Operation.None) return;
            if ((_sense & (Tcu2703Sense.DataCheck | Tcu2703Sense.InterventionRequired | Tcu2703Sense.Timeout)) != 0) status |= S370UnitStatus.UnitCheck;
            Finish();
            _signals?.EndOperation(status);
        }

        private void Finish()
        {
            _op = Operation.None;
            _data = null;
            _timeoutAt = long.MaxValue;
            _mdwCount = 0;
            _mdwNext = 0;
            _txPendingCode = -1;
        }

        private void OnLineWoken() => _owner.Reschedule();

        /// <summary>The eight bits of a byte in the other order.</summary>
        private static int Reverse(int b)
        {
            int r = 0;
            for (int i = 0; i < 8; i++) r |= ((b >> i) & 1) << (7 - i);
            return r;
        }

        /// <summary>Byte S B A 8 4 2 1 C (bit 0 high) to the line code (B in bit 0, C in bit 6).</summary>
        internal static int ByteToIbmCode(byte b)
        {
            int code = 0;
            for (int k = 0; k < 7; k++) code |= ((b >> (6 - k)) & 1) << k;
            return code;
        }

        /// <summary>Line code to byte S B A 8 4 2 1 C, the shift bit from the case.</summary>
        internal static byte IbmCodeToByte(int code, bool upper)
        {
            int b = upper ? 0x80 : 0;
            for (int k = 0; k < 7; k++) b |= ((code >> k) & 1) << (6 - k);
            return (byte)b;
        }
    }
}
