//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// One value a choice of a <see cref="MachineOptionKind.Choice"/> option needs, such as the TCP
    /// port of a telnet server: a configuration window shows one field for it.
    /// </summary>
    /// <remarks>
    /// <para>Declared in <see cref="MachineOptionAttribute.ValueParameters"/> as
    /// <c>name:Label:int:MIN:MAX</c> (a whole number from MIN to MAX), <c>name:Label:text</c>
    /// (text that must not be empty), <c>name:Label:listen</c> (where a server listens: <c>all</c>,
    /// <c>local</c>, a network card's name or an IPv4 address) or <c>name:Label:address:PREFIX</c> (a network card's
    /// station address, six bytes in hex joined by <c>:</c>, whose maker's prefix PREFIX is
    /// written as hex digits with no separators, such as <c>00001B</c>), several for one choice
    /// separated by <c>;</c>. The label is what the field is called on screen, in plain words.</para>
    /// <para>A number and a text can have a default after them (<c>name:Label:int:1:65535:3094</c>,
    /// <c>name:Label:text:239.3.9.4</c>): the field starts with it, and a setting's text may leave
    /// the value out (<see cref="Default"/>).</para>
    /// <para>A station address is only allowed as the first parameter of a choice, as it holds
    /// <c>:</c> itself (<see cref="MachineOptionChoiceText"/> gives the first parameter the rest of
    /// the text).</para>
    /// <para>The option's text form is the choice and its parameters joined by <c>:</c>
    /// (<see cref="MachineOptionChoiceText"/>).</para>
    /// </remarks>
    public sealed class MachineOptionParameter
    {
        // The bytes of a network station address.
        private const int StationAddressBytes = 6;

        /// <summary>
        /// Initializes a new <see cref="MachineOptionParameter"/>.
        /// </summary>
        /// <param name="name">The parameter's name, such as <c>port</c>.</param>
        /// <param name="label">What the field is called on screen, such as <c>Port number</c>.</param>
        /// <param name="isNumber">True for a whole number checked against <paramref name="min"/> and <paramref name="max"/>; false for text.</param>
        /// <param name="min">The smallest number allowed (numbers only).</param>
        /// <param name="max">The largest number allowed (numbers only).</param>
        public MachineOptionParameter(string name, string label, bool isNumber, long min, long max)
        {
            Name = name;
            Label = label;
            IsNumber = isNumber;
            Min = min;
            Max = max;
            AddressPrefix = Array.Empty<byte>();
        }

        /// <summary>
        /// Initializes a station address parameter: six bytes in hex, joined by <c>:</c>.
        /// </summary>
        /// <param name="name">The parameter's name, such as <c>address</c>.</param>
        /// <param name="label">What the field is called on screen, such as <c>Station address</c>.</param>
        /// <param name="addressPrefix">The maker's prefix that <see cref="NewStationAddress"/> keeps: one to five bytes.</param>
        /// <exception cref="ArgumentException"><paramref name="addressPrefix"/> is empty or longer than five bytes.</exception>
        public MachineOptionParameter(string name, string label, byte[] addressPrefix)
        {
            if (addressPrefix == null || addressPrefix.Length == 0 || addressPrefix.Length >= StationAddressBytes)
            {
                throw new ArgumentException("A station address prefix is one to five bytes.", nameof(addressPrefix));
            }
            Name = name;
            Label = label;
            IsNumber = false;
            AddressPrefix = (byte[])addressPrefix.Clone();
        }

        /// <summary>Gets the parameter's name, such as <c>port</c>.</summary>
        public string Name { get; }

        /// <summary>Gets what the field is called on screen, such as <c>Port number</c>.</summary>
        public string Label { get; }

        /// <summary>Gets whether the parameter is a whole number (true) or text (false).</summary>
        public bool IsNumber { get; }

        /// <summary>Gets the smallest number allowed, for a number.</summary>
        public long Min { get; }

        /// <summary>Gets the largest number allowed, for a number.</summary>
        public long Max { get; }

        /// <summary>Gets whether the parameter is a network card's station address (six bytes in hex).</summary>
        public bool IsStationAddress => AddressPrefix.Length > 0;

        /// <summary>
        /// Gets whether the parameter says where a server listens (<c>name:Label:listen</c>):
        /// <c>all</c>, <c>local</c>, a network card's name or an IPv4 address
        /// (<see cref="Network.HostListenAddresses"/>). A window offers those as a list to pick from.
        /// </summary>
        public bool IsListenAddress { get; private set; }

        /// <summary>
        /// Gets the value the parameter has when the setting's text leaves it out, and the value its
        /// field starts with; empty when the value must be given.
        /// </summary>
        public string Default { get; private set; } = string.Empty;

        /// <summary>Gets the maker's prefix a new station address keeps; empty when the parameter is not a station address.</summary>
        public byte[] AddressPrefix { get; }

        /// <summary>
        /// Checks a value typed for this parameter.
        /// </summary>
        /// <param name="value">The value as typed.</param>
        /// <param name="error">What is wrong with it, in plain words, when it is not valid.</param>
        /// <returns>True when the value is valid.</returns>
        /// <remarks>
        /// A number must be a whole number from <see cref="Min"/> to <see cref="Max"/>. Text must
        /// not be empty, and must not hold <c>|</c> or start or end with a space; a <c>:</c> is
        /// allowed in the first parameter of a choice only (<see cref="MachineOptionChoiceText"/>
        /// reads the others from the right).
        /// </remarks>
        public bool Validate(string? value, out string error)
        {
            string text = value ?? string.Empty;
            if (IsListenAddress)
            {
                if (!Network.HostListenAddresses.TryResolve(text, out _, out string listenError))
                {
                    error = Label + ": " + listenError;
                    return false;
                }
                error = string.Empty;
                return true;
            }
            if (IsNumber)
            {
                if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
                    || number < Min || number > Max)
                {
                    error = Label + " must be a whole number from "
                        + Min.ToString(CultureInfo.InvariantCulture) + " to " + Max.ToString(CultureInfo.InvariantCulture) + ".";
                    return false;
                }
                error = string.Empty;
                return true;
            }

            if (text.Trim().Length == 0)
            {
                error = Label + " must not be empty.";
                return false;
            }
            if (text.Trim().Length != text.Length || text.IndexOf('|') >= 0)
            {
                error = Label + " must not start or end with a space or hold a '|'.";
                return false;
            }
            if (IsStationAddress)
            {
                return ValidateStationAddress(text, out error);
            }
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Makes a new station address: the maker's prefix, then random bytes.
        /// </summary>
        /// <param name="random">Where the random bytes come from.</param>
        /// <returns>The address as six bytes in hex joined by <c>:</c>, such as <c>00:00:1B:4F:A2:07</c>.</returns>
        /// <exception cref="InvalidOperationException">The parameter is not a station address.</exception>
        /// <remarks>
        /// Added 2026-11-18 for the "new random address" button of a network card's settings
        /// (Ronny's request): the prefix says who made the card, so it stays; the rest is new.
        /// The prefix decides whether the address is an individual one (bit 0 of the first byte
        /// clear), so a declared prefix must be one.
        /// </remarks>
        public string NewStationAddress(Random random)
        {
            if (!IsStationAddress) throw new InvalidOperationException(Label + " is not a station address.");
            if (random == null) throw new ArgumentNullException(nameof(random));
            Span<byte> address = stackalloc byte[StationAddressBytes];
            for (int i = 0; i < AddressPrefix.Length; i++)
            {
                address[i] = AddressPrefix[i];
            }
            random.NextBytes(address.Slice(AddressPrefix.Length));
            System.Text.StringBuilder text = new System.Text.StringBuilder(StationAddressBytes * 3);
            for (int i = 0; i < StationAddressBytes; i++)
            {
                if (i > 0) text.Append(':');
                text.Append(address[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        /// <summary>
        /// Reads the parameters declared for one choice.
        /// </summary>
        /// <param name="declaration">
        /// The declaration, such as <c>host:Host name:text;port:Port number:int:1:65535</c>.
        /// </param>
        /// <returns>The parameters, in order.</returns>
        /// <exception cref="FormatException">The declaration is not written as described in the class remarks.</exception>
        public static MachineOptionParameter[] ParseList(string declaration)
        {
            if (string.IsNullOrWhiteSpace(declaration))
            {
                return Array.Empty<MachineOptionParameter>();
            }

            string[] parts = declaration.Split(';');
            List<MachineOptionParameter> list = new List<MachineOptionParameter>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string[] fields = parts[i].Trim().Split(':');
                if (fields.Length == 3 && fields[2].Trim() == "listen")
                {
                    list.Add(new MachineOptionParameter(fields[0].Trim(), fields[1].Trim(), false, 0, 0) { IsListenAddress = true });
                    continue;
                }
                if (fields.Length is 3 or 4 && fields[2].Trim() == "text")
                {
                    list.Add(new MachineOptionParameter(fields[0].Trim(), fields[1].Trim(), false, 0, 0)
                    {
                        Default = fields.Length == 4 ? fields[3].Trim() : string.Empty,
                    });
                    continue;
                }
                if (fields.Length == 4 && fields[2].Trim() == "address"
                    && TryReadPrefix(fields[3].Trim(), out byte[] prefix))
                {
                    if (list.Count > 0)
                    {
                        throw new FormatException("Option parameter '" + parts[i] + "': a station address must be the first parameter of its choice.");
                    }
                    list.Add(new MachineOptionParameter(fields[0].Trim(), fields[1].Trim(), prefix));
                    continue;
                }
                if (fields.Length is 5 or 6 && fields[2].Trim() == "int"
                    && long.TryParse(fields[3].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long min)
                    && long.TryParse(fields[4].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long max))
                {
                    MachineOptionParameter number = new MachineOptionParameter(fields[0].Trim(), fields[1].Trim(), true, min, max)
                    {
                        Default = fields.Length == 6 ? fields[5].Trim() : string.Empty,
                    };
                    if (number.Default.Length > 0 && !number.Validate(number.Default, out string why))
                    {
                        throw new FormatException("Option parameter '" + parts[i] + "': the default is not valid. " + why);
                    }
                    list.Add(number);
                    continue;
                }
                throw new FormatException("Option parameter '" + parts[i] + "' is not name:Label:text[:DEFAULT], name:Label:listen, name:Label:int:MIN:MAX[:DEFAULT] or name:Label:address:PREFIX.");
            }
            return list.ToArray();
        }

        // A station address: six bytes of one or two hex digits joined by ':', not a multicast
        // address (bit 0 of the first byte set), as a card's own address never is.
        private bool ValidateStationAddress(string text, out string error)
        {
            string[] parts = text.Split(':');
            if (parts.Length != StationAddressBytes)
            {
                error = Label + " must be six bytes in hex joined by ':', such as 00:00:1B:12:34:56.";
                return false;
            }
            byte first = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0 || parts[i].Length > 2
                    || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value))
                {
                    error = Label + ": byte " + (i + 1).ToString(CultureInfo.InvariantCulture) + " must be one or two hex digits, not '" + parts[i] + "'.";
                    return false;
                }
                if (i == 0) first = value;
            }
            if ((first & 0x01) != 0)
            {
                error = Label + " is a multicast address (bit 0 of the first byte set); a card needs an individual address.";
                return false;
            }
            error = string.Empty;
            return true;
        }

        // A prefix written as hex digits with no separators, one to five bytes, such as 00001B.
        private static bool TryReadPrefix(string digits, out byte[] prefix)
        {
            prefix = Array.Empty<byte>();
            if (digits.Length == 0 || digits.Length % 2 != 0 || digits.Length >= StationAddressBytes * 2)
            {
                return false;
            }
            byte[] bytes = new byte[digits.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                if (!byte.TryParse(digits.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
                {
                    return false;
                }
            }
            prefix = bytes;
            return true;
        }
    }
}
