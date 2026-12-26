//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Tcu2703
{
    /// <summary>The terminal control of a group of 2703 lines (GA27-2703-2 pages 35-36, "Terminal Controls").</summary>
    public enum Tcu2703LineKind
    {
        /// <summary>Telegraph Terminal Control Type II with the Telegraph Attachment: Teletype Model 33/35 on TWX, 110 bits a second (page 44).</summary>
        Teletype,

        /// <summary>IBM Terminal Control Type I: IBM 2741 in correspondence code, 134.5 bits a second (page 39).</summary>
        Ibm2741Correspondence,

        /// <summary>IBM Terminal Control Type I: IBM 2741 in PTTC/EBCD code, 134.5 bits a second (page 39).</summary>
        Ibm2741Ebcd,

        /// <summary>Synchronous Terminal Control for EBCDIC, binary synchronous (pages 47-64): CRC-16 block check, transparency; no Autocall, no Station-Selection, no Synchronous Clock feature. 2400 bits a second by default.</summary>
        BinarySynchronous,
    }

    /// <summary>
    /// One 2703 line set as the device list gives it: its terminal control, the number of lines (one
    /// subchannel each, addresses one after another), the line speed, the modem, and the telnet ports
    /// of the terminals at the far ends.
    /// </summary>
    /// <remarks>
    /// <para>A 2703 line set has eight start-stop lines or four synchronous ones (GA27-2703-2 page 9:
    /// "Each line set consists of eight line adapters (four, for synchronous)"); the device list may
    /// give fewer, as "Addresses are assigned to all eight lines even if lines are not attached"
    /// (page 13). Every line of a set has the same terminal control (page 9).</para>
    /// <para>The defaults are chosen values: a switched line (dial-up, so Enable waits for a caller),
    /// the 2741 Break feature on the 2741 lines (TSO's 2741 support uses the attention key).</para>
    /// </remarks>
    public sealed class Tcu2703Group
    {
        /// <summary>Gets the terminal control.</summary>
        public Tcu2703LineKind Kind { get; init; }

        /// <summary>Gets the number of lines, 1 to 8 (1 to 4 for binary synchronous).</summary>
        public int Lines { get; init; } = 1;

        /// <summary>Gets the line speed in thousandths of a bit a second; 0 takes the terminal control's own (110 or 134.5 bits a second).</summary>
        public long MilliBitsPerSecond { get; init; }

        /// <summary>Gets a value indicating whether the lines are switched (dial-up) rather than leased.</summary>
        public bool Switched { get; init; } = true;

        /// <summary>Gets a value indicating whether the IBM Terminal Control Type I has the 2741 Break feature (page 35, page 46).</summary>
        public bool Break2741 { get; init; } = true;

        /// <summary>Gets the telnet port of the first line's terminal; line n listens on this plus n. -1 for no terminals; 0 takes free ports.</summary>
        public int FirstPort { get; init; } = -1;

        /// <summary>Gets the address the telnet ports listen on.</summary>
        public string ListenAddress { get; init; } = "127.0.0.1";

        /// <summary>Gets the line speed in force, in thousandths of a bit a second.</summary>
        public long Speed => MilliBitsPerSecond > 0 ? MilliBitsPerSecond : Kind switch
        {
            Tcu2703LineKind.Teletype => 110_000,
            Tcu2703LineKind.BinarySynchronous => 2_400_000,
            _ => 134_500,
        };

        /// <summary>Check the values.</summary>
        /// <exception cref="ArgumentException">A value out of range.</exception>
        public void Validate()
        {
            int most = Kind == Tcu2703LineKind.BinarySynchronous ? 4 : 8;
            if (Lines < 1 || Lines > most) throw new ArgumentException("a 2703 line set has 1 to " + most + " lines (GA27-2703-2 page 9).");
            if (FirstPort > 0 && FirstPort + Lines - 1 > 65535) throw new ArgumentException("the telnet ports of the lines go past 65535.");
            if (FirstPort < -1) throw new ArgumentException("the first telnet port must be -1 (none), 0 (free ports) or a port.");
        }
    }
}
