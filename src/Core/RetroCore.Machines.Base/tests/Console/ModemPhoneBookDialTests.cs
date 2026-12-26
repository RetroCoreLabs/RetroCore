//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The phone book on the Hayes Smartmodem 2400 and its TCP telephone line: ATDT of a listed
    /// number calls the host and port the book gives (a test listener on 127.0.0.1); an unlisted
    /// number that is no line on this computer ends in NO CARRIER (Hayes Smartmodem 2400 user's
    /// guide, A-9). Also the <c>modem-phonebook</c>
    /// arguments.
    /// </summary>
    [TestFixture]
    public class ModemPhoneBookDialTests
    {
        private const ulong TicksPerSecond = 115_200;

        private TcpListener _listener = null!;
        private ModemPhoneBook _book = null!;
        private TcpPhoneLine _line = null!;
        private HayesSmartmodem2400 _modem = null!;
        private ulong _now;

        [SetUp]
        public void SetUp()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Assert.That(ModemPhoneBook.TryParse("555-1234=127.0.0.1:" + port, out _book, out string error), Is.True, error);
            _line = new TcpPhoneLine(0, _book);
            _modem = new HayesSmartmodem2400(_line, TicksPerSecond);
            _now = 1;
            _modem.SetDtr(true, _now);
            Type("ATE0\r");
        }

        [TearDown]
        public void TearDown()
        {
            _line.Dispose();
            _listener.Stop();
            _listener.Dispose();
        }

        /// <summary>
        /// ATDT of a listed number connects to the listener the book names, and a byte typed
        /// on line arrives there.
        /// </summary>
        [Test]
        public void Atdt_ListedNumber_ConnectsToTheBooksHostAndPort()
        {
            Type("ATDT5551234\r");

            Socket? far = null;
            StringBuilder seen = new StringBuilder();
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 10_000 && !(far != null && _modem.Online))
            {
                if (far == null && _listener.Pending())
                {
                    far = _listener.AcceptSocket();
                }
                Run(5);
                seen.Append(Output());
            }

            Assert.That(far, Is.Not.Null, "the call did not reach the listener the phone book names");
            Assert.That(_modem.Online, Is.True, "the modem did not go on line; it said: " + seen);
            Assert.That(seen.ToString(), Does.Contain("CONNECT"));

            _modem.ReceiveFromComputer((byte)'X', 2400, _now += 100);
            _modem.Update(_now);
            byte[] buffer = new byte[1];
            far!.ReceiveTimeout = 5000;
            Assert.That(far.Receive(buffer), Is.EqualTo(1));
            Assert.That(buffer[0], Is.EqualTo((byte)'X'));
            far.Dispose();
        }

        /// <summary>
        /// An unlisted number of digits that is no TCP port (above 65535) calls nobody: the line
        /// ends the call, and the modem answers NO CARRIER (the result while waiting for carrier,
        /// A-9) and stays in command state.
        /// </summary>
        [Test]
        public void Atdt_UnlistedNumber_GivesNoCarrier()
        {
            Type("ATDT5559999\r");

            Run(1000);

            Assert.That(Output(), Is.EqualTo("\r\nNO CARRIER\r\n"));
            Assert.That(_modem.Online, Is.False);
            Assert.That(_listener.Pending(), Is.False);
        }

        /// <summary>
        /// The arguments fill the book; arguments without the option leave it; the empty argument
        /// (the settings window's empty table) empties it; an entry that does not read is refused
        /// by name and the book is left as it was.
        /// </summary>
        [Test]
        public void Options_FillKeepEmptyAndRefuse()
        {
            ModemPhoneBook book = new ModemPhoneBook();
            ModemPhoneBookOptions.Apply(book, new[] { "--modem-phonebook=5551234=127.0.0.1:2323", "--modem-phonebook=1=h:9" });
            Assert.That(book.ToString(), Is.EqualTo("5551234=127.0.0.1:2323\n1=h:9"));

            ModemPhoneBookOptions.Apply(book, new[] { "--tty0=modem" });
            Assert.That(book.Count, Is.EqualTo(2));

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => ModemPhoneBookOptions.Apply(book, new[] { "--modem-phonebook=5551234" }));
            Assert.That(ex!.Message, Does.Contain("modem-phonebook").And.Contain("NUMBER=HOST:PORT"));
            Assert.That(book.Count, Is.EqualTo(2));

            ModemPhoneBookOptions.Apply(book, new[] { "--modem-phonebook=" });
            Assert.That(book.Count, Is.EqualTo(0));
        }

        private string Type(string text)
        {
            ulong charTicks = TicksPerSecond * 10 / 2400;
            for (int i = 0; i < text.Length; i++)
            {
                _now += charTicks;
                _modem.ReceiveFromComputer((byte)text[i], 2400, _now);
                _modem.Update(_now);
            }
            return Output();
        }

        private void Run(int milliseconds)
        {
            ulong end = _now + (ulong)milliseconds * TicksPerSecond / 1000;
            while (_now < end)
            {
                _now += 115;
                _modem.Update(_now);
            }
        }

        private string Output()
        {
            StringBuilder sb = new StringBuilder();
            while (_modem.TryTakeByteForComputer(out byte b))
            {
                sb.Append((char)b);
            }
            return sb.ToString();
        }
    }
}
