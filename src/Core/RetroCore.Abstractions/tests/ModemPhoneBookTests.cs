//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The modems' phone book: reading an entry, looking a dialled number up, and the settings
    /// check and empty-book argument of the <c>modem-phonebook</c> option.
    /// </summary>
    [TestFixture]
    public class ModemPhoneBookTests
    {
        /// <summary>
        /// A listed number gives its host and port.
        /// </summary>
        [Test]
        public void Lookup_ListedNumber_GivesItsHostAndPort()
        {
            Assert.That(ModemPhoneBook.TryParse("5551234=127.0.0.1:2323\n5550000=bbs.example.org:23", out ModemPhoneBook book, out string error), Is.True, error);

            Assert.That(book.TryLookup("5551234", out string host, out int port), Is.True);
            Assert.That(host, Is.EqualTo("127.0.0.1"));
            Assert.That(port, Is.EqualTo(2323));
            Assert.That(book.TryLookup("5550000", out host, out port), Is.True);
            Assert.That(host, Is.EqualTo("bbs.example.org"));
            Assert.That(port, Is.EqualTo(23));
        }

        /// <summary>
        /// A number not in the book is not found, and neither is a part of a listed one.
        /// </summary>
        [Test]
        public void Lookup_UnlistedNumber_IsNotFound()
        {
            ModemPhoneBook.TryParse("5551234=127.0.0.1:2323", out ModemPhoneBook book, out _);

            Assert.That(book.TryLookup("5559999", out _, out _), Is.False);
            Assert.That(book.TryLookup("555123", out _, out _), Is.False);
            Assert.That(book.TryLookup("", out _, out _), Is.False);
            Assert.That(new ModemPhoneBook().TryLookup("5551234", out _, out _), Is.False);
        }

        /// <summary>
        /// Spaces, dashes and brackets are ignored on both sides, as a modem ignores them in a
        /// dial string.
        /// </summary>
        [Test]
        public void Lookup_IgnoresSpacesDashesAndBrackets()
        {
            ModemPhoneBook.TryParse("(555) 123-4=127.0.0.1:2323", out ModemPhoneBook book, out string error);
            Assert.That(error, Is.Empty);

            Assert.That(book.TryLookup("555-1234", out string host, out int port), Is.True);
            Assert.That(host, Is.EqualTo("127.0.0.1"));
            Assert.That(port, Is.EqualTo(2323));
        }

        /// <summary>
        /// Entries that do not read are refused with the reason.
        /// </summary>
        [TestCase("5551234", "NUMBER=HOST:PORT")]
        [TestCase("5551234=127.0.0.1", "has no port")]
        [TestCase("5551234=127.0.0.1:0", "1 to 65535")]
        [TestCase("5551234=127.0.0.1:70000", "1 to 65535")]
        [TestCase("=127.0.0.1:23", "empty")]
        [TestCase("555x=127.0.0.1:23", "only the digits")]
        [TestCase("5551234=:23", "host to call is empty")]
        public void ParseEntry_RefusesWhatDoesNotRead(string entry, string reason)
        {
            Assert.That(ModemPhoneBook.TryParseEntry(entry, out _, out _, out _, out string error), Is.False);
            Assert.That(error, Does.Contain(reason));
        }

        /// <summary>
        /// The same number twice is refused: a dialled number must call one place.
        /// </summary>
        [Test]
        public void Parse_SameNumberTwice_IsRefused()
        {
            Assert.That(ModemPhoneBook.TryParse("5551234=a:1\n555-1234=b:2", out _, out string error), Is.False);
            Assert.That(error, Does.Contain("listed twice"));
        }

        /// <summary>
        /// Compose writes what the reader reads, and the book writes itself back the same way.
        /// </summary>
        [Test]
        public void Compose_RoundTrips()
        {
            string text = ModemPhoneBook.Compose("5551234", "127.0.0.1", 2323);
            Assert.That(text, Is.EqualTo("5551234=127.0.0.1:2323"));
            Assert.That(ModemPhoneBook.TryParse(text + "\n1=h:9", out ModemPhoneBook book, out _), Is.True);
            Assert.That(book.ToString(), Is.EqualTo("5551234=127.0.0.1:2323\n1=h:9"));
            book.GetEntry(1, out string number, out string host, out int port);
            Assert.That(number + " " + host + " " + port, Is.EqualTo("1 h 9"));
        }

        /// <summary>
        /// ReplaceWith puts the other book's entries in place of the old ones.
        /// </summary>
        [Test]
        public void ReplaceWith_TakesTheOtherBooksEntries()
        {
            ModemPhoneBook.TryParse("1=a:1", out ModemPhoneBook book, out _);
            ModemPhoneBook.TryParse("2=b:2", out ModemPhoneBook other, out _);

            book.ReplaceWith(other);

            Assert.That(book.TryLookup("1", out _, out _), Is.False);
            Assert.That(book.TryLookup("2", out _, out _), Is.True);
        }

        /// <summary>
        /// The option's settings check refuses an entry that does not read, so the settings window
        /// refuses to save it; an empty table becomes the empty-book argument.
        /// </summary>
        [Test]
        public void Option_ChecksEntries_AndAnEmptyTableIsAnArgument()
        {
            Dictionary<string, string> bad = new Dictionary<string, string> { ["modem-phonebook"] = "5551234=127.0.0.1" };
            MachineOptionParser.BuildArgs(typeof(PhoneBookMachine), bad, out IReadOnlyList<string> errors);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("has no port"));

            Dictionary<string, string> good = new Dictionary<string, string> { ["modem-phonebook"] = "5551234=127.0.0.1:2323\n1=h:9" };
            string[] args = MachineOptionParser.BuildArgs(typeof(PhoneBookMachine), good, out errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args, Is.EqualTo(new[] { "--modem-phonebook=5551234=127.0.0.1:2323", "--modem-phonebook=1=h:9" }));

            Dictionary<string, string> empty = new Dictionary<string, string> { ["modem-phonebook"] = "" };
            args = MachineOptionParser.BuildArgs(typeof(PhoneBookMachine), empty, out errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args, Is.EqualTo(new[] { "--modem-phonebook=" }));
        }

        [MachineOption(Name = "modem-phonebook", Repeatable = true, Kind = MachineOptionKind.PhoneBook,
            ValueCheck = typeof(ModemPhoneBookEntryCheck), Description = "phone book")]
        private sealed class PhoneBookMachine
        {
        }
    }
}
