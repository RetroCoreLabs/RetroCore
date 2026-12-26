//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>
    /// Start-stop terminals at the far end of a line: the 134.5 bits a second clock, the IBM 2741
    /// code charts (GA24-3415-3 Figures 6 and 10), the framing of a character, the 2741's line
    /// control (GA24-3415-3 page 11), hanging up, and the telnet port.
    /// </summary>
    [TestFixture]
    public sealed class StartStopTerminalTests
    {
        /// <summary>The 2741's 134.5 bits a second: bit 269 begins at exactly 2 seconds; the int clock is unchanged.</summary>
        [Test]
        public void Clock_RunsAtAFractionalSpeed()
        {
            LineClock clock = new LineClock(134_500L);
            long time = 0;
            for (int i = 0; i < 269; i++) time = clock.NextAfter(time);
            Assert.That(time, Is.EqualTo(2_000_000_000L));
            Assert.That(clock.NextAfter(0), Is.EqualTo(7_434_944L));
            Assert.That(new LineClock(110).NextAfter(0), Is.EqualTo(9_090_909L));
        }

        /// <summary>Every code of both 2741 charts has odd parity over its seven bits (GA27-2703-2 page 39: odd parity); a misread bit would show.</summary>
        [TestCase(Ibm2741CodeKind.Correspondence)]
        [TestCase(Ibm2741CodeKind.Ebcd)]
        public void Ibm2741_EveryGraphicHasOddParity(Ibm2741CodeKind kind)
        {
            Ibm2741Code table = Ibm2741Code.For(kind);
            int graphics = 0;
            for (int code = 0; code < 128; code++)
            {
                if (table.Graphic(code, false) == '\0') continue;
                graphics++;
                Assert.That(System.Numerics.BitOperations.PopCount((uint)code) & 1, Is.EqualTo(1), "code " + code.ToString("X2"));
            }

            // 18 rows of digits and signs and 26 letters in each chart.
            Assert.That(graphics, Is.EqualTo(44));
        }

        /// <summary>Rows read from the charts: correspondence 'a' is B C 4 2 1, EBCD 'a' is B A 1; both have '9' on EOA's code (8 2 1 in correspondence).</summary>
        [Test]
        public void Ibm2741_ChartRows()
        {
            Ibm2741Code c = Ibm2741Code.For(Ibm2741CodeKind.Correspondence);
            Ibm2741Code e = Ibm2741Code.For(Ibm2741CodeKind.Ebcd);
            Assert.That(c.TryCode('a', out int ca, out bool upper), Is.True);
            Assert.That((ca, upper), Is.EqualTo((Ibm2741Code.B | Ibm2741Code.C | Ibm2741Code.Four | Ibm2741Code.Two | Ibm2741Code.One, false)));
            Assert.That(e.TryCode('a', out int ea, out _), Is.True);
            Assert.That(ea, Is.EqualTo(Ibm2741Code.B | Ibm2741Code.A | Ibm2741Code.One));
            Assert.That(c.Graphic(Ibm2741Code.EndOfAddress, false), Is.EqualTo('9'));
            Assert.That(c.TryCode('H', out int ch, out bool cu), Is.True);
            Assert.That((ch, cu), Is.EqualTo((Ibm2741Code.A | Ibm2741Code.Eight | Ibm2741Code.One, true)));
        }

        /// <summary>A Teletype frames a character as a start bit, eight levels with level 1 first and level 8 a mark, and two stop bits.</summary>
        [Test]
        public void Teletype_FramesACharacter()
        {
            TestHost host = new TestHost { Connected = true };
            StartStopTerminalStation station = new StartStopTerminalStation(new Teletype33Terminal(host), host);
            station.Advance(0);
            host.Keys.Enqueue('A');
            station.Advance(StartStopTerminalStation.PollNanoseconds);
            StringBuilder bits = new StringBuilder();
            for (int i = 0; i < 13; i++) bits.Append(station.SendBit() ? '1' : '0');

            // 'A' is 1000001: levels 1-7 = 1 0 0 0 0 0 1, level 8 a mark; then two stop bits and idle mark.
            Assert.That(bits.ToString(), Is.EqualTo("0100000111111"));
            Assert.That(host.Text, Is.EqualTo("A"));
        }

        /// <summary>GA24-3415-3 page 11: the 2741 sends EOA when the call comes up; Return sends NL then EOT and locks the keyboard.</summary>
        [Test]
        public void Ibm2741_LineControl()
        {
            TestHost host = new TestHost { Connected = true };
            Ibm2741Terminal terminal = new Ibm2741Terminal(Ibm2741CodeKind.Correspondence, host);
            StartStopTerminalStation station = new StartStopTerminalStation(terminal, host);
            station.Advance(0);
            Assert.That(Collect(station, 1), Is.EqualTo(new[] { Ibm2741Code.EndOfAddress }));
            Assert.That(terminal.KeyboardUnlocked, Is.True);
            host.Keys.Enqueue('A');
            host.Keys.Enqueue('\r');
            station.Advance(StartStopTerminalStation.PollNanoseconds);
            Assert.That(Collect(station, 4), Is.EqualTo(new[] { Ibm2741Code.UpperCase, Ibm2741Code.B | Ibm2741Code.C | Ibm2741Code.Four | Ibm2741Code.Two | Ibm2741Code.One, Ibm2741Code.NewLine, Ibm2741Code.EndOfTransmission }));
            Assert.That(terminal.KeyboardUnlocked, Is.False);

            // The computer: EOA, 'b', EOT - the terminal prints b and goes back to transmit with EOA.
            Send(station, Ibm2741Code.EndOfAddress, 7);
            Send(station, Ibm2741Code.LowerCase, 7);
            Send(station, Ibm2741Code.A | Ibm2741Code.C | Ibm2741Code.Eight | Ibm2741Code.Two | Ibm2741Code.One, 7);
            Send(station, Ibm2741Code.EndOfTransmission, 7);
            Assert.That(host.Text, Is.EqualTo("A\r\nb"));
            Assert.That(terminal.KeyboardUnlocked, Is.True);
            Assert.That(Collect(station, 1), Is.EqualTo(new[] { Ibm2741Code.EndOfAddress }));
        }

        /// <summary>Data terminal ready off on a switched line hangs up the far end (GA27-2703-2 page 28, Disable).</summary>
        [Test]
        public void DataTerminalReadyOff_HangsUp()
        {
            TestHost host = new TestHost { Connected = true };
            StartStopTerminalStation station = new StartStopTerminalStation(new Teletype33Terminal(host), host);
            CommLine line = new CommLine(new CommLineSettings { Switched = true, BitsPerSecond = 110 }, station);
            line.Advance(0);
            line.SetControls(true, true, 1);
            Assert.That(line.DataSetReady, Is.True);
            line.SetControls(false, false, 2);
            Assert.That(host.HangUps, Is.EqualTo(1));
            Assert.That(line.DataSetReady, Is.False);
        }

        /// <summary>The telnet port offers echo and suppress go-ahead, folds CR LF into CR, and turns BREAK into the break key.</summary>
        [Test]
        [Timeout(10_000)]
        public void Telnet_NegotiatesAndFoldsEndOfLine()
        {
            using TelnetTerminalPort port = new TelnetTerminalPort("127.0.0.1", 0);
            port.Start();
            using TcpClient client = new TcpClient("127.0.0.1", port.Port);
            NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 5000;
            byte[] offer = new byte[9];
            int got = 0;
            while (got < offer.Length) got += stream.Read(offer, got, offer.Length - got);

            // IAC WILL ECHO, IAC WILL SGA, IAC DO SGA.
            Assert.That(offer, Is.EqualTo(new byte[] { 255, 251, 1, 255, 251, 3, 255, 253, 3 }));
            stream.Write(new byte[] { (byte)'h', (byte)'\r', (byte)'\n', (byte)'i', (byte)'\r', 0, 255, 243 });
            List<int> input = new List<int>();
            for (int i = 0; i < 500 && input.Count < 5; i++)
            {
                if (port.TryTake(out int key)) input.Add(key);
                else Thread.Sleep(10);
            }

            Assert.That(port.Connected, Is.True);
            Assert.That(input, Is.EqualTo(new[] { 'h', '\r', 'i', '\r', TerminalInput.Break }));
            port.Print(new byte[] { (byte)'o', (byte)'k' });
            byte[] back = new byte[2];
            got = 0;
            while (got < 2) got += stream.Read(back, got, 2 - got);
            Assert.That(Encoding.ASCII.GetString(back), Is.EqualTo("ok"));
        }

        /// <summary>The line codes a station sends, frame by frame: start bit, data bits, stop bit.</summary>
        private static int[] Collect(StartStopTerminalStation station, int characters)
        {
            int[] codes = new int[characters];
            int dataBits = station.Terminal.DataBits;
            for (int c = 0; c < characters; c++)
            {
                Assert.That(station.SendBit(), Is.False, "start bit");
                int code = 0;
                for (int i = 0; i < dataBits; i++)
                {
                    if (station.SendBit()) code |= 1 << i;
                }

                for (int i = 0; i < station.Terminal.StopBits; i++) Assert.That(station.SendBit(), Is.True, "stop bit");
                codes[c] = code;
            }

            return codes;
        }

        /// <summary>Send a character into a station bit by bit.</summary>
        private static void Send(StartStopTerminalStation station, int code, int dataBits)
        {
            station.ReceiveBit(false);
            for (int i = 0; i < dataBits; i++) station.ReceiveBit(((code >> i) & 1) != 0);
            station.ReceiveBit(true);
        }

        private sealed class TestHost : ITerminalHost
        {
            private readonly StringBuilder _text = new StringBuilder();

            public bool Connected { get; set; }

            public Queue<int> Keys { get; } = new Queue<int>();

            public string Text => _text.ToString();

            public int HangUps { get; private set; }

            public bool TryTake(out int input) => Keys.TryDequeue(out input);

            public void Print(ReadOnlySpan<byte> text) => _text.Append(Encoding.UTF8.GetString(text));

            public void HangUp()
            {
                HangUps++;
                Connected = false;
            }
        }
    }
}
