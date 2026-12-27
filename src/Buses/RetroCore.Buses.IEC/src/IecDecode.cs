//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Text;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// Human-readable decode of the IEC bus enums (<see cref="IECLine"/>, <see cref="IECCommand"/>,
    /// <see cref="IecByteDirection"/>) and of a decoded command / traffic byte, driven by the
    /// <see cref="DescriptionAttribute"/> metadata declared on those enums.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the IEC analogue of the chip register-map decoration: the human-readable text lives
    /// ONCE, as metadata on the enum, and every consumer (the CLI bus trace, the Avalonia bus-debug
    /// UI, the C128 burst diagnostics) reads it through here instead of hand-rolling string literals.
    /// Pair it with <see cref="IecBusSniffer"/> (which already yields <see cref="IECCommandInfo"/> +
    /// <see cref="IecByteDirection"/>) to print a fully decoded protocol trace.
    /// </para>
    /// <para>
    /// The descriptions are reflected ONCE at type initialisation and cached in arrays indexed by the
    /// enum value — this is a decode/debug surface, never the bus hot loop, so the one-time reflection
    /// cost is irrelevant and the per-call lookup is an array index (the <see cref="IECLine"/> and
    /// <see cref="IECCommandInfo"/> overloads allocate a string for the composite result, which is the
    /// consumer's choice, as the bus-debug performance contract allows).
    /// </para>
    /// </remarks>
    public static class IecDecode
    {
        // Descriptions reflected ONCE at type init and cached, indexed by the enum's integer value
        // (both enums are contiguous from 0). The bus hot path never calls this.
        private static readonly string[] CommandText = BuildDescriptions(typeof(IECCommand));
        private static readonly string[] DirectionText = BuildDescriptions(typeof(IecByteDirection));

        // The individually-assertable bus lines (composite/None excluded), paired with their text.
        private static readonly IECLine[] LineFlags = { IECLine.Atn, IECLine.Clk, IECLine.Data, IECLine.Srq, IECLine.Reset };
        private static readonly string[] LineText = BuildLineDescriptions();

        /// <summary>Human-readable name of a command class (e.g. "LISTEN device").</summary>
        /// <param name="command">The command class.</param>
        /// <returns>The declared description, or the enum name as a fallback.</returns>
        public static string Describe(IECCommand command)
        {
            int i = (int)command;
            return (i >= 0 && i < CommandText.Length) ? CommandText[i] : command.ToString();
        }

        /// <summary>Human-readable name of a transfer direction (e.g. "device -&gt; controller").</summary>
        /// <param name="direction">The transfer direction.</param>
        /// <returns>The declared description, or the enum name as a fallback.</returns>
        public static string Describe(IecByteDirection direction)
        {
            int i = (int)direction;
            return (i >= 0 && i < DirectionText.Length) ? DirectionText[i] : direction.ToString();
        }

        /// <summary>
        /// Decode the asserted (pulled-low) lines into e.g. "ATN|DATA"; "idle" when none asserted.
        /// </summary>
        /// <param name="lines">The wired-OR bus state.</param>
        /// <returns>A "|"-joined description of every asserted line.</returns>
        public static string Describe(IECLine lines)
        {
            if (lines == IECLine.None)
            {
                return "idle";
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < LineFlags.Length; i++)
            {
                if ((lines & LineFlags[i]) != 0)
                {
                    if (sb.Length > 0) { sb.Append('|'); }
                    sb.Append(LineText[i]);
                }
            }
            return sb.Length > 0 ? sb.ToString() : lines.ToString();
        }

        /// <summary>
        /// Decode a command byte: e.g. "LISTEN device 8 ($28)", "OPEN channel 1 ($F1)", "UNTALK ($5F)".
        /// </summary>
        /// <param name="info">The decoded command (from <see cref="IECCommandInfo.Decode"/> / the sniffer).</param>
        /// <returns>A descriptive string including the device/channel address and raw byte.</returns>
        public static string Describe(IECCommandInfo info)
        {
            string head = Describe(info.Command);
            switch (info.Command)
            {
                // These carry an address: LISTEN/TALK a device number; SECONDARY/OPEN/CLOSE a channel.
                case IECCommand.Listen:
                case IECCommand.Talk:
                case IECCommand.Secondary:
                case IECCommand.Open:
                case IECCommand.Close:
                    return $"{head} {info.Address} (${info.Raw:X2})";
                // UNLISTEN/UNTALK/Unknown carry no address.
                default:
                    return $"{head} (${info.Raw:X2})";
            }
        }

        /// <summary>
        /// Decode a traffic (data) byte: hex + its PETSCII character
        /// + the inferred direction — e.g. "$54 'T' controller -&gt; device".
        /// </summary>
        /// <param name="value">The data byte.</param>
        /// <param name="direction">The inferred transfer direction.</param>
        /// <returns>A descriptive string for the byte.</returns>
        public static string DescribeData(byte value, IecByteDirection direction)
        {
            return $"${value:X2} '{Character(value)}' {Describe(direction)}";
        }

        /// <summary>
        /// The character a byte is in PETSCII, the way the machines print it after power-on: capital
        /// letters and signs. Everything else is a full stop.
        /// </summary>
        /// <param name="value">The byte.</param>
        /// <returns>The character.</returns>
        public static char Character(byte value)
        {
            // $5C, $5E and $5F are where PETSCII differs from ASCII among the signs.
            switch (value)
            {
                case 0x5C: return '\u00A3';   // pound sign
                case 0x5E: return '\u2191';   // arrow up
                case 0x5F: return '\u2190';   // arrow left
                case 0xA0: return ' ';        // shifted space
                default: return value >= 0x20 && value <= 0x5D ? (char)value : '.';
            }
        }

        /// <summary>The text of some bytes in PETSCII, without a carriage return at the end.</summary>
        /// <param name="bytes">The bytes.</param>
        /// <returns>The text.</returns>
        public static string Text(IReadOnlyList<byte> bytes)
        {
            int count = bytes.Count;
            if (count > 0 && bytes[count - 1] == 0x0D)
            {
                count--;
            }
            StringBuilder text = new StringBuilder(count);
            for (int i = 0; i < count; i++)
            {
                text.Append(Character(bytes[i]));
            }
            return text.ToString();
        }

        // Build a description array indexed by the enum's integer value (enum assumed contiguous from 0).
        private static string[] BuildDescriptions(Type enumType)
        {
            Array values = Enum.GetValues(enumType);
            string[] result = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                object v = values.GetValue(i)!;
                int index = (int)Convert.ToInt64(v);
                string name = v.ToString()!;
                result[index] = DescriptionOf(enumType, name) ?? name;
            }
            return result;
        }

        private static string[] BuildLineDescriptions()
        {
            string[] result = new string[LineFlags.Length];
            for (int i = 0; i < LineFlags.Length; i++)
            {
                string name = LineFlags[i].ToString();
                result[i] = DescriptionOf(typeof(IECLine), name) ?? name;
            }
            return result;
        }

        private static string? DescriptionOf(Type enumType, string name)
        {
            FieldInfo? field = enumType.GetField(name);
            DescriptionAttribute? attr = field?.GetCustomAttribute<DescriptionAttribute>();
            return attr?.Description;
        }
    }
}
