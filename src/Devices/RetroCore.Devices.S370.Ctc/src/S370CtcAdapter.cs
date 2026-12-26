//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Threading;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>The link to the other machine came up or went down.</summary>
    /// <param name="adapter">The adapter side.</param>
    /// <param name="up">True when it came up.</param>
    public delegate void CtcLinkChangedHandler(S370CtcAdapter adapter, bool up);

    /// <summary>Something went wrong that the user should hear about.</summary>
    /// <param name="message">What, in plain words.</param>
    public delegate void CtcProblemHandler(string message);

    /// <summary>
    /// One side of a System/370 channel-to-channel adapter (IBM GA22-6983-0), as the channel device
    /// at that side's address, with the other side in another emulator reached over TCP.
    /// </summary>
    /// <remarks>
    /// <para>The adapter's state (both command registers, the latches) is kept by the X side
    /// (<see cref="CtcSide.X"/>), as the real adapter sits in the X system. The Y side sends each
    /// command to the X side and waits for the initial status (at most
    /// <see cref="CtcSettings.RequestTimeoutMilliseconds"/>). Data moves between the two channels
    /// one byte at a time in the order of page 10: the adapter takes a byte from the writing
    /// channel, then gives it to the reading channel, until either channel stops; so the writer
    /// gives one byte more than the reader takes when the reader stops first, and the incorrect
    /// length table of page 13 comes out of the real channel's own count rules.</para>
    /// <para>Threads: the channel calls and <see cref="Clock"/> come on the machine thread; the
    /// link has its own threads, which only queue events for <see cref="Clock"/> (and, on the X
    /// side, answer the Y side through the adapter's lock).</para>
    /// </remarks>
    public sealed partial class S370CtcAdapter : IS370Device, IS370SignalingDevice, IS370HaltableDevice, IS370ResettableDevice, IS370ChainAwareDevice,
        IS370TestStatusDevice, IS370StatusSelectingDevice, IS370OperationalDevice, IS370CommandChainingDevice, IS370ChannelTypeAwareDevice,
        IWakeableDevice, IDisposable, ICtcLinkHandler
    {
        // Message types of the requests and replies between Y and X (README "Wire protocol"). The
        // event and data types are the CtcEventKind numbers.
        private const byte SelectRequest = 0x02;
        private const byte SelectReply = 0x03;
        private const byte HaltRequest = 0x04;
        private const byte HaltReply = 0x05;
        private const byte AttentionTakenMessage = 0x06;
        private const byte TransferEndedMessage = 0x07;
        private const byte ResetMessage = 0x08;
        private const byte InterfaceStateMessage = 0x09;
        private const byte TestRequest = 0x0A;
        private const byte TestReply = 0x0B;
        private const byte ProbeRequest = 0x0C;
        private const byte ProbeReply = 0x0D;
        private const byte ChannelTypeMessage = 0x0E;

        // How often, in machine time, a sleeping adapter looks for events of the link: more often
        // while a read or write waits for the other side.
        private const long HostPollNanoseconds = 1_000_000;
        private const long OperationPollNanoseconds = 100_000;

        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;
        private double _clockHz;

        private readonly CtcSettings _settings;
        private readonly int _side;
        private readonly CtcAdapterCore? _core;
        private readonly CtcLink _link;
        private readonly ConcurrentQueue<CtcEvent> _events = new ConcurrentQueue<CtcEvent>();

        // The Y side's one request in flight (only the machine thread asks).
        private readonly object _replyLock = new object();
        private uint _requestNumber;
        private uint _awaitedNumber;
        private byte[]? _reply;
        private bool _replyFailed;

        private IS370DeviceSignals? _signals;
        private S370UnitStatus _pending;
        private int _pendingAttention;
        private int _presentedAttention;
        private bool _controlOutstanding;

        // This side's interface is in use by the channel (page 11 conditions 1 and 2): from a
        // selection until the channel takes the ending status without indicating command
        // chaining (GA22-6974-4 page 22: chaining is indicated when the status is accepted and
        // "is valid until reselection is made").
        private bool _interfaceActive;

        // The type of the channel this side is attached to, -1 until attached.
        private int _channelType = -1;

        // What this side last told the adapter about its interface (page 11 conditions 1 to 3);
        // _reportState asks the Y side to tell it again (the link came up).
        private bool _reportedBusy;
        private int _reportedHandled;
        private volatile bool _reportState = true;

        // Adapter events (AddStatus to StartTransfer) this side has carried out, for the reports.
        private int _handledAdapterEvents;

        // The operator moved the I/O interface switch: -1 nothing waiting, 0 DSBL, 1 ENBL. Taken
        // on the machine thread at the next Clock, after this side's state was reported.
        private volatile int _switchRequest = -1;

        // The last command accepted at Select, for Execute.
        private CtcCommandKind _lastKind;
        private byte _lastData;

        // The read or write in progress with the adapter.
        private OperationState _op;
        private IS370DataPath? _opData;
        private bool _opWriter;

        /// <summary>Create one side of the adapter. Nothing listens or connects until <see cref="Start"/>.</summary>
        /// <param name="settings">The settings; validated here.</param>
        public S370CtcAdapter(CtcSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            settings.Validate();
            _settings = settings;
            _side = (int)settings.Side;
            _link = new CtcLink(settings, this);
            if (settings.Side == CtcSide.X)
            {
                _core = new CtcAdapterCore(settings.HighSpeedDataMode, settings.InterfaceSwitchEnabled);
                _core.SetSink(0, new QueueSink(this));
                _core.SetSink(1, new LinkSink(_link));
            }
        }

        /// <summary>Raised when the link to the other machine comes up or goes down; on a link thread.</summary>
        public event CtcLinkChangedHandler? LinkChanged;

        /// <summary>Raised for a problem on the link; on a link thread.</summary>
        public event CtcProblemHandler? Problem;

        /// <summary>
        /// Gets the device type for configuration lists: 0x3088. The System/370 adapter of
        /// GA22-6983-0 has no product number of its own and no Sense ID command (X'E4' decodes as
        /// sense adapter state, Figure 1); 3088 is the number the configuration lists use for a
        /// channel-to-channel device. The behaviour is GA22-6983-0's, not checked against a 3088 manual.
        /// </summary>
        public ushort DeviceType => 0x3088;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <summary>Gets a value indicating whether a control of this side waits for the other side's sense command byte (TEST I/O gives busy, page 10).</summary>
        public bool Busy => _controlOutstanding;

        /// <summary>
        /// Gets the status TEST I/O sees when this side holds no interruption condition: attention
        /// while the other side's read, read backward, write or control is still in the adapter
        /// (page 10, "Test I/O", item 3; page 13, "Attention": TEST I/O "does not reset the
        /// attention status bit. Any subsequent test I/O receives the attention status until a
        /// match"). The Y side asks the X side over the link.
        /// </summary>
        public S370UnitStatus TestIoStatus
        {
            get
            {
                if (_core != null)
                {
                    return _core.TestStatus(_side);
                }

                Span<byte> request = stackalloc byte[4];
                byte[]? reply = Ask(TestRequest, request);
                return reply == null ? S370UnitStatus.None : (S370UnitStatus)reply[4];
            }
        }

        /// <summary>
        /// Gets a value indicating whether the adapter answers to this side's address. The X side
        /// always: the adapter sits in the X system and is powered with it (page 5). The Y side
        /// not when the link to the X machine is down ("When channel X power is off, the adapter
        /// is disabled", page 5) or the adapter is offline to Y (page 11: "An unavailable adapter
        /// does not respond to its address"); the channel then gives condition code 3
        /// (GA22-7000-4 page 193, "Device Not Operational"). The Y side asks the X side, which
        /// keeps the adapter online until the selection that follows arrives.
        /// </summary>
        public bool Operational
        {
            get
            {
                if (_core != null)
                {
                    return true;
                }

                if (!_link.IsUp)
                {
                    return false;
                }

                Span<byte> request = stackalloc byte[4];
                byte[]? reply = Ask(ProbeRequest, request);

                // Report this side's interface at the next Clock, which ends the X side's hold
                // if no selection follows.
                _wake?.Invoke();
                _reportState = true;
                return reply != null && reply[4] != 0;
            }
        }

        /// <summary>Gets which side this is.</summary>
        public CtcSide Side => _settings.Side;

        /// <summary>Gets the port this side listens on, or -1 when it connects.</summary>
        public int ListenPort => _link.ListenPort;

        /// <summary>Gets a value indicating whether the other machine is connected.</summary>
        public bool LinkUp => _link.IsUp;

        /// <summary>Gets a value indicating whether the adapter is in extended mode; known on the X side only (false on Y).</summary>
        public bool ExtendedMode => _core != null && _core.Extended;

        /// <summary>Gets a value indicating whether the adapter is plugwired for high-speed data mode (page 6); X side setting.</summary>
        public bool HighSpeedDataMode => _settings.HighSpeedDataMode;

        /// <summary>
        /// Gets a value indicating whether the I/O INTF DSBLD indicator is lit (page 11, Figure 2):
        /// the adapter is offline to the Y side. Known on the X side only (false on Y).
        /// </summary>
        public bool InterfaceDisabledIndicator => _core != null && _core.IndicatorLit;

        /// <summary>Start listening or connecting.</summary>
        public void Start() => _link.Start();

        /// <summary>Stop listening and connecting; the connection closes.</summary>
        public void Dispose() => _link.Dispose();

        /// <summary>
        /// Move the I/O interface switch on the operator's console (GA22-6983-0 page 11, Figure 2).
        /// At DSBL the adapter goes offline to the Y side, and the indicator lights, once neither
        /// side has an operation, a chain, pending or stacked status, or a control command
        /// outstanding; it stays offline until the switch is moved to ENBL. X side only. Any
        /// thread; the move takes effect at the next <see cref="Clock"/>, on the machine thread.
        /// </summary>
        /// <param name="enabled">True for ENBL, false for DSBL.</param>
        /// <exception cref="InvalidOperationException">Called on the Y side.</exception>
        public void SetInterfaceSwitch(bool enabled)
        {
            if (_core == null)
            {
                throw new InvalidOperationException("The I/O interface switch is on the X side, where the adapter is (GA22-6983-0 pages 5, 11).");
            }

            _switchRequest = enabled ? 1 : 0;
        }

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <inheritdoc/>
        public void ClearPendingStatus()
        {
            _wake?.Invoke();
            if ((_pending & S370UnitStatus.Attention) != 0)
            {
                // The program has the attention now (TEST I/O, the interruption, or START I/O with
                // it as status): the adapter may match this side's next command (page 11 item 2).
                TellAttentionTaken(_pendingAttention);
            }

            _pending = S370UnitStatus.None;
        }

        /// <summary>
        /// The channel offers a command while this side holds status. Only an attention may let
        /// a read, read backward or write through to the adapter, which decides: in compatibility
        /// mode a matching command proceeds and the attention is reset ("A Read-Write Match is
        /// Always Performed - The attention status does not have to be cleared before the match
        /// is performed", page 12; page 11 item 1); otherwise busy and attention (page 11 item 2,
        /// page 9 item 3). Every other command, and any other pending status, is answered by the
        /// channel with busy and the status (page 9 item 2).
        /// </summary>
        /// <param name="command">The command code.</param>
        /// <returns>True to offer it to the adapter.</returns>
        public bool SelectsWithPendingStatus(byte command)
        {
            if (_pending != S370UnitStatus.Attention)
            {
                return false;
            }

            // Figure 1: write (and write end-of-file) xxxxxx01, read xxxxxx10, read backward
            // xxxx1100.
            return (command & 0x03) == 0x01 || (command & 0x03) == 0x02 || (command & 0x0F) == 0x0C;
        }

        /// <inheritdoc/>
        public void CommandStarting(byte command, bool commandChaining)
        {
            // The adapter takes the chaining indication from the channel when status is accepted
            // (StatusTaken), as on the interface (GA22-6974-4 page 22); nothing to do here.
        }

        /// <inheritdoc/>
        public void StatusTaken(S370UnitStatus status, bool commandChaining)
        {
            _wake?.Invoke();
            _interfaceActive = commandChaining;
        }

        /// <summary>
        /// The channel this side is attached to. High-speed data mode needs block multiplexer
        /// channels on both sides (page 6: "channels X and Y must be block multiplexer channels.
        /// Otherwise, the high-speed data mode cannot be used"): the X side refuses any other
        /// channel; the Y side tells the X side its channel type when the link comes up.
        /// </summary>
        /// <param name="type">The channel type.</param>
        /// <exception cref="InvalidOperationException">X side plugwired for high-speed data mode on a channel that is not a block multiplexer.</exception>
        public void ChannelAttached(S370ChannelType type)
        {
            if (_core != null && _settings.HighSpeedDataMode && type != S370ChannelType.BlockMultiplexer)
            {
                throw new InvalidOperationException("High-speed data mode needs a block multiplexer channel on the X side (GA22-6983-0 page 6); this adapter is on a " + type + " channel.");
            }

            _channelType = (int)type;
        }

        /// <summary>The command at initial selection; <see cref="Select"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        private S370UnitStatus SelectCore(byte command)
        {
            _wake?.Invoke();
            _interfaceActive = true;
            CtcSelectAnswer answer = _core != null ? _core.Select(_side, command) : AskSelect(command);
            if (answer.PresentedAttention != 0)
            {
                Presented(answer.PresentedAttention);
            }

            if (answer.Kind == CtcCommandKind.Control && answer.Status == S370UnitStatus.ChannelEnd)
            {
                // Channel end now, device end when the other side senses the command (page 8).
                _controlOutstanding = true;
            }

            _lastKind = answer.Kind;
            _lastData = answer.Data;
            return answer.Status;
        }

        /// <summary>The command after selection; <see cref="Execute"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the operation takes.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus ExecuteCore(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            _wake?.Invoke();
            nanoseconds = 0;
            switch (_lastKind)
            {
                case CtcCommandKind.SenseAdapterState:
                case CtcCommandKind.SenseCommandByte:
                    // One data byte, then channel end and device end (page 9).
                    data.TryPutByte(_lastData);
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case CtcCommandKind.Read:
                case CtcCommandKind.ReadBackward:
                case CtcCommandKind.Write:
                    // Waits for the other side's matching command, or has matched it and the
                    // transfer starts at the next Clock.
                    _op = OperationState.Waiting;
                    _opData = data;
                    _opWriter = _lastKind == CtcCommandKind.Write;
                    nanoseconds = IS370SignalingDevice.NoEndYet;
                    return S370UnitStatus.None;

                default:
                    throw new InvalidOperationException("Channel-to-channel command X'" + command.ToString("X2") + "' (" + _lastKind + ") was not accepted at Select and cannot be executed.");
            }
        }

        /// <inheritdoc/>
        public bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds)
        {
            _wake?.Invoke();
            ending = S370UnitStatus.None;
            nanoseconds = 0;
            bool waiting = operationTimed && _op != OperationState.None;
            S370UnitStatus give = _core != null ? _core.Halt(_side, waiting) : AskHalt(waiting);
            if ((give & S370UnitStatus.DeviceEnd) != 0)
            {
                _controlOutstanding = false;
            }

            if (give != S370UnitStatus.None)
            {
                Raise(give, 0);
            }

            if (!waiting)
            {
                return false;
            }

            // Page 11: "sets channel end and device end if the reset occurred after initial status
            // time" for the halting channel.
            _op = OperationState.None;
            _opData = null;
            ending = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            return true;
        }

        /// <summary>
        /// The channel signals system reset to this side (GA22-7000-4 page 195; GA22-6983-0 page
        /// 11, "System or Selective Reset"): every operation of this side is already ended by the
        /// channel; the adapter forgets this side's command and latches, and the other side's
        /// operation with it ends.
        /// </summary>
        public void SystemReset()
        {
            _wake?.Invoke();
            _op = OperationState.None;
            _opData = null;
            _pending = S370UnitStatus.None;
            _controlOutstanding = false;
            _interfaceActive = false;
            if (_core != null)
            {
                _core.Reset(_side);
            }
            else
            {
                _link.Send(ResetMessage, ReadOnlySpan<byte>.Empty);
            }
        }

        /// <inheritdoc/>
        public void ChainEnded()
        {
            _wake?.Invoke();
            _interfaceActive = false;
        }

        /// <summary>
        /// Scheduler tick on the machine thread: carry out what the adapter and the other side
        /// sent, then tell the adapter when this side's interface went in or out of use (page 11).
        /// </summary>
        /// <param name="tick">The tick.</param>
        public void Clock(in SchedulerTick tick)
        {
            while (_events.TryDequeue(out CtcEvent e))
            {
                Handle(e);
            }

            ReportInterfaceState();
            int request = _switchRequest;
            if (request >= 0 && _core != null)
            {
                _switchRequest = -1;
                _core.SetInterfaceSwitch(request == 1);
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: none while a transfer moves bytes, events wait or this
        /// side's state is not reported. The link's events and the operator's switch come on
        /// other threads, which must not touch the scheduler, so a sleeping adapter looks for
        /// them every millisecond of machine time, ten times as often while a read or write waits.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            if (_op == OperationState.Transferring || !_events.IsEmpty || _switchRequest >= 0) return 0;
            if (ReportDue() && (_core != null || _link.IsUp)) return 0;
            return WakeClocks.Until(0, _op == OperationState.None ? HostPollNanoseconds : OperationPollNanoseconds, _clockHz);
        }

        /// <inheritdoc/>
        void ICtcLinkHandler.LinkUp()
        {
            // Called before the link lets anything be sent (CtcLink.Serve), so no adapter event
            // goes out on the new connection before both counts start again from zero.
            if (_core != null)
            {
                _core.SideConnected(1);
            }
            else
            {
                // Queued ahead of every message of the new connection; the Y side then tells the
                // X side its interface state.
                _events.Enqueue(new CtcEvent(CtcEventKind.LinkReset, S370UnitStatus.None, 0));
            }

            LinkChanged?.Invoke(this, true);
        }

        /// <inheritdoc/>
        void ICtcLinkHandler.LinkMessage(byte type, ReadOnlySpan<byte> payload)
        {
            if (_core != null)
            {
                // X side: requests from Y are answered here, on the link thread, under the
                // adapter's lock.
                switch (type)
                {
                    case SelectRequest:
                    {
                        CtcSelectAnswer a = _core.Select(1, payload[4]);
                        Span<byte> reply = stackalloc byte[12];
                        payload.Slice(0, 4).CopyTo(reply);
                        reply[4] = (byte)a.Status;
                        reply[5] = (byte)a.Kind;
                        reply[6] = a.Data;
                        BinaryPrimitives.WriteInt32BigEndian(reply.Slice(7), a.PresentedAttention);
                        reply[11] = a.NotOperational ? (byte)1 : (byte)0;
                        _link.Send(SelectReply, reply);
                        return;
                    }

                    case HaltRequest:
                    {
                        S370UnitStatus give = _core.Halt(1, payload[4] != 0);
                        Span<byte> reply = stackalloc byte[5];
                        payload.Slice(0, 4).CopyTo(reply);
                        reply[4] = (byte)give;
                        _link.Send(HaltReply, reply);
                        return;
                    }

                    case AttentionTakenMessage:
                        _core.AttentionTaken(1, BinaryPrimitives.ReadInt32BigEndian(payload));
                        return;

                    case TransferEndedMessage:
                        _core.TransferEnded(1);
                        return;

                    case ResetMessage:
                        _core.Reset(1);
                        return;

                    case InterfaceStateMessage:
                        _core.SetInterfaceBusy(1, payload[0] != 0, BinaryPrimitives.ReadInt32BigEndian(payload.Slice(1)));
                        return;

                    case TestRequest:
                    {
                        Span<byte> reply = stackalloc byte[5];
                        payload.Slice(0, 4).CopyTo(reply);
                        reply[4] = (byte)_core.TestStatus(1);
                        _link.Send(TestReply, reply);
                        return;
                    }

                    case ProbeRequest:
                    {
                        Span<byte> reply = stackalloc byte[5];
                        payload.Slice(0, 4).CopyTo(reply);
                        reply[4] = _core.ProbeY() ? (byte)1 : (byte)0;
                        _link.Send(ProbeReply, reply);
                        return;
                    }

                    case ChannelTypeMessage:
                        if (_settings.HighSpeedDataMode && payload[0] != (byte)S370ChannelType.BlockMultiplexer)
                        {
                            Problem?.Invoke("The Y side of the channel-to-channel adapter is on a " + (S370ChannelType)payload[0] + " channel; high-speed data mode needs block multiplexer channels on both sides (GA22-6983-0 page 6). The link is dropped.");
                            _link.Drop();
                        }

                        return;
                }
            }
            else if (type == SelectReply || type == HaltReply || type == TestReply || type == ProbeReply)
            {
                lock (_replyLock)
                {
                    if (BinaryPrimitives.ReadUInt32BigEndian(payload) == _awaitedNumber)
                    {
                        _reply = payload.ToArray();
                        Monitor.PulseAll(_replyLock);
                    }
                }

                return;
            }

            if (type >= (byte)CtcEventKind.AddStatus && type <= (byte)CtcEventKind.ReaderEnd)
            {
                _events.Enqueue(ReadEvent((CtcEventKind)type, payload));
                return;
            }

            Problem?.Invoke("Message type X'" + type.ToString("X2") + "' on the channel-to-channel link is not known; ignored.");
        }

        /// <inheritdoc/>
        void ICtcLinkHandler.LinkDown()
        {
            if (_core != null)
            {
                // The Y machine is gone: its channel is offline to the interface, and GA22-6974-4
                // page 24 gives a system reset "when the channel is offline to the I/O interface"
                // (and again when its power comes on). Its interface is no longer in use.
                _core.Reset(1);
                _core.SideGone(1);
            }
            else
            {
                lock (_replyLock)
                {
                    _replyFailed = true;
                    Monitor.PulseAll(_replyLock);
                }

                // The adapter is gone: an operation in progress ends as for a halt on the other
                // side (page 11, CE, DE, UC). Our choice for a lost link.
                _events.Enqueue(new CtcEvent(CtcEventKind.EndOperation, S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck, 0));

                // A control waiting for the X side's sense command byte will never be sensed now:
                // its device end is given, as for a halt (CtcAdapterCore.Disconnect).
                if (_controlOutstanding)
                {
                    _events.Enqueue(new CtcEvent(CtcEventKind.AddStatus, S370UnitStatus.DeviceEnd, 0));
                }
            }

            LinkChanged?.Invoke(this, false);
        }

        /// <inheritdoc/>
        void ICtcLinkHandler.LinkProblem(string message) => Problem?.Invoke(message);

        /// <summary>Turn a message from the link into an event.</summary>
        /// <param name="kind">The message type.</param>
        /// <param name="payload">Its bytes.</param>
        /// <returns>The event.</returns>
        private static CtcEvent ReadEvent(CtcEventKind kind, ReadOnlySpan<byte> payload)
        {
            switch (kind)
            {
                case CtcEventKind.AddStatus:
                    return new CtcEvent(kind, (S370UnitStatus)payload[0], BinaryPrimitives.ReadInt32BigEndian(payload.Slice(1)));
                case CtcEventKind.CancelAttention:
                    return new CtcEvent(kind, S370UnitStatus.None, BinaryPrimitives.ReadInt32BigEndian(payload));
                case CtcEventKind.EndOperation:
                    return new CtcEvent(kind, (S370UnitStatus)payload[0], 0);
                case CtcEventKind.StartTransfer:
                case CtcEventKind.Byte:
                    return new CtcEvent(kind, S370UnitStatus.None, payload[0]);
                default:
                    return new CtcEvent(kind, S370UnitStatus.None, 0);
            }
        }

        /// <summary>Write an event as a link message (README "Wire protocol").</summary>
        /// <param name="link">The link.</param>
        /// <param name="e">The event.</param>
        /// <returns>False when the link is down and nothing was sent.</returns>
        private static bool SendEvent(CtcLink link, in CtcEvent e)
        {
            Span<byte> payload = stackalloc byte[5];
            int n;
            switch (e.Kind)
            {
                case CtcEventKind.AddStatus:
                    payload[0] = (byte)e.Status;
                    BinaryPrimitives.WriteInt32BigEndian(payload.Slice(1), e.Value);
                    n = 5;
                    break;
                case CtcEventKind.CancelAttention:
                    BinaryPrimitives.WriteInt32BigEndian(payload, e.Value);
                    n = 4;
                    break;
                case CtcEventKind.EndOperation:
                    payload[0] = (byte)e.Status;
                    n = 1;
                    break;
                case CtcEventKind.StartTransfer:
                case CtcEventKind.Byte:
                    payload[0] = (byte)e.Value;
                    n = 1;
                    break;
                default:
                    n = 0;
                    break;
            }

            return link.Send((byte)e.Kind, payload.Slice(0, n));
        }

        /// <summary>One event on the machine thread.</summary>
        /// <param name="e">The event.</param>
        private void Handle(in CtcEvent e)
        {
            if (e.Kind >= CtcEventKind.AddStatus && e.Kind <= CtcEventKind.StartTransfer)
            {
                _handledAdapterEvents++;
            }

            switch (e.Kind)
            {
                case CtcEventKind.LinkReset:
                    _handledAdapterEvents = 0;
                    _reportState = true;
                    if (_channelType >= 0)
                    {
                        Span<byte> type = stackalloc byte[1];
                        type[0] = (byte)_channelType;
                        _link.Send(ChannelTypeMessage, type);
                    }

                    break;

                case CtcEventKind.AddStatus:
                {
                    S370UnitStatus status = e.Status;
                    if ((status & S370UnitStatus.Attention) != 0 && e.Value <= _presentedAttention)
                    {
                        // Already given to the program with a START I/O answer.
                        status &= ~S370UnitStatus.Attention;
                    }

                    if ((status & S370UnitStatus.DeviceEnd) != 0)
                    {
                        _controlOutstanding = false;
                    }

                    if (status != S370UnitStatus.None)
                    {
                        Raise(status, e.Value);
                    }

                    break;
                }

                case CtcEventKind.CancelAttention:
                    Presented(e.Value);
                    break;

                case CtcEventKind.EndOperation:
                    if (_op != OperationState.None)
                    {
                        _op = OperationState.None;
                        _opData = null;
                        _signals?.EndOperation(e.Status);
                    }

                    break;

                case CtcEventKind.StartTransfer:
                    if (_op != OperationState.Waiting)
                    {
                        // The operation was halted before the transfer began: the other side must
                        // not wait for bytes or requests that never come.
                        _link.Send((byte)((e.Value & CtcEvent.StartWriter) != 0 ? CtcEventKind.WriterEnd : CtcEventKind.ReaderEnd), ReadOnlySpan<byte>.Empty);
                        TellTransferEnded();
                        break;
                    }

                    _op = OperationState.Transferring;
                    if (!_opWriter)
                    {
                        // The reader asks for the first byte. In high-speed data mode it asks for
                        // two: the adapter "prefetches two bytes of data from the writing channel
                        // before the reading channel can stop data transfer" (page 13 note), so
                        // the writer always runs two bytes ahead and gives two more than the
                        // reader takes when the reader stops first (page 10, page 13 row 5).
                        _link.Send((byte)CtcEventKind.Next, ReadOnlySpan<byte>.Empty);
                        if ((e.Value & CtcEvent.StartHighSpeed) != 0)
                        {
                            _link.Send((byte)CtcEventKind.Next, ReadOnlySpan<byte>.Empty);
                        }
                    }

                    break;

                case CtcEventKind.Next:
                    if (_op == OperationState.Transferring && _opWriter)
                    {
                        Span<byte> one = stackalloc byte[1];
                        if (_opData!.TryTakeByte(out one[0]))
                        {
                            _link.Send((byte)CtcEventKind.Byte, one);
                        }
                        else
                        {
                            _link.Send((byte)CtcEventKind.WriterEnd, ReadOnlySpan<byte>.Empty);
                            FinishTransfer();
                        }
                    }

                    break;

                case CtcEventKind.Byte:
                    if (_op == OperationState.Transferring && !_opWriter)
                    {
                        if (_opData!.TryPutByte((byte)e.Value))
                        {
                            _link.Send((byte)CtcEventKind.Next, ReadOnlySpan<byte>.Empty);
                        }
                        else
                        {
                            _link.Send((byte)CtcEventKind.ReaderEnd, ReadOnlySpan<byte>.Empty);
                            FinishTransfer();
                        }
                    }

                    break;

                case CtcEventKind.WriterEnd:
                case CtcEventKind.ReaderEnd:
                    if (_op == OperationState.Transferring)
                    {
                        FinishTransfer();
                    }

                    break;
            }
        }

        /// <summary>
        /// Tell the adapter when this side's interface goes in or out of use: an operation or a
        /// channel program running, status pending, or a control waiting for its device end
        /// (page 11 conditions 1 to 4 as this side sees them). Stacked status (presented, not yet
        /// accepted) is inside the channel program window: the channel ends the program only after
        /// the ending status was accepted (IS370ChainAwareDevice).
        /// </summary>
        private void ReportInterfaceState()
        {
            bool busy = InterfaceBusy();
            int handled = _handledAdapterEvents;
            if (!ReportDue())
            {
                return;
            }

            if (_core != null)
            {
                _core.SetInterfaceBusy(_side, busy, handled);
            }
            else
            {
                Span<byte> payload = stackalloc byte[5];
                payload[0] = busy ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteInt32BigEndian(payload.Slice(1), handled);
                if (!_link.Send(InterfaceStateMessage, payload))
                {
                    return;
                }
            }

            _reportedBusy = busy;
            _reportedHandled = handled;
            _reportState = false;
        }

        /// <summary>This side's interface is in use, as <see cref="ReportInterfaceState"/> reports it.</summary>
        /// <returns>True when in use.</returns>
        private bool InterfaceBusy() => _interfaceActive || _pending != S370UnitStatus.None || _op != OperationState.None || _controlOutstanding;

        /// <summary>The adapter has not been told the state of this side's interface yet.</summary>
        /// <returns>True when a report is due.</returns>
        private bool ReportDue() => InterfaceBusy() != _reportedBusy || _handledAdapterEvents != _reportedHandled || _reportState;

        /// <summary>This side's part of the transfer is over: channel end and device end.</summary>
        private void FinishTransfer()
        {
            _op = OperationState.None;
            _opData = null;
            TellTransferEnded();
            _signals?.EndOperation(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd);
        }

        /// <summary>Add status for the program and tell the channel.</summary>
        /// <param name="status">The status.</param>
        /// <param name="attention">The attention number when it holds attention.</param>
        private void Raise(S370UnitStatus status, int attention)
        {
            if ((status & S370UnitStatus.Attention) != 0)
            {
                _pendingAttention = attention;
            }

            _pending |= status;
            _signals?.StatusPending();
        }

        /// <summary>The attention with this number (and every earlier one) reached the program another way, or was withdrawn.</summary>
        /// <param name="attention">The number.</param>
        private void Presented(int attention)
        {
            if (attention > _presentedAttention)
            {
                _presentedAttention = attention;
            }

            if ((_pending & S370UnitStatus.Attention) != 0 && _pendingAttention <= attention)
            {
                _pending &= ~S370UnitStatus.Attention;
            }
        }

        /// <summary>Tell the adapter the program took an attention.</summary>
        /// <param name="attention">Its number.</param>
        private void TellAttentionTaken(int attention)
        {
            if (_core != null)
            {
                _core.AttentionTaken(_side, attention);
                return;
            }

            Span<byte> payload = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(payload, attention);
            _link.Send(AttentionTakenMessage, payload);
        }

        /// <summary>Tell the adapter this side's transfer ended.</summary>
        private void TellTransferEnded()
        {
            if (_core != null)
            {
                _core.TransferEnded(_side);
            }
            else
            {
                _link.Send(TransferEndedMessage, ReadOnlySpan<byte>.Empty);
            }
        }

        /// <summary>
        /// Y side: send the command to the X side and wait for the initial status. The channel
        /// has already found the adapter operational (<see cref="Operational"/>), and the X side
        /// keeps it online until this request arrives, so an offline answer cannot come. Only a
        /// link lost, or no answer in time, between that check and this request is left; see
        /// <see cref="NotOperationalAnswer"/>.
        /// </summary>
        /// <param name="command">The command byte.</param>
        /// <returns>The answer.</returns>
        private CtcSelectAnswer AskSelect(byte command)
        {
            Span<byte> request = stackalloc byte[5];
            request[4] = command;
            byte[]? reply = Ask(SelectRequest, request);
            if (reply == null || reply[11] != 0)
            {
                // The link went between the operational check and this request (README "Choices
                // and limits").
                return NotOperationalAnswer(command);
            }

            return new CtcSelectAnswer((S370UnitStatus)reply[4], (CtcCommandKind)reply[5], reply[6], BinaryPrimitives.ReadInt32BigEndian(reply.AsSpan(7)));
        }

        /// <summary>
        /// Y side: the answer when the link to the X machine is lost after the channel found the
        /// adapter operational and before the selection got its answer. On the real interface
        /// the adapter losing power in the middle of a selection is an interface error, which
        /// the manuals read here do not describe for the adapter; our choice is the answer of a
        /// not-ready X side (page 8): unit check, and sense adapter state gives intervention
        /// required. Listed in the README under "Choices and limits".
        /// </summary>
        /// <param name="command">The command byte.</param>
        /// <returns>The answer.</returns>
        private static CtcSelectAnswer NotOperationalAnswer(byte command)
        {
            if ((command & 0x1F) == 0x04)
            {
                return new CtcSelectAnswer(S370UnitStatus.None, CtcCommandKind.SenseAdapterState, 0x40, 0);
            }

            return new CtcSelectAnswer(S370UnitStatus.UnitCheck, CtcCommandKind.NoOperation, 0, 0);
        }

        /// <summary>Y side: the halt, through the X side.</summary>
        /// <param name="waiting">True when an operation was in progress.</param>
        /// <returns>Status for this side.</returns>
        private S370UnitStatus AskHalt(bool waiting)
        {
            Span<byte> request = stackalloc byte[5];
            request[4] = waiting ? (byte)1 : (byte)0;
            byte[]? reply = Ask(HaltRequest, request);
            return reply == null ? S370UnitStatus.None : (S370UnitStatus)reply[4];
        }

        /// <summary>Send a request with a fresh number in its first four bytes and wait for the reply with that number.</summary>
        /// <param name="type">The request type.</param>
        /// <param name="request">The request; its first four bytes are filled here.</param>
        /// <returns>The reply payload, or null when there is no link or no answer in time (the link is then dropped).</returns>
        private byte[]? Ask(byte type, Span<byte> request)
        {
            lock (_replyLock)
            {
                _requestNumber++;
                _awaitedNumber = _requestNumber;
                _reply = null;
                _replyFailed = false;
            }

            BinaryPrimitives.WriteUInt32BigEndian(request, _awaitedNumber);
            if (!_link.Send(type, request))
            {
                return null;
            }

            long deadline = Environment.TickCount64 + _settings.RequestTimeoutMilliseconds;
            lock (_replyLock)
            {
                while (_reply == null && !_replyFailed)
                {
                    long left = deadline - Environment.TickCount64;
                    if (left <= 0)
                    {
                        break;
                    }

                    Monitor.Wait(_replyLock, (int)left);
                }

                if (_reply != null)
                {
                    return _reply;
                }
            }

            if (!_replyFailed)
            {
                Problem?.Invoke("The X side of the channel-to-channel adapter did not answer within " + _settings.RequestTimeoutMilliseconds + " ms; the link is dropped.");
                _link.Drop();
            }

            return null;
        }

        /// <summary>The state of this side's read or write.</summary>
        private enum OperationState
        {
            /// <summary>None.</summary>
            None,

            /// <summary>Accepted, waiting for the other side's matching command or the start of the transfer.</summary>
            Waiting,

            /// <summary>Moving data.</summary>
            Transferring,
        }

        /// <summary>Events for the X side itself: into its own queue.</summary>
        private sealed class QueueSink : ICtcEventSink
        {
            private readonly S370CtcAdapter _owner;

            /// <summary>Create the sink.</summary>
            /// <param name="owner">The X side.</param>
            public QueueSink(S370CtcAdapter owner) => _owner = owner;

            /// <inheritdoc/>
            public bool Post(in CtcEvent e)
            {
                _owner._events.Enqueue(e);
                return true;
            }
        }

        /// <summary>Events for the Y side: over the link (dropped while it is down).</summary>
        private sealed class LinkSink : ICtcEventSink
        {
            private readonly CtcLink _link;

            /// <summary>Create the sink.</summary>
            /// <param name="link">The link.</param>
            public LinkSink(CtcLink link) => _link = link;

            /// <inheritdoc/>
            public bool Post(in CtcEvent e) => SendEvent(_link, e);
        }
    }
}
