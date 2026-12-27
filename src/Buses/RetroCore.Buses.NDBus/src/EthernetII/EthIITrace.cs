//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Buses.NDBus.EthernetII
{
    /// <summary>
    /// Differential trace writer for the Ethernet II card (NDBusEthernetII).
    /// Writes the line format defined by the nd100x port
    /// (nd100x docs/ethernet-port/TRACE-FORMAT.md) so the C# card and the nd100x C
    /// card can be compared line by line. Off unless a trace is attached to the
    /// card (NDBusEthernetII.Trace); every call site tests for null first, so a card
    /// without a trace pays one null check per event.
    /// </summary>
    public sealed class EthIITrace : IDisposable
    {
        private readonly TextWriter _writer;
        private long _seqNd;
        private long _seqM68k;
        private long _seqNet;

        /// <summary>
        /// When false, the per-byte 68000 bus lines (R8/W8) are not written - for long runs
        /// (a whole TPE program) where they would be gigabytes. Default true.
        /// </summary>
        public bool BusBytes { get; set; } = true;

        /// <summary>Current ND-100 tick, supplied by the card.</summary>
        public Func<long> Tick { get; set; } = () => 0;

        public EthIITrace(string path)
        {
            _writer = new StreamWriter(path, false, new System.Text.ASCIIEncoding()) { NewLine = "\n" };
        }

        public EthIITrace(TextWriter writer)
        {
            _writer = writer;
        }

        private void Line(string stream, ref long seq, string evt, string fields)
        {
            _writer.Write(stream);
            _writer.Write(' ');
            _writer.Write(seq++);
            _writer.Write(' ');
            _writer.Write(Tick());
            _writer.Write(' ');
            _writer.Write(evt);
            if (fields.Length > 0)
            {
                _writer.Write(' ');
                _writer.Write(fields);
            }
            _writer.Write('\n');
        }

        public void Nd(string evt, string fields) => Line("ND", ref _seqNd, evt, fields);
        public void M68k(string evt, string fields)
        {
            if (!BusBytes && (evt == "R8" || evt == "W8"))
                return;
            Line("M68K", ref _seqM68k, evt, fields);
        }
        public void Net(string evt, string fields) => Line("NET", ref _seqNet, evt, fields);

        public void Flush() => _writer.Flush();

        public void Dispose()
        {
            _writer.Flush();
            _writer.Dispose();
        }
    }
}
