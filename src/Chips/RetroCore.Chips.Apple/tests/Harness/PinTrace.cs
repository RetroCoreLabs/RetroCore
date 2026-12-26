//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// Identifies which transceiver OUTPUT pin a recorded <see cref="PinEvent"/> belongs to.
    /// </summary>
    public enum TransceiverPin
    {
        /// <summary>CB1 shift clock (RB2).</summary>
        Cb1,

        /// <summary>CB2 shift data out (RB3).</summary>
        Cb2Out,

        /// <summary>IRQ (RB4 → VIA1 PB3).</summary>
        Irq,

        /// <summary>ADB data line drive (RA2).</summary>
        AdbOut,
    }

    /// <summary>
    /// One recorded transceiver output-pin level change.
    /// </summary>
    public readonly struct PinEvent
    {
        /// <summary>The harness tick at which the change was observed.</summary>
        public readonly long Tick;

        /// <summary>The pin that changed.</summary>
        public readonly TransceiverPin Pin;

        /// <summary>The new level (<see langword="true"/> = high).</summary>
        public readonly bool Level;

        /// <summary>
        /// Create a recorded pin event.
        /// </summary>
        /// <param name="tick">The harness tick.</param>
        /// <param name="pin">The pin that changed.</param>
        /// <param name="level">The new level.</param>
        public PinEvent(long tick, TransceiverPin pin, bool level)
        {
            Tick = tick;
            Pin = pin;
            Level = level;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return "t" + Tick.ToString() + " " + Pin.ToString() + "=" + (Level ? "1" : "0");
        }
    }

    /// <summary>
    /// An ordered recording of a transceiver's output-pin level changes, with comparison
    /// and shift-decode helpers used to cross-validate two transceiver implementations
    /// (e.g. an HLE against the LLE PIC1654S core running the real firmware).
    /// </summary>
    /// <remarks>
    /// The harness records ONLY changes (not every tick), so the trace is a compact
    /// edge list. <see cref="FirstLogicalDivergence"/> compares the ordered (pin, level)
    /// sequence while ignoring exact ticks — the right notion of equality when two
    /// implementations differ in timing but must produce the same logical waveform.
    /// </remarks>
    public sealed class PinTrace
    {
        private readonly List<PinEvent> _events = new List<PinEvent>();

        /// <summary>The recorded events, in order.</summary>
        public IReadOnlyList<PinEvent> Events => _events;

        /// <summary>The number of recorded events.</summary>
        public int Count => _events.Count;

        /// <summary>
        /// Append an output-pin level change.
        /// </summary>
        /// <param name="tick">The harness tick at which it was observed.</param>
        /// <param name="pin">The pin that changed.</param>
        /// <param name="level">The new level.</param>
        public void Record(long tick, TransceiverPin pin, bool level)
        {
            _events.Add(new PinEvent(tick, pin, level));
        }

        /// <summary>
        /// Compare two traces by their LOGICAL (pin, level) event SEQUENCE, ignoring
        /// exact ticks. Returns the index of the first divergence, or <c>-1</c> if the
        /// two traces are logically identical. A length mismatch (one trace a prefix of
        /// the other) reports the index just past the shorter trace.
        /// </summary>
        /// <param name="expected">The reference trace (e.g. from the real firmware).</param>
        /// <param name="actual">The trace under test (e.g. from an HLE).</param>
        /// <returns>The index of the first differing event, or <c>-1</c> if identical.</returns>
        public static int FirstLogicalDivergence(PinTrace expected, PinTrace actual)
        {
            int ec = expected._events.Count;
            int ac = actual._events.Count;
            int n = ec < ac ? ec : ac;
            for (int i = 0; i < n; i++)
            {
                PinEvent e = expected._events[i];
                PinEvent a = actual._events[i];
                if (e.Pin != a.Pin || e.Level != a.Level)
                {
                    return i;
                }
            }
            if (ec != ac)
            {
                return n;
            }
            return -1;
        }

        /// <summary>
        /// Decode the bytes the modem shifted OUT to the host. The 342S0440-B convention
        /// (firmware <c>function_009</c>): set CB2 to the data bit, then RAISE CB1 — so
        /// each CB1 RISING edge samples the current CB2-out level as one bit, MSB-first,
        /// 8 bits per byte. Trailing bits that do not complete a byte are discarded.
        /// </summary>
        /// <returns>The decoded bytes, in shift order.</returns>
        public byte[] DecodeShiftedOutBytes()
        {
            List<byte> bytes = new List<byte>();
            bool cb1 = false;
            bool cb2 = false;
            int bitCount = 0;
            int current = 0;
            for (int i = 0; i < _events.Count; i++)
            {
                PinEvent ev = _events[i];
                if (ev.Pin == TransceiverPin.Cb2Out)
                {
                    cb2 = ev.Level;
                    continue;
                }
                if (ev.Pin != TransceiverPin.Cb1)
                {
                    continue;
                }
                bool prev = cb1;
                cb1 = ev.Level;
                if (!prev && cb1) // rising edge of CB1 = the VIA's shift sample point
                {
                    current = (current << 1) | (cb2 ? 1 : 0);
                    bitCount++;
                    if (bitCount == 8)
                    {
                        bytes.Add((byte)(current & 0xFF));
                        current = 0;
                        bitCount = 0;
                    }
                }
            }
            return bytes.ToArray();
        }

        /// <summary>
        /// Count CB1 rising edges in the trace (one per shifted bit).
        /// </summary>
        /// <returns>The number of CB1 low→high transitions.</returns>
        public int CountClockRisingEdges()
        {
            bool cb1 = false;
            int edges = 0;
            for (int i = 0; i < _events.Count; i++)
            {
                PinEvent ev = _events[i];
                if (ev.Pin != TransceiverPin.Cb1)
                {
                    continue;
                }
                bool prev = cb1;
                cb1 = ev.Level;
                if (!prev && cb1)
                {
                    edges++;
                }
            }
            return edges;
        }

        /// <summary>
        /// A compact one-line dump of the trace, for assertion failure messages.
        /// </summary>
        /// <returns>The space-separated event list.</returns>
        public string Dump()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _events.Count; i++)
            {
                if (i != 0)
                {
                    sb.Append(' ');
                }
                sb.Append(_events[i].ToString());
            }
            return sb.ToString();
        }
    }
}
