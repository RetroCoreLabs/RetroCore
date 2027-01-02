//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// The Commodore IEC serial bus's one trace: the bus activity window's source and the
    /// recorder the <c>bus.*</c> commands and the MCP tools use. It records who pulls which line,
    /// the command and data bytes, fast serial bytes, files moved without the bus, and calls nobody
    /// answered; and it groups them into transfers (<see cref="Transfers"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Two stores.</b> A LOAD of 6,000 bytes makes about 170,000 line changes and 6,000
    /// bytes, so the line changes have a store of their own (<see cref="IBusTraceSource.LineRecorder"/>)
    /// and never push out commands and bytes. Each store drops its oldest records when full.</para>
    /// <para><b>A line record</b> has Kind = <see cref="BusActivityKind.Control"/>, Address = the
    /// line's bit number (0 ATN, 1 CLK, 2 DATA, 3 SRQ, 4 RESET), Member = the device that pulls the
    /// line or lets it go (-1 the computer), and Value = every line after it (<see cref="IECLine"/>
    /// bits; a set bit is a line pulled low) plus two flags: pulled or let go, and whether the line
    /// itself changed or somebody else holds it too (<see cref="IecTraceAddress"/>).</para>
    /// <para><b>Bytes.</b> While it records, the trace runs every edge through its own
    /// <see cref="IecBusSniffer"/> (whatever the line: filter keeps), and each byte that sniffer
    /// completes is one record: Kind = <see cref="BusActivityKind.Data"/>, Address = 8 plus the
    /// <see cref="IecByteDirection"/> (8 a command byte under ATN, 9 controller to device, 10 device
    /// to controller), Value = the byte, Member = 1 for the last byte (EOI), else -1. Only the byte
    /// is stored; it is put into words when the trace is read, with
    /// <see cref="IECCommandInfo.Decode"/> and <see cref="IecDecode"/>. The command byte values are
    /// the ones Commodore's C64 KERNAL source sends (serial4.0: TALK ORA #$40, LISTN ORA #$20, UNTLK
    /// #$5F, UNLSN #$3F; open: ORA #$F0 and the secondary address ORA #$60; save, CLSEI: ORA
    /// #$E0).</para>
    /// <para><b>Fast serial.</b> The machine hands a fast byte over whole, so its bits are not on the
    /// lines. The machine says so through <see cref="IECBus.NoteFastByte"/>: Kind =
    /// <see cref="BusActivityKind.Data"/>, Address = 12 to a device or 13 from one, Value = the byte,
    /// Member = the drive.</para>
    /// <para><b>What is no byte.</b> A program's own transfer code moves the lines in its own way. The
    /// trace says so instead of making bytes of it (<see cref="IecBusSniffer.OnOtherTraffic"/>):
    /// Kind = <see cref="BusActivityKind.Control"/>, Address = 16 where it starts, 17 where it ends,
    /// Value = the CLK pulses and Member = the SRQ pulses in it so far. Address 18 is a call nobody
    /// answered (Member = the device called), 19 a RESET. All of these are kept with the bytes
    /// (kind:bytes).</para>
    /// <para><b>The shortcut.</b> A machine that serves LOAD and SAVE straight between the drive and
    /// memory moves no bit over the bus. It says so through <see cref="IECBus.NoteShortcut"/>: Kind =
    /// <see cref="BusActivityKind.Command"/>, Address = the device number, Value = the bytes moved,
    /// Member = the number of the note in this trace's list. It reads, in plain words, that the bus
    /// was not used, so a trace without line changes during a LOAD never looks like a bus that did
    /// nothing.</para>
    /// <para>Built on the bus's shareable <see cref="IECBus.OnBusActivity"/> edge event, not the
    /// single-slot sniffer monitor, joined only while the trace records or a window watches
    /// (<see cref="TracedBusActivitySourceBase"/>).</para>
    /// </remarks>
    public sealed class IecBusActivitySource : TracedBusActivitySourceBase, IBusTransferSource, IBusLineSource, IBusEventSource, IBusFilterFields
    {
        // The keys this bus's own recording test takes as keeping terms.
        private static readonly string[] s_ownFilterKeys = { "kind", "line" };

        // What this bus can filter on, in the order of the Field* constants. The number of line: is the bit of the
        // line in IECLine (as LineBits names them), that of command: the IECCommand.
        private static readonly BusFilterField[] s_filterFields =
        {
            BusFilterField.OfNames("kind", "what was recorded", new[]
            {
                new BusFilterValue("lines", 1L << FieldKindLines, "a line changes, and who made it", "line", "control"),
                new BusFilterValue("bytes", 1L << FieldKindBytes, "a command or data byte, fast ones too", "byte"),
                new BusFilterValue("fastload", 1L << FieldKindShortcut, "a load or save that skipped the bus", "shortcut", "skipped"),
                new BusFilterValue("notes", 1L << FieldKindNotes, "what is said about the traffic: not the byte protocol, nobody answered, reset", "note"),
            }),
            BusFilterField.OfNames("line", "the line of a line change", new[]
            {
                new BusFilterValue("atn", 1L << 0, "ATN"),
                new BusFilterValue("clk", 1L << 1, "CLK", "clock"),
                new BusFilterValue("data", 1L << 2, "DATA"),
                new BusFilterValue("srq", 1L << 3, "SRQ"),
                new BusFilterValue("reset", 1L << 4, "RESET"),
            }),
            BusFilterField.OfDecimal("device", "the device that changed a line, took part in a fast byte or a skipped load, or did not answer", 0, 30, "who"),
            BusFilterField.OfNames("dir", "which way a byte goes", new[]
            {
                new BusFilterValue("in", 1L << 0, "from a device to the computer"),
                new BusFilterValue("out", 1L << 1, "from the computer to a device; a command byte too"),
            }),
            BusFilterField.OfNames("command", "the command of a byte under ATN", new[]
            {
                new BusFilterValue("listen", 1L << (int)IECCommand.Listen, "LISTEN"),
                new BusFilterValue("unlisten", 1L << (int)IECCommand.Unlisten, "UNLISTEN"),
                new BusFilterValue("talk", 1L << (int)IECCommand.Talk, "TALK"),
                new BusFilterValue("untalk", 1L << (int)IECCommand.Untalk, "UNTALK"),
                new BusFilterValue("secondary", 1L << (int)IECCommand.Secondary, "the secondary address after LISTEN or TALK"),
                new BusFilterValue("close", 1L << (int)IECCommand.Close, "CLOSE"),
                new BusFilterValue("open", 1L << (int)IECCommand.Open, "OPEN"),
            }),
            BusFilterField.OfHex("value", "the byte", 0, 0xFF, "byte"),
        };

        private const int FieldKind = 0;
        private const int FieldLine = 1;
        private const int FieldDevice = 2;
        private const int FieldDirection = 3;
        private const int FieldCommand = 4;
        private const int FieldValue = 5;

        private const int FieldKindLines = 0;
        private const int FieldKindBytes = 1;
        private const int FieldKindShortcut = 2;
        private const int FieldKindNotes = 3;

        /// <summary>Bits in <see cref="IECLine"/>; one position per bit.</summary>
        private const int LineCount = 8;

        private const int KindLines = 1;
        private const int KindShortcut = 2;
        private const int KindBytes = 4;

        /// <summary>A listener has given up a byte that is owed after this part of a second: 1 ms.</summary>
        private const int ListenerWaitsPerSecond = 1000;

        private static readonly string[] s_lineNames = { "ATN", "CLK", "DATA", "SRQ", "RESET" };

        private readonly IECBus _bus;
        private readonly IECBusActivity _handler;
        private readonly IecOutputsChanged _outputsHandler;
        private readonly List<IecShortcutNote> _notes = new List<IecShortcutNote>();
        private readonly IecBusSniffer _bytes = new IecBusSniffer();
        private readonly IecTransferReader _transfers = new IecTransferReader();

        // What each device pulled when last looked at, to see who changed what.
        private readonly List<IECDevice> _known = new List<IECDevice>();
        private readonly List<IECLine> _pulled = new List<IECLine>();

        private readonly IecTraceWaitOver _waitOver;

        // A device that was told to talk owes a byte, and the wait for it runs.
        private bool _waitsForByte;

        private int _kindMask = KindLines | KindShortcut | KindBytes;
        private bool _feeding;
        private bool _startsAgain;
        private int _lineMask = 0xFF;
        private int _clearsSeen;

        /// <summary>Build the source over a bus.</summary>
        /// <param name="name">Picker name, normally "IEC".</param>
        /// <param name="bus">The bus.</param>
        public IecBusActivitySource(string name, IECBus bus)
            : base(name, "Line", LineCount, BusActivityKind.Control, ringCapacity: 1024, linesApart: true)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnEdge;
            _outputsHandler = OnOutputs;
            _waitOver = OnWaitOver;
            _bytes.OnCommand += OnCommandByte;
            _bytes.OnData += OnDataByte;
            _bytes.OnOtherTraffic += OnOtherTraffic;
            _bytes.OnNoAnswer += OnNoAnswer;
            Recorder.Recorded += OnRecorded;
        }

        /// <inheritdoc/>
        public override string FilterHelp =>
            "kind:lines,bytes,fastload (lines = every line change and who made it, bytes = the command and data bytes, fast ones too, and where the traffic is not the standard byte protocol, fastload = a LOAD or SAVE that skipped the bus)  " +
            "line:atn,clk,data,srq,reset (limits only the line records). Example: line:atn";

        /// <inheritdoc/>
        public string EventHelp =>
            "transfer-end  error  device:<0-30>  channel:<0-15>  dir:in,out (in = to the computer)  " +
            "command:listen,unlisten,talk,untalk,open,close,secondary  byte:<hex>  text:\"READ ERROR\"  line:atn,clk,data,srq,reset. Example: error device:8";

        /// <inheritdoc/>
        public IReadOnlyList<BusTransfer> Transfers
        {
            get
            {
                ForgetWhatWasCleared();
                return _transfers.Transfers;
            }
        }

        /// <inheritdoc/>
        public string MemberName(int member) => IecTransferReader.MemberName(member);

        /// <inheritdoc/>
        public char Character(byte value) => IecDecode.Character(value);

        /// <inheritdoc/>
        public IReadOnlyList<string> LineNames => s_lineNames;

        /// <inheritdoc/>
        public int CallLine => 0;   // ATN

        /// <inheritdoc/>
        public void ReadLines(List<BusLineState> into)
        {
            into.Clear();
            IReadOnlyList<IECDevice> devices = _bus.Devices;
            List<int> holders = new List<int>();
            for (int bit = 0; bit < s_lineNames.Length; bit++)
            {
                holders.Clear();
                for (int i = 0; i < devices.Count; i++)
                {
                    // A machine may have more than one part on the bus as the computer.
                    if (((int)devices[i].OutputLines & (1 << bit)) != 0 && !holders.Contains(devices[i].DeviceNumber))
                    {
                        holders.Add(devices[i].DeviceNumber);
                    }
                }
                into.Add(new BusLineState(s_lineNames[bit], ((int)_bus.BusState & (1 << bit)) != 0, holders.ToArray()));
            }
        }

        /// <inheritdoc/>
        public bool TryReadChange(in BusTraceRecord record, out BusLineChange change)
        {
            bool isLine = record.Kind == BusActivityKind.Control && record.Address < (uint)s_lineNames.Length;
            change = isLine
                ? new BusLineChange((int)record.Address, record.Member, (record.Value & IecTraceAddress.PullsFlag) != 0, record.Value & 0x1F)
                : default;
            return isLine;
        }

        /// <inheritdoc/>
        public bool TryReadByte(in BusTraceRecord record, out BusByteMark mark)
        {
            mark = default;
            if (record.Kind != BusActivityKind.Data)
            {
                return false;
            }
            byte value = (byte)record.Value;
            // Fast serial would clock its bits with SRQ and carry them on DATA.
            const uint FastLines = (uint)(IECLine.Data | IECLine.Srq);
            switch (record.Address)
            {
                case IecTraceAddress.CommandByte:
                    mark = new BusByteMark(record.Time, value, -1, CommandWords(IECCommandInfo.Decode(value)), 0);
                    return true;
                case IecTraceAddress.ByteToDevice:
                    mark = new BusByteMark(record.Time, value, -1, string.Empty, 0);
                    return true;
                case IecTraceAddress.ByteFromDevice:
                    mark = new BusByteMark(record.Time, value, BusByteMark.UnknownMember, string.Empty, 0);
                    return true;
                case IecTraceAddress.FastByteToDevice:
                    mark = new BusByteMark(record.Time, value, -1, string.Empty, FastLines);
                    return true;
                case IecTraceAddress.FastByteFromDevice:
                    mark = new BusByteMark(record.Time, value, record.Member, string.Empty, FastLines);
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            if (position >= LineCount) return "line " + position;
            IECLine line = (IECLine)(1 << (int)position);
            return line.ToString().ToUpperInvariant();
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            // Value carries the new bus state; the line's bit says whether it is now pulled low.
            bool asserted = (sample.Value & (1u << (int)sample.Position)) != 0;
            return DescribePosition(sample.Position) + (asserted ? " pulled low" : " released");
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_filterFields;

        /// <inheritdoc/>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            // What a record holds is in IecTraceAddress. A line change: kind Control, the line's bit as address (0 to
            // 7), the device as member. A byte: kind Data. A skipped load or save: kind Command, the device as
            // address. The rest is kind Control with an address from IecTraceAddress.OtherStart up.
            bool lineChange = record.Kind == BusActivityKind.Control && record.Address < IecTraceAddress.Byte;
            bool isByte = record.Kind == BusActivityKind.Data;
            bool fastByte = isByte && (record.Address == IecTraceAddress.FastByteToDevice || record.Address == IecTraceAddress.FastByteFromDevice);
            switch (field)
            {
                case FieldKind:
                    return lineChange ? FieldKindLines
                        : isByte ? FieldKindBytes
                        : record.Kind == BusActivityKind.Command ? FieldKindShortcut : FieldKindNotes;
                case FieldLine:
                    return lineChange ? record.Address : BusRecordFilter.NoValue;
                case FieldDevice:
                    if (record.Kind == BusActivityKind.Command)
                    {
                        return record.Address;
                    }
                    bool hasDevice = lineChange || fastByte || (record.Address == IecTraceAddress.NoAnswer && record.Kind == BusActivityKind.Control);
                    return hasDevice && record.Member >= 0 ? record.Member : BusRecordFilter.NoValue;
                case FieldDirection:
                    if (!isByte)
                    {
                        return BusRecordFilter.NoValue;
                    }
                    return record.Address == IecTraceAddress.ByteFromDevice || record.Address == IecTraceAddress.FastByteFromDevice ? 0 : 1;
                case FieldCommand:
                    if (!isByte || record.Address != IecTraceAddress.CommandByte)
                    {
                        return BusRecordFilter.NoValue;
                    }
                    IECCommand command = IECCommandInfo.Decode((byte)record.Value).Command;
                    return command == IECCommand.Unknown ? BusRecordFilter.NoValue : (long)command;
                case FieldValue:
                    return isByte ? record.Value & 0xFF : BusRecordFilter.NoValue;
                default:
                    return BusRecordFilter.NoValue;
            }
        }

        /// <inheritdoc/>
        public override string DescribeRecord(in BusTraceRecord record)
        {
            if (record.Kind == BusActivityKind.Command)
            {
                return DescribeShortcut(in record);
            }
            byte value = (byte)record.Value;
            switch (record.Address)
            {
                case IecTraceAddress.CommandByte:
                    return "under ATN: " + IecDecode.Describe(IECCommandInfo.Decode(value));
                case IecTraceAddress.ByteToDevice:
                case IecTraceAddress.ByteFromDevice:
                    return "data: " + IecDecode.DescribeData(value, (IecByteDirection)(record.Address - IecTraceAddress.Byte))
                        + (record.Member == 1 ? ", last byte (EOI)" : string.Empty);
                case IecTraceAddress.FastByteToDevice:
                case IecTraceAddress.FastByteFromDevice:
                    return "data: " + IecDecode.DescribeData(value, record.Address == IecTraceAddress.FastByteToDevice
                            ? IecByteDirection.ControllerToDevice
                            : IecByteDirection.DeviceToController)
                        + ", fast serial with " + MemberName(record.Member) + ", handed over whole";
                case IecTraceAddress.OtherStart:
                    return "not the standard byte protocol from here: a program's own transfer code or fast serial, no bytes read";
                case IecTraceAddress.OtherEnd:
                    return "end of traffic that is not the standard byte protocol: "
                        + Number(record.Value) + " CLK and " + Number(record.Member) + " SRQ pulses"
                        + (record.Member > 0 ? " (SRQ clocks fast serial)" : string.Empty);
                case IecTraceAddress.NoAnswer:
                    return record.Member < 0 ? "nobody on the bus answered ATN" : "device " + Number(record.Member) + " was called and nobody answered";
                case IecTraceAddress.Reset:
                    return "RESET pulled low: every transfer is broken off";
                case IecTraceAddress.NothingSent:
                    return "the device that was told to talk sent nothing in the time a listener waits: it has nothing to send";
                default:
                    return DescribeLine(in record);
            }
        }

        /// <inheritdoc/>
        public bool CheckEventTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            bool needsLines = term.Key == "line";
            if ((_kindMask & (needsLines ? KindLines : KindBytes)) == 0)
            {
                error = "The trace's filter (" + FilterText + ") leaves out the " + (needsLines ? "line changes" : "bytes") + " that '" + term.Key + "' needs.";
                return false;
            }
            for (int i = 0; i < term.Values.Length; i++)
            {
                if (!IsEventValue(term.Key, term.Values[i]))
                {
                    error = "'" + term.Values[i] + "' is not a value for " + term.Key + ":.";
                    return false;
                }
            }
            bool isWord = term.Key == "error" || term.Key == "transfer-end";
            if (isWord == (term.Values.Length == 0) && (isWord || IsEventKey(term.Key)))
            {
                return true;
            }
            error = "'" + term.Key + "' is not an event of the IEC bus" + (IsEventKey(term.Key) ? " without a value" : string.Empty) + ".";
            return false;
        }

        /// <inheritdoc/>
        public bool EventMatches(IReadOnlyList<BusTraceFilterTerm> terms, in BusTraceRecord record)
        {
            for (int i = 0; i < terms.Count; i++)
            {
                if (!TermMatches(terms[i], in record))
                {
                    return false;
                }
            }
            return true;
        }

        /// <inheritdoc/>
        public string DescribeEvent(in BusTraceRecord record)
        {
            BusTransfer? ended = record.Kind == BusActivityKind.Control && record.Address < IecTraceAddress.Byte ? null : _transfers.JustEnded;
            return ended != null
                ? "transfer " + Number(ended.Id) + ", " + ended.What + ": " + (ended.IsFailed ? "ERROR, " : string.Empty) + ended.Result
                : DescribeRecord(in record);
        }

        /// <summary>
        /// Records that a machine moved a file without the bus. Called by <see cref="IECBus.NoteShortcut"/>.
        /// </summary>
        /// <param name="what">Load or save.</param>
        /// <param name="device">The device number, e.g. 8.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="bytes">The bytes moved.</param>
        /// <param name="problem">What went wrong, or empty.</param>
        internal void RecordShortcut(IecShortcut what, int device, string fileName, int bytes, string problem)
        {
            if (!IsTracing || (_kindMask & KindShortcut) == 0)
            {
                return;
            }
            ForgetWhatWasCleared();
            _notes.Add(new IecShortcutNote(what, fileName ?? string.Empty, problem ?? string.Empty));
            Record((uint)device, (uint)bytes, BusActivityKind.Command, _notes.Count - 1);
        }

        /// <summary>Records a fast serial byte. Called by <see cref="IECBus.NoteFastByte"/>.</summary>
        /// <param name="device">The drive that sends or takes it.</param>
        /// <param name="value">The byte.</param>
        /// <param name="fromDevice">True when the drive sends it.</param>
        internal void RecordFastByte(int device, byte value, bool fromDevice)
        {
            if (!IsTracing || (_kindMask & KindBytes) == 0)
            {
                return;
            }
            StartSniffer();
            _bytes.FastByteHandedOver(fromDevice);
            Record(fromDevice ? IecTraceAddress.FastByteFromDevice : IecTraceAddress.FastByteToDevice, value, BusActivityKind.Data, device);
        }

        /// <inheritdoc/>
        protected override void Hook()
        {
            _known.Clear();
            _pulled.Clear();
            RememberDevices(_bus.Devices);
            _bus.OnBusActivity += _handler;
            _bus.LineWatcher = _outputsHandler;
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.OnBusActivity -= _handler;
            _bus.LineWatcher = null;
            _feeding = false;
            StopWaitingForAByte();
        }

        /// <inheritdoc/>
        protected override string[] OwnFilterKeys => s_ownFilterKeys;

        /// <inheritdoc/>
        protected override bool CheckTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            string[] values = term.Values;
            switch (term.Key)
            {
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a kind the IEC bus records; use lines, bytes or fastload.";
                            return false;
                        }
                    }
                    return true;
                case "line":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (LineBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not an IEC line; use atn, clk, data, srq or reset.";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The IEC bus has no addresses; its filter knows kind: and line:, not '" + term.Key + ":'.";
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
        {
            int kinds = KindLines | KindShortcut | KindBytes;
            int lines = 0xFF;
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm term = terms[i];
                string[] values = term.Values;
                int mask = 0;
                if (term.Key == "kind")
                {
                    for (int v = 0; v < values.Length; v++) mask |= KindBits(values[v]);
                    kinds &= mask;
                }
                else
                {
                    for (int v = 0; v < values.Length; v++) mask |= LineBits(values[v]);
                    lines &= mask;
                }
            }
            _kindMask = kinds;
            _lineMask = lines;
        }

        /// <summary>One settled bus edge, on the machine's thread: the bytes, and the window's picture.</summary>
        /// <param name="previous">State before.</param>
        /// <param name="current">State after.</param>
        private void OnEdge(IECLine previous, IECLine current)
        {
            int changed = (int)previous ^ (int)current;
            if (IsTracing && (_kindMask & KindBytes) != 0)
            {
                StartSniffer();
                _bytes.OnBusEdge(previous, current);
                if ((changed & (int)current & (int)IECLine.Reset) != 0)
                {
                    Record(IecTraceAddress.Reset, 0, BusActivityKind.Control, -1);
                }
                WaitForAByte(_bytes.TalkerOwesAByte);
            }
            else
            {
                _feeding = false;
                StopWaitingForAByte();
            }
            for (int bit = 0; bit < LineCount; bit++)
            {
                if ((changed & (1 << bit)) != 0)
                {
                    Show((ulong)bit, BusActivityKind.Control, (uint)current);
                }
            }
        }

        // A trace that starts (or a bytes filter set) mid-byte must not finish a byte from bits it
        // never saw: the sniffer starts clean, and finds the next byte from ATN or the
        // ready-for-data handshake.
        private void StartSniffer()
        {
            if (!_feeding)
            {
                _bytes.Reset();
                _feeding = true;
                _startsAgain = true;
            }
        }

        // The bus worked out its lines: one record for each line a device pulled or let go.
        private void OnOutputs(IReadOnlyList<IECDevice> devices, IECLine before, IECLine after)
        {
            bool same = devices.Count == _known.Count;
            for (int i = 0; same && i < devices.Count; i++)
            {
                same = ReferenceEquals(devices[i], _known[i]);
            }
            if (!same)
            {
                // A device was attached or taken away. One that is gone lets its lines go.
                for (int i = 0; i < _known.Count; i++)
                {
                    if (!Contains(devices, _known[i]))
                    {
                        OutputChanged(_known[i].DeviceNumber, _pulled[i], IECLine.None, before, after);
                    }
                }
                RememberDevices(devices);
            }
            for (int i = 0; i < devices.Count; i++)
            {
                IECLine now = devices[i].OutputLines;
                if (now != _pulled[i])
                {
                    IECLine then = _pulled[i];
                    _pulled[i] = now;
                    OutputChanged(devices[i].DeviceNumber, then, now, before, after);
                }
            }
        }

        private void OutputChanged(int device, IECLine then, IECLine now, IECLine before, IECLine after)
        {
            if (!IsTracing || (_kindMask & KindLines) == 0)
            {
                return;
            }
            int changed = ((int)then ^ (int)now) & _lineMask;
            for (int bit = 0; changed != 0; bit++, changed >>= 1)
            {
                if ((changed & 1) == 0)
                {
                    continue;
                }
                uint value = (uint)after;
                if (((int)now & (1 << bit)) != 0)
                {
                    value |= IecTraceAddress.PullsFlag;
                }
                if ((((int)before ^ (int)after) & (1 << bit)) != 0)
                {
                    value |= IecTraceAddress.LineChangedFlag;
                }
                RecordLine((uint)bit, value, device);
            }
        }

        // Takes on the devices as they are, keeping what is known of those that stay. A new one
        // counts as pulling nothing, except when the trace has just been switched on.
        private void RememberDevices(IReadOnlyList<IECDevice> devices)
        {
            bool first = _known.Count == 0;
            List<IECLine> pulled = new List<IECLine>(devices.Count);
            for (int i = 0; i < devices.Count; i++)
            {
                int at = _known.IndexOf(devices[i]);
                pulled.Add(at >= 0 ? _pulled[at] : (first ? devices[i].OutputLines : IECLine.None));
            }
            _known.Clear();
            _pulled.Clear();
            for (int i = 0; i < devices.Count; i++)
            {
                _known.Add(devices[i]);
                _pulled.Add(pulled[i]);
            }
        }

        private static bool Contains(IReadOnlyList<IECDevice> devices, IECDevice device)
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (ReferenceEquals(devices[i], device))
                {
                    return true;
                }
            }
            return false;
        }

        // Every record of commands and bytes goes to the transfers as it is made, so they stay whole
        // also when the store has dropped their first records.
        private void OnRecorded(in BusTraceRecord record)
        {
            ForgetWhatWasCleared();
            if (_startsAgain)
            {
                _startsAgain = false;
                _transfers.StartAgain(in record);
            }
            _transfers.Feed(in record, record.Kind == BusActivityKind.Command ? NoteOf(in record) : null);
        }

        // After bus.clear the transfers and the notes of the shortcuts go too.
        private void ForgetWhatWasCleared()
        {
            int clears = Recorder.ClearCount;
            if (clears != _clearsSeen)
            {
                _clearsSeen = clears;
                _transfers.Clear();
                _notes.Clear();
            }
        }

        private IecShortcutNote? NoteOf(in BusTraceRecord record)
        {
            return record.Member >= 0 && record.Member < _notes.Count ? _notes[record.Member] : null;
        }

        // A command byte the sniffer completed: one record, put into words when read.
        private void OnCommandByte(IECCommandInfo command, byte rawByte)
        {
            Record(IecTraceAddress.CommandByte, rawByte, BusActivityKind.Data, -1);
        }

        // A data byte the sniffer completed.
        private void OnDataByte(byte data, IecByteDirection direction, bool eoi)
        {
            // Member 1 marks the last byte (EOI), -1 any other.
            Record(IecTraceAddress.Byte + (uint)direction, data, BusActivityKind.Data, eoi ? 1 : -1);
        }

        // Traffic that carries no standard bytes, where it starts and ends.
        private void OnOtherTraffic(bool ended, int clockPulses, int srqPulses)
        {
            Record(ended ? IecTraceAddress.OtherEnd : IecTraceAddress.OtherStart, (uint)clockPulses, BusActivityKind.Control, srqPulses);
        }

        private void OnNoAnswer(int device)
        {
            Record(IecTraceAddress.NoAnswer, 0, BusActivityKind.Control, device);
        }

        // A talker that owes a byte and does not send it has nothing to send: a drive does that for a
        // file it does not have. Nothing on the lines says when the listener gives up, so the bus counts
        // the time. The C64 KERNAL waits for the byte with timer B of CIA 1 set to a high byte of 1, which
        // is 256 to 511 cycles, once before its answer and once after (ROM EE20h to EE4Dh); when the second
        // wait runs out it sets status bit 1, read time-out (EE42h, EDB2h), and LOAD says FILE NOT FOUND.
        // A recording of 2027-01-01 has 531 us from ready-for-data to the answer. A thousandth of a
        // second after the answer is past that for every such wait.
        private void WaitForAByte(bool owed)
        {
            if (owed == _waitsForByte)
            {
                return;
            }
            if (!owed)
            {
                StopWaitingForAByte();
                return;
            }
            _waitsForByte = _bus.TellTraceAfter(Math.Max(1, _bus.ClocksPerSecond / ListenerWaitsPerSecond), _waitOver);
        }

        private void StopWaitingForAByte()
        {
            if (_waitsForByte)
            {
                _waitsForByte = false;
                _bus.ForgetTraceWait();
            }
        }

        // The wait is over and no line has moved: the talker sent nothing.
        private void OnWaitOver()
        {
            if (!_waitsForByte)
            {
                return;
            }
            _waitsForByte = false;
            if (IsTracing && _feeding && _bytes.TalkerOwesAByte)
            {
                Record(IecTraceAddress.NothingSent, 0, BusActivityKind.Control, -1);
            }
        }

        // ── Events ──

        private static bool IsEventKey(string key)
        {
            return key == "device" || key == "channel" || key == "dir" || key == "command" || key == "byte" || key == "text" || key == "line";
        }

        private static bool IsEventValue(string key, string value)
        {
            switch (key)
            {
                case "device": return IsNumberUpTo(value, 30);
                case "channel": return IsNumberUpTo(value, 15);
                case "dir": return value == "in" || value == "out";
                case "command": return CommandOf(value) != IECCommand.Unknown;
                case "byte": return byte.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
                case "line": return LineBits(value) != 0;
                default: return key == "text";
            }
        }

        private static bool IsNumberUpTo(string value, int highest)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number <= highest;
        }

        private static IECCommand CommandOf(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "listen": return IECCommand.Listen;
                case "unlisten": return IECCommand.Unlisten;
                case "talk": return IECCommand.Talk;
                case "untalk": return IECCommand.Untalk;
                case "open": return IECCommand.Open;
                case "close": return IECCommand.Close;
                case "secondary": return IECCommand.Secondary;
                default: return IECCommand.Unknown;
            }
        }

        // Whether one term fits a record that was just made. The transfers have had it already.
        private bool TermMatches(in BusTraceFilterTerm term, in BusTraceRecord record)
        {
            bool isLine = record.Kind == BusActivityKind.Control && record.Address < IecTraceAddress.Byte;
            BusTransfer? ended = isLine ? null : _transfers.JustEnded;
            if (term.Key == "transfer-end")
            {
                return ended != null;
            }
            if (term.Key == "error")
            {
                return ended != null && ended.IsFailed;
            }
            for (int i = 0; i < term.Values.Length; i++)
            {
                if (ValueMatches(term.Key, term.Values[i], isLine, ended, in record))
                {
                    return true;
                }
            }
            return false;
        }

        private bool ValueMatches(string key, string value, bool isLine, BusTransfer? ended, in BusTraceRecord record)
        {
            bool isData = record.Kind == BusActivityKind.Data && record.Address != IecTraceAddress.CommandByte;
            bool fromDevice = record.Address == IecTraceAddress.ByteFromDevice || record.Address == IecTraceAddress.FastByteFromDevice;
            switch (key)
            {
                case "device":
                    int device = isLine ? record.Member : (ended != null ? ended.Member : _transfers.Device);
                    return device == int.Parse(value, CultureInfo.InvariantCulture);
                case "channel":
                    int channel = isLine ? -1 : (ended != null ? ended.Channel : _transfers.Channel);
                    return channel == int.Parse(value, CultureInfo.InvariantCulture);
                case "dir":
                    return isData && fromDevice == (value == "in");
                case "command":
                    return record.Kind == BusActivityKind.Data && record.Address == IecTraceAddress.CommandByte
                        && IECCommandInfo.Decode((byte)record.Value).Command == CommandOf(value);
                case "byte":
                    return isData && record.Value == byte.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                case "text":
                    return isData && _transfers.RecentEndsWith(value);
                case "line":
                    return isLine && (record.Value & IecTraceAddress.LineChangedFlag) != 0 && (LineBits(value) & (1 << (int)record.Address)) != 0;
                default:
                    return false;
            }
        }

        // ── Words ──

        private string DescribeShortcut(in BusTraceRecord record)
        {
            IecShortcutNote? note = NoteOf(in record);
            bool load = note == null || note.What == IecShortcut.Load;
            string head = (load ? "LOAD \"" : "SAVE \"") + (note != null ? note.FileName : "?") + (load ? "\" from device " : "\" to device ")
                + Number(record.Address) + " did NOT use the bus";
            if (note != null && note.Error.Length > 0)
            {
                return head + " and failed: " + note.Error;
            }
            return head + ": the fast " + (load ? "load put " : "save took ") + Number(record.Value)
                + (load ? " bytes straight into memory" : " bytes straight from memory")
                + " (set the drive to bit-level to see the transfer on the bus)";
        }

        private string DescribeLine(in BusTraceRecord record)
        {
            string line = DescribePosition(record.Address);
            string who = record.Member < 0 ? "the computer" : MemberName(record.Member);
            bool pulls = (record.Value & IecTraceAddress.PullsFlag) != 0;
            string what;
            if ((record.Value & IecTraceAddress.LineChangedFlag) != 0)
            {
                what = line + (pulls ? " pulled low by " : " released by ") + who;
            }
            else
            {
                what = who + (pulls ? " pulls " + line + " too, it was low already" : " lets go of " + line + ", somebody else still holds it");
            }
            return what + "; lines now " + LowLines(record.Value);
        }

        // "LISTEN 8", "UNLISTEN": short enough for a box in the picture of the lines.
        private static string CommandWords(IECCommandInfo info)
        {
            string word = info.Command.ToString().ToUpperInvariant();
            bool alone = info.Command == IECCommand.Unlisten || info.Command == IECCommand.Untalk || info.Command == IECCommand.Unknown;
            return alone ? word : word + " " + Number(info.Address);
        }

        private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        // "ATN CLK", or "all released".
        private static string LowLines(uint lines)
        {
            if ((lines & 0x1F) == 0)
            {
                return "all released";
            }
            StringBuilder sb = new StringBuilder(24);
            for (int bit = 0; bit < s_lineNames.Length; bit++)
            {
                if ((lines & (1u << bit)) == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(s_lineNames[bit]);
            }
            return sb.Append(" low").ToString();
        }

        // The kind bit a filter word names.
        private static int KindBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "lines":
                case "line":
                case "control": return KindLines;
                case "fastload":
                case "shortcut":
                case "skipped": return KindShortcut;
                case "bytes":
                case "byte": return KindBytes;
                default: return 0;
            }
        }

        // The line bit a filter word names.
        private static int LineBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "atn": return 1 << 0;
                case "clk":
                case "clock": return 1 << 1;
                case "data": return 1 << 2;
                case "srq": return 1 << 3;
                case "reset": return 1 << 4;
                default: return 0;
            }
        }
    }
}
