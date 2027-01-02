//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.Econet
{
    /// <summary>
    /// An Econet segment's one trace: the bus activity window's source and the recorder the
    /// <c>bus.*</c> commands and the MCP tools use. One record per frame the bus routes.
    /// </summary>
    /// <remarks>
    /// <para>For the window: one position per station number (0..255). Each routed frame shows a
    /// <see cref="BusActivityKind.Write"/> at the sending station and a
    /// <see cref="BusActivityKind.Read"/> at the receiving one, carrying the frame length, so the
    /// map shows who talks and who listens.</para>
    /// <para>For the trace, each frame is one record with Kind = <see cref="BusActivityKind.Data"/>,
    /// Address = the destination station (255 = broadcast), Value = the frame length, and Member =
    /// the sending station in bits 0-7, frame bytes 4 and 5 in bits 8-15 and 16-23, and what the
    /// frame is in bits 24-25 (0 an acknowledge, 1 a scout or a broadcast, 2 a data frame).</para>
    /// <para>What a frame is follows the four-way handshake of Acorn's Econet Advanced User Guide
    /// (October 1983, "The four-way handshake"): a scout (destination station and network, source
    /// station and network, control byte, port byte), the destination's acknowledge (the four
    /// address bytes), the data frame (the four address bytes, then the data), and a final
    /// acknowledge. The frame alone cannot say which it is (a data frame with two data bytes is six
    /// bytes, like a scout), so the trace follows the handshake: the frame the scout's sender sends
    /// to its destination after that destination's acknowledge is the data frame. Bytes 4 and 5 are
    /// the control and port of a scout and the first two data bytes of a data frame.</para>
    /// <para>The bus hands each frame to the trace first, before its shareable
    /// <see cref="EconetBus.OnFrameRouted"/> event, and only while the trace records or a window
    /// watches (<see cref="TracedBusActivitySourceBase"/>). Joining that event instead put a frame
    /// sent by a listener from inside it (the AUN gateway's local scout acknowledge) before the frame
    /// it answered.
    /// A record holds no data bytes; an <see cref="EconetTransferReader"/> keeps them while it follows the
    /// same frames, and tells the traffic as messages from one station to another.</para>
    /// </remarks>
    public sealed class EconetBusActivitySource : TracedBusActivitySourceBase, IBusTransferSource, IBusEventSource, IBusMemberSource, IBusFilterFields
    {
        // The keys this bus's own recording test takes as keeping terms.
        private static readonly string[] s_ownFilterKeys = { "station", "port" };

        private static readonly BusFilterField s_fromField = BusFilterField.OfDecimal("from", "the station that sends the frame", 0, 255);

        // What this bus can filter on, in the order of the Field* constants. The numbers of kind: are the Shape* ones.
        private static readonly BusFilterField[] s_filterFields =
        {
            BusFilterField.OfNames("kind", "the kind of frame", new[]
            {
                new BusFilterValue("scout", 1L << ShapeScout, "the first frame of a handshake, with the port"),
                new BusFilterValue("data", 1L << ShapeData, "the frame with the data"),
                new BusFilterValue("ack", 1L << ShapeAck, "an acknowledge", "acknowledge"),
            }),
            s_fromField,
            BusFilterField.OfDecimal("to", "the station the frame is for; 255 is every station", 0, 255),
            BusFilterField.OfEither("station", "the station that sends the frame or the one it is for", s_fromField, FieldFrom, FieldTo, "who"),
            BusFilterField.OfHex("port", "the port of a scout; the other frames do not carry it", 0, 0xFF),
        };

        private const int FieldKind = 0;
        private const int FieldFrom = 1;
        private const int FieldTo = 2;
        private const int FieldPort = 4;

        /// <summary>Station numbers are a byte.</summary>
        private const int StationCount = 256;

        /// <summary>Member bits 24-25: what the frame is.</summary>
        private const int ShapeShift = 24;
        private const int ShapeAck = 0;
        private const int ShapeScout = 1;
        private const int ShapeData = 2;

        // The four-way handshake the trace is following (emulation thread).
        private const int StageNone = 0;
        private const int StageScout = 1;
        private const int StageAcked = 2;
        private const int StageData = 3;

        private readonly EconetBus _bus;
        private readonly EconetTransferReader _transfers;

        // Compiled filter: -1 = any.
        private int _station = -1;
        private int _port = -1;

        private int _stage = StageNone;
        private int _scoutFrom;
        private int _scoutTo;
        private int _scoutPort;

        /// <summary>Build the source over a bus.</summary>
        /// <param name="name">Picker name, normally "Econet".</param>
        /// <param name="bus">The bus.</param>
        public EconetBusActivitySource(string name, EconetBus bus)
            : base(name, "Station", StationCount, BusActivityKind.Read | BusActivityKind.Write, ringCapacity: 1024)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _transfers = new EconetTransferReader(this);
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusTransfer> Transfers => _transfers.Book.Read();

        /// <inheritdoc/>
        public string EventHelp => BusTransferBook.EventHelp;

        /// <inheritdoc/>
        public string MemberName(int member) => _transfers.MemberName(member);

        /// <inheritdoc/>
        public void ReadMembers(List<BusMember> into) => _transfers.ReadMembers(into);

        /// <inheritdoc/>
        public bool CheckEventTerm(in BusTraceFilterTerm term, out string error) => BusTransferBook.CheckEventTerm(in term, out error);

        /// <inheritdoc/>
        public bool EventMatches(IReadOnlyList<BusTraceFilterTerm> terms, in BusTraceRecord record)
        {
            return _transfers.Book.EventMatches(terms, in record);
        }

        /// <inheritdoc/>
        public string DescribeEvent(in BusTraceRecord record) => _transfers.Book.DescribeEvent(in record);

        /// <inheritdoc/>
        public override string FilterHelp =>
            "station:<0-255> (sender or receiver)  port:<hex> (a scout with that port and the data frame that follows it). Example: station:254 port:99";

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            return "station " + position.ToString(CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            return DescribePosition(sample.Position)
                + (sample.Kind == BusActivityKind.Write ? " sent " : " received ")
                + sample.Value.ToString(CultureInfo.InvariantCulture) + " bytes";
        }

        /// <inheritdoc/>
        public override string DescribeRecord(in BusTraceRecord record)
        {
            int member = record.Member;
            string to = record.Address == EconetStation.Broadcast
                ? "every station (broadcast)"
                : DescribePosition(record.Address);
            string text = DescribePosition((ulong)(member & 0xFF)) + " to " + to + ": ";
            string b4 = ((member >> 8) & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + "h";
            string b5 = ((member >> 16) & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + "h";
            switch ((member >> ShapeShift) & 3)
            {
                case ShapeScout:
                    return text + (record.Address == EconetStation.Broadcast ? "broadcast, " : "scout, ")
                        + record.Value.ToString(CultureInfo.InvariantCulture) + " bytes, control " + b4 + ", port " + b5;
                case ShapeData:
                    uint data = record.Value > 4 ? record.Value - 4 : 0;
                    string first = data == 0 ? string.Empty : data == 1 ? ", first " + b4 : ", first " + b4 + " " + b5;
                    return text + "data, " + data.ToString(CultureInfo.InvariantCulture) + " bytes after the address" + first;
                default:
                    return text + "acknowledge, " + record.Value.ToString(CultureInfo.InvariantCulture) + " bytes";
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_filterFields;

        /// <inheritdoc/>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            // As ObserveFrame makes a record: the receiver as address; in the member the sender (bits 0-7), bytes 4
            // and 5 of the frame (bits 8-15 and 16-23) and the shape (from bit 24). Byte 5 of a scout is its port.
            int shape = (record.Member >> ShapeShift) & 3;
            switch (field)
            {
                case FieldKind: return shape;
                case FieldFrom: return record.Member & 0xFF;
                case FieldTo: return record.Address;
                case FieldPort: return shape == ShapeScout ? (record.Member >> 16) & 0xFF : BusRecordFilter.NoValue;
                default: return BusRecordFilter.NoValue;
            }
        }

        /// <inheritdoc/>
        protected override void Hook()
        {
            _transfers.StartAgain();
            _stage = StageNone;
            _bus.SetFrameObserver(this);
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.SetFrameObserver(null);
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
                case "station":
                    if (values.Length != 1 || !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out int s) || s > 255)
                    {
                        error = "station: takes one station number, 0 to 255.";
                        return false;
                    }
                    return true;
                case "port":
                    if (values.Length != 1 || !int.TryParse(values[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int p) || p < 0 || p > 0xFF)
                    {
                        error = "port: takes one port number in hex, 00 to FF.";
                        return false;
                    }
                    return true;
                default:
                    error = "The Econet bus's filter knows station: and port:, not '" + term.Key + ":'.";
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
        {
            int station = -1;
            int port = -1;
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm term = terms[i];
                if (term.Key == "station")
                {
                    station = int.Parse(term.Values[0], NumberStyles.None, CultureInfo.InvariantCulture);
                }
                else
                {
                    port = int.Parse(term.Values[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
            }
            _station = station;
            _port = port;
        }

        // Which frame of the four-way handshake this is, and move the handshake on.
        private int Follow(int source, int dest, int length, int port)
        {
            if (_stage == StageAcked && source == _scoutFrom && dest == _scoutTo)
            {
                _stage = StageData;
                return ShapeData;
            }
            if (length < 6)
            {
                if (source == _scoutTo && dest == _scoutFrom)
                {
                    _stage = _stage == StageScout ? StageAcked : StageNone;
                }
                return ShapeAck;
            }
            _scoutFrom = source;
            _scoutTo = dest;
            _scoutPort = port;
            _stage = dest == EconetStation.Broadcast ? StageNone : StageScout;
            return ShapeScout;
        }

        /// <summary>
        /// One frame moved from a station to a station. Emulation thread. The bus calls this before
        /// it raises <see cref="EconetBus.OnFrameRouted"/>, so a station that answers from inside
        /// that event (the AUN gateway acknowledging a scout) is recorded after the frame it answers.
        /// </summary>
        /// <param name="sourceStation">Sender.</param>
        /// <param name="destStation">Receiver (255 = broadcast).</param>
        /// <param name="frame">The frame.</param>
        internal void ObserveFrame(int sourceStation, int destStation, ReadOnlySpan<byte> frame)
        {
            uint length = (uint)frame.Length;
            int source = sourceStation & 0xFF;
            int dest = destStation & 0xFF;
            Show((ulong)source, BusActivityKind.Write, length);
            Show((ulong)dest, BusActivityKind.Read, length);

            if (!IsTracing)
            {
                return;
            }
            int shape = Follow(source, dest, frame.Length, frame.Length > 5 ? frame[5] : 0);
            if (_station >= 0 && _station != source && _station != dest)
            {
                return;
            }
            if (_port >= 0)
            {
                bool match = shape == ShapeScout ? frame[5] == _port : shape == ShapeData && _scoutPort == _port;
                if (!match)
                {
                    return;
                }
            }
            // Before the record is made, so that an end is known when its record comes.
            ulong time = Now();
            _transfers.Frame(source, dest, frame, shape == ShapeScout, shape == ShapeData, _transfers.Book.NextRecord, time);
            int member = source | (shape << ShapeShift);
            if (frame.Length > 4) member |= frame[4] << 8;
            if (frame.Length > 5) member |= frame[5] << 16;
            RecordAt(time, (uint)dest, length, BusActivityKind.Data, member);
        }
    }

    /// <summary>
    /// Reads the frames of an Econet as messages: a station asks whether another one is there, hears that it is,
    /// sends its data, and hears that the data came.
    /// </summary>
    /// <remarks>
    /// <para>Written from Acorn's Econet Advanced User Guide, October 1983: "The four-way handshake" (pages 30
    /// and 31), and "Communicating with the file server" (pages 63 to 70): a message to the file server begins
    /// with the reply port and the function code, its answer with a command code and a return code, and a return
    /// code that is not zero is followed by the error in words, ended by a carriage return.</para>
    /// <para>Nothing is allocated while the machine runs; the words are made when the transfers are read.</para>
    /// </remarks>
    internal sealed class EconetTransferReader : IBusTransferWords
    {
        private const int StepScout = 1;
        private const int StepThere = 2;
        private const int StepData = 3;
        private const int StepCame = 4;
        private const int StepBroadcast = 5;
        private const int StepOther = 6;

        private const int ResultOk = 0;
        private const int ResultNobody = 1;
        private const int ResultCut = 2;
        private const int ResultNoScout = 3;
        private const int ResultServerError = 4;

        private const int Stations = 256;

        // What a message is, in Work.
        private const int WorkMessage = 0;
        private const int WorkBroadcast = 1;
        private const int WorkAnswer = 2;
        private const int WorkOther = 3;
        private const int WorkFunction = 0x100;     // plus the file server's function code

        private readonly BusTransferBook _book;
        private readonly bool[] _seen = new bool[Stations];
        private readonly bool[] _isServer = new bool[Stations];

        // What the file server owes a station: the port it asked to be answered on, and the function; -1 for none.
        private readonly int[] _replyPort = new int[Stations];
        private readonly int[] _asked = new int[Stations];

        private int _now;
        private int _from;
        private int _to;
        private int _port;
        private int _stage;         // 1 asked, 2 is there, 3 data sent

        /// <summary>Builds a reader.</summary>
        /// <param name="trace">The bus's trace.</param>
        internal EconetTransferReader(IBusTraceSource trace)
        {
            _book = new BusTransferBook(trace, this);
            _replyPort.AsSpan().Fill(-1);
            _asked.AsSpan().Fill(-1);
        }

        /// <summary>Gets the transfers and their events.</summary>
        internal BusTransferBook Book => _book;

        /// <summary>The trace joins the bus: what went on unseen in between is not known.</summary>
        internal void StartAgain()
        {
            _now = 0;
            _replyPort.AsSpan().Fill(-1);
            _asked.AsSpan().Fill(-1);
        }

        /// <summary>One frame that is recorded. Machine thread.</summary>
        /// <param name="source">The sender.</param>
        /// <param name="dest">The receiver; 255 for all.</param>
        /// <param name="frame">The frame.</param>
        /// <param name="isScout">Whether it is a scout or a broadcast.</param>
        /// <param name="isData">Whether it is the data of a handshake.</param>
        /// <param name="record">The number of the record it gets.</param>
        /// <param name="time">When.</param>
        internal void Frame(int source, int dest, ReadOnlySpan<byte> frame, bool isScout, bool isData, long record, ulong time)
        {
            if (_book.FollowClear())
            {
                StartAgain();
            }
            _seen[source] = true;
            if (_now != 0 && _stage == 1 && _port == EconetPort.Immediate && source == _to && dest == _from)
            {
                // An immediate operation has no data frame of the asker's: the answer comes at once, with
                // the bytes that were asked for or with none.
                _book.Store.Step(_now, StepData, source, 0, record, time);
                if (frame.Length > 4) Data(frame.Slice(4), source, record, time);
                End(ResultOk, record, time);
                return;
            }
            if (isScout)
            {
                if (_now != 0) End(_stage == 1 ? ResultNobody : ResultCut, record, time);
                _from = source;
                _to = dest;
                _port = frame[5];
                _now = _book.Store.Open(source, record, time);
                ref BusTransferHead head = ref _book.Store.Head(_now);
                head.Extra = (frame[4] << 8) | frame[5];
                head.Extra2 = dest;
                if (dest == EconetStation.Broadcast)
                {
                    head.Work = WorkBroadcast;
                    _book.Store.Step(_now, StepBroadcast, source, 0, record, time);
                    Data(frame.Slice(6), source, record, time);
                    End(ResultOk, record, time);
                    return;
                }
                _stage = 1;
                _book.Store.Step(_now, StepScout, source, 0, record, time);
                // An immediate operation carries what it needs in the scout (port 0).
                Data(frame.Slice(6), source, record, time);
                return;
            }
            if (isData && _now != 0)
            {
                _stage = 3;
                _book.Store.Step(_now, StepData, source, 0, record, time);
                ReadOnlySpan<byte> data = frame.Length > 4 ? frame.Slice(4) : default;
                Data(data, source, record, time);
                Understand(data);
                return;
            }
            if (_now != 0 && source == _to && dest == _from)
            {
                _seen[source] = true;
                if (_stage == 1)
                {
                    _stage = 2;
                    _book.Store.Step(_now, StepThere, source, 0, record, time);
                    return;
                }
                _book.Store.Step(_now, StepCame, source, 0, record, time);
                End(ResultOk, record, time);
                return;
            }
            // A frame of a message whose start is not in the recording.
            int other = _book.Store.Open(source, record, time);
            ref BusTransferHead lost = ref _book.Store.Head(other);
            lost.Work = WorkOther;
            lost.Extra2 = dest;
            _book.Store.Step(other, StepOther, source, 0, record, time);
            if (frame.Length > 4) Data(frame.Slice(4), source, record, time, other);
            _book.Close(other, ResultNoScout, BusTransferState.Note, record, time);
        }

        private void Data(ReadOnlySpan<byte> bytes, int source, long record, ulong time, int id = 0)
        {
            int to = id == 0 ? _now : id;
            for (int i = 0; i < bytes.Length; i++)
            {
                _book.Store.Byte(to, bytes[i], true, false, record, time);
            }
        }

        private void Understand(ReadOnlySpan<byte> data)
        {
            ref BusTransferHead head = ref _book.Store.Head(_now);
            if (_port == EconetPort.FileServer && data.Length >= 2)
            {
                head.Work = WorkFunction + data[1];
                _isServer[_to] = true;
                _replyPort[_from] = data[0];
                _asked[_from] = data[1];
            }
            else if (_isServer[_from] && _replyPort[_to] == _port && data.Length >= 2)
            {
                head.Work = WorkAnswer;
                head.Cause = data[1];
                head.Block = -1;
                head.Extra = (head.Extra & 0xFFFF) | ((long)(_asked[_to] + 1) << 16);
            }
        }

        private void End(int result, long record, ulong time)
        {
            ref BusTransferHead head = ref _book.Store.Head(_now);
            if (result == ResultOk && head.Work == WorkAnswer && head.Cause > 0) result = ResultServerError;
            BusTransferState state = result == ResultOk ? BusTransferState.Done
                : result == ResultNobody ? BusTransferState.Note : BusTransferState.Problem;
            _book.Close(_now, result, state, record, time);
            _now = 0;
            _stage = 0;
        }

        // ── Words ──

        /// <summary>What a station is called.</summary>
        /// <param name="member">Its number.</param>
        /// <returns>The name, e.g. <c>station 12</c>.</returns>
        internal string MemberName(int member)
        {
            string number = "station " + member.ToString(CultureInfo.InvariantCulture);
            return member >= 0 && member < Stations && _isServer[member] ? "file server (" + number + ")" : number;
        }

        /// <summary>Gives the stations that sent something.</summary>
        /// <param name="into">Is emptied and filled.</param>
        internal void ReadMembers(List<BusMember> into)
        {
            _book.FollowClear();
            into.Clear();
            for (int i = 0; i < Stations; i++)
            {
                if (!_seen[i]) continue;
                bool busy = _now != 0 && (i == _from || i == _to);
                string state = !busy ? "quiet" : i == _from ? "sends to station " + _to.ToString(CultureInfo.InvariantCulture) : "listens to station " + _from.ToString(CultureInfo.InvariantCulture);
                into.Add(new BusMember(i, Capital(MemberName(i)), string.Empty, state, busy) { Kind = _isServer[i] ? BusMemberKind.Disk : BusMemberKind.Computer });
            }
        }

        /// <inheritdoc/>
        public void TransferInWords(in BusTransferHead head, BusTransfer transfer)
        {
            string from = Capital(MemberName(head.Member));
            string to = head.Extra2 == EconetStation.Broadcast ? "every station" : MemberName((int)head.Extra2);
            int port = (int)(head.Extra & 0xFF);
            switch (head.Work)
            {
                case WorkBroadcast:
                    transfer.What = from + " calls to every station, port " + Hex(port) + PortName(port);
                    break;
                case WorkAnswer:
                    transfer.What = from + " answers " + to + ": " + Function((int)((head.Extra >> 16) & 0x1FF) - 1);
                    break;
                case WorkOther:
                    transfer.What = from + " sends to " + to + ", part of a message that began before the recording";
                    break;
                case WorkMessage:
                    transfer.What = from + " sends to " + to + ", port " + Hex(port) + PortName(port);
                    break;
                default:
                    string line = head.Work == WorkFunction ? CommandLine(transfer.DataFromDevice) : string.Empty;
                    transfer.What = from + " asks the " + to + ": " + Function(head.Work - WorkFunction) + line;
                    break;
            }
            transfer.Channel = port;
            if (!transfer.IsFinished) return;
            switch (head.Result)
            {
                case ResultNobody:
                    transfer.Cause = Capital(to) + " did not answer: it is not there, or does not listen on this port.";
                    transfer.Result = "nobody answers";
                    break;
                case ResultCut:
                    transfer.Cause = "The message stopped before the receiver said that the data came.";
                    transfer.Result = "broken off";
                    break;
                case ResultServerError:
                    string words = ErrorText(transfer.DataFromDevice);
                    transfer.Cause = "The file server says no: " + (words.Length > 0 ? words + " (error " : "(error ") + Hex(head.Cause) + ").";
                    transfer.Result = transfer.Cause;
                    break;
                case ResultNoScout:
                    transfer.Result = "its start is not in the recording";
                    break;
                default:
                    transfer.Result = "OK";
                    break;
            }
        }

        /// <inheritdoc/>
        public string StepInWords(in BusTransferHead head, in BusTransferMark mark, ReadOnlySpan<byte> bytes)
        {
            string count = mark.Bytes.ToString("N0", CultureInfo.InvariantCulture) + (mark.Bytes == 1 ? " byte" : " bytes");
            switch (mark.Code)
            {
                case StepScout: return "asks: station " + head.Extra2.ToString(CultureInfo.InvariantCulture) + ", are you there? (scout)"
                    + (mark.Bytes > 0 ? ", with " + count + " of data" : string.Empty);
                case StepThere: return "answers: yes (acknowledge)";
                case StepData: return "sends " + count + " of data";
                case StepCame: return "says that the data came (acknowledge)";
                case StepBroadcast: return "calls to all stations at once" + (mark.Bytes > 0 ? ", with " + count + " of data" : string.Empty);
                case StepOther: return "sends a frame" + (mark.Bytes > 0 ? " with " + count + " of data" : string.Empty);
                default: return string.Empty;
            }
        }

        // The command line of function 0 begins after the five bytes of the transmit header.
        private static string CommandLine(List<byte>? data)
        {
            return data == null ? string.Empty : Quoted(data, 5);
        }

        private static string ErrorText(List<byte>? data)
        {
            return data == null ? string.Empty : Quoted(data, 2).TrimStart();
        }

        private static string Quoted(List<byte> data, int from)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder(32);
            for (int i = from; i < data.Count && data[i] != 0x0D; i++)
            {
                text.Append(data[i] >= 0x20 && data[i] < 0x7F ? (char)data[i] : '.');
            }
            return text.Length == 0 ? string.Empty : " \"" + text + "\"";
        }

        // The 27 functions of the guide, pages 65 to 70.
        private static string Function(int function)
        {
            switch (function)
            {
                case 0: return "carry out the command";
                case 1: return "save a file";
                case 2: return "load a file";
                case 3: return "what is in this directory";
                case 4: return "the heading of the catalogue";
                case 5: return "load a file as a command";
                case 6: return "open a file";
                case 7: return "close a file";
                case 8: return "read a byte";
                case 9: return "write a byte";
                case 10: return "read bytes";
                case 11: return "write bytes";
                case 12: return "how far is this file read, or how long is it";
                case 13: return "go to another place in this file";
                case 14: return "the names of the discs";
                case 15: return "who is logged on";
                case 16: return "the date and the time";
                case 17: return "is this the end of the file";
                case 18: return "what is known about a file";
                case 19: return "change what is known about a file";
                case 20: return "delete a file";
                case 21: return "the user's directories";
                case 22: return "change what happens at the start";
                case 23: return "log off";
                case 24: return "what is known about a user";
                case 25: return "the version of the file server";
                case 26: return "how much room is free";
                default: return "function " + function.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string PortName(int port)
        {
            switch (port)
            {
                case EconetPort.Immediate: return " (an immediate operation)";
                case EconetPort.FileServer: return " (the file server's)";
                case EconetPort.Bridge: return " (the bridge's)";
                case EconetPort.PrintServer: return " (the printer server's)";
                default: return string.Empty;
            }
        }

        private static string Hex(int value)
        {
            return value.ToString("X2", CultureInfo.InvariantCulture) + "h";
        }

        private static string Capital(string words)
        {
            return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words.Substring(1);
        }
    }
}
