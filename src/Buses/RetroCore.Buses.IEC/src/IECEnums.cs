//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// The lines of the Commodore IEC serial bus. Each line is open-collector and
    /// wired-OR: a flag set in a device's contribution means that device is
    /// pulling the line to its active (low) state.
    /// </summary>
    /// <remarks>
    /// The standard bus has three driven lines (ATN, CLK, DATA) plus RESET; the
    /// C128/1571 fast-serial extension adds SRQ as a burst clock. "Asserted"
    /// throughout this package means the electrical line is pulled low (true),
    /// matching how a CIA reads it.
    /// </remarks>
    [Flags]
    public enum IECLine : byte
    {
        /// <summary>No line asserted.</summary>
        [Description("idle")]
        None = 0,

        /// <summary>Attention — the controller pulls this to begin a command sequence.</summary>
        [Description("ATN (attention — command sequence)")]
        Atn = 1 << 0,

        /// <summary>Clock — the talker's handshake line.</summary>
        [Description("CLK (talker clock)")]
        Clk = 1 << 1,

        /// <summary>Data — the listener's handshake line; also carries EOI signalling.</summary>
        [Description("DATA (listener data / EOI)")]
        Data = 1 << 2,

        /// <summary>Fast-serial clock (C128 burst mode); idle on the standard bus.</summary>
        [Description("SRQ (fast-serial burst clock)")]
        Srq = 1 << 3,

        /// <summary>Bus reset.</summary>
        [Description("RESET")]
        Reset = 1 << 4
    }

    /// <summary>
    /// The command classes carried in a byte sent while ATN is asserted.
    /// </summary>
    public enum IECCommand
    {
        /// <summary>LISTEN &lt;device&gt; ($20-$3E) — address a device to receive.</summary>
        [Description("LISTEN device")]
        Listen,

        /// <summary>UNLISTEN ($3F) — release all listeners.</summary>
        [Description("UNLISTEN")]
        Unlisten,

        /// <summary>TALK &lt;device&gt; ($40-$5E) — address a device to send.</summary>
        [Description("TALK device")]
        Talk,

        /// <summary>UNTALK ($5F) — release the talker.</summary>
        [Description("UNTALK")]
        Untalk,

        /// <summary>Secondary address / re-open a channel ($60-$6F).</summary>
        [Description("SECONDARY (re-open channel)")]
        Secondary,

        /// <summary>CLOSE &lt;channel&gt; ($E0-$EF).</summary>
        [Description("CLOSE channel")]
        Close,

        /// <summary>OPEN &lt;channel&gt; ($F0-$FF).</summary>
        [Description("OPEN channel")]
        Open,

        /// <summary>Not a recognised command byte.</summary>
        [Description("?? unrecognised command byte")]
        Unknown
    }

    /// <summary>
    /// A decoded ATN command byte: its class and the device or channel number it
    /// carries.
    /// </summary>
    public readonly struct IECCommandInfo
    {
        /// <summary>The command class.</summary>
        public readonly IECCommand Command;

        /// <summary>The device number (LISTEN/TALK) or secondary channel (OPEN/CLOSE/Secondary).</summary>
        public readonly int Address;

        /// <summary>The raw command byte.</summary>
        public readonly byte Raw;

        /// <summary>Construct a decoded command.</summary>
        /// <param name="command">Command class.</param>
        /// <param name="address">Device or channel number.</param>
        /// <param name="raw">Raw byte.</param>
        public IECCommandInfo(IECCommand command, int address, byte raw)
        {
            Command = command;
            Address = address;
            Raw = raw;
        }

        /// <summary>
        /// Decode a byte received while ATN is asserted into its command class and
        /// address per the CBM serial protocol.
        /// </summary>
        /// <param name="value">The ATN command byte.</param>
        /// <returns>The decoded command.</returns>
        public static IECCommandInfo Decode(byte value)
        {
            // $3F UNLISTEN and $5F UNTALK are exact bytes; everything else is a
            // high-nibble command with the low nibble (or low 5 bits) as address.
            if (value == 0x3F)
            {
                return new IECCommandInfo(IECCommand.Unlisten, 0, value);
            }
            if (value == 0x5F)
            {
                return new IECCommandInfo(IECCommand.Untalk, 0, value);
            }

            switch (value & 0xF0)
            {
                case 0x20:
                case 0x30:
                    return new IECCommandInfo(IECCommand.Listen, value & 0x1F, value);
                case 0x40:
                case 0x50:
                    return new IECCommandInfo(IECCommand.Talk, value & 0x1F, value);
                case 0x60:
                    return new IECCommandInfo(IECCommand.Secondary, value & 0x0F, value);
                case 0xE0:
                    return new IECCommandInfo(IECCommand.Close, value & 0x0F, value);
                case 0xF0:
                    return new IECCommandInfo(IECCommand.Open, value & 0x0F, value);
                default:
                    return new IECCommandInfo(IECCommand.Unknown, 0, value);
            }
        }
    }
}
