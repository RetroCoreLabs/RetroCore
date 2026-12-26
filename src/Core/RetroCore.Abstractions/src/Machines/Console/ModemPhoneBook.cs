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

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// The phone book of an emulated modem: a dialled telephone number that is listed here is
    /// called at a network address (host and TCP port) instead.
    /// </summary>
    /// <remarks>
    /// <para>Guests that can only dial digits (a BBS dialler, a SLIP or PPP dialler that wants a
    /// real telephone number) reach a network service this way: for example 5551234 to the
    /// dial-up port of a server on this computer. The book is empty by default, and then every
    /// number is dialled as before.</para>
    /// <para>One entry is written <c>NUMBER=HOST:PORT</c>, for example
    /// <c>5551234=127.0.0.1:2323</c>. In the number, spaces, dashes and brackets are ignored, as a
    /// modem ignores them in a dial string, so <c>555-1234</c> is the same entry; what is left must
    /// be the digits 0 to 9, <c>*</c> and <c>#</c>.</para>
    /// <para>This is the one reader and the one table for every modem model in RetroCore: the
    /// Hayes Smartmodem 2400 on a serial line and the Hayes command-set console transport both
    /// look a number up here.</para>
    /// <para>Threads: the settings may change the book on one thread while a modem dials on
    /// another, so every member takes the book's lock.</para>
    /// </remarks>
    public sealed class ModemPhoneBook
    {
        /// <summary>
        /// The longest telephone number an entry can hold (the Hayes command line holds 40
        /// characters).
        /// </summary>
        public const int MaxNumberLength = 40;

        private readonly object _gate = new object();
        private readonly List<Entry> _entries = new List<Entry>();

        /// <summary>
        /// Gets the number of entries.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        /// <summary>
        /// Reads one entry, <c>NUMBER=HOST:PORT</c>.
        /// </summary>
        /// <param name="text">The entry.</param>
        /// <param name="number">The number with only its digits, <c>*</c> and <c>#</c> kept.</param>
        /// <param name="host">The host name or address to call.</param>
        /// <param name="port">The TCP port to call, 1 to 65535.</param>
        /// <param name="error">What is wrong, in plain words, when it does not read; otherwise empty.</param>
        /// <returns><c>true</c> when the entry reads.</returns>
        public static bool TryParseEntry(string? text, out string number, out string host, out int port, out string error)
        {
            number = string.Empty;
            host = string.Empty;
            port = 0;
            string entry = text == null ? string.Empty : text.Trim();
            int equals = entry.IndexOf('=');
            if (equals < 0)
            {
                error = "'" + entry + "' is not a phone book entry: write NUMBER=HOST:PORT, for example 5551234=127.0.0.1:2323.";
                return false;
            }
            if (!TryNormaliseNumber(entry.Substring(0, equals), out number, out error))
            {
                return false;
            }
            string address = entry.Substring(equals + 1).Trim();
            int colon = address.LastIndexOf(':');
            if (colon < 0)
            {
                error = "the address '" + address + "' for " + number + " has no port: write HOST:PORT, for example 127.0.0.1:2323.";
                return false;
            }
            host = address.Substring(0, colon).Trim();
            if (!TryCheckHost(host, out error))
            {
                return false;
            }
            if (!TryParsePort(address.Substring(colon + 1).Trim(), out port, out error))
            {
                return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Reads a whole book: one entry per line (or separated by <c>;</c>); empty lines are skipped.
        /// </summary>
        /// <param name="text">The entries.</param>
        /// <param name="book">The book read, empty when the text holds no entry.</param>
        /// <param name="error">What is wrong with the first entry that does not read; otherwise empty.</param>
        /// <returns><c>true</c> when every entry reads and no number is listed twice.</returns>
        public static bool TryParse(string? text, out ModemPhoneBook book, out string error)
        {
            book = new ModemPhoneBook();
            error = string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }
            string[] parts = text.Split('\n', ';');
            for (int i = 0; i < parts.Length; i++)
            {
                string one = parts[i].Trim();
                if (one.Length == 0)
                {
                    continue;
                }
                if (!TryParseEntry(one, out string number, out string host, out int port, out error))
                {
                    return false;
                }
                if (!book.TryAdd(number, host, port, out error))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Writes one entry the way <see cref="TryParseEntry"/> reads it.
        /// </summary>
        /// <param name="number">The telephone number.</param>
        /// <param name="host">The host name or address.</param>
        /// <param name="port">The TCP port.</param>
        /// <returns>The entry, <c>NUMBER=HOST:PORT</c>.</returns>
        public static string Compose(string number, string host, int port)
        {
            return number.Trim() + "=" + host.Trim() + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Keeps only what a telephone number is made of: the digits, <c>*</c> and <c>#</c>.
        /// Spaces, dashes and brackets are dropped, as a modem drops them from a dial string.
        /// </summary>
        /// <param name="text">The number as typed.</param>
        /// <param name="number">The number kept.</param>
        /// <param name="error">What is wrong, in plain words, when it is not a number; otherwise empty.</param>
        /// <returns><c>true</c> when the text is a telephone number.</returns>
        public static bool TryNormaliseNumber(string? text, out string number, out string error)
        {
            number = string.Empty;
            string raw = text == null ? string.Empty : text;
            StringBuilder kept = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= '0' && c <= '9') || c == '*' || c == '#')
                {
                    kept.Append(c);
                }
                else if (c == ' ' || c == '-' || c == '(' || c == ')')
                {
                    // Ignored in a dial string (Hayes Smartmodem 2400 user's guide, 2-2).
                }
                else
                {
                    error = "the telephone number '" + raw.Trim() + "' holds '" + c + "': only the digits 0 to 9, * and # can be dialled.";
                    return false;
                }
            }
            if (kept.Length == 0)
            {
                error = "the telephone number is empty.";
                return false;
            }
            if (kept.Length > MaxNumberLength)
            {
                error = "the telephone number '" + raw.Trim() + "' is longer than " + MaxNumberLength + " digits.";
                return false;
            }
            number = kept.ToString();
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Adds an entry.
        /// </summary>
        /// <param name="number">The telephone number (spaces, dashes and brackets are ignored).</param>
        /// <param name="host">The host name or address to call.</param>
        /// <param name="port">The TCP port to call.</param>
        /// <param name="error">What is wrong, in plain words, when the entry is refused; otherwise empty.</param>
        /// <returns><c>true</c> when the entry was added; <c>false</c> when it does not read or the number is listed already.</returns>
        public bool TryAdd(string number, string host, int port, out string error)
        {
            if (!TryNormaliseNumber(number, out string kept, out error)
                || !TryCheckHost(host == null ? string.Empty : host.Trim(), out error))
            {
                return false;
            }
            if (port < 1 || port > 65535)
            {
                error = "the port " + port.ToString(CultureInfo.InvariantCulture) + " is not 1 to 65535.";
                return false;
            }
            lock (_gate)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].Number, kept, StringComparison.Ordinal))
                    {
                        error = "the telephone number " + kept + " is listed twice.";
                        return false;
                    }
                }
                _entries.Add(new Entry(kept, host!.Trim(), port));
            }
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Replaces every entry with those of another book (the settings were applied again).
        /// </summary>
        /// <param name="other">The book to copy.</param>
        public void ReplaceWith(ModemPhoneBook other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }
            Entry[] copy;
            lock (other._gate)
            {
                copy = other._entries.ToArray();
            }
            lock (_gate)
            {
                _entries.Clear();
                _entries.AddRange(copy);
            }
        }

        /// <summary>
        /// Looks a dialled number up.
        /// </summary>
        /// <param name="dialled">What the modem dialled; spaces, dashes and brackets are ignored.</param>
        /// <param name="host">The host to call, when the number is listed.</param>
        /// <param name="port">The TCP port to call, when the number is listed.</param>
        /// <returns><c>true</c> when the number is in the book.</returns>
        public bool TryLookup(string? dialled, out string host, out int port)
        {
            host = string.Empty;
            port = 0;
            if (!TryNormaliseNumber(dialled, out string number, out _))
            {
                return false;
            }
            lock (_gate)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].Number, number, StringComparison.Ordinal))
                    {
                        host = _entries[i].Host;
                        port = _entries[i].Port;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Gets one entry by position, in the order the entries were added.
        /// </summary>
        /// <param name="index">The position, 0 to <see cref="Count"/> - 1.</param>
        /// <param name="number">The telephone number.</param>
        /// <param name="host">The host it calls.</param>
        /// <param name="port">The TCP port it calls.</param>
        /// <exception cref="ArgumentOutOfRangeException">There is no entry at <paramref name="index"/>.</exception>
        public void GetEntry(int index, out string number, out string host, out int port)
        {
            lock (_gate)
            {
                if (index < 0 || index >= _entries.Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                number = _entries[index].Number;
                host = _entries[index].Host;
                port = _entries[index].Port;
            }
        }

        /// <summary>
        /// Writes the entries, one per line, the way <see cref="TryParse"/> reads them.
        /// </summary>
        /// <returns>The entries.</returns>
        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            lock (_gate)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append('\n');
                    }
                    sb.Append(Compose(_entries[i].Number, _entries[i].Host, _entries[i].Port));
                }
            }
            return sb.ToString();
        }

        private static bool TryCheckHost(string host, out string error)
        {
            if (host.Length == 0)
            {
                error = "the host to call is empty.";
                return false;
            }
            for (int i = 0; i < host.Length; i++)
            {
                char c = host[i];
                if (c <= ' ' || c == '=' || c == ';')
                {
                    error = "the host '" + host + "' holds a space or a '" + c + "'.";
                    return false;
                }
            }
            error = string.Empty;
            return true;
        }

        private static bool TryParsePort(string text, out int port, out string error)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            {
                port = 0;
                error = "the port '" + text + "' is not a number from 1 to 65535.";
                return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// One phone book entry.
        /// </summary>
        private readonly struct Entry
        {
            public readonly string Number;
            public readonly string Host;
            public readonly int Port;

            public Entry(string number, string host, int port)
            {
                Number = number;
                Host = host;
                Port = port;
            }
        }
    }

    /// <summary>
    /// The settings check of one phone book entry (<see cref="MachineOptionKind.PhoneBook"/>),
    /// through <see cref="ModemPhoneBook.TryParseEntry"/>, the one reader.
    /// </summary>
    public sealed class ModemPhoneBookEntryCheck : IMachineOptionValueCheck
    {
        /// <inheritdoc />
        public bool Check(string value, out string error)
        {
            return ModemPhoneBook.TryParseEntry(value, out _, out _, out _, out error);
        }
    }
}
