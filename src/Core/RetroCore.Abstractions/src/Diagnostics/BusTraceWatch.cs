//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// Told that the event a <see cref="BusTraceWatch"/> looks for has come, on the machine's thread.
    /// </summary>
    /// <param name="watch">The watch.</param>
    /// <param name="record">The record that is the event.</param>
    public delegate void BusTraceWatchHit(BusTraceWatch watch, in BusTraceRecord record);

    /// <summary>
    /// Looks at every record a bus's trace makes and tells when one is the event asked for:
    /// <c>error device:8</c>, <c>transfer-end</c>, <c>text:"READ ERROR"</c>. The commands that wait for
    /// an event and those that stop the machine at one are built on it.
    /// </summary>
    /// <remarks>
    /// <para>It sees what the trace records, so the trace must be on and its filter must let the event
    /// through. It costs nothing when there is no watch.</para>
    /// <para>A bus that knows its own events (<see cref="IBusEventSource"/>) decides; on any other bus
    /// the one word is <c>text:</c>, which looks in the record's words.</para>
    /// <para>Create, start and stop it on the machine thread or under the emulation engine's lock.</para>
    /// </remarks>
    public sealed class BusTraceWatch
    {
        private readonly IBusTraceSource _trace;
        private readonly List<BusTraceFilterTerm> _terms;
        private readonly BusTraceWatchHit _hit;
        private readonly BusTraceRecorded _handler;
        private bool _started;

        private BusTraceWatch(IBusTraceSource trace, string text, List<BusTraceFilterTerm> terms, BusTraceWatchHit hit)
        {
            _trace = trace;
            _terms = terms;
            _hit = hit;
            _handler = OnRecorded;
            Text = text;
        }

        /// <summary>Gets the event as it was asked for.</summary>
        public string Text { get; }

        /// <summary>Gets the trace it looks at.</summary>
        public IBusTraceSource Trace => _trace;

        /// <summary>Gives one line naming the event words a bus knows.</summary>
        /// <param name="trace">The bus's trace.</param>
        /// <returns>The line.</returns>
        public static string HelpFor(IBusTraceSource trace)
        {
            return trace is IBusEventSource source
                ? source.EventHelp
                : "text:\"words to look for in a record, as bus.dump prints it\"";
        }

        /// <summary>Reads an event and makes a watch for it, not started yet.</summary>
        /// <param name="trace">The bus's trace.</param>
        /// <param name="text">The event.</param>
        /// <param name="hit">Whom to tell.</param>
        /// <param name="watch">The watch, or null when the text was refused.</param>
        /// <param name="error">Why it was refused, in plain words; empty when taken.</param>
        /// <returns>True when the text was taken.</returns>
        public static bool TryCreate(IBusTraceSource trace, string? text, BusTraceWatchHit hit, out BusTraceWatch? watch, out string error)
        {
            if (trace == null) throw new ArgumentNullException(nameof(trace));
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            watch = null;
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            if (!BusTraceFilterText.TryParseEvent(text, terms, out error))
            {
                return false;
            }
            for (int i = 0; i < terms.Count; i++)
            {
                if (trace is IBusEventSource source)
                {
                    if (!source.CheckEventTerm(terms[i], out error))
                    {
                        return false;
                    }
                }
                else if (terms[i].Key != "text" || terms[i].Values.Length == 0)
                {
                    error = "This bus knows only text:, not '" + terms[i].Key + "'.";
                    return false;
                }
            }
            watch = new BusTraceWatch(trace, text!.Trim(), terms, hit);
            return true;
        }

        /// <summary>
        /// Puts the event that was found into words. Only inside the call that tells of it: the bus
        /// then still knows what ended with that record.
        /// </summary>
        /// <param name="record">The record.</param>
        /// <returns>The words.</returns>
        public string Describe(in BusTraceRecord record)
        {
            return _trace is IBusEventSource source ? source.DescribeEvent(in record) : _trace.DescribeRecord(in record);
        }

        /// <summary>Starts looking.</summary>
        public void Start()
        {
            if (_started)
            {
                return;
            }
            _started = true;
            _trace.Recorder.Recorded += _handler;
            BusTraceRecorder? lines = _trace.LineRecorder;
            if (lines != null)
            {
                lines.Recorded += _handler;
            }
        }

        /// <summary>Stops looking.</summary>
        public void Stop()
        {
            if (!_started)
            {
                return;
            }
            _started = false;
            _trace.Recorder.Recorded -= _handler;
            BusTraceRecorder? lines = _trace.LineRecorder;
            if (lines != null)
            {
                lines.Recorded -= _handler;
            }
        }

        private void OnRecorded(in BusTraceRecord record)
        {
            // A watch stopped by the one before it in the same round is still called once more.
            if (_started && !record.IsMarker && Matches(in record))
            {
                _hit(this, in record);
            }
        }

        private bool Matches(in BusTraceRecord record)
        {
            if (_trace is IBusEventSource source)
            {
                return source.EventMatches(_terms, in record);
            }
            string words = _trace.DescribeRecord(in record);
            for (int i = 0; i < _terms.Count; i++)
            {
                bool found = false;
                string[] values = _terms[i].Values;
                for (int v = 0; v < values.Length && !found; v++)
                {
                    found = words.Contains(values[v], StringComparison.OrdinalIgnoreCase);
                }
                if (!found)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
