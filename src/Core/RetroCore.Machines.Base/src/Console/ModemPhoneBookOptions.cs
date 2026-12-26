//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// The <c>modem-phonebook</c> machine option: its name, its help text and how a machine puts
    /// it in its <see cref="ModemPhoneBook"/>. One option for every machine with a modem, so one
    /// .ini line means the same on each.
    /// </summary>
    public static class ModemPhoneBookOptions
    {
        /// <summary>
        /// The option name.
        /// </summary>
        public const string Name = "modem-phonebook";

        /// <summary>
        /// The help text of the option (the settings window and <c>machine.info</c> show it).
        /// </summary>
        public const string Help =
            "The modems' phone book, one entry per row: a telephone number and the host and TCP port it calls, so a guest that can only dial"
            + " digits reaches a network service (for example 5551234 to 127.0.0.1:2323, a dial-up server on this computer). Empty by default;"
            + " a number not in the book is dialled as before (digits only: a TCP port on this computer). Spaces, dashes and brackets in a number"
            + " are ignored. Saved with the machine's setup; a change counts from the next call."
            + " In an .ini startup script: machine.start pcat486 --args \"--modem-phonebook=5551234=127.0.0.1:2323\" (one --modem-phonebook= per entry).";

        /// <summary>
        /// Puts the <c>modem-phonebook</c> entries of an argument list in <paramref name="book"/>.
        /// Does nothing when the list holds no <c>--modem-phonebook=</c>, so a call with other
        /// settings only leaves the book as it is; <c>--modem-phonebook=</c> with nothing after it
        /// (the settings window's empty table) empties the book.
        /// </summary>
        /// <param name="book">The machine's phone book.</param>
        /// <param name="args">The machine's arguments; null reads as none.</param>
        /// <exception cref="ArgumentException">An entry cannot be read, or a number is listed twice; the message says which and why. The book is then left as it was.</exception>
        public static void Apply(ModemPhoneBook book, string[]? args)
        {
            if (book == null) throw new ArgumentNullException(nameof(book));
            if (args == null)
            {
                return;
            }
            string prefix = "--" + Name + "=";
            ModemPhoneBook wanted = new ModemPhoneBook();
            bool seen = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null || !a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                seen = true;
                string entry = a.Substring(prefix.Length).Trim();
                if (entry.Length == 0)
                {
                    continue;
                }
                if (!ModemPhoneBook.TryParseEntry(entry, out string number, out string host, out int port, out string error)
                    || !wanted.TryAdd(number, host, port, out error))
                {
                    throw new ArgumentException(Name + ": " + error, nameof(args));
                }
            }
            if (seen)
            {
                book.ReplaceWith(wanted);
            }
        }
    }
}
