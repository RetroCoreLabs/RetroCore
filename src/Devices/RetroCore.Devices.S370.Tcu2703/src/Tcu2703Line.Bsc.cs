//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Tcu2703
{
    /// <summary>
    /// The binary synchronous part of a 2703 line: the Synchronous Features ("SF") with the
    /// Synchronous Terminal Control for EBCDIC, as IBM 2703 Transmission Control, Component
    /// Description GA27-2703-2 pages 47-64 give them (pages cited at the code).
    /// </summary>
    /// <remarks>
    /// <para>The line is half duplex (page 50): it sends with request to send on and receives
    /// with it off. It sends without a gap, one character after the other, bit 7 of each byte
    /// first (page 51); it receives by hunting for two SYN characters in the bit stream ("sync
    /// pattern", page 48), after which it is in character phase and takes eight bits a character.
    /// The block check is CRC-16 (page 53, Table II) in <see cref="BscBlockCheck"/>.</para>
    /// <para>The 2703 holds up to eight bytes of a line between the channel and the line (page
    /// 12: "eight bytes for BSC"; MDW-1 and MDW-2, page 17). A Write takes bytes from the channel
    /// into those eight, four at a time; a Read gives the channel four at a time, or fewer at the
    /// end. Characters received in character phase while no Read runs are kept in the same
    /// eight bytes for the Read that follows (a Prepare or a Poll command-chained to a Read);
    /// a ninth is lost, and the Read then sets Lost Data (page 58 note).</para>
    /// <para>Not installed: Autocall (Dial is rejected, page 57), Station-Selection (Address
    /// Prepare and Search are rejected, pages 56, 59-61), Synchronous Clock (the modem gives the
    /// bit clock, so a Write starts with two SYN characters, not six, page 58). What the manual
    /// leaves open throws <see cref="NotSupportedException"/>: at initial selection the command
    /// gets Command Reject; at a command's start or in the middle of an operation the command ends
    /// with Unit Check and Equipment Check; only this line, and the problem list names it once
    /// (rows "IBM 2703 BSC" in Nuget/BUGS.md).</para>
    /// </remarks>
    public sealed partial class Tcu2703Line
    {
        /// <summary>The three-second timeout of a binary synchronous Read, Poll, and second transparent Write (pages 58, 59, 61).</summary>
        public const long BscTimeout = 3_000_000_000;

        /// <summary>Two SYN characters (DLE SYN in transparent mode) go into the data every second in text mode (page 48).</summary>
        public const long BscSyncInterval = 1_000_000_000;

        /// <summary>Set Mode byte bit 1: Error Index byte mode (page 56).</summary>
        private const byte SetModeErrorIndex = 0x40;

        /// <summary>Error Index byte bit 4: data check in the block (page 50).</summary>
        private const byte ErrorIndexDataCheck = 0x08;

        /// <summary>Error Index byte bit 5: overrun in the block (page 50).</summary>
        private const byte ErrorIndexOverrun = 0x04;

        /// <summary>The 2703's eight bytes of a synchronous line (page 12).</summary>
        private const int BscBufferSize = 8;

        private readonly bool _bsc;

        // Set Mode (page 56): done since the last reset or Disable, and the Error Index byte mode.
        private bool _bscModeSet;
        private bool _bscErrorIndexMode;

        // Transmitter. _bscTransmitting is request to send on: the line is in transmit mode.
        private bool _bscTransmitting;
        private int _bscTxChar;
        private int _bscTxBits;
        private readonly byte[] _bscGen = new byte[16];
        private int _bscGenHead;
        private int _bscGenCount;
        private BscAfter _bscAfter;
        private BscBlockCheck _bscTxCheck;
        private bool _bscTxText;
        private bool _bscTxTransparent;
        private bool _bscTxLastDle;
        private bool _bscSecondWrite;
        private bool _bscIdle;
        private bool _bscWriteHalted;
        private long _bscSyncDue;
        private int _bscHeld = -1;

        // The bytes from the channel for a Write or Poll (MDW-1 and MDW-2 as a ring).
        private readonly byte[] _bscOut = new byte[BscBufferSize];
        private int _bscOutHead;
        private int _bscOutCount;
        private bool _bscOutStopped;

        // Poll: receiving the reply, the index character, a timeout to pass to the chained Read.
        private bool _bscPollReceiving;
        private bool _bscPollAwaitPad;
        private int _bscPollIndex = -1;
        private bool _bscPollTimedOut;

        // Receiver.
        private bool _bscPhase;
        private int _bscHunt;
        private int _bscRxChar;
        private int _bscRxBits;
        private BscBlockCheck _bscRxCheck;
        private bool _bscRxText;
        private bool _bscRxTransparent;
        private bool _bscRxDle;
        private bool _bscRxLastDle;
        private bool _bscRxSawSyn;
        private int _bscRxCheckLeft;
        private byte _bscRxEnd;
        private byte _bscRxPadFor;
        private byte _bscErrorIndex;
        private BscTimer _bscTimer;
        private bool _bscDrain;

        // Characters received in character phase with no Read running.
        private readonly byte[] _bscPending = new byte[BscBufferSize];
        private int _bscPendingCount;
        private bool _bscPendingLost;

        /// <summary>What the transmitter does when the characters queued are out.</summary>
        private enum BscAfter
        {
            None,

            /// <summary>The Write or Poll ends: transmit mode off, Channel End and Device End.</summary>
            EndWrite,

            /// <summary>The Write ends but the line goes on sending time-fill in sync (page 59, page 62 Write).</summary>
            EndKeepSending,

            /// <summary>The Poll's ENQ and pad are out: receive mode, the three-second timeout (page 61).</summary>
            PollReceive,
        }

        /// <summary>Which timer runs in <c>_timeoutAt</c>.</summary>
        private enum BscTimer
        {
            None,
            Read,
            Poll,
            Idle,
        }

        /// <summary>Gets a value indicating whether a binary synchronous line is in character phase (it has found two SYN characters, page 48).</summary>
        public bool CharacterPhase => _bscPhase;

        /// <summary>Gets a value indicating whether a binary synchronous line is in transparent mode, sending or receiving (page 59).</summary>
        public bool TransparentMode => _bscTxTransparent || _bscRxTransparent;

        /// <summary>Gets a value indicating whether a binary synchronous line is in Error Index byte mode (Set Mode, page 56).</summary>
        public bool ErrorIndexMode => _bscErrorIndexMode;

        private bool BscStepping => _bscTransmitting || _bscPhase || _line.CarrierDetect || _bscRxBits > 0;

        /// <summary>Command reject at initial selection on a binary synchronous line (page 56; pages 31-33).</summary>
        private bool BscRejects(byte command)
        {
            switch (command)
            {
                case Tcu2703Commands.Enable:
                    if (!_bscModeSet)
                    {
                        // Pages 56-57 say Set Mode must come first and not what happens otherwise:
                        // refused with Command Reject on this line, and named.
                        throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": Enable with no Set Mode since the last reset or Disable - GA27-2703-2 pages 56-57 say Set Mode must come first and do not say what happens otherwise; refused with Command Reject (BUGS.md \"IBM 2703 BSC: Enable before Set Mode\").");
                    }

                    return false;
                case Tcu2703Commands.Wrap:
                    // Not built (page 25): refused with Command Reject on this line, and named.
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": the Wrap command is not modeled yet (GA27-2703-2 page 25); refused with Command Reject (BUGS.md \"IBM 2703: Wrap and Poll on IBM Type I not built\").");
                case Tcu2703Commands.SetMode:
                case Tcu2703Commands.Disable:
                case Tcu2703Commands.Write:
                case Tcu2703Commands.Read:
                case Tcu2703Commands.Prepare:
                case Tcu2703Commands.Poll:
                case Tcu2703Commands.Sense:
                case Tcu2703Commands.NoOp:
                case Tcu2703Commands.Sadzer:
                case Tcu2703Commands.Sadone:
                case Tcu2703Commands.Sadtwo:
                case Tcu2703Commands.Sadthree:
                    return false;
                default:
                    // Dial without the Autocall feature: Command Reject (page 57). Address Prepare
                    // and Search without the Station-Selection feature, and Break, Inhibit,
                    // Search, Reserve, Release and undefined codes: "a command that is not
                    // defined or cannot be executed by the 2703" (page 31).
                    return true;
            }
        }

        /// <summary>Start an accepted command on a binary synchronous line.</summary>
        private S370UnitStatus BscStart(byte command, IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            switch (command)
            {
                case Tcu2703Commands.NoOp:
                case Tcu2703Commands.Sadzer:
                case Tcu2703Commands.Sadone:
                case Tcu2703Commands.Sadtwo:
                case Tcu2703Commands.Sadthree:
                    return Ends;
                case Tcu2703Commands.Sense:
                    data.TryPutByte(_sense);
                    return Ends;
            }

            // The line still holds sync between the two Writes of a transparent block (page 59)
            // or after DLE ITB ended a second Write: only the next Write or Disable is described.
            if (_bscIdle && command != Tcu2703Commands.Write && command != Tcu2703Commands.Disable)
            {
                throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": command " + command.ToString("X2") + " while the line holds sync between Writes - GA27-2703-2 page 59 describes only the next Write (BUGS.md \"IBM 2703 BSC: sync between Writes\").");
            }

            // What waited for a Read is gone when another command comes.
            if (command != Tcu2703Commands.Read)
            {
                _bscPendingCount = 0;
                _bscPendingLost = false;
                _bscPollIndex = -1;
                _bscPollTimedOut = false;
            }

            switch (command)
            {
                case Tcu2703Commands.SetMode:
                    // Page 56: one byte from storage; bit 1 is the Error Index byte mode, the other
                    // bits are not used. Halt I/O cannot reach it: the byte is taken at once.
                    if (data.TryTakeByte(out byte mode))
                    {
                        _bscErrorIndexMode = (mode & SetModeErrorIndex) != 0;
                        _bscModeSet = true;
                    }

                    return Ends;
                case Tcu2703Commands.Enable:
                    // Selection refused an Enable with no Set Mode before it (BscRejects).
                    // Page 56.1: a private line ends at once; a switched line when the local data
                    // set is operational. Request to send stays off: the line is in receive mode.
                    _enabled = true;
                    _line.SetControls(true, false, now);
                    if (_line.DataSetReady) return Ends;
                    _op = Operation.Enable;
                    nanoseconds = IS370SignalingDevice.NoEndYet;
                    Started(now);
                    return S370UnitStatus.None;
                case Tcu2703Commands.Disable:
                    // Page 57: the enabling is reset, a call on a switched line ends, and Set Mode
                    // must come again before Enable.
                    _enabled = false;
                    _bscModeSet = false;
                    _bscErrorIndexMode = false;
                    BscTransmitterOff(now);
                    BscLosePhase();
                    _timeoutAt = long.MaxValue;
                    _bscTimer = BscTimer.None;
                    _line.SetControls(false, false, now);
                    return Ends;
                case Tcu2703Commands.Write:
                case Tcu2703Commands.Poll:
                    return BscStartWrite(command == Tcu2703Commands.Poll ? Operation.Poll : Operation.Write, data, now, out nanoseconds);
                case Tcu2703Commands.Read:
                    return BscStartRead(data, now, out nanoseconds);
                case Tcu2703Commands.Prepare:
                    BscNeedEnabled(command);
                    BscNeedDataSet(command);

                    // Page 57: Prepare ends when a sync pattern has been detected. A line already in
                    // character phase has detected it.
                    if (_bscPhase) return Ends;
                    _op = Operation.Prepare;
                    nanoseconds = IS370SignalingDevice.NoEndYet;
                    Started(now);
                    return S370UnitStatus.None;
                default:
                    // Selection rejected everything else; a command that gets here is a fault of this model.
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": command " + command.ToString("X2") + " is not modeled on a binary synchronous line.");
            }
        }

        private S370UnitStatus BscStartWrite(Operation op, IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            byte command = op == Operation.Poll ? Tcu2703Commands.Poll : Tcu2703Commands.Write;
            BscNeedEnabled(command);
            BscNeedDataSet(command);
            _op = op;
            _data = data;
            _bscOutHead = 0;
            _bscOutCount = 0;
            _bscOutStopped = false;
            _bscHeld = -1;
            _bscWriteHalted = false;
            _bscPollReceiving = false;
            _bscPollAwaitPad = false;
            _bscAfter = BscAfter.None;
            BscFillOut();
            if (_bscIdle && op == Operation.Write)
            {
                // The second Write of a transparent block (page 59), or the Write after DLE ITB:
                // the line is sending already; no leading characters.
                _bscIdle = false;
                _timeoutAt = long.MaxValue;
                _bscTimer = BscTimer.None;
                _bscSecondWrite = _bscTxTransparent;
            }
            else
            {
                // Page 58: a character of marks, a pad and two SYN characters before the first
                // character. The receiver stops: the line is half duplex.
                BscLosePhase();
                _bscIdle = false;
                _bscSecondWrite = false;
                _bscTxText = false;
                _bscTxTransparent = false;
                _bscTxLastDle = false;
                _bscGenHead = 0;
                _bscGenCount = 0;
                _bscTxBits = 0;
                BscPush(BscCharacters.Pad);
                BscPush(BscCharacters.Pad);
                BscPush(BscCharacters.Syn);
                BscPush(BscCharacters.Syn);
                _bscTransmitting = true;
                _line.SetControls(true, true, now);
            }

            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        private S370UnitStatus BscStartRead(IS370DataPath data, long now, out long nanoseconds)
        {
            nanoseconds = ImmediateNanoseconds;
            BscNeedEnabled(Tcu2703Commands.Read);

            // Page 58: common-carrier equipment not operational, sense bit 1.
            if (!_line.DataSetReady) return InterventionRequired();
            _op = Operation.Read;
            _data = data;
            _mdwCount = 0;
            _bscRxText = false;
            _bscRxTransparent = false;
            _bscRxDle = false;
            _bscRxLastDle = false;
            _bscRxCheckLeft = 0;
            _bscRxPadFor = 0;
            _bscErrorIndex = 0;
            _bscRxSawSyn = _bscPhase;

            // Page 58: three seconds from the Read's acceptance to SOH, STX or an ending character.
            _timeoutAt = now + BscTimeout;
            _bscTimer = BscTimer.Read;

            // The index character of a Poll and the characters that came before the Read go to
            // storage at the next clock, never inside this channel call.
            _bscDrain = _bscPollIndex >= 0 || _bscPollTimedOut || _bscPendingCount > 0 || _bscPendingLost;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            Started(now);
            return S370UnitStatus.None;
        }

        /// <summary>A Read takes what waited for it: the Poll's index character (page 61), then the characters received before it.</summary>
        private void BscDrain(long now)
        {
            _bscDrain = false;
            if (_op != Operation.Read) return;
            if (_bscPendingLost)
            {
                // Page 58 note: data lost because the Read was late.
                _bscPendingLost = false;
                _sense |= Tcu2703Sense.LostData;
            }

            if (_bscPollIndex >= 0)
            {
                byte index = (byte)_bscPollIndex;
                _bscPollIndex = -1;
                if (!BscPut(index)) return;
            }

            if (_bscPollTimedOut)
            {
                // Page 62: the Timeout sense bit set during the Poll ends the chained Read with Unit
                // Check and Timeout. The order (index first, then the ending) follows the sentence
                // order of page 62; the manual does not say whether the index is stored first.
                _bscPollTimedOut = false;
                _sense |= Tcu2703Sense.Timeout;
                BscEndRead(Ends);
                return;
            }

            int n = _bscPendingCount;
            int i = 0;
            while (i < n && _op == Operation.Read)
            {
                BscReadCharacter(_bscPending[i], now);
                i++;
            }

            // What a Read that ended did not take stays for the next one.
            int left = n - i;
            for (int k = 0; k < left; k++) _bscPending[k] = _bscPending[i + k];
            _bscPendingCount = left;
        }

        /// <summary>Halt I/O on a binary synchronous line (pages 63-64).</summary>
        private bool BscHalt(out S370UnitStatus ending)
        {
            ending = S370UnitStatus.None;
            switch (_op)
            {
                case Operation.Write:
                    // Page 64: the SF sends the characters it holds, then the command ends. The
                    // manual names no pad and no block check here, and none is added.
                    if (!_bscTransmitting || (!_line.ClearToSend(_owner.Now) && _bscTxBits == 0))
                    {
                        BscTransmitterOff(_owner.Now);
                        ending = Ends;
                        Finish();
                        return true;
                    }

                    _bscWriteHalted = true;
                    _bscOutStopped = true;
                    return false;
                case Operation.Poll:
                    // Page 64: Poll ends at once with Channel End and Device End.
                    BscTransmitterOff(_owner.Now);
                    _bscPollReceiving = false;
                    ending = Ends;
                    Finish();
                    return true;
                case Operation.Read:
                    // Page 64: data transfer stops, Unit Check and Lost Data, the command ends at once.
                    _sense |= Tcu2703Sense.LostData;
                    _mdwCount = 0;
                    BscLosePhase();
                    ending = Ends | S370UnitStatus.UnitCheck;
                    Finish();
                    return true;
                case Operation.Prepare:
                    // Page 63: before character phase (a Prepare in phase has ended already).
                    ending = Ends | S370UnitStatus.UnitException;
                    Finish();
                    return true;
                case Operation.Enable:
                    // Page 63: on a switched network before the call is answered, Unit Exception.
                    // "Otherwise ... the SF is not reset" - read as: in this case it is, so the
                    // enabling is reset as on a start-stop line (page 30).
                    _enabled = false;
                    _line.SetControls(false, false, _owner.Now);
                    ending = Ends | S370UnitStatus.UnitException;
                    Finish();
                    return true;
                default:
                    return false;
            }
        }

        private void BscReset()
        {
            _bscModeSet = false;
            _bscErrorIndexMode = false;
            _bscTransmitting = false;
            _bscTxBits = 0;
            _bscGenCount = 0;
            _bscAfter = BscAfter.None;
            _bscTxText = false;
            _bscTxTransparent = false;
            _bscSecondWrite = false;
            _bscIdle = false;
            _bscPollReceiving = false;
            _bscPollIndex = -1;
            _bscPollTimedOut = false;
            _bscPendingCount = 0;
            _bscPendingLost = false;
            _bscDrain = false;
            _bscTimer = BscTimer.None;
            BscLosePhase();
        }

        private void BscNeedEnabled(byte command)
        {
            if (_enabled) return;
            throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": command " + command.ToString("X2") + " on a binary synchronous line that is not enabled - GA27-2703-2 page 57 says Prepare is accepted only on an enabled line and gives no status for the others (BUGS.md \"IBM 2703 BSC: command on a line not enabled\").");
        }

        private void BscNeedDataSet(byte command)
        {
            if (_line.DataSetReady) return;
            throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": command " + command.ToString("X2") + " with the data set not ready - GA27-2703-2 page 58 gives status for this only under Read (BUGS.md \"IBM 2703 BSC: data set not ready\").");
        }

        /// <summary>The data set went off: a Read ends with Intervention Required (page 58); for Write and Poll the manual gives no status.</summary>
        private void BscCheckDataSet()
        {
            if (_line.DataSetReady) return;
            if (_op == Operation.Read)
            {
                _sense |= Tcu2703Sense.InterventionRequired;
                BscEndRead(Ends);
            }
            else if (_op == Operation.Write || _op == Operation.Poll || _op == Operation.Prepare)
            {
                throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": the data set went off during " + _op + " - GA27-2703-2 page 58 ends a Write on it but gives no status (BUGS.md \"IBM 2703 BSC: data set not ready\").");
            }
        }

        private void BscTimeoutDue(long now)
        {
            BscTimer timer = _bscTimer;
            _bscTimer = BscTimer.None;
            switch (timer)
            {
                case BscTimer.Read:
                    if (_op != Operation.Read) return;

                    // Page 58: Channel End, Device End and Unit Check, sense bit 7.
                    _sense |= Tcu2703Sense.Timeout;
                    BscEndRead(Ends);
                    return;
                case BscTimer.Poll:
                    if (_op != Operation.Poll) return;
                    if (_bscPhase)
                    {
                        throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": Poll timed out in character phase - GA27-2703-2 page 61 gives the ending only for a line not in phase (BUGS.md \"IBM 2703 BSC: Poll replies\").");
                    }

                    // Page 61: Channel End, Device End and Status Modifier; the Timeout sense bit is
                    // set and ends the chained Read (page 62).
                    // The ending is the one page 61 gives, without Unit Check although a sense bit is
                    // set: the Unit Check comes on the chained Read.
                    _sense |= Tcu2703Sense.Timeout;
                    _bscPollTimedOut = true;
                    _bscPollReceiving = false;
                    Finish();
                    _signals?.EndOperation(Ends | S370UnitStatus.StatusModifier);
                    return;
                case BscTimer.Idle:
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": no Write within three seconds while the line holds sync between Writes - GA27-2703-2 page 59 gives Unit Check and Timeout, but the Write that would carry it has ended (BUGS.md \"IBM 2703 BSC: sync between Writes\").");
            }
        }

        /// <summary>One bit time of a binary synchronous line: a bit out in transmit mode, a bit in otherwise.</summary>
        private void BscStep(long t)
        {
            // The data set going off ends a Read; for the other commands the manual gives no status.
            if (_op != Operation.None && _op != Operation.Enable && !_line.DataSetReady) BscCheckDataSet();
            bool sending = false;
            bool mark = true;
            if (_bscTransmitting && _line.ClearToSend(t))
            {
                if (_bscTxBits > 0 || BscLoadCharacter(t))
                {
                    sending = true;
                    mark = (_bscTxChar & 1) != 0;
                    _bscTxChar >>= 1;
                    _bscTxBits--;
                }
            }

            bool received = _line.Bit(sending, mark, t);
            if (!_bscTransmitting && !sending) BscReceiveBit(received, t);
        }

        /// <summary>The next character to send, bit 7 of the byte (its low-order bit) first; false when transmit mode ended.</summary>
        private bool BscLoadCharacter(long t)
        {
            if (!_line.DataSetReady) BscCheckDataSet();
            while (_bscGenCount == 0)
            {
                if (!BscProduce(t)) return false;
            }

            _bscTxChar = _bscGen[_bscGenHead];
            _bscGenHead = (_bscGenHead + 1) & (_bscGen.Length - 1);
            _bscGenCount--;
            _bscTxBits = 8;
            return true;
        }

        /// <summary>Queue the next characters for the line, or end; false when transmit mode ended.</summary>
        private bool BscProduce(long t)
        {
            switch (_bscAfter)
            {
                case BscAfter.EndWrite:
                    _bscAfter = BscAfter.None;
                    BscTransmitterOff(t);
                    BscEnd(Ends, false);
                    return false;
                case BscAfter.EndKeepSending:
                    // The ending first: it clears the line's timer, which the idle time-fill sets again.
                    _bscAfter = BscAfter.None;
                    BscEnd(Ends, false);
                    BscStartIdle(t);
                    return true;
                case BscAfter.PollReceive:
                    // Page 61: after the ENQ the SF enters receive mode, Channel End and Device
                    // End are not given, and a three-second timeout starts.
                    _bscAfter = BscAfter.None;
                    BscTransmitterOff(t);
                    _bscPollReceiving = true;
                    _bscPollAwaitPad = false;
                    _timeoutAt = t + BscTimeout;
                    _bscTimer = BscTimer.Poll;
                    return false;
            }

            if (_op != Operation.Write && _op != Operation.Poll)
            {
                if (_bscIdle)
                {
                    // Time-fill between Writes: DLE SYN in transparent mode, SYN in text (page 62, Write).
                    if (_bscTxTransparent) BscPush(BscCharacters.Dle);
                    BscPush(BscCharacters.Syn);
                    return true;
                }

                BscTransmitterOff(t);
                return false;
            }

            // Page 48: two SYN characters every second in text mode (DLE SYN in transparent mode).
            if (_bscTxText && t >= _bscSyncDue)
            {
                _bscSyncDue = t + BscSyncInterval;
                if (_bscTxTransparent)
                {
                    BscPush(BscCharacters.Dle);
                    BscPush(BscCharacters.Syn);
                }
                else
                {
                    BscPush(BscCharacters.Syn);
                    BscPush(BscCharacters.Syn);
                }

                return true;
            }

            if (!BscNextByte(out byte b))
            {
                BscInterfaceStop();
                return true;
            }

            if (_op == Operation.Poll && !_bscTxText) BscPollByte(b, t);
            else BscWriteByte(b, t);

            // Page 62, Write: the Stop signal says the last character has been transferred. The
            // first Write of a transparent block ends with it (page 59), while that character is
            // still going out, so the chained second Write follows it with no time-fill between.
            if (_op == Operation.Write && _bscTxTransparent && !_bscSecondWrite && !_bscWriteHalted
                && _bscOutStopped && _bscOutCount == 0 && _bscHeld < 0 && _bscAfter == BscAfter.None)
            {
                BscEnd(Ends, false);
                BscStartIdle(t);
            }

            return true;
        }

        /// <summary>The channel gives no more bytes (count used up, page 62), or Halt I/O emptied the buffer (page 64).</summary>
        private void BscInterfaceStop()
        {
            if (_op == Operation.Write && _bscTxTransparent && !_bscSecondWrite && !_bscWriteHalted)
            {
                // Page 59, page 62 Write: the first Write of a transparent block ends; the SF keeps
                // transparent sync with DLE SYN until the second Write.
                _bscAfter = BscAfter.EndKeepSending;
                return;
            }

            if (_bscWriteHalted)
            {
                // Page 64: Halt I/O - the buffered characters are out, the command ends.
                _bscTxText = false;
                _bscTxTransparent = false;
                _bscAfter = BscAfter.EndWrite;
                return;
            }

            // Page 58: a pad after the last character. Page 48: the stop ends text mode; page 59:
            // a second Write ending on its count leaves transparent mode. Page 62: a Poll whose
            // list ends sends what it holds and ends with Channel End and Device End.
            _bscTxText = false;
            _bscTxTransparent = false;
            BscPush(BscCharacters.Pad);
            _bscAfter = BscAfter.EndWrite;
        }

        /// <summary>A byte of a Write (pages 48-49, 58-59).</summary>
        private void BscWriteByte(byte b, long t)
        {
            if (_bscTxTransparent)
            {
                if (_bscSecondWrite && b == BscCharacters.Dle)
                {
                    // Page 59: under the second Write no DLE is added; DLE ETB, DLE ETX or DLE ITB
                    // leaves transparent mode and ends the command. The first DLE of a sequence is
                    // not in the block check (page 49).
                    BscPushData(BscCharacters.Dle, false);
                    if (!BscNextByte(out byte follower)) return;
                    if (follower == BscCharacters.Etb || follower == BscCharacters.Etx || follower == BscCharacters.Itb)
                    {
                        _bscTxTransparent = false;
                        BscPushData(follower, true);
                        BscEndOfBlock(follower, true);
                        return;
                    }

                    BscPushData(follower, true);
                    return;
                }

                if (b == BscCharacters.Dle)
                {
                    // Page 49: a DLE from storage goes out as DLE DLE; the first is not in the check.
                    BscPushData(BscCharacters.Dle, false);
                }

                BscPushData(b, true);
                return;
            }

            if (_bscTxText)
            {
                // Page 48: SYN is never in the check. ETB and ETX send the check and a pad and turn
                // the line round; ITB sends the check and two SYN characters and goes on.
                if (b == BscCharacters.Syn)
                {
                    BscPushData(b, false);
                }
                else
                {
                    BscPushData(b, true);
                    if (b == BscCharacters.Etb || b == BscCharacters.Etx || b == BscCharacters.Itb)
                    {
                        BscEndOfBlock(b, false);
                    }
                    else if (b == BscCharacters.Stx && _bscTxLastDle)
                    {
                        // Page 59: DLE STX after the SYN characters of an ITB block: transparent
                        // again, DLE and STX in the check.
                        _bscTxTransparent = true;
                    }
                }

                _bscTxLastDle = b == BscCharacters.Dle;
                return;
            }

            // Control mode. Page 48: SOH or STX enters text mode and starts the check, without
            // itself; DLE STX enters transparent mode (page 49).
            BscPushData(b, false);
            if (b == BscCharacters.Soh || b == BscCharacters.Stx)
            {
                _bscTxText = true;
                _bscTxTransparent = b == BscCharacters.Stx && _bscTxLastDle;
                _bscTxCheck.Reset();
                _bscSyncDue = t + BscSyncInterval;
            }

            _bscTxLastDle = b == BscCharacters.Dle;
        }

        /// <summary>A byte of a Poll in control mode (page 61): the poll list until ENQ, then the index character.</summary>
        private void BscPollByte(byte b, long t)
        {
            if (b != BscCharacters.Enq)
            {
                BscWriteByte(b, t);
                return;
            }

            // The index character follows ENQ in storage and is kept for the chained Read; a pad
            // follows the turnaround character (page 49).
            BscPushData(b, false);
            _bscPollIndex = BscNextByte(out byte index) ? index : -1;
            BscPush(BscCharacters.Pad);
            _bscAfter = BscAfter.PollReceive;
        }

        /// <summary>ETB, ETX or ITB has gone into the check: queue the check characters and what follows them.</summary>
        private void BscEndOfBlock(byte end, bool secondWrite)
        {
            BscPush(_bscTxCheck.FirstCheckCharacter);
            BscPush(_bscTxCheck.SecondCheckCharacter);
            _bscTxCheck.Reset();
            if (end == BscCharacters.Itb)
            {
                // Page 48: two SYN characters after the check; the direction is not reversed. Page
                // 59: DLE ITB ends the second Write, and the line stays in text mode.
                BscPush(BscCharacters.Syn);
                BscPush(BscCharacters.Syn);
                if (secondWrite)
                {
                    _bscSecondWrite = false;
                    _bscAfter = BscAfter.EndKeepSending;
                }

                return;
            }

            // Pages 48 and 58: the check, one pad, then receive mode; bytes after the end are not sent.
            _bscTxText = false;
            _bscTxTransparent = false;
            BscPush(BscCharacters.Pad);
            _bscAfter = BscAfter.EndWrite;
        }

        /// <summary>The line goes on sending time-fill after a Write ended (pages 59, 62).</summary>
        private void BscStartIdle(long t)
        {
            _bscIdle = true;
            _bscSecondWrite = false;
            _timeoutAt = t + BscTimeout;
            _bscTimer = BscTimer.Idle;
        }

        private void BscTransmitterOff(long t)
        {
            _bscIdle = false;
            if (!_bscTransmitting) return;
            _bscTransmitting = false;
            _bscTxBits = 0;
            _bscGenCount = 0;
            _bscGenHead = 0;
            _line.SetControls(_line.DataTerminalReady, false, t);
            _bscHunt = 0;
            _bscRxBits = 0;
        }

        private void BscPushData(byte b, bool inCheck)
        {
            if (inCheck) _bscTxCheck.AddCharacter(b);
            BscPush(b);
        }

        private void BscPush(byte b)
        {
            _bscGen[(_bscGenHead + _bscGenCount) & (_bscGen.Length - 1)] = b;
            _bscGenCount++;
        }

        /// <summary>The next byte of a Write or Poll from the eight bytes, refilled four at a time (page 17).</summary>
        private bool BscNextByte(out byte b)
        {
            if (_bscHeld >= 0)
            {
                b = (byte)_bscHeld;
                _bscHeld = -1;
                return true;
            }

            if (_bscOutCount <= BscBufferSize / 2) BscFillOut();
            if (_bscOutCount == 0)
            {
                b = 0;
                return false;
            }

            b = _bscOut[_bscOutHead];
            _bscOutHead = (_bscOutHead + 1) & (BscBufferSize - 1);
            _bscOutCount--;
            return true;
        }

        private void BscFillOut()
        {
            if (_bscOutStopped || _data == null) return;
            int room = BscBufferSize - _bscOutCount;
            if (room > BscBufferSize / 2) room = BscBufferSize / 2;
            if (_bscOutCount == 0) room = BscBufferSize;
            for (int i = 0; i < room; i++)
            {
                if (!_data.TryTakeByte(out byte b))
                {
                    _bscOutStopped = true;
                    return;
                }

                _bscOut[(_bscOutHead + _bscOutCount) & (BscBufferSize - 1)] = b;
                _bscOutCount++;
            }
        }

        /// <summary>One received bit: hunt for SYN SYN, or assemble a character in phase.</summary>
        private void BscReceiveBit(bool mark, long t)
        {
            int bit = mark ? 1 : 0;
            if (!_bscPhase)
            {
                // The last sixteen bits, the oldest in bit 0: the first character in the low byte.
                _bscHunt = (_bscHunt >> 1) | (bit << 15);
                if (_bscHunt == ((BscCharacters.Syn << 8) | BscCharacters.Syn))
                {
                    _bscPhase = true;
                    _bscRxBits = 0;
                    _bscRxChar = 0;
                    _bscRxSawSyn = true;
                    BscSyncFound();
                }

                return;
            }

            _bscRxChar |= bit << _bscRxBits;
            if (++_bscRxBits < 8) return;
            byte c = (byte)_bscRxChar;
            _bscRxBits = 0;
            _bscRxChar = 0;
            BscCharacter(c, t);
        }

        /// <summary>Character phase is established.</summary>
        private void BscSyncFound()
        {
            // Page 57: Prepare ends when a sync pattern has been detected.
            if (_op == Operation.Prepare) BscEnd(Ends, false);
        }

        private void BscCharacter(byte c, long t)
        {
            if (_op == Operation.Read)
            {
                BscReadCharacter(c, t);
                return;
            }

            if (_op == Operation.Poll && _bscPollReceiving)
            {
                BscPollReply(c, t);
                return;
            }

            // No Read yet: the character waits in the 2703's eight bytes.
            if (_bscPendingCount < BscBufferSize)
            {
                _bscPending[_bscPendingCount++] = c;
                return;
            }

            CharactersWithoutCommand++;
            _bscPendingLost = true;
            BscLosePhase();
        }

        /// <summary>A character after a Poll's ENQ (page 61).</summary>
        private void BscPollReply(byte c, long t)
        {
            if (_bscPollAwaitPad)
            {
                _bscPollAwaitPad = false;
                if (!BscCharacters.IsValidPad(c))
                {
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": EOT answered a poll with no valid pad after it - GA27-2703-2 page 61 does not say what follows (BUGS.md \"IBM 2703 BSC: Poll replies\").");
                }

                // Page 61-62: a negative reply. The SF returns to transmit mode and sends the next
                // character after the index character at once, with no characters of its own
                // before it (the manual names none); a list that has ended ends the Poll.
                BscLosePhase();
                _timeoutAt = long.MaxValue;
                _bscTimer = BscTimer.None;
                _bscPollReceiving = false;
                if (!BscNextByte(out byte next))
                {
                    BscEnd(Ends, false);
                    return;
                }

                _bscHeld = next;
                _bscTransmitting = true;
                _bscTxBits = 0;
                _line.SetControls(true, true, t);
                return;
            }

            if (c == BscCharacters.Syn) return;
            if (c == BscCharacters.Eot)
            {
                _bscPollAwaitPad = true;
                return;
            }

            // Page 61: the first character after phase is not EOT: Channel End, Device End and
            // Status Modifier. The character is the first the chained Read takes after the index.
            _timeoutAt = long.MaxValue;
            _bscTimer = BscTimer.None;
            _bscPollReceiving = false;
            _bscPending[0] = c;
            _bscPendingCount = 1;
            BscEnd(Ends | S370UnitStatus.StatusModifier, false);
        }

        /// <summary>A received character under Read (pages 48-50, 58-59).</summary>
        private void BscReadCharacter(byte c, long t)
        {
            if (_bscRxCheckLeft > 0)
            {
                _bscRxCheck.AddCharacter(c);
                if (--_bscRxCheckLeft > 0) return;
                if (!_bscRxCheck.IsZero)
                {
                    // Page 58: data check, sense bit 4; page 50: bit 4 of the Error Index byte.
                    _sense |= Tcu2703Sense.DataCheck;
                    _bscErrorIndex |= ErrorIndexDataCheck;
                }

                _bscRxCheck.Reset();
                if (_bscErrorIndexMode)
                {
                    // Page 50: the Error Index byte follows ITB, ETB or ETX in storage.
                    byte index = _bscErrorIndex;
                    _bscErrorIndex = 0;
                    if (!BscPut(index)) return;
                }

                // Page 49.1: after ITB the SF stays in text mode and a new check starts with the
                // next character but SYN; ETB and ETX end the Read and the SF hunts again.
                if (_bscRxEnd != BscCharacters.Itb) BscEndRead(Ends);
                return;
            }

            if (_bscRxPadFor != 0)
            {
                byte end = _bscRxPadFor;
                _bscRxPadFor = 0;
                if (BscCharacters.IsValidPad(c))
                {
                    // Pages 49-49.1, 58: EOT ends with Unit Exception; ENQ, NAK and DLE-stick with
                    // Channel End and Device End. No check is compared.
                    BscEndRead(end == BscCharacters.Eot ? Ends | S370UnitStatus.UnitException : Ends);
                    return;
                }

                // Page 49 note: an invalid pad goes to storage as data and receiving goes on.
                BscPut(c);
                return;
            }

            if (!_bscRxTransparent && c == BscCharacters.Syn)
            {
                // Page 49: SYN is deleted and not in the check.
                _bscRxSawSyn = true;
                return;
            }

            if (_bscRxSawSyn)
            {
                // Page 58: the three seconds run again from each SYN sequence followed by a non-SYN character.
                _bscRxSawSyn = false;
                _timeoutAt = t + BscTimeout;
                _bscTimer = BscTimer.Read;
            }

            if (_bscRxTransparent)
            {
                BscReadTransparent(c);
                return;
            }

            if (_bscRxText)
            {
                BscReadText(c);
                return;
            }

            BscReadControl(c, t);
        }

        private void BscReadTransparent(byte c)
        {
            if (!_bscRxDle)
            {
                // Page 49.1: every first DLE in transparent mode is deleted and not in the check.
                if (c == BscCharacters.Dle)
                {
                    _bscRxDle = true;
                    return;
                }

                _bscRxCheck.AddCharacter(c);
                BscPut(c);
                return;
            }

            _bscRxDle = false;
            switch (c)
            {
                case BscCharacters.Dle:
                    // DLE DLE: one DLE to storage, in the check once.
                    _bscRxCheck.AddCharacter(c);
                    BscPut(c);
                    return;
                case BscCharacters.Syn:
                    // DLE SYN: time-fill, deleted, not in the check.
                    return;
                case BscCharacters.Etb:
                case BscCharacters.Etx:
                case BscCharacters.Itb:
                    // Page 49.1: the end character as in normal mode; transparent mode ends.
                    _bscRxTransparent = false;
                    _bscRxCheck.AddCharacter(c);
                    if (!BscPut(c)) return;
                    _bscRxEnd = c;
                    _bscRxCheckLeft = 2;
                    return;
                case BscCharacters.Enq:
                    _bscRxTransparent = false;
                    _bscRxCheck.AddCharacter(c);
                    if (!BscPut(c)) return;
                    _bscRxPadFor = c;
                    return;
                case BscCharacters.Eot:
                case BscCharacters.Nak:
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": DLE " + (c == BscCharacters.Eot ? "EOT" : "NAK") + " received in transparent mode - GA27-2703-2 page 49.1 makes it a data check, page 59 an end of transparent mode (BUGS.md \"IBM 2703 BSC: DLE EOT and DLE NAK in transparent mode\").");
                default:
                    // Page 49.1: DLE and any other character sets Data Check; receiving goes on.
                    // The character goes to storage, the DLE being deleted as every first DLE is (page 59).
                    _sense |= Tcu2703Sense.DataCheck;
                    _bscErrorIndex |= ErrorIndexDataCheck;
                    _bscRxCheck.AddCharacter(c);
                    BscPut(c);
                    return;
            }
        }

        private void BscReadText(byte c)
        {
            _bscRxCheck.AddCharacter(c);
            if (!BscPut(c)) return;
            switch (c)
            {
                case BscCharacters.Etb:
                case BscCharacters.Etx:
                case BscCharacters.Itb:
                    // Pages 49, 49.1: the check characters follow.
                    _bscRxEnd = c;
                    _bscRxCheckLeft = 2;
                    break;
                case BscCharacters.Enq:
                case BscCharacters.Nak:
                case BscCharacters.Eot:
                    // Pages 49-49.1: ended by a valid pad.
                    _bscRxPadFor = c;
                    break;
                case BscCharacters.Stx:
                    // Page 59: DLE STX in text mode (after an ITB block) starts transparent mode.
                    if (_bscRxLastDle) _bscRxTransparent = true;
                    break;
            }

            // Page 50: in text mode a DLE-stick sequence is data.
            _bscRxLastDle = c == BscCharacters.Dle;
        }

        private void BscReadControl(byte c, long t)
        {
            switch (c)
            {
                case BscCharacters.Soh:
                case BscCharacters.Stx:
                    // Page 49: text mode; the check starts, without this character. DLE STX: transparent.
                    if (!BscPut(c)) return;
                    _bscRxText = true;
                    _bscRxTransparent = c == BscCharacters.Stx && _bscRxLastDle;
                    _bscRxCheck.Reset();
                    _bscRxLastDle = false;
                    _timeoutAt = t + BscTimeout;
                    _bscTimer = BscTimer.Read;
                    return;
                case BscCharacters.Etb:
                case BscCharacters.Etx:
                case BscCharacters.Itb:
                    throw new NotSupportedException("IBM 2703 at " + Address.ToString("X3") + ": " + (c == BscCharacters.Etb ? "ETB" : c == BscCharacters.Etx ? "ETX" : "ITB") + " received outside text mode - GA27-2703-2 pages 49-49.1 describe it only after SOH or STX started the block check (BUGS.md \"IBM 2703 BSC: block end outside text mode\").");
                case BscCharacters.Enq:
                case BscCharacters.Nak:
                case BscCharacters.Eot:
                    if (!BscPut(c)) return;
                    _bscRxPadFor = c;
                    _bscRxLastDle = false;
                    return;
                default:
                    if (!BscPut(c)) return;

                    // Page 49.1: outside text mode a DLE-stick sequence (ACK 0, ACK 1, WACK, RVI)
                    // followed by a valid pad ends the Read like NAK.
                    if (_bscRxLastDle && BscCharacters.IsStick(c))
                    {
                        _bscRxPadFor = BscCharacters.Dle;
                        _bscRxLastDle = false;
                        return;
                    }

                    _bscRxLastDle = c == BscCharacters.Dle;
                    return;
            }
        }

        /// <summary>A received byte into the data word; four go to the channel at once (page 17). False when the Read ended (count used up).</summary>
        private bool BscPut(byte b)
        {
            _mdw[_mdwCount++] = b;
            if (_mdwCount < 4) return true;
            return BscFlush();
        }

        private bool BscFlush()
        {
            if (_mdwCount == 0 || _data == null) return true;
            int n = _mdwCount;
            _mdwCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (!_data.TryPutByte(_mdw[i]))
                {
                    // Page 58: count decremented to zero, sense bit 6; page 62: the Interface Stop
                    // stops the transfer, Unit Check and Lost Data.
                    _sense |= Tcu2703Sense.LostData;
                    BscLosePhase();
                    BscEnd(Ends, true);
                    return false;
                }
            }

            return true;
        }

        /// <summary>The Read ends: what is in the data word goes to the channel, the SF hunts for sync again (page 49).</summary>
        private void BscEndRead(S370UnitStatus status)
        {
            if (_op != Operation.Read) return;
            if (!BscFlush()) return;
            BscLosePhase();
            BscEnd(status, true);
        }

        /// <summary>End the running command (outside a channel call); any sense bit set gives Unit Check.</summary>
        private void BscEnd(S370UnitStatus status, bool read)
        {
            if (_op == Operation.None) return;
            if (_sense != 0) status |= S370UnitStatus.UnitCheck;
            if (read) _mdwCount = 0;
            _bscTimer = BscTimer.None;
            Finish();
            _signals?.EndOperation(status);
        }

        private void BscLosePhase()
        {
            _bscPhase = false;
            _bscHunt = 0;
            _bscRxBits = 0;
            _bscRxChar = 0;
            _bscRxTransparent = false;
            _bscRxText = false;
            _bscRxDle = false;
        }
    }
}
