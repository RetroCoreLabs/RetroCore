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
    /// The frame's data bytes are not kept (a record holds no payload).</para>
    /// </remarks>
    public sealed class EconetBusActivitySource : TracedBusActivitySourceBase
    {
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
        }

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
        protected override void Hook()
        {
            _bus.SetFrameObserver(this);
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.SetFrameObserver(null);
        }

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
            int member = source | (shape << ShapeShift);
            if (frame.Length > 4) member |= frame[4] << 8;
            if (frame.Length > 5) member |= frame[5] << 16;
            Record((uint)dest, length, BusActivityKind.Data, member);
        }
    }
}
