//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// Pins the observation event <see cref="IConsoleOutputActivity.OnBytesEmitted"/> on both console
    /// classes: it sees every emitted byte on both emit paths, with or without a receiver, and it
    /// never changes who receives the bytes.
    /// </summary>
    /// <remarks>
    /// The trap this guards: the delivery events give the burst subscriber precedence over the
    /// single-byte subscriber. A trace that used them would either steal bursts from a transport or
    /// miss them. The observation event is raised in addition, so a trace and a transport can coexist.
    /// </remarks>
    [TestFixture]
    public class ConsoleOutputActivityTests
    {
        /// <summary>
        /// Collects everything an observation subscriber sees.
        /// </summary>
        private sealed class Watcher
        {
            public readonly List<byte> Seen = new List<byte>();

            public void OnEmitted(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    Seen.Add(data[i]);
                }
            }
        }

        [Test]
        public void MachineConsole_RaisesOnBothEmitPaths_WithNoReceiverAttached()
        {
            MachineConsole port = new MachineConsole("ttya", ConsoleKind.Serial);
            Watcher watcher = new Watcher();
            ((IConsoleOutputActivity)port).OnBytesEmitted += watcher.OnEmitted;

            port.EmitByteToHost(0x41);
            port.EmitBytesToHost(new byte[] { 0x42, 0x43 });

            Assert.That(watcher.Seen, Is.EqualTo(new byte[] { 0x41, 0x42, 0x43 }));
        }

        [Test]
        public void MachineConsole_ObservationDoesNotChangeDelivery()
        {
            MachineConsole port = new MachineConsole("ttya", ConsoleKind.Serial);
            List<byte> singles = new List<byte>();
            port.OnByteOutput += b => singles.Add(b);

            Watcher watcher = new Watcher();
            ((IConsoleOutputActivity)port).OnBytesEmitted += watcher.OnEmitted;

            // No burst subscriber, so the single-byte receiver must still get the whole burst.
            port.EmitBytesToHost(new byte[] { 0x44, 0x45, 0x46 });

            Assert.That(singles, Is.EqualTo(new byte[] { 0x44, 0x45, 0x46 }), "the receiver still sees the burst");
            Assert.That(watcher.Seen, Is.EqualTo(new byte[] { 0x44, 0x45, 0x46 }), "and so does the watcher");
        }

        [Test]
        public void HistoryBufferedConsole_RaisesWhatItReceivesFromTheInnerPort()
        {
            MachineConsole inner = new MachineConsole("ttya", ConsoleKind.Serial);
            HistoryBufferedConsole wrapped = new HistoryBufferedConsole(inner, 64);
            Watcher watcher = new Watcher();
            ((IConsoleOutputActivity)wrapped).OnBytesEmitted += watcher.OnEmitted;

            inner.EmitByteToHost(0x31);
            inner.EmitBytesToHost(new byte[] { 0x32, 0x33 });

            Assert.That(watcher.Seen, Is.EqualTo(new byte[] { 0x31, 0x32, 0x33 }));
            Assert.That(wrapped.TotalBytesEmitted, Is.EqualTo(3), "history bookkeeping is unchanged");
        }
    }
}
