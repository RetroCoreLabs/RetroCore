//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.IO;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>A printout is finished.</summary>
    /// <param name="printer">The printer.</param>
    /// <param name="text">The printed text (see <see cref="Ibm3287Printout"/> for its form).</param>
    public delegate void Ibm3287PrintedHandler(Ibm3287Printer printer, string text);

    /// <summary>
    /// One IBM 3287 printer (models 1 and 2) on a locally attached (channel, non-SNA) 3274 D unit,
    /// in 3270 data stream mode, as an S/370 channel device.
    /// </summary>
    /// <remarks>
    /// <para>The channel commands and status are those of the 3274 B and D units for a printer
    /// (GA23-0061-2 Figure 1-8, Figures 3-3 to 3-6): a write ends with channel end alone; device
    /// end follows when the buffer transfer is over, or, when the WCC has Start Print, when the
    /// printer "becomes not busy after completing a printout" (Figure 3-6). The printer is busy
    /// meanwhile (Figure 3-3 bit 3).</para>
    /// <para>The printer buffer is the shared RetroIO 3270 model. A printout goes to a host text
    /// file (<see cref="Ibm3287Settings.OutputFile"/>) formatted by <see cref="Ibm3287Printout"/>,
    /// and every write-type record goes on, in the TN3270 command codes, to a TN3270 printer client
    /// (terminal type <c>IBM-3287-1</c>) when one is attached; that client does its own printing.</para>
    /// <para>Ready: with a host file the printer is always ready; without one it is ready only
    /// while a client is attached. A not-ready printer answers every command but Sense with unit
    /// check, sense Intervention Required (Figure 3-4), and presents device end when it becomes ready
    /// (Figure 3-6, "A device changes ... from not ready to ready").</para>
    /// <para>Threads: channel calls and <see cref="Clock"/> on the machine thread; the station
    /// methods only queue, as on <see cref="Ibm3270Display"/>.</para>
    /// </remarks>
    public sealed partial class Ibm3287Printer : IS370Device, IS370SignalingDevice, IS370ChainAwareDevice, IS370CommandChainingDevice, IS370ResettableDevice, IWakeableDevice, IStationDevice
    {
        private readonly Ibm3287Settings _settings;
        private readonly ScreenModel _model;
        private readonly Ibm3287Printout _printout = new Ibm3287Printout();

        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;

        // The scheduler's host wake: rung by any thread after it queued a station event.
        private DeviceWake? _hostWake;
        private double _clockHz;

        private readonly ConcurrentQueue<StationEvent> _events = new ConcurrentQueue<StationEvent>();

        // The last record the model raised through InboundRecord (a read reply), copied.
        private byte[] _capture = new byte[4096];
        private int _captureLength;
        private string? _modelError;

        private IS370DeviceSignals? _signals;
        private byte _sense;
        private S370UnitStatus _pending;

        // Busy until _busyUntil, then device end (plus _endExtra, unit check with sense for an error).
        private bool _busy;
        private long _busyUntil;
        private S370UnitStatus _endExtra;
        private long _now;

        // A write ended with Channel End and the channel has not taken it yet: the busy time
        // (transfer, and print) runs from when it does, so Device End never comes before it.
        private bool _busyWaitsForChannelEnd;
        private long _busyLength;

        // A write with Start Print ended and its channel program has not: the print waits for
        // the program's end. A write with Start Print "chained to the next command" has its print
        // suppressed (Figure 1-19, Operation Check item 3), so the chain's end decides.
        private bool _printHeld;
        private byte _heldWcc;

        // The command that just ended was a Write Structured Field or a write with Start Print:
        // a command chained after it is not allowed (Figure 3-6 part 2, page 3-10). The channel
        // says at the write's Channel End whether it chains (StatusTaken), before the write's own
        // Device End, which then carries the unit check.
        private bool _chainForbidden;

        // The read state of the printer for a Read Partition Query (GA23-0061-2 Figure 1-16 part
        // B, page 1-60; pages 1-65, 1-66), the query reply it holds, and the Attention that
        // follows the WSF's Device End (page 1-35).
        private PrinterReadState _readState;
        private byte[] _queryReply = Array.Empty<byte>();
        private bool _attentionDue;

        // What a Select RB, RMP, RBP or WRT needs next (pages 1-71, 1-72), and the address the
        // four-byte Write after Select RMP or RBP set.
        private Ibm3274SelectExpect _selectExpect;
        private int _readPosition;

        private IDisplayStationLink? _link;

        /// <summary>Create the printer with its settings.</summary>
        /// <param name="settings">The settings; validated here.</param>
        public Ibm3287Printer(Ibm3287Settings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            settings.Validate();
            _settings = settings;
            _model = new ScreenModel(settings.DefaultRows, settings.DefaultColumns, settings.AlternateRows, settings.AlternateColumns);
            _model.InboundRecord += OnModelInbound;
            _model.ProtocolError += OnModelError;
        }

        /// <summary>Raised when a printout is finished, on the machine thread.</summary>
        public event Ibm3287PrintedHandler? Printed;

        /// <summary>Raised when something cannot be carried out (a host file that cannot be written, a client record).</summary>
        public event Ibm3270ProblemHandler? Problem;

        /// <summary>Gets the device type for configuration lists: 0x3287. Sense ID reports the 3274.</summary>
        public ushort DeviceType => 0x3287;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        public bool Busy => _busy;

        /// <summary>Gets the current sense byte.</summary>
        public byte SenseByte => _sense;

        /// <summary>Gets the printer buffer, for tests and a debugger view.</summary>
        public ScreenModel Buffer => _model;

        /// <summary>Gets a value indicating whether a TN3270 printer client is attached.</summary>
        public bool StationAttached => _link != null;

        /// <summary>Gets a value indicating whether a query reply waits for a read command (Data Pending Read).</summary>
        public bool QueryPending => _readState == PrinterReadState.DataPendingRead;

        /// <summary>Gets a value indicating whether a sent query reply waits for its acknowledgment (Retry Read).</summary>
        public bool QueryRetry => _readState == PrinterReadState.RetryRead;

        /// <summary>Gets a value indicating whether the printer is ready: a host file, or a client attached.</summary>
        public bool Ready => !string.IsNullOrEmpty(_settings.OutputFile) || _link != null;

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <inheritdoc/>
        public void ClearPendingStatus() => _pending = S370UnitStatus.None;

        /// <summary>
        /// The channel program has ended. A write with Start Print that ended it was the last
        /// command, so its print is made now (Figure 1-9 programming note 1: Start Print belongs
        /// on the last write of a chain). A Select still waiting for its chained command has none.
        /// </summary>
        public void ChainEnded()
        {
            _selectExpect = Ibm3274SelectExpect.None;
            if (_printHeld)
            {
                _printHeld = false;
                PrintNow(_heldWcc);
            }
        }

        /// <summary>
        /// A command is about to be offered: whatever the last command left for the chaining
        /// check belongs to an operation that is over.
        /// </summary>
        /// <param name="command">The command code.</param>
        /// <param name="commandChaining">Whether its CCW chains commands; the chaining that counts is the one given with its Channel End.</param>
        public void CommandStarting(byte command, bool commandChaining) => _chainForbidden = false;

        /// <summary>
        /// The channel took status. At the Channel End of a Write Structured Field or a write with
        /// Start Print, command chaining means "A Write, Erase/Write, Write Structured Field, or
        /// Erase/Write Alternate command containing a WCC with a Start Print bit is chained to a
        /// subsequent command, or a WSF command was chained to a subsequent command" (Figure 3-6
        /// part 2, page 3-10): sense Operation Check, and the write's Device End carries Unit
        /// Check, which ends the chain. The print is suppressed (Figure 1-19, Operation Check
        /// item 3), so the held print is dropped.
        /// </summary>
        /// <param name="status">The status taken.</param>
        /// <param name="commandChaining">True when the channel goes on to the next command.</param>
        public void StatusTaken(S370UnitStatus status, bool commandChaining)
        {
            _wake?.Invoke();
            if ((status & S370UnitStatus.ChannelEnd) == 0)
            {
                return;
            }

            if (_busyWaitsForChannelEnd)
            {
                _busyWaitsForChannelEnd = false;
                _busyUntil = _now + _busyLength;
            }

            if (!_chainForbidden)
            {
                return;
            }

            _chainForbidden = false;
            if (commandChaining)
            {
                _printHeld = false;
                _sense = Ibm3274Sense.OperationCheck;
                _endExtra |= S370UnitStatus.UnitCheck;
            }
        }

        /// <summary>
        /// The channel signals system reset (GA22-7000-4 page 195): status, sense and the busy time
        /// are dropped, and a held print is dropped with the program it belonged to. GA23-0061-2
        /// page 1-20: "Once the display or printer is placed in alternate mode, operation continues
        /// in alternate mode until ... in locally attached 3270 systems, a system reset sequence
        /// occurs. Only these conditions return the display or printer to the default-value ...
        /// character print capacity." The size change is made the one way the 3270 data stream
        /// has, an Erase/Write with WCC 0 (page 1-20: "the Erase/Write Alternate and Erase/Write
        /// commands are used to switch ... a print capacity"), which also clears the buffer; the
        /// manual does not say what a system reset leaves in the printer buffer.
        /// </summary>
        public void SystemReset()
        {
            _pending = S370UnitStatus.None;
            _sense = 0;
            _busy = false;
            _endExtra = S370UnitStatus.None;
            _printHeld = false;
            _chainForbidden = false;
            _busyWaitsForChannelEnd = false;
            _attentionDue = false;
            _selectExpect = Ibm3274SelectExpect.None;
            if (_model.Rows != _settings.DefaultRows || _model.Columns != _settings.DefaultColumns)
            {
                Span<byte> record = stackalloc byte[2];
                record[0] = Command3270.EraseWrite;
                record[1] = 0;
                if (!ApplyAndForward(record))
                {
                    throw new InvalidOperationException("The 3270 model refused Erase/Write for system reset: " + _modelError);
                }
            }
        }

        /// <inheritdoc/>
        public void StationResponse(bool positive, byte status)
        {
            // The session asks only for ERROR-RESPONSE, so a positive one carries nothing to do.
            if (!positive)
            {
                PostEvent(new StationEvent(StationEventKind.NegativeResponse, null, null, status));
            }
        }

        /// <inheritdoc/>
        public void StationErrorCleared() => PostEvent(new StationEvent(StationEventKind.ErrorCleared, null, null));

        /// <summary>The command at initial selection; <see cref="Select"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        private S370UnitStatus SelectCore(byte command)
        {
            _wake?.Invoke();
            // Pending status goes, with Busy, in place of initial status (GA23-0061-2 page 3-6).
            if (_pending != S370UnitStatus.None)
            {
                S370UnitStatus stacked = S370UnitStatus.Busy | _pending;
                _pending = S370UnitStatus.None;
                return stacked;
            }

            // "Busy alone ... when addressed device is busy because it is performing a print
            // operation or an Erase All Unprotected command" (Figure 3-3 bit 3).
            if (_busy)
            {
                return S370UnitStatus.Busy;
            }

            // Sense is reset by every other command but No Operation (page 1-73).
            if (command != Ibm3274Command.NoOperation && command != Ibm3274Command.Sense)
            {
                _sense = 0;
            }

            if (_selectExpect != Ibm3274SelectExpect.None && !Ibm3274Streams.Fits(_selectExpect, command))
            {
                // The wrong command after a Select RB, RMP, RBP or WRT: "CE, DE, UC, OC will be
                // sent to the host" (pages 1-71, 1-72; Figure 3-5, page 3-8).
                _selectExpect = Ibm3274SelectExpect.None;
                _sense = Ibm3274Sense.OperationCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            // "A command other than Sense was addressed to a device that the control unit has
            // recorded as ... 'not ready'": UC, sense IR (Figure 3-4).
            if (!Ready && command != Ibm3274Command.Sense)
            {
                _sense = Ibm3274Sense.InterventionRequired;
                return S370UnitStatus.UnitCheck;
            }

            switch (command)
            {
                case Ibm3274Command.Write:
                case Ibm3274Command.EraseWrite:
                case Ibm3274Command.EraseWriteAlternate:
                case Ibm3274Command.ReadBuffer:
                case Ibm3274Command.ReadModified:
                case Ibm3274Command.Sense:
                case Ibm3274Command.SenseId:
                    return S370UnitStatus.None;

                case Ibm3274Command.NoOperation:
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case Ibm3274Command.EraseAllUnprotected:
                    // Immediate: channel end now, device end later (Figure 3-4, Figure 3-6).
                    // A valid outbound transmission: acknowledges a query reply (page 1-62).
                    _readState = PrinterReadState.Normal;
                    Span<byte> record = stackalloc byte[1];
                    record[0] = Command3270.EraseAllUnprotected;
                    if (!ApplyAndForward(record))
                    {
                        throw new InvalidOperationException("The 3270 model refused Erase All Unprotected: " + _modelError);
                    }

                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.SelectReadModified:
                    // Immediate commands: channel end now, device end when done (Figure 3-4,
                    // pages 1-70 to 1-72). The 3274 sends them to any device address; the printer
                    // buffer is read by the chained read itself, so nothing is kept here.
                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.SelectReadBuffer:
                    _selectExpect = Ibm3274SelectExpect.ReadBuffer;
                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.SelectReadModifiedFromPosition:
                    _selectExpect = Ibm3274SelectExpect.PositionWriteThenReadModified;
                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.SelectReadBufferFromPosition:
                    _selectExpect = Ibm3274SelectExpect.PositionWriteThenReadBuffer;
                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.SelectWrite:
                    _selectExpect = Ibm3274SelectExpect.WriteOrStructuredField;
                    StartBusy(_settings.TransferNanoseconds, S370UnitStatus.None);
                    return S370UnitStatus.ChannelEnd;

                case Ibm3274Command.WriteStructuredField:
                    _selectExpect = Ibm3274SelectExpect.None;
                    return S370UnitStatus.None;

                default:
                    // An invalid command: UC, sense Command Reject (Figure 3-4).
                    _sense = Ibm3274Sense.CommandReject;
                    return S370UnitStatus.UnitCheck;
            }
        }

        /// <summary>The command after selection; <see cref="Execute"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the operation takes.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus ExecuteCore(byte command, IS370DataPath data, out long nanoseconds)
        {
            _wake?.Invoke();
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            switch (command)
            {
                case Ibm3274Command.Write:
                    if (_selectExpect == Ibm3274SelectExpect.PositionWriteThenReadModified || _selectExpect == Ibm3274SelectExpect.PositionWriteThenReadBuffer)
                    {
                        return PositionWrite(data);
                    }

                    _selectExpect = Ibm3274SelectExpect.None;
                    return WriteCommand(Command3270.Write, data);

                case Ibm3274Command.EraseWrite:
                    return WriteCommand(Command3270.EraseWrite, data);

                case Ibm3274Command.EraseWriteAlternate:
                    return WriteCommand(Command3270.EraseWriteAlternate, data);

                case Ibm3274Command.WriteStructuredField:
                    return StructuredFieldCommand(data);

                case Ibm3274Command.ReadBuffer:
                case Ibm3274Command.ReadModified:
                    ReadOnlySpan<byte> reply;
                    if (_readState != PrinterReadState.Normal)
                    {
                        // A query is pending or its reply was sent (page 1-64, items 3 and 4): Read
                        // Modified sends the query reply, Read Buffer the buffer; Figure 1-16 part
                        // B, "Read Command Local Attachment": Data Pending Read to Retry Read,
                        // Retry Read stays.
                        _readState = PrinterReadState.RetryRead;
                        reply = command == Ibm3274Command.ReadModified ? _queryReply : ReadFromModel(Command3270.ReadBuffer);
                        _selectExpect = Ibm3274SelectExpect.None;
                        for (int i = 0; i < reply.Length; i++)
                        {
                            if (!data.TryPutByte(reply[i]))
                            {
                                break;
                            }
                        }

                        return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                    }

                    reply = ReadFromModel(command == Ibm3274Command.ReadBuffer ? Command3270.ReadBuffer : Command3270.ReadModified);
                    if (_selectExpect == Ibm3274SelectExpect.ReadBufferFromPosition)
                    {
                        reply = Ibm3274Streams.ReadBufferFrom(reply, _readPosition);
                    }
                    else if (_selectExpect == Ibm3274SelectExpect.ReadModifiedFromPosition)
                    {
                        reply = Ibm3274Streams.ReadModifiedFrom(reply, _readPosition);
                    }

                    _selectExpect = Ibm3274SelectExpect.None;
                    for (int i = 0; i < reply.Length; i++)
                    {
                        if (!data.TryPutByte(reply[i]))
                        {
                            break;
                        }
                    }

                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case Ibm3274Command.Sense:
                    data.TryPutByte(_sense);
                    _sense = 0;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case Ibm3274Command.SenseId:
                    // FF 3274 1D: the control unit, a D unit (page 1-73).
                    if (data.TryPutByte(0xFF) && data.TryPutByte(0x32) && data.TryPutByte(0x74))
                    {
                        data.TryPutByte(0x1D);
                    }

                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                default:
                    throw new InvalidOperationException("3274 command X'" + command.ToString("X2") + "' was not accepted by Select and cannot be executed.");
            }
        }

        /// <summary>Scheduler tick on the machine thread: device end when the printer is done, then station events.</summary>
        /// <param name="tick">The tick.</param>
        public void Clock(in SchedulerTick tick)
        {
            _now = tick.EmulatedNanoseconds;

            // The query's Attention after the WSF's Device End (page 1-35), at the next tick.
            if (_attentionDue && !_busy)
            {
                _attentionDue = false;
                Raise(S370UnitStatus.Attention);
            }

            if (_busy && _now >= _busyUntil)
            {
                _busy = false;
                S370UnitStatus extra = _endExtra;
                _endExtra = S370UnitStatus.None;
                Raise(S370UnitStatus.DeviceEnd | extra);
            }

            while (_events.TryDequeue(out StationEvent? e))
            {
                if (e.Kind == StationEventKind.Connected)
                {
                    bool wasReady = Ready;
                    _link = e.Link;
                    if (!wasReady)
                    {
                        // Not ready to ready: device end (Figure 3-6).
                        Raise(S370UnitStatus.DeviceEnd);
                    }
                }
                else if (e.Kind == StationEventKind.Disconnected)
                {
                    if (ReferenceEquals(_link, e.Link))
                    {
                        _link = null;
                    }
                }
                else if (e.Kind == StationEventKind.NegativeResponse)
                {
                    // RFC 2355 section 10.4.1: Unit Check with Command Reject, Intervention
                    // Required or Operation Check from the status byte (0, 1, 2; 3 Component
                    // Disconnected is the printer gone, Intervention Required, Figure 1-19 bit 1).
                    byte status = e.Status;
                    _sense = status == 0 ? Ibm3274Sense.CommandReject : status == 2 ? Ibm3274Sense.OperationCheck : Ibm3274Sense.InterventionRequired;
                    Raise(S370UnitStatus.UnitCheck);
                }
                else if (e.Kind == StationEventKind.ErrorCleared)
                {
                    // RFC 2355 section 10.4.1, the matching status bits: the printer is ready
                    // again, "not ready to ready" Device End (Figure 3-6 part 1, page 3-9).
                    Raise(S370UnitStatus.DeviceEnd);
                }
                else
                {
                    Problem?.Invoke("The TN3270 printer client sent a record of " + e.Record!.Length + " bytes; a 3287 in 3270 data stream mode takes none, so it is ignored.");
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: until the busy time ends. Station events come on a host
        /// thread, which must not touch the scheduler: it queues the event and rings the host
        /// wake (<see cref="PostEvent"/>), and the machine thread wakes the device at its next tick.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            if ((_attentionDue && !_busy) || !_events.IsEmpty) return 0;
            if (!_busy) return IWakeableDevice.NoWorkUntilWoken;
            return WakeClocks.Until(_now, _busyUntil, _clockHz);
        }

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake)
        {
            _hostWake = hostWake;
        }

        /// <summary>
        /// Queue a station event for the machine thread and ring the host wake. Any thread.
        /// </summary>
        /// <param name="e">The event.</param>
        private void PostEvent(StationEvent e)
        {
            _events.Enqueue(e);
            _hostWake?.Invoke();
        }

        /// <inheritdoc/>
        public void StationConnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            PostEvent(new StationEvent(StationEventKind.Connected, link, null));
        }

        /// <inheritdoc/>
        public void StationRecord(ReadOnlySpan<byte> record) =>
            PostEvent(new StationEvent(StationEventKind.Record, null, record.ToArray()));

        /// <inheritdoc/>
        public void StationDisconnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            PostEvent(new StationEvent(StationEventKind.Disconnected, link, null));
        }

        /// <summary>A Write, Erase/Write or Erase/Write Alternate.</summary>
        /// <param name="snaCommand">The same command in the TN3270 code.</param>
        /// <param name="data">The channel data path.</param>
        /// <returns>Channel end alone (Figure 3-5); device end follows.</returns>
        private S370UnitStatus WriteCommand(byte snaCommand, IS370DataPath data)
        {
            byte[] record = new byte[256];
            int length = 0;
            record[length++] = snaCommand;
            while (data.TryTakeByte(out byte value))
            {
                if (length == record.Length)
                {
                    Array.Resize(ref record, record.Length * 2);
                }

                record[length++] = value;
            }

            if (!ApplyAndForward(record.AsSpan(0, length)))
            {
                // A 3274 D unit "received an invalid buffer address in data stream of Write-type
                // command, or data stream ended before providing all characters required": DE, UC
                // with Operation Check as asynchronous status (Figure 3-6 part 2; the D unit
                // updates the buffer as it goes, so part of it may have changed).
                _sense = Ibm3274Sense.OperationCheck;
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.UnitCheck);
                return S370UnitStatus.ChannelEnd;
            }

            // A valid outbound transmission acknowledges a query reply (page 1-62).
            _readState = PrinterReadState.Normal;
            byte wcc = length > 1 ? record[1] : (byte)0;
            if ((wcc & Wcc.StartPrinter) != 0)
            {
                _chainForbidden = true;
                // The print is held until the channel program ends (ChainEnded); a command
                // chained after this write suppresses it (Figure 1-19, Operation Check item 3).
                _printHeld = true;
                _heldWcc = wcc;
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds + _settings.PrintNanoseconds, S370UnitStatus.None);
            }
            else
            {
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.None);
            }

            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// The Write after Select RMP or RBP: exactly four bytes, WCC SBA xx (pages 1-71, 1-72).
        /// Anything else is the wrong sequence: CE, DE, UC, OC.
        /// </summary>
        /// <param name="data">The channel data path.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus PositionWrite(IS370DataPath data)
        {
            byte[] write = new byte[5];
            int length = 1;
            write[0] = Command3270.Write;
            while (data.TryTakeByte(out byte value))
            {
                if (length < write.Length)
                {
                    write[length] = value;
                }

                length++;
            }

            Ibm3274SelectExpect next = _selectExpect == Ibm3274SelectExpect.PositionWriteThenReadModified
                ? Ibm3274SelectExpect.ReadModifiedFromPosition
                : Ibm3274SelectExpect.ReadBufferFromPosition;
            _selectExpect = Ibm3274SelectExpect.None;
            if (length != 5 || write[2] != Order3270.SetBufferAddress
                || !BufferAddress.TryDecode(write[3], write[4], out int address) || address >= _model.Size
                || (write[1] & Wcc.StartPrinter) != 0 || !ApplyAndForward(write))
            {
                _sense = Ibm3274Sense.OperationCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            _selectExpect = next;
            _readPosition = address;
            _readState = PrinterReadState.Normal;

            // "Return Device End to the host when the data stream is completed" (pages 1-71,
            // 1-72): Channel End first, Device End after the transfer.
            StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.None);
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// Write Structured Field to the printer (3274 D units; the first data byte is the length
        /// of the first field, page 1-24). The fields go to the buffer model and on to the client;
        /// an Outbound 3270DS write with Start Print holds a print as a Write does. SCS Data
        /// (X'41') is for LU type 1 only (page 1-34, "SCS Data Structured Field": "directed to a
        /// printer in an LU type 1 session"), which a local non-SNA 3287 is not; the model refuses
        /// fields it does not take, which ends with DE, UC and Operation Check like a refused write.
        /// </summary>
        /// <param name="data">The channel data path.</param>
        /// <returns>Channel end; device end follows.</returns>
        private S370UnitStatus StructuredFieldCommand(IS370DataPath data)
        {
            byte[] fields = new byte[256];
            int length = 0;
            while (data.TryTakeByte(out byte value))
            {
                if (length == fields.Length)
                {
                    Array.Resize(ref fields, fields.Length * 2);
                }

                fields[length++] = value;
            }

            ReadOnlySpan<byte> stream = fields.AsSpan(0, length);
            if (length == 0 || !Ibm3274Streams.Scan(stream, out bool query, out bool readOperation, out byte printWcc) || readOperation
                || (query && !Ibm3274Streams.QueryIsLastAndExact(stream)))
            {
                // An error in the WSF data: DE, UC, OC (page 1-35; Figure 3-6 part 2).
                _sense = Ibm3274Sense.OperationCheck;
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.UnitCheck);
                return S370UnitStatus.ChannelEnd;
            }

            // The query is answered by the device; the other fields go to the buffer model and the
            // client.
            byte[] others = query ? Ibm3274Streams.WithoutReadPartition(stream) : stream.ToArray();
            if (others.Length > 0)
            {
                byte[] record = new byte[others.Length + 1];
                record[0] = Command3270.WriteStructuredField;
                others.CopyTo(record.AsSpan(1));
                if (!ApplyAndForward(record))
                {
                    _sense = Ibm3274Sense.OperationCheck;
                    StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.UnitCheck);
                    return S370UnitStatus.ChannelEnd;
                }
            }

            // A Write Structured Field acknowledges a query reply (page 1-62). Then the query:
            // Figure 1-16 part B, "Read Partition-Query": Normal and Retry Read to Data Pending
            // Read, Data Pending Read no action; a printer has no enter action, so the states
            // with enter data never occur. The state before this WSF decides.
            PrinterReadState before = _readState;
            _readState = PrinterReadState.Normal;
            if (query && before != PrinterReadState.DataPendingRead)
            {
                // Page 1-65, local attachment: "A channel attention occurs" and the device goes to
                // Data Pending Read; page 1-35: DE first, then the Attention.
                _queryReply = BuildQueryReply();
                _readState = PrinterReadState.DataPendingRead;
                _attentionDue = true;
            }
            else if (query)
            {
                _readState = before;
            }

            // "Command chaining involving the WSF command is not allowed, except after a Select
            // Write" (page 1-24).
            _chainForbidden = true;
            if (printWcc != 0)
            {
                _printHeld = true;
                _heldWcc = printWcc;
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds + _settings.PrintNanoseconds, S370UnitStatus.None);
            }
            else
            {
                StartBusyAfterChannelEnd(_settings.TransferNanoseconds, S370UnitStatus.None);
            }

            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// The query reply of a non-SNA 3287 on a 3274 D unit (GA23-0061-2 pages 1-49 to 1-58).
        /// The reply "for a control unit with a device without an EAB" is AID X'88', Usable Area
        /// and Implicit Partition (page 1-50); this printer has no extended attributes. Usable
        /// Area (pages 1-52 to 1-54) with the 3287 values of its tables: a hard-copy device with
        /// 14-bit addressing allowed (byte 4), width X'84' and depth X'66' ("For a printer, the
        /// values returned correspond to the maximum print position (MPP) and maximum print line
        /// supported by the hardware, not to the current settings"), unit inch, X dot spacing
        /// X'00010064', Y X'0002008C', matrix block 10 by 8 dots, then the character buffer size.
        /// For the 3287 that size is "Dependent on installed buffer size (2K or 4K). Equivalent to
        /// display sizes"; the display rows give the largest size of each model (3278-3: X'0A00',
        /// 2560), so the printer gives its largest, the alternate size. That reading of
        /// "equivalent" is this device's. Implicit Partition (pages 1-57, 1-58), the printer
        /// form "sent inbound in reply to a Query directed to ... any non-SNA printer device":
        /// parameter X'03', default and alternate printer buffer sizes in cells, four bytes each,
        /// "those in effect at the time the reply is generated" for non-SNA.
        /// </summary>
        /// <returns>The reply as Read Modified sends it.</returns>
        private byte[] BuildQueryReply()
        {
            int defaultSize = _settings.DefaultRows * _settings.DefaultColumns;
            int alternateSize = _settings.AlternateRows * _settings.AlternateColumns;
            byte[] reply = new byte[1 + 23 + 17];
            int n = 0;
            reply[n++] = 0x88;

            // Usable Area, 23 bytes.
            reply[n++] = 0x00;
            reply[n++] = 0x17;
            reply[n++] = 0x81;
            reply[n++] = 0x81;
            reply[n++] = 0x11;
            reply[n++] = 0x00;
            reply[n++] = 0x00;
            reply[n++] = 0x84;
            reply[n++] = 0x00;
            reply[n++] = 0x66;
            reply[n++] = 0x00;
            reply[n++] = 0x00;
            reply[n++] = 0x01;
            reply[n++] = 0x00;
            reply[n++] = 0x64;
            reply[n++] = 0x00;
            reply[n++] = 0x02;
            reply[n++] = 0x00;
            reply[n++] = 0x8C;
            reply[n++] = 0x0A;
            reply[n++] = 0x08;
            reply[n++] = (byte)(alternateSize >> 8);
            reply[n++] = (byte)alternateSize;

            // Implicit Partition, 17 bytes.
            reply[n++] = 0x00;
            reply[n++] = 0x11;
            reply[n++] = 0x81;
            reply[n++] = 0xA6;
            reply[n++] = 0x00;
            reply[n++] = 0x00;
            reply[n++] = 0x0B;
            reply[n++] = 0x03;
            reply[n++] = 0x00;
            reply[n++] = (byte)(defaultSize >> 24);
            reply[n++] = (byte)(defaultSize >> 16);
            reply[n++] = (byte)(defaultSize >> 8);
            reply[n++] = (byte)defaultSize;
            reply[n++] = (byte)(alternateSize >> 24);
            reply[n++] = (byte)(alternateSize >> 16);
            reply[n++] = (byte)(alternateSize >> 8);
            reply[n] = (byte)alternateSize;
            return reply;
        }

        /// <summary>Print the buffer, add it to the host file and tell listeners.</summary>
        /// <param name="wcc">The WCC with Start Print.</param>
        private void PrintNow(byte wcc)
        {
            string text = _printout.Print(_model, wcc, _settings.MaxPrintPosition);
            string? file = _settings.OutputFile;
            if (!string.IsNullOrEmpty(file))
            {
                try
                {
                    File.AppendAllText(file, text);
                }
                catch (IOException ex)
                {
                    Problem?.Invoke("The 3287 host file '" + file + "' could not be written: " + ex.Message);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Problem?.Invoke("The 3287 host file '" + file + "' could not be written: " + ex.Message);
                }
            }

            Printed?.Invoke(this, text);
        }

        /// <summary>
        /// The ending of a write-type command: busy for a time that starts when the channel takes
        /// this Channel End (<see cref="StatusTaken"/>), then device end plus
        /// <paramref name="extra"/> (Figure 3-6: device end "when the buffer transfer is
        /// completed", or after the printout).
        /// </summary>
        /// <param name="nanoseconds">How long, from the Channel End being taken.</param>
        /// <param name="extra">Status added to the device end.</param>
        private void StartBusyAfterChannelEnd(long nanoseconds, S370UnitStatus extra)
        {
            _busy = true;
            _busyUntil = long.MaxValue;
            _busyWaitsForChannelEnd = true;
            _busyLength = nanoseconds;
            _endExtra = extra;
        }

        /// <summary>Busy for a time, then device end plus <paramref name="extra"/>.</summary>
        /// <param name="nanoseconds">How long.</param>
        /// <param name="extra">Status added to the device end.</param>
        private void StartBusy(long nanoseconds, S370UnitStatus extra)
        {
            _busy = true;
            _busyWaitsForChannelEnd = false;
            _busyUntil = _now + nanoseconds;
            _endExtra = extra;
        }

        /// <summary>Add status to the pending status and tell the channel.</summary>
        /// <param name="status">The status.</param>
        private void Raise(S370UnitStatus status)
        {
            _pending |= status;
            _signals?.StatusPending();
        }

        /// <summary>Apply an outbound record to the buffer and, when taken, send it to the client.</summary>
        /// <param name="record">The record, TN3270 command first.</param>
        /// <returns>False when the model refused it.</returns>
        private bool ApplyAndForward(ReadOnlySpan<byte> record)
        {
            _modelError = null;
            if (!_model.ProcessOutbound(record))
            {
                Problem?.Invoke("The program's 3270 data stream to the printer was refused: " + _modelError);
                return false;
            }

            _link?.SendRecord(record);
            return true;
        }

        /// <summary>Run a read on the buffer and return the reply.</summary>
        /// <param name="snaCommand">Read Buffer or Read Modified, TN3270 code.</param>
        /// <returns>The reply.</returns>
        private ReadOnlySpan<byte> ReadFromModel(byte snaCommand)
        {
            Span<byte> command = stackalloc byte[1];
            command[0] = snaCommand;
            _captureLength = 0;
            _modelError = null;
            if (!_model.ProcessOutbound(command))
            {
                throw new InvalidOperationException("The 3270 model refused a read command: " + _modelError);
            }

            return _capture.AsSpan(0, _captureLength);
        }

        /// <summary>Keep a copy of a record the model sent.</summary>
        /// <param name="record">The record.</param>
        private void OnModelInbound(ReadOnlySpan<byte> record)
        {
            if (record.Length > _capture.Length)
            {
                _capture = new byte[record.Length * 2];
            }

            record.CopyTo(_capture);
            _captureLength = record.Length;
        }

        /// <summary>Keep the model's protocol error.</summary>
        /// <param name="message">The message.</param>
        private void OnModelError(string message) => _modelError = message;

        /// <summary>
        /// The read states a 3287 can be in (GA23-0061-2 Figure 1-16 part B, page 1-60). A printer
        /// has no enter action, so Data Pending Enter, Data Pending Stacked Enter, Retry Enter and
        /// Retry Stacked Enter never occur, nor does the RESET key row.
        /// </summary>
        private enum PrinterReadState
        {
            /// <summary>State 1, Normal.</summary>
            Normal,

            /// <summary>State 3, Data Pending Read: a query reply waits for a read command.</summary>
            DataPendingRead,

            /// <summary>State 6, Retry Read: the query reply was sent and is not yet acknowledged.</summary>
            RetryRead,
        }

        /// <summary>What a station event is.</summary>
        private enum StationEventKind
        {
            /// <summary>A client reached 3270 mode.</summary>
            Connected,

            /// <summary>The client sent a record.</summary>
            Record,

            /// <summary>The client went.</summary>
            Disconnected,

            /// <summary>A TN3270E NEGATIVE-RESPONSE arrived.</summary>
            NegativeResponse,

            /// <summary>A TN3270E ERR-COND-CLEARED arrived.</summary>
            ErrorCleared,
        }

        /// <summary>One queued station event.</summary>
        private sealed class StationEvent
        {
            /// <summary>Create the event.</summary>
            /// <param name="kind">What it is.</param>
            /// <param name="link">The link, for Connected and Disconnected.</param>
            /// <param name="record">The record, for Record.</param>
            /// <param name="status">The response status byte, for NegativeResponse.</param>
            public StationEvent(StationEventKind kind, IDisplayStationLink? link, byte[]? record, byte status = 0)
            {
                Kind = kind;
                Link = link;
                Record = record;
                Status = status;
            }

            /// <summary>Gets the response status byte.</summary>
            public byte Status { get; }

            /// <summary>Gets what it is.</summary>
            public StationEventKind Kind { get; }

            /// <summary>Gets the link.</summary>
            public IDisplayStationLink? Link { get; }

            /// <summary>Gets the record.</summary>
            public byte[]? Record { get; }
        }
    }
}
