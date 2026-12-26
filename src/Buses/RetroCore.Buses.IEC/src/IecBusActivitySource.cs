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
    /// recorder the <c>bus.*</c> commands and the MCP tools use. One record each time a line
    /// (ATN, CLK, DATA, SRQ, RESET) changes, and one record each time a fast load moved a file
    /// without using the bus at all.
    /// </summary>
    /// <remarks>
    /// <para>For the window: one position per line, one <see cref="BusActivityKind.Control"/>
    /// sample each time a line changes state.</para>
    /// <para>For the trace, a line record has Kind = <see cref="BusActivityKind.Control"/>,
    /// Address = the line's bit number (0 ATN, 1 CLK, 2 DATA, 3 SRQ, 4 RESET), Value = every line
    /// after the change (<see cref="IECLine"/> bits; a set bit is a line pulled low) and
    /// Member = -1.</para>
    /// <para><b>The fast load.</b> A machine that serves LOAD from the drive straight into
    /// memory (the KERNAL LOAD shortcut) moves no bit over the bus, so the bus cannot see it. The
    /// machine says so through <see cref="IECBus.NoteBusSkipped"/>, and the trace keeps one record
    /// for it: Kind = <see cref="BusActivityKind.Command"/>, Address = the device number,
    /// Value = the bytes moved, Member = the file name's number in this trace's list of names. It
    /// reads, in plain words, that the load skipped the bus, so a trace that shows no line changes
    /// during a LOAD never looks like a bus that did nothing.</para>
    /// <para>Built on the bus's shareable <see cref="IECBus.OnBusActivity"/> edge event, not the
    /// single-slot sniffer monitor, joined only while the trace records or a window watches
    /// (<see cref="TracedBusActivitySourceBase"/>).</para>
    /// <para><b>The bytes.</b> While it records, the trace also runs every edge through its own
    /// <see cref="IecBusSniffer"/> (whatever the line: filter keeps), and each byte that sniffer
    /// completes is one record: Kind = <see cref="BusActivityKind.Data"/>, Address = 8 plus the
    /// <see cref="IecByteDirection"/> (8 a command byte under ATN, 9 controller to device, 10 device
    /// to controller), Value = the byte, Member = -1. Only the byte is stored; it is put into words
    /// when the trace is read, with <see cref="IECCommandInfo.Decode"/> and <see cref="IecDecode"/>:
    /// LISTEN / TALK with the device number, UNLISTEN, UNTALK, the secondary address, OPEN and CLOSE
    /// with the channel. The command byte values are the ones Commodore's C64 KERNAL source sends
    /// (serial4.0: TALK ORA #$40, LISTN ORA #$20, UNTLK #$5F, UNLSN #$3F; open: ORA #$F0 and the
    /// secondary address ORA #$60; save, CLSEI: ORA #$E0). The sniffer does not see EOI (a timing
    /// gap), so the last byte of a transfer is not marked.</para>
    /// </remarks>
    public sealed class IecBusActivitySource : TracedBusActivitySourceBase
    {
        /// <summary>Bits in <see cref="IECLine"/>; one position per bit.</summary>
        private const int LineCount = 8;

        private const int KindLines = 1;
        private const int KindShortcut = 2;
        private const int KindBytes = 4;

        /// <summary>A byte record's Address is this plus its <see cref="IecByteDirection"/>.</summary>
        private const uint ByteAddressBase = 8;

        private readonly IECBus _bus;
        private readonly IECBusActivity _handler;
        private readonly List<string> _names = new List<string>();
        private readonly IecBusSniffer _bytes = new IecBusSniffer();
        private int _kindMask = KindLines | KindShortcut | KindBytes;
        private bool _feeding;
        private int _lineMask = 0xFF;

        /// <summary>Build the source over a bus.</summary>
        /// <param name="name">Picker name, normally "IEC".</param>
        /// <param name="bus">The bus.</param>
        public IecBusActivitySource(string name, IECBus bus)
            : base(name, "Line", LineCount, BusActivityKind.Control, ringCapacity: 1024)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnEdge;
            _bytes.OnCommand += OnCommandByte;
            _bytes.OnData += OnDataByte;
        }

        /// <inheritdoc/>
        public override string FilterHelp =>
            "kind:lines,bytes,fastload (lines = every line change, bytes = the command and data bytes the lines carried, fastload = a load that skipped the bus)  " +
            "line:atn,clk,data,srq,reset (limits only the line records). Example: line:atn";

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
        public override string DescribeRecord(in BusTraceRecord record)
        {
            if (record.Kind == BusActivityKind.Command)
            {
                string file = record.Member >= 0 && record.Member < _names.Count ? _names[record.Member] : "?";
                return "LOAD \"" + file + "\" from device " + record.Address.ToString(CultureInfo.InvariantCulture)
                    + " did NOT use the bus: the fast load put " + record.Value.ToString(CultureInfo.InvariantCulture)
                    + " bytes straight into memory (set the drive to bit-level to see the transfer on the bus)";
            }
            if (record.Kind == BusActivityKind.Data)
            {
                byte b = (byte)record.Value;
                IecByteDirection direction = (IecByteDirection)(record.Address - ByteAddressBase);
                return direction == IecByteDirection.Command
                    ? "under ATN: " + IecDecode.Describe(IECCommandInfo.Decode(b))
                    : "data: " + IecDecode.DescribeData(b, direction) + (record.Member == 1 ? ", last byte (EOI)" : string.Empty);
            }
            bool low = (record.Value & (1u << (int)record.Address)) != 0;
            return DescribePosition(record.Address) + (low ? " pulled low" : " released") + "; lines now " + LineNames(record.Value);
        }

        /// <summary>
        /// Records that a load moved a file without the bus. Called by <see cref="IECBus.NoteBusSkipped"/>.
        /// </summary>
        /// <param name="device">The device number, e.g. 8.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="bytes">The bytes put into memory.</param>
        internal void RecordBusSkipped(int device, string fileName, int bytes)
        {
            if (!IsTracing || (_kindMask & KindShortcut) == 0)
            {
                return;
            }
            _names.Add(fileName ?? string.Empty);
            Record((uint)device, (uint)bytes, BusActivityKind.Command, _names.Count - 1);
        }

        /// <inheritdoc/>
        protected override void Hook()
        {
            _bus.OnBusActivity += _handler;
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.OnBusActivity -= _handler;
        }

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

        /// <summary>One settled bus edge. Emulation thread: a record per line that changed.</summary>
        /// <param name="previous">State before.</param>
        /// <param name="current">State after.</param>
        private void OnEdge(IECLine previous, IECLine current)
        {
            int changed = (int)previous ^ (int)current;
            if (IsTracing && (_kindMask & KindBytes) != 0)
            {
                // A trace that starts (or a bytes filter set) mid-byte must not finish a byte from
                // bits it never saw: the sniffer starts clean, and finds the next byte from ATN or
                // the ready-for-data handshake.
                if (!_feeding)
                {
                    _bytes.Reset();
                    _feeding = true;
                }
                _bytes.OnBusEdge(previous, current);
            }
            else
            {
                _feeding = false;
            }
            bool record = IsTracing && (_kindMask & KindLines) != 0;
            for (int bit = 0; bit < LineCount; bit++)
            {
                if ((changed & (1 << bit)) == 0)
                {
                    continue;
                }
                if (record && (_lineMask & (1 << bit)) != 0)
                {
                    Record((uint)bit, (uint)current, BusActivityKind.Control, -1);
                }
                Show((ulong)bit, BusActivityKind.Control, (uint)current);
            }
        }

        // A command byte the sniffer completed: one record, put into words when read.
        private void OnCommandByte(IECCommandInfo command, byte rawByte)
        {
            Record(ByteAddressBase + (uint)IecByteDirection.Command, rawByte, BusActivityKind.Data, -1);
        }

        // A data byte the sniffer completed.
        private void OnDataByte(byte data, IecByteDirection direction, bool eoi)
        {
            // Member 1 marks the last byte (EOI), -1 any other.
            Record(ByteAddressBase + (uint)direction, data, BusActivityKind.Data, eoi ? 1 : -1);
        }

        // "ATN CLK", or "all released".
        private static string LineNames(uint lines)
        {
            if ((lines & 0x1F) == 0)
            {
                return "all released";
            }
            StringBuilder sb = new StringBuilder(24);
            string[] names = { "ATN", "CLK", "DATA", "SRQ", "RESET" };
            for (int bit = 0; bit < names.Length; bit++)
            {
                if ((lines & (1u << bit)) == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(names[bit]);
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
