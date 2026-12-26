//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using RetroCore.Abstractions.Machines.Console;

using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the shared console byte trace: both directions are recorded in order, runs merge per
    /// port and direction and split at the line width, untraced ports still count, a full ring
    /// drops the oldest, and the line formatter lays bytes out the same way every time.
    /// </summary>
    [TestFixture]
    public class ConsoleByteTraceTests
    {
        /// <summary>
        /// A console that offers both observation surfaces, driven directly by the tests.
        /// </summary>
        private sealed class WatchablePort : IMachineConsole, IConsoleInputActivity, IConsoleOutputActivity
        {
            public WatchablePort(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public ConsoleKind Kind => ConsoleKind.Serial;

            public int? BaudRate => 9600;

            public Encoding Encoding => Encoding.ASCII;

            public bool CanAcceptInput => true;

            public int PendingInputCount => 0;

            public int PendingOutputCount => 0;

            public event ConsoleByteOutput? OnByteOutput;

            public event ConsoleBytesOutput? OnBytesOutput;

            public event ConsoleByteInput? OnByteInput;

            public event ConsoleBytesOutput? OnBytesEmitted;

            public bool TryWriteByte(byte b)
            {
                OnByteInput?.Invoke(b);
                return true;
            }

            public bool TryWriteBytes(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    OnByteInput?.Invoke(data[i]);
                }
                return true;
            }

            public void Emit(string text)
            {
                byte[] bytes = Encoding.ASCII.GetBytes(text);
                OnBytesEmitted?.Invoke(bytes);
                OnBytesOutput?.Invoke(bytes);
                OnByteOutput?.Invoke(bytes[0]);
            }
        }

        /// <summary>
        /// A console with no observation surface at all.
        /// </summary>
        private sealed class BlindPort : IMachineConsole
        {
            public string Name => "blind";

            public ConsoleKind Kind => ConsoleKind.Teletype;

            public int? BaudRate => null;

            public Encoding Encoding => Encoding.ASCII;

            public bool CanAcceptInput => true;

            public int PendingInputCount => 0;

            public int PendingOutputCount => 0;

            public event ConsoleByteOutput? OnByteOutput;

            public event ConsoleBytesOutput? OnBytesOutput;

            public bool TryWriteByte(byte b) => true;

            public bool TryWriteBytes(ReadOnlySpan<byte> data) => true;

            public void Touch()
            {
                OnByteOutput?.Invoke(0);
                OnBytesOutput?.Invoke(ReadOnlySpan<byte>.Empty);
            }
        }

        /// <summary>
        /// Collects drained runs as formatted lines.
        /// </summary>
        private sealed class LineSink
        {
            public readonly List<string> Lines = new List<string>();

            public void OnRun(ConsoleTracePort port, ConsoleTraceDirection direction, ReadOnlySpan<byte> bytes)
            {
                Lines.Add(ConsoleTraceFormatter.FormatLine(port.Name, direction, bytes));
            }
        }

        [Test]
        public void BothDirections_AreRecordedInOrder_AndCounted()
        {
            WatchablePort ttya = new WatchablePort("ttya");
            ConsoleByteTrace trace = new ConsoleByteTrace(256);
            ConsoleTracePort entry = trace.Add(ttya);

            ttya.Emit("Hello");
            ttya.TryWriteByte(0x0D);
            ttya.Emit("OK");

            LineSink sink = new LineSink();
            int runs = trace.Drain(sink.OnRun);

            Assert.That(runs, Is.EqualTo(3));
            Assert.That(sink.Lines[0], Does.StartWith("ttya      TX  48 65 6C 6C 6F "));
            Assert.That(sink.Lines[0], Does.EndWith("|Hello           |"));
            Assert.That(sink.Lines[1], Does.StartWith("ttya      RX  0D "));
            Assert.That(sink.Lines[1], Does.EndWith("|.               |"));
            Assert.That(sink.Lines[2], Does.StartWith("ttya      TX  4F 4B "));
            Assert.That(entry.MachineToHostBytes, Is.EqualTo(7));
            Assert.That(entry.HostToMachineBytes, Is.EqualTo(1));
            Assert.That(entry.SeesOutput, Is.True);
            Assert.That(entry.SeesInput, Is.True);
            Assert.That(trace.Available, Is.EqualTo(0), "drained");
        }

        [Test]
        public void Runs_SplitAtTheLineWidth_AndPerPort()
        {
            WatchablePort a = new WatchablePort("a");
            WatchablePort b = new WatchablePort("b");
            ConsoleByteTrace trace = new ConsoleByteTrace(256);
            trace.Add(a);
            trace.Add(b);

            a.Emit("0123456789ABCDEFGHIJ");
            b.Emit("x");
            a.Emit("y");

            LineSink sink = new LineSink();
            trace.Drain(sink.OnRun);

            Assert.That(sink.Lines.Count, Is.EqualTo(4));
            Assert.That(sink.Lines[0], Does.EndWith("|0123456789ABCDEF|"), "the first sixteen");
            Assert.That(sink.Lines[1], Does.EndWith("|GHIJ            |"), "the rest, same port");
            Assert.That(sink.Lines[2], Does.StartWith("b         TX  78 "));
            Assert.That(sink.Lines[3], Does.StartWith("a         TX  79 "));
        }

        [Test]
        public void UntracedPort_CountsButRecordsNothing()
        {
            WatchablePort ttya = new WatchablePort("ttya");
            ConsoleByteTrace trace = new ConsoleByteTrace(256);
            ConsoleTracePort entry = trace.Add(ttya);
            trace.SetTraced(0, false);

            ttya.Emit("quiet");
            ttya.TryWriteByte(0x41);

            LineSink sink = new LineSink();
            Assert.That(trace.Drain(sink.OnRun), Is.EqualTo(0));
            Assert.That(entry.Traced, Is.False);
            Assert.That(entry.MachineToHostBytes, Is.EqualTo(5));
            Assert.That(entry.HostToMachineBytes, Is.EqualTo(1));

            trace.SetTraced(0, true);
            ttya.Emit("loud");
            Assert.That(trace.Drain(sink.OnRun), Is.EqualTo(1));
        }

        [Test]
        public void FullRing_DropsTheOldest_AndCountsIt()
        {
            WatchablePort ttya = new WatchablePort("ttya");
            ConsoleByteTrace trace = new ConsoleByteTrace(16);
            trace.Add(ttya);

            ttya.Emit("0123456789ABCDEFGHIJ");

            Assert.That(trace.Capacity, Is.EqualTo(16));
            Assert.That(trace.Dropped, Is.EqualTo(4));
            LineSink sink = new LineSink();
            trace.Drain(sink.OnRun);
            Assert.That(sink.Lines.Count, Is.EqualTo(1));
            Assert.That(sink.Lines[0], Does.EndWith("|456789ABCDEFGHIJ|"), "the four oldest are gone");

            trace.Clear();
            Assert.That(trace.Dropped, Is.EqualTo(0));
        }

        [Test]
        public void PortWithoutObservationSurfaces_IsListedAndSaysSo()
        {
            BlindPort blind = new BlindPort();
            ConsoleByteTrace trace = new ConsoleByteTrace(16);
            ConsoleTracePort entry = trace.Add(blind);

            blind.Touch();

            Assert.That(entry.SeesOutput, Is.False);
            Assert.That(entry.SeesInput, Is.False);
            Assert.That(entry.MachineToHostBytes, Is.EqualTo(0));
            Assert.That(trace.Available, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_UnhooksEveryPort()
        {
            WatchablePort ttya = new WatchablePort("ttya");
            ConsoleByteTrace trace = new ConsoleByteTrace(16);
            ConsoleTracePort entry = trace.Add(ttya);
            trace.Dispose();

            ttya.Emit("gone");
            ttya.TryWriteByte(1);

            Assert.That(trace.Available, Is.EqualTo(0));
            Assert.That(entry.MachineToHostBytes, Is.EqualTo(0));
            Assert.That(entry.HostToMachineBytes, Is.EqualTo(0));
        }

        [Test]
        public void FormatLine_PadsEveryColumn_AndDotsUnprintables()
        {
            byte[] bytes = { 0x1B, (byte)'[', (byte)'H', 0x00, 0x7F, (byte)'z' };
            string line = ConsoleTraceFormatter.FormatLine("console", ConsoleTraceDirection.HostToMachine, bytes);

            // name padded to 8 + 2, "RX" + 2, 16 cells of 3, then the 16-wide text between bars.
            Assert.That(line.Length, Is.EqualTo(8 + 2 + 2 + 2 + 16 * 3 + 18));
            Assert.That(line, Does.StartWith("console   RX  1B 5B 48 00 7F 7A    "));
            Assert.That(line, Does.EndWith(" |.[H..z          |"));
            Assert.That(ConsoleTraceFormatter.DirectionLabel(ConsoleTraceDirection.MachineToHost), Is.EqualTo("TX"));
        }
    }
}
