//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// High-level protocol monitor the bus feeds every settled edge. A concrete monitor reconstructs
    /// the byte stream (ATN commands + data bytes) from the wire so it works for HLE devices and
    /// genuine-ROM LLE drives alike. This is the IEC analogue of <c>IMemoryStreamer</c> — an opt-in
    /// diagnostic hook the bus calls only when one is attached.
    /// </summary>
    public interface IIecBusMonitor
    {
        /// <summary>
        /// Called by the bus after it settles to a new wired-OR state.
        /// </summary>
        /// <param name="previous">The wired-OR bus state before this change.</param>
        /// <param name="current">The wired-OR bus state after this change.</param>
        void OnBusEdge(IECLine previous, IECLine current);
    }

    /// <summary>
    /// The direction of an observed IEC data byte, as inferred from the most recent ATN command.
    /// </summary>
    public enum IecByteDirection
    {
        /// <summary>A command byte sent by the controller under ATN (LISTEN/TALK/OPEN/…).</summary>
        [System.ComponentModel.Description("command (under ATN)")]
        Command,

        /// <summary>A data byte the controller sent to the addressed listener (e.g. a filename, write data).</summary>
        [System.ComponentModel.Description("controller -> device")]
        ControllerToDevice,

        /// <summary>A data byte the addressed talker sent back to the controller (e.g. file contents, status).</summary>
        [System.ComponentModel.Description("device -> controller")]
        DeviceToController
    }

    /// <summary>
    /// Raised when the sniffer decodes a complete ATN command byte.
    /// </summary>
    /// <param name="command">The decoded command (class + device/channel).</param>
    /// <param name="rawByte">The raw command byte as it appeared on the wire.</param>
    public delegate void IecCommandObserved(IECCommandInfo command, byte rawByte);

    /// <summary>
    /// Raised when the sniffer decodes a complete data byte (ATN released).
    /// </summary>
    /// <param name="data">The data byte.</param>
    /// <param name="direction">Inferred transfer direction (controller→device or device→controller).</param>
    /// <param name="eoi">True when the byte was flagged end-of-information (EOI).</param>
    public delegate void IecDataObserved(byte data, IecByteDirection direction, bool eoi);

    /// <summary>
    /// Raised when lines moved with ATN released in a way that is not the standard byte protocol: a
    /// program's own transfer code, or fast serial. Raised once when it ends, with the counts, and
    /// also when it starts if CLK moves in it, since such a stretch can last for minutes. Fast
    /// serial that moves SRQ only is over in eight pulses and is raised at its end only.
    /// </summary>
    /// <param name="ended">False when it starts, true when it ends.</param>
    /// <param name="clockPulses">CLK pulses so far that belong to no byte.</param>
    /// <param name="srqPulses">SRQ pulses so far that belong to no byte.</param>
    public delegate void IecOtherTrafficObserved(bool ended, int clockPulses, int srqPulses);

    /// <summary>Raised when the computer called and nobody on the bus answered.</summary>
    /// <param name="device">The device it called, or -1 when nobody answered ATN itself.</param>
    public delegate void IecNoAnswerObserved(int device);

    /// <summary>
    /// A passive, read-only IEC protocol analyzer. Attach it with <see cref="IECBus.AttachMonitor"/>
    /// and subscribe to <see cref="OnCommand"/> / <see cref="OnData"/> to get a high-level decode of
    /// the bus traffic for debugging, unit tests, and the Avalonia bus-debug UI.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The decode follows the RECEIVE half of <see cref="IecSerialDevice"/> - the same CLK/DATA
    /// handshake the genuine KERNAL bit-bangs - but never drives a line, so it observes devices
    /// without a processor and genuine-ROM drives identically. Bytes are 8 bits LSB first, each
    /// sampled when the talker RELEASES CLK; DATA asserted (low) is a logical 0, released (high) a
    /// logical 1.
    /// </para>
    /// <para>
    /// <b>What counts as a byte.</b> Every step of the handshake in Commodore's C64 KERNAL (the ROM
    /// with SHA-1 1d503e56df85a62fee696e7618dc5b4e781df1bb, sending a byte at ED40h to EDACh) must be there: the listener holds
    /// DATA low while the talker releases CLK (ready to send), the listener then releases DATA
    /// (ready for data), eight CLK pulses follow, and the listener pulls DATA low while the talker
    /// holds CLK low (the byte is taken). DATA may change during the bits only while CLK is low. Clock pulses without all of it are not a byte: on
    /// 2026-12-27 a C128 with a real-ROM 1571 moved 6,028 fast bytes, one CLK change each, and this
    /// class, which did not look for the answer then, made 335 bytes $FF of them.
    /// </para>
    /// <para>
    /// <b>Anything else</b> with ATN released is reported by <see cref="OnOtherTraffic"/> as line
    /// movement without a byte value, since the lines alone do not say what it carries.
    /// </para>
    /// <para>
    /// <b>EOI</b> is read from the order of the line changes, no clock needed: after ready-for-data
    /// the talker of a last byte waits (over 200 us) until the listener pulls DATA low and lets it go
    /// again, and only then pulls CLK for bit 0. Commodore's C64 KERNAL (serial4.0) does it on both
    /// sides: ISOUR ISR02/ISR03 as talker, ACPTR ACP00C as listener.
    /// </para>
    /// <para>
    /// A byte is reported when the listener's answer is seen, a few cycles after bit 7.
    /// </para>
    /// <para>
    /// <b>Nobody there.</b> A device that was told to listen holds DATA low when ATN is released, so
    /// CLK let go with DATA free means it is not there; so does an ATN during which nobody pulled
    /// DATA at all. The C64 KERNAL looks at the same line at ED44h before it sends a byte, and gives
    /// DEVICE NOT PRESENT.
    /// </para>
    /// </remarks>
    public sealed class IecBusSniffer : IIecBusMonitor
    {
        /// <summary>
        /// More CLK pulses than this, or this many SRQ pulses, without a byte make other traffic. A
        /// standard transfer has a few CLK pulses between its bytes (the turnaround after TALK);
        /// eight SRQ pulses are one fast byte.
        /// </summary>
        private const int OtherTrafficPulses = 8;

        private Phase _phase = Phase.WaitHold;

        private int _bitCount;
        private byte _shift;
        private bool _eoi;          // the listener pulled DATA between ready-for-data and bit 0
        private bool _eoiAnswered;  // and let it go again: the talker's byte is due
        private bool _commandMode;

        // Direction: a TALK command (then ATN release) turns the bus around so the addressed device
        // sends to the controller; otherwise the controller sends to a listener.
        private bool _talkAddressed;

        // CLK and SRQ pulses with ATN released since the last byte or ATN change: those that belong
        // to no byte, and those of the byte being read (dropped when it is a byte, added when not).
        private int _otherClock;
        private int _otherSrq;
        private int _frameClock;
        private bool _inOther;
        private int _expectedSrq;     // SRQ pulses of a fast byte that was already handed over whole

        // For "nobody answered": whether a listener is called and has not been heard since, and
        // what ATN brought so far.
        private bool _listenerCalled;
        private int _listener;
        private bool _dataSeenUnderAtn;
        private bool _commandSeenUnderAtn;

        /// <summary>Raised when a complete ATN command byte is decoded.</summary>
        public event IecCommandObserved? OnCommand;

        /// <summary>Raised when a complete data byte is decoded (ATN released).</summary>
        public event IecDataObserved? OnData;

        /// <summary>Raised about traffic that is not the standard byte protocol, see <see cref="IecOtherTrafficObserved"/>.</summary>
        public event IecOtherTrafficObserved? OnOtherTraffic;

        /// <summary>Raised when the computer called and nobody answered.</summary>
        public event IecNoAnswerObserved? OnNoAnswer;

        /// <summary>
        /// Tells the sniffer that a fast serial byte was handed over whole, so that the pulses that go
        /// with it are known: eight on SRQ when the computer sends, one on CLK when a drive does.
        /// </summary>
        /// <param name="fromDevice">True when a drive sent it.</param>
        public void FastByteHandedOver(bool fromDevice)
        {
            _listenerCalled = false;
            _otherClock = 0;
            _frameClock = 0;
            if (!fromDevice)
            {
                _expectedSrq += 8;
            }
        }

        /// <summary>Drop all decode state back to idle (e.g. on a bus reset between tests).</summary>
        public void Reset()
        {
            _commandMode = false;
            _talkAddressed = false;
            _inOther = false;
            _otherClock = 0;
            _otherSrq = 0;
            _expectedSrq = 0;
            _listenerCalled = false;
            StartByte();
        }

        /// <summary>
        /// Gets a value indicating whether a device that was told to talk owes a byte: it said it was
        /// ready to send, the listener answered as for a last byte (DATA low, then free again), and no
        /// bit has come since. A talker with something to send starts its byte at once; one that has
        /// nothing, a drive asked for a file it does not have, stays like this.
        /// </summary>
        public bool TalkerOwesAByte => _eoiAnswered && _talkAddressed && !_commandMode && _phase == Phase.WaitStart;

        /// <inheritdoc/>
        public void OnBusEdge(IECLine previous, IECLine current)
        {
            // A bus reset drops us to power-on decode state.
            if ((current & IECLine.Reset) != 0)
            {
                EndOtherTraffic();
                Reset();
                return;
            }

            bool atn = (current & IECLine.Atn) != 0;
            bool clk = (current & IECLine.Clk) != 0;
            bool data = (current & IECLine.Data) != 0;
            bool srqPulled = (current & ~previous & IECLine.Srq) != 0;
            bool clkWas = (previous & IECLine.Clk) != 0;
            bool dataWas = (previous & IECLine.Data) != 0;
            bool atnChanged = atn != _commandMode;   // right also when the first change comes with ATN low

            if (atnChanged)
            {
                // DATA still low at the ATN change is the answer to a byte that waits for one.
                if (_phase == Phase.WaitAnswer && data)
                {
                    EmitByte();
                }
                EndOtherTraffic();
                if (!atn && !_commandSeenUnderAtn && !_dataSeenUnderAtn)
                {
                    OnNoAnswer?.Invoke(-1);
                }
                _commandMode = atn;
                if (atn)
                {
                    _listenerCalled = false;
                    _commandSeenUnderAtn = false;
                    _dataSeenUnderAtn = false;
                    _talkAddressed = false;   // a fresh command sequence re-addresses the bus
                }
                StartByte();
            }

            if (atn && data)
            {
                _dataSeenUnderAtn = true;
            }

            if (srqPulled && !_commandMode)
            {
                _listenerCalled = false;
                if (_expectedSrq > 0)
                {
                    _expectedSrq--;      // of a fast byte that was reported whole
                    _frameClock = 0;
                }
                else
                {
                    _otherSrq++;
                }
                // SRQ clocks fast serial, never a standard byte: what was being read is not one.
                // CLK is held low through a fast byte, and its release is the next ready-to-send.
                NotAByte(clk);
            }
            Step(clk, data, clkWas, dataWas);
        }

        // Waits for the next byte, forgetting the pulses of the one before.
        private void StartByte()
        {
            _phase = Phase.WaitHold;
            _bitCount = 0;
            _shift = 0;
            _frameClock = 0;
            _eoiAnswered = false;
        }

        // The handshake, one line change at a time. "low" is a line that is pulled.
        private void Step(bool clk, bool data, bool clkWas, bool dataWas)
        {
            if (clkWas && !clk)
            {
                _frameClock++;
            }
            if (_phase >= Phase.BitWaitRelease && _phase <= Phase.WaitLastHold && !clk && data != dataWas)
            {
                // A talker changes DATA only while it holds CLK low, or as it pulls it, so a listener
                // can read the bit at any time CLK is released (C64 KERNAL ED66h to ED8Bh: DATA is set,
                // then CLK let go, then CLK pulled and DATA let go in one write).
                NotAByte(clk);
                return;
            }
            switch (_phase)
            {
                case Phase.WaitHold:
                    // The talker holds CLK low before it says it is ready to send. A command that
                    // starts with CLK and DATA both released (ATN pulled after an UNLISTEN) would
                    // otherwise be read one bit early.
                    if (clk)
                    {
                        _phase = Phase.WaitReadyToSend;
                    }
                    break;

                case Phase.WaitReadyToSend:
                    // CLK released while the listener holds DATA: ready to send.
                    if (!clk)
                    {
                        if (data)
                        {
                            _phase = Phase.WaitReadyForData;
                        }
                        else
                        {
                            if (_listenerCalled)
                            {
                                _listenerCalled = false;
                                OnNoAnswer?.Invoke(_listener);
                            }
                            NotAByte(clk);
                        }
                    }
                    break;

                case Phase.WaitReadyForData:
                    // The listener releases DATA while CLK is still released: ready for data.
                    if (clk)
                    {
                        NotAByte(clk);
                    }
                    else if (!data)
                    {
                        _eoi = false;
                        _eoiAnswered = false;
                        _phase = Phase.WaitStart;
                    }
                    break;

                case Phase.WaitStart:
                    // The talker pulls CLK to begin bit 0. A listener that pulls DATA before that is
                    // acknowledging an EOI (serial4.0 ACPTR ACP00C; the talker waits in ISOUR ISR03).
                    if (clk)
                    {
                        _bitCount = 0;
                        _shift = 0;
                        _eoiAnswered = false;
                        _phase = Phase.BitWaitRelease;
                    }
                    else if (data)
                    {
                        _eoi = true;
                    }
                    else if (_eoi && dataWas)
                    {
                        // The listener's answer is over; the talker now has to begin its byte.
                        _eoiAnswered = true;
                    }
                    break;

                case Phase.BitWaitRelease:
                    // The bit is valid when the talker RELEASES CLK. DATA released (high) = logical 1.
                    if (!clk)
                    {
                        if (!data)
                        {
                            _shift |= (byte)(1 << _bitCount);
                        }
                        _bitCount++;
                        _phase = _bitCount >= 8 ? Phase.WaitLastHold : Phase.BitWaitAssert;
                    }
                    break;

                case Phase.BitWaitAssert:
                    // Between bits the talker re-asserts CLK before releasing it for the next bit.
                    if (clk)
                    {
                        _phase = Phase.BitWaitRelease;
                    }
                    break;

                case Phase.WaitLastHold:
                    // The talker holds CLK low after bit 7 and lets go of DATA.
                    if (clk)
                    {
                        _phase = Phase.WaitAnswer;
                    }
                    break;

                case Phase.WaitAnswer:
                    // The listener pulls DATA: the byte is taken (C64 KERNAL EDA6h waits for it, and
                    // gives up with an error). When bit 7 is a 0 the listener can
                    // pull before the talker lets go, and DATA never goes high in between; then DATA
                    // is still low when the talker releases CLK for the next byte.
                    if (data && (!dataWas || !clk))
                    {
                        EmitByte();
                        StartByte();
                        _phase = clk ? Phase.WaitReadyToSend : Phase.WaitReadyForData;
                        break;
                    }
                    if (!clk)
                    {
                        NotAByte(clk);
                    }
                    break;
            }
        }

        // What was read is not a standard byte: its CLK pulses count as other traffic, and the next
        // byte is looked for from here.
        private void NotAByte(bool clk)
        {
            if (!_commandMode)
            {
                _otherClock += _frameClock;
                if (!_inOther && _otherClock > OtherTrafficPulses)
                {
                    _inOther = true;
                    OnOtherTraffic?.Invoke(false, _otherClock, _otherSrq);
                }
            }
            StartByte();
            if (clk)
            {
                _phase = Phase.WaitReadyToSend;
            }
        }

        // A standard byte, an ATN change or a reset ends other traffic.
        private void EndOtherTraffic()
        {
            if (_inOther || _otherSrq >= OtherTrafficPulses)
            {
                _inOther = false;
                OnOtherTraffic?.Invoke(true, _otherClock + _frameClock, _otherSrq);
            }
            _otherClock = 0;
            _otherSrq = 0;
        }

        private void EmitByte()
        {
            _frameClock = 0;
            EndOtherTraffic();
            if (_commandMode)
            {
                IECCommandInfo info = IECCommandInfo.Decode(_shift);
                _commandSeenUnderAtn = true;
                if (info.Command == IECCommand.Listen)
                {
                    _listenerCalled = true;
                    _listener = info.Address;
                }
                else if (info.Command == IECCommand.Unlisten || info.Command == IECCommand.Talk)
                {
                    _listenerCalled = false;
                }
                if (info.Command == IECCommand.Talk)
                {
                    _talkAddressed = true;
                }
                else if (info.Command == IECCommand.Untalk || info.Command == IECCommand.Listen)
                {
                    _talkAddressed = false;
                }
                OnCommand?.Invoke(info, _shift);
            }
            else
            {
                _listenerCalled = false;
                IecByteDirection dir = _talkAddressed ? IecByteDirection.DeviceToController : IecByteDirection.ControllerToDevice;
                OnData?.Invoke(_shift, dir, _eoi);
            }
        }

        private enum Phase
        {
            WaitHold,
            WaitReadyToSend,
            WaitReadyForData,
            WaitStart,
            BitWaitRelease,
            BitWaitAssert,
            WaitLastHold,
            WaitAnswer,
        }
    }
}
