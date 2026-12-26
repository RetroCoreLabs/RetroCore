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
    /// <param name="eoi">True when the byte was flagged end-of-information (best-effort; see remarks).</param>
    public delegate void IecDataObserved(byte data, IecByteDirection direction, bool eoi);

    /// <summary>
    /// A passive, read-only IEC protocol analyzer. Attach it with <see cref="IECBus.AttachMonitor"/>
    /// and subscribe to <see cref="OnCommand"/> / <see cref="OnData"/> to get a high-level decode of
    /// the bus traffic for debugging, unit tests, and the Avalonia bus-debug UI.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The decode mirrors the RECEIVE half of <see cref="IecSerialDevice"/> exactly — the same
    /// CLK/DATA handshake the genuine KERNAL bit-bangs — but never drives a line, so it observes
    /// HLE devices and genuine-ROM LLE drives identically. Bytes are 8 bits LSB first, each sampled
    /// when the talker RELEASES CLK; DATA asserted (low) is a logical 0, released (high) a logical 1.
    /// </para>
    /// <para>
    /// EOI is read from the order of the line changes, no clock needed: after ready-for-data the
    /// talker of a last byte waits (over 200 µs) until the listener pulls DATA low and lets it go
    /// again, and only then pulls CLK for bit 0. Commodore's C64 KERNAL (serial4.0) does it on both
    /// sides: ISOUR ISR02/ISR03 as talker, ACPTR ACP00C as listener. A DATA pull between
    /// ready-for-data and the first CLK pull is that acknowledgement, so the byte is flagged EOI.
    /// </para>
    /// </remarks>
    public sealed class IecBusSniffer : IIecBusMonitor
    {
        private Phase _phase = Phase.Idle;
        private bool _atnPrev;

        private int _bitCount;
        private byte _shift;
        // The listener pulled DATA between ready-for-data and bit 0: the EOI acknowledgement.
        private bool _eoi;
        private bool _commandMode;

        // Direction inference: a TALK command (then ATN release) turns the bus around so the
        // addressed device sends back to the controller; otherwise the controller sends to a listener.
        private bool _talkAddressed;

        /// <summary>Raised when a complete ATN command byte is decoded.</summary>
        public event IecCommandObserved? OnCommand;

        /// <summary>Raised when a complete data byte is decoded (ATN released).</summary>
        public event IecDataObserved? OnData;

        /// <summary>Drop all decode state back to idle (e.g. on a bus reset between tests).</summary>
        public void Reset()
        {
            _phase = Phase.Idle;
            _atnPrev = false;
            _bitCount = 0;
            _shift = 0;
            _commandMode = false;
            _talkAddressed = false;
        }

        /// <inheritdoc/>
        public void OnBusEdge(IECLine previous, IECLine current)
        {
            // A bus reset drops us to power-on decode state.
            if ((current & IECLine.Reset) != 0)
            {
                Reset();
                return;
            }

            bool atn = (current & IECLine.Atn) != 0;
            bool clk = (current & IECLine.Clk) != 0;
            bool data = (current & IECLine.Data) != 0;

            // ATN edges frame command vs data, mirroring IecSerialDevice.Enter/LeaveCommandMode.
            if (atn && !_atnPrev)
            {
                _commandMode = true;
                _talkAddressed = false;   // a fresh command sequence re-addresses the bus
                StartByte();
            }
            else if (!atn && _atnPrev)
            {
                _commandMode = false;
                // The data that follows flows toward the talker if one was addressed, else to the listener.
                StartByte();
            }
            _atnPrev = atn;

            Step(clk, data);
        }

        private void StartByte()
        {
            _phase = Phase.WaitHold;
            _bitCount = 0;
            _shift = 0;
        }

        // Level-based receive FSM framed on the IEC ready-for-data (RFD) handshake, so it works for
        // BOTH transfer directions — including the TALK turnaround, whose extra CLK releases (the
        // controller handing CLK to the drive, then the drive's own ready-release) would otherwise be
        // mis-sampled as data bits. A byte begins only after RFD: the talker has released CLK AND the
        // listener has released DATA (both lines high), after which the talker re-asserts CLK (the
        // "not-EOI" beat) and clocks 8 bits, each valid on the CLK release. Passive — never drives.
        //
        // The ready-for-data only counts after the talker has held CLK low: Commodore's C64 KERNAL
        // (serial4.0, ISOURA then ISOUR) pulls CLK low, checks the listener holds DATA low, releases
        // CLK (ready to send), waits for DATA to be released (ready for data), then pulls CLK low
        // for bit 0. A command that starts with CLK and DATA both already released (ATN pulled
        // after an UNLISTEN, which releases CLK) is otherwise read one bit early: the drive pulls
        // DATA in answer to ATN, and that 0 was taken as bit 0 (TALK 8, 48h, came out as 90h).
        private void Step(bool clk, bool data)
        {
            switch (_phase)
            {
                case Phase.WaitHold:
                    // The talker holds CLK low before it says it is ready to send.
                    if (clk)
                    {
                        _phase = Phase.WaitRfd;
                    }
                    break;

                case Phase.WaitRfd:
                    // Ready-for-data: CLK released by the talker AND DATA released by the listener.
                    if (!clk && !data)
                    {
                        _eoi = false;
                        _phase = Phase.WaitStart;
                    }
                    break;

                case Phase.WaitStart:
                    // A listener that pulls DATA here, before the talker's CLK, is acknowledging
                    // an EOI (serial4.0 ACPTR ACP00C; the talker waits for it in ISOUR ISR03).
                    if (data)
                    {
                        _eoi = true;
                    }
                    // The talker re-asserts CLK to begin bit 0.
                    if (clk)
                    {
                        _bitCount = 0;
                        _shift = 0;
                        _phase = Phase.BitWaitRelease;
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
                        if (_bitCount >= 8)
                        {
                            EmitByte();
                            // The next byte (if any) re-runs the handshake: the talker holds
                            // CLK low again, then ready to send and ready for data.
                            _phase = Phase.WaitHold;
                        }
                        else
                        {
                            _phase = Phase.BitWaitAssert;
                        }
                    }
                    break;

                case Phase.BitWaitAssert:
                    // Between bits the talker re-asserts CLK before releasing it for the next bit.
                    if (clk)
                    {
                        _phase = Phase.BitWaitRelease;
                    }
                    break;
            }
        }

        private void EmitByte()
        {
            if (_commandMode)
            {
                IECCommandInfo info = IECCommandInfo.Decode(_shift);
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
                IecByteDirection dir = _talkAddressed ? IecByteDirection.DeviceToController : IecByteDirection.ControllerToDevice;
                OnData?.Invoke(_shift, dir, _eoi);
            }
        }

        private enum Phase
        {
            Idle,
            WaitHold,
            WaitRfd,
            WaitStart,
            BitWaitRelease,
            BitWaitAssert
        }
    }
}
