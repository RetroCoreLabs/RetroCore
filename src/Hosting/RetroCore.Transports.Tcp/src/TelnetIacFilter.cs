//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Stateful RFC 854 telnet IAC (Interpret-As-Command) filter. Strips
    /// command escape sequences from an inbound byte stream so the
    /// emulated machine sees only payload bytes.
    /// </summary>
    /// <remarks>
    /// <para>State is preserved between <see cref="Filter"/> calls so IAC
    /// sequences split across socket reads parse correctly. Recognises:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description><c>IAC IAC</c> (<c>0xFF 0xFF</c>) — emits a single <c>0xFF</c>.</description>
    ///   </item>
    ///   <item>
    ///     <description><c>IAC WILL/WONT/DO/DONT OPT</c> — 3-byte negotiation, consumed.</description>
    ///   </item>
    ///   <item>
    ///     <description><c>IAC SB ... IAC SE</c> — sub-negotiation, consumed.</description>
    ///   </item>
    ///   <item>
    ///     <description><c>IAC CMD</c> for NOP/DM/BRK/IP/AO/AYT/EC/EL/GA — consumed.</description>
    ///   </item>
    ///   <item>
    ///     <description>All other bytes — passed through verbatim.</description>
    ///   </item>
    /// </list>
    /// <para>The class is not thread-safe; each transport owns one instance.</para>
    /// </remarks>
    public sealed class TelnetIacFilter
    {
        private const byte IAC = 0xFF;
        private const byte SB = 0xFA;
        private const byte SE = 0xF0;
        private const byte WILL = 0xFB;
        private const byte WONT = 0xFC;
        private const byte DO = 0xFD;
        private const byte DONT = 0xFE;

        private enum FilterState
        {
            Pass,
            AfterIac,
            AfterNegotiation,
            InSubneg,
            InSubnegIac,
        }

        private FilterState _state;

        /// <summary>Creates a fresh filter in the pass-through state.</summary>
        public TelnetIacFilter()
        {
            _state = FilterState.Pass;
        }

        /// <summary>
        /// Resets the parser state. Call after a socket reconnect so a
        /// half-consumed IAC sequence from the previous session doesn't
        /// leak into the new one.
        /// </summary>
        public void Reset()
        {
            _state = FilterState.Pass;
        }

        /// <summary>
        /// Copies non-IAC bytes from <paramref name="source"/> into
        /// <paramref name="destination"/>, dropping recognised IAC
        /// sequences. Returns the number of bytes written.
        /// </summary>
        /// <param name="source">Inbound bytes from the socket.</param>
        /// <param name="destination">Buffer to receive the filtered payload. Must be at least <c>source.Length</c> bytes.</param>
        /// <returns>Count of bytes written to <paramref name="destination"/>. Always at most <c>source.Length</c>.</returns>
        public int Filter(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            if (destination.Length < source.Length)
            {
                throw new ArgumentException("Destination buffer must be at least source length.", nameof(destination));
            }

            int produced = 0;
            for (int i = 0; i < source.Length; i++)
            {
                byte b = source[i];
                switch (_state)
                {
                    case FilterState.Pass:
                        if (b == IAC)
                        {
                            _state = FilterState.AfterIac;
                        }
                        else
                        {
                            destination[produced++] = b;
                        }
                        break;

                    case FilterState.AfterIac:
                        if (b == IAC)
                        {
                            destination[produced++] = IAC;
                            _state = FilterState.Pass;
                        }
                        else if (b == WILL || b == WONT || b == DO || b == DONT)
                        {
                            _state = FilterState.AfterNegotiation;
                        }
                        else if (b == SB)
                        {
                            _state = FilterState.InSubneg;
                        }
                        else
                        {
                            _state = FilterState.Pass;
                        }
                        break;

                    case FilterState.AfterNegotiation:
                        _state = FilterState.Pass;
                        break;

                    case FilterState.InSubneg:
                        if (b == IAC)
                        {
                            _state = FilterState.InSubnegIac;
                        }
                        break;

                    case FilterState.InSubnegIac:
                        if (b == SE)
                        {
                            _state = FilterState.Pass;
                        }
                        else if (b == IAC)
                        {
                            _state = FilterState.InSubneg;
                        }
                        else
                        {
                            _state = FilterState.InSubneg;
                        }
                        break;
                }
            }

            return produced;
        }
    }
}
