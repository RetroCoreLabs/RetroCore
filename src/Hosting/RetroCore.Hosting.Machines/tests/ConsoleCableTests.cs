//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The cable between a computer's console port and an emulated terminal's line carries every byte,
    /// in order, both ways, and holds the computer's text until the terminal has its carrier signal.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleCableTests
    {
        private const int LongestWait = 10_000;

        /// <summary>A terminal's line whose carrier and free room the test sets.</summary>
        private sealed class Line : ISerialPort
        {
            private readonly object _lock = new object();
            private readonly StringBuilder _received = new StringBuilder();
            private readonly ManualResetEventSlim _asked = new ManualResetEventSlim();
            private int _wantedLength = int.MaxValue;
            private readonly ManualResetEventSlim _arrived = new ManualResetEventSlim();

            public string Name => "line";
            public ConsoleKind Kind => ConsoleKind.Serial;
            public int? BaudRate => 9600;
            public Encoding Encoding => Encoding.ASCII;
            public bool CanAcceptInput => Room > 0;
            public int PendingInputCount => 0;
            public int PendingOutputCount => 0;
            public volatile bool Carrier = true;
            public volatile int Room = int.MaxValue;

            public event ConsoleByteOutput? OnByteOutput;
            public event ConsoleBytesOutput? OnBytesOutput { add { } remove { } }
            public event ConsoleSignalChanged? OnSignalChanged { add { } remove { } }

            public bool HasListener => OnByteOutput != null;

            public bool GetSignal(ConsoleSignal signal)
            {
                _asked.Set();
                return Carrier;
            }

            public void SetSignal(ConsoleSignal signal, bool asserted) { }

            public bool TryWriteByte(byte b)
            {
                _asked.Set();
                lock (_lock)
                {
                    if (Room == 0) return false;
                    Room--;
                    _received.Append((char)b);
                    if (_received.Length >= _wantedLength) _arrived.Set();
                }
                return true;
            }

            public bool TryWriteBytes(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    if (!TryWriteByte(data[i])) return false;
                }
                return true;
            }

            public void Type(string text)
            {
                for (int i = 0; i < text.Length; i++) OnByteOutput?.Invoke((byte)text[i]);
            }

            // Ends when that many characters are there; what they are is the caller's to check.
            public string Read(int length)
            {
                lock (_lock)
                {
                    _wantedLength = length;
                    if (_received.Length >= length) _arrived.Set();
                    else _arrived.Reset();
                }
                Assert.That(_arrived.Wait(LongestWait), Is.True, "only got '" + Received + "'");
                return Received;
            }

            public string Received
            {
                get { lock (_lock) return _received.ToString(); }
            }

            // Two looks at the line prove that the cable has passed it once with the state it has now.
            public void LetTheCableTry()
            {
                for (int i = 0; i < 2; i++)
                {
                    _asked.Reset();
                    Assert.That(_asked.Wait(LongestWait), Is.True, "the cable does not look at the line");
                }
            }
        }

        private MachineConsole _port = null!;
        private Line _line = null!;
        private ConsoleCable _cable = null!;

        [SetUp]
        public void SetUp()
        {
            _port = new MachineConsole("console", ConsoleKind.Serial);
            _line = new Line();
            _cable = new ConsoleCable(_port, _line);
        }

        [TearDown]
        public void TearDown()
        {
            _cable.Detach();
        }

        private static void Print(MachineConsole port, string text)
        {
            port.EmitBytesToHost(Encoding.ASCII.GetBytes(text));
        }

        [Test]
        public void TextOfTheComputer_ArrivesInOrder()
        {
            _cable.Attach(_line);

            Print(_port, "SINTRAN III ");
            for (int i = 0; i < 7; i++) _port.EmitByteToHost((byte)"RUNNING"[i]);

            Assert.That(_line.Read(19), Is.EqualTo("SINTRAN III RUNNING"));
        }

        [Test]
        public void KeysOfTheTerminal_ReachTheComputer_InOrder()
        {
            _cable.Attach(_line);

            _line.Type("SYSTEM\r");

            StringBuilder got = new StringBuilder();
            Assert.That(SpinWait.SpinUntil(() =>
            {
                while (_port.TryDequeueInput(out byte b)) got.Append((char)b);
                return got.Length >= 7;
            }, LongestWait), Is.True, "only got '" + got + "'");
            Assert.That(got.ToString(), Is.EqualTo("SYSTEM\r"));
        }

        [Test]
        public void TextPrintedBeforeTheCarrierIsThere_WaitsInTheCable()
        {
            _line.Carrier = false;
            _cable.Attach(_line);
            Print(_port, "EARLY");

            _line.LetTheCableTry();
            Assert.That(_line.Received, Is.Empty);

            _line.Carrier = true;
            Assert.That(_line.Read(5), Is.EqualTo("EARLY"));
        }

        [Test]
        public void AFullTerminal_LosesNothing()
        {
            _line.Room = 3;
            _cable.Attach(_line);
            Print(_port, "ABCDEFGH");
            Assert.That(_line.Read(3), Is.EqualTo("ABC"));
            _line.LetTheCableTry();

            _line.Room = int.MaxValue;

            Assert.That(_line.Read(8), Is.EqualTo("ABCDEFGH"));
        }

        [Test]
        public void ATerminalPluggedInLate_GetsWhatWasPrintedBefore_Once()
        {
            HistoryBufferedConsole remembered = new HistoryBufferedConsole(_port);
            Print(_port, "BEFORE ");
            ConsoleCable late = new ConsoleCable(remembered, _line);
            late.Attach(_line);
            try
            {
                Print(_port, "AFTER");
                Assert.That(_line.Read(12), Is.EqualTo("BEFORE AFTER"));
            }
            finally
            {
                late.Detach();
            }
        }

        [Test]
        public void ACableTakenOut_LetsGoOfBothPorts()
        {
            List<ConsoleTransportState> states = new List<ConsoleTransportState>();
            _cable.OnStateChanged += (state, _) => states.Add(state);
            _cable.Attach(_line);

            _cable.Detach();
            Print(_port, "GONE");

            Assert.That(states, Is.EqualTo(new[] { ConsoleTransportState.Open, ConsoleTransportState.Closed }));
            Assert.That(_line.HasListener, Is.False);
            Assert.That(_line.Received, Is.Empty);
        }
    }
}
