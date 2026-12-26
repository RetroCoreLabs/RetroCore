//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Common;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The parts of the System/360 and System/370 emulator that can write lines to the emulator
    /// log. Each one is switched on and off by itself; all are off at start.
    /// </summary>
    [Flags]
    public enum S370LogCategory : uint
    {
        /// <summary>No part.</summary>
        None = 0,

        /// <summary>The machine: power-on, reset, the load key and its IPL, operator keys, why the machine stops running.</summary>
        Machine = 1u << 0,

        /// <summary>The CPU: interruptions taken (old and new PSW), program checks, wait state, stop and start.</summary>
        Cpu = 1u << 1,

        /// <summary>The channels: I/O instructions and their condition codes, every CCW, chaining, status, CSW stores, I/O interruptions.</summary>
        Channel = 1u << 2,

        /// <summary>Disk drives (2311 to 3390): commands, seek and search addresses, sense, unit checks.</summary>
        Dasd = 1u << 3,

        /// <summary>Tape drives: commands, tape marks, sense, unit checks.</summary>
        Tape = 1u << 4,

        /// <summary>Console printer-keyboards (3215, 3210, 1052): commands, REQUEST key, unit checks.</summary>
        Console = 1u << 5,

        /// <summary>Card readers, card punches and printers: commands, end of file, unit checks.</summary>
        UnitRecord = 1u << 6,

        /// <summary>3270 display stations and 3287 printers: commands, attention, unit checks.</summary>
        Display3270 = 1u << 7,

        /// <summary>Channel-to-channel adapters: commands, attention, unit checks.</summary>
        Ctc = 1u << 8,

        /// <summary>Every part.</summary>
        All = Machine | Cpu | Channel | Dasd | Tape | Console | UnitRecord | Display3270 | Ctc,
    }

    /// <summary>
    /// The System/360 and System/370 emulator's log switches. Lines go through the shared
    /// <see cref="Logger"/> (the same destinations, file and log window as every other machine),
    /// each starting with a <c>[S370 Part]</c> tag the log window shows as the category.
    /// </summary>
    /// <remarks>
    /// <para>Every call site tests <see cref="IsOn"/> before it builds its text, so a part that
    /// is off costs one field read and one AND: no string is made and nothing is allocated.</para>
    /// <para>The lines are written at <see cref="Logger.LogLevel.Information"/>, so switching a
    /// part on is enough to see it; the log level only hides them when it is set above
    /// Information. A part that is on writes nothing while the log goes nowhere (log.dest off and
    /// no log window open).</para>
    /// <para>The switches are process-wide (one set for every S/370 machine), as the shared
    /// logger's level and destinations are.</para>
    /// </remarks>
    public static class S370Log
    {
        /// <summary>The level every S/370 log line is written at.</summary>
        public const Logger.LogLevel Level = Logger.LogLevel.Information;

        /// <summary>The names <see cref="TryParse"/> reads, in the order <see cref="Format"/> writes them.</summary>
        private static readonly string[] s_names = { "machine", "cpu", "channel", "dasd", "tape", "console", "unitrecord", "3270", "ctc" };

        /// <summary>The tags put in front of the lines, in the same order as <see cref="s_names"/>.</summary>
        private static readonly string[] s_tags = { "[S370 Machine] ", "[S370 CPU] ", "[S370 Channel] ", "[S370 DASD] ", "[S370 Tape] ", "[S370 Console] ", "[S370 Unit record] ", "[S370 3270] ", "[S370 CTC] " };

        /// <summary>The parts that are on, as <see cref="S370LogCategory"/> bits.</summary>
        private static uint s_on;

        /// <summary>Gets the parts that are on.</summary>
        public static S370LogCategory Enabled => (S370LogCategory)s_on;

        /// <summary>Gets the list of part names <see cref="TryParse"/> reads, for help text.</summary>
        public static string NameList => "machine, cpu, channel, dasd, tape, console, unitrecord, 3270, ctc, all";

        /// <summary>
        /// Tell whether a part's lines would be written now: the part is on and the shared log
        /// has a destination at a level that lets <see cref="Level"/> through.
        /// </summary>
        /// <param name="category">One part.</param>
        /// <returns>True when a line for the part would be written.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsOn(S370LogCategory category) => (s_on & (uint)category) != 0 && Logger.IsLogEnabled(Level);

        /// <summary>Switch parts on or off, leaving the others as they are.</summary>
        /// <param name="categories">One part or several.</param>
        /// <param name="on">True to switch them on.</param>
        public static void Set(S370LogCategory categories, bool on)
        {
            if (on) s_on |= (uint)categories;
            else s_on &= ~(uint)categories;
        }

        /// <summary>Write one line for a part. Call only after <see cref="IsOn"/> said true.</summary>
        /// <param name="category">The one part the line is about.</param>
        /// <param name="text">The line, without the tag.</param>
        public static void Write(S370LogCategory category, string text)
        {
            Logger.Log(Tag(category) + text, Level);
        }

        /// <summary>
        /// Read a list of part names such as <c>channel,dasd</c> (commas, plus signs or spaces
        /// between them; any case). <c>all</c> is every part; <c>none</c> is no part.
        /// </summary>
        /// <param name="text">The names.</param>
        /// <param name="categories">The parts named.</param>
        /// <returns>False when a name is not known; <paramref name="categories"/> is then None.</returns>
        public static bool TryParse(string? text, out S370LogCategory categories)
        {
            categories = S370LogCategory.None;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] parts = text.Split(new[] { ',', '+', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            uint result = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                if (string.Equals(name, "all", StringComparison.OrdinalIgnoreCase))
                {
                    result |= (uint)S370LogCategory.All;
                    continue;
                }

                if (string.Equals(name, "none", StringComparison.OrdinalIgnoreCase)) continue;

                int found = -1;
                for (int n = 0; n < s_names.Length; n++)
                {
                    if (string.Equals(name, s_names[n], StringComparison.OrdinalIgnoreCase))
                    {
                        found = n;
                        break;
                    }
                }

                if (found < 0) return false;
                result |= 1u << found;
            }

            categories = (S370LogCategory)result;
            return true;
        }

        /// <summary>Write a set of parts as the names <see cref="TryParse"/> reads.</summary>
        /// <param name="categories">The parts.</param>
        /// <returns>For example <c>channel,dasd</c>, or <c>none</c>.</returns>
        public static string Format(S370LogCategory categories)
        {
            uint bits = (uint)categories;
            if (bits == 0) return "none";

            StringBuilder sb = new StringBuilder();
            for (int n = 0; n < s_names.Length; n++)
            {
                if ((bits & (1u << n)) == 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(s_names[n]);
            }

            return sb.ToString();
        }

        /// <summary>The tag for one part (the lowest bit set picks it).</summary>
        /// <param name="category">The part.</param>
        /// <returns>The tag with a trailing space.</returns>
        private static string Tag(S370LogCategory category)
        {
            uint bits = (uint)category;
            for (int n = 0; n < s_tags.Length; n++)
            {
                if ((bits & (1u << n)) != 0) return s_tags[n];
            }

            return "[S370] ";
        }
    }
}
