//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// Tests for <see cref="HistoryBufferedConsole"/> — the TX history ring that lets a
    /// late <c>console.show</c> replay what the guest already printed into a brand-new
    /// renderer. Covers the ring semantics and the decorator-transparency contract.
    /// </summary>
    [TestFixture]
    public class HistoryBufferedConsoleTests
    {
        /// <summary>Collect every byte a replay hands back.</summary>
        /// <param name="h">Console to replay.</param>
        /// <returns>The replayed bytes in order.</returns>
        private static List<byte> Replay(HistoryBufferedConsole h)
        {
            List<byte> got = new List<byte>();
            h.ReplayHistory(b => got.Add(b));
            return got;
        }

        [Test]
        public void DefaultCapacityIs256K_EnoughForA500LineScrollbackReplay()
        {
            // The renderer is constructed fresh on attach, so this ring is the hard
            // ceiling on how much scrollback can exist after a mid-session attach.
            Assert.That(HistoryBufferedConsole.DefaultHistoryCapacity, Is.EqualTo(256 * 1024));

            // 500 lines x 80 columns of plain text is ~40 KB; the ring must clear
            // that by a wide margin because it stores RAW bytes including escapes.
            Assert.That(HistoryBufferedConsole.DefaultHistoryCapacity, Is.GreaterThan(500 * 80));
        }

        [Test]
        public void EmittedBytesAreRetained_AndReplayedInOrder()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            inner.EmitByteToHost(0x41);
            inner.EmitByteToHost(0x42);
            inner.EmitByteToHost(0x43);

            Assert.That(h.HistoryCount, Is.EqualTo(3));
            Assert.That(Replay(h), Is.EqualTo(new byte[] { 0x41, 0x42, 0x43 }));
        }

        [Test]
        public void RingWraps_KeepingOnlyTheMostRecentBytes()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner, capacity: 8);

            for (int i = 0; i < 20; i++) inner.EmitByteToHost((byte)i);

            Assert.That(h.HistoryCount, Is.EqualTo(8), "count caps at capacity");
            Assert.That(Replay(h), Is.EqualTo(new byte[] { 12, 13, 14, 15, 16, 17, 18, 19 }),
                "the OLDEST bytes are the ones dropped");
        }

        [Test]
        public void ZeroCapacity_IsTransparentPassThrough_WithNoHistory()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner, capacity: 0);

            List<byte> seen = new List<byte>();
            h.OnByteOutput += b => seen.Add(b);

            inner.EmitByteToHost(0x55);

            Assert.That(seen, Is.EqualTo(new byte[] { 0x55 }), "bytes still flow through");
            Assert.That(h.HistoryCount, Is.EqualTo(0));
            Assert.That(Replay(h), Is.Empty);
        }

        [Test]
        public void ClearHistory_DropsRetainedBytes()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            inner.EmitByteToHost(0x41);
            h.ClearHistory();

            Assert.That(h.HistoryCount, Is.EqualTo(0));
            Assert.That(Replay(h), Is.Empty);
        }

        // ── Decorator transparency ─────────────────────────────────────────

        [Test]
        public void Wrapper_Implements_IConsoleInputActivity()
        {
            // MachineBase.WireConsoleActivity feature-detects this to light the
            // serial RX LED. A wrapper that swallowed the surface would silently
            // kill the LED on every wrapped port.
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            Assert.That(h is IConsoleInputActivity, Is.True);
        }

        [Test]
        public void OnByteInput_IsForwardedFromTheInnerPort()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            List<byte> rx = new List<byte>();
            ((IConsoleInputActivity)h).OnByteInput += b => rx.Add(b);

            bool ok = h.TryWriteBytes(new byte[] { 0x10, 0x20 });

            Assert.That(ok, Is.True);
            Assert.That(rx, Is.EqualTo(new byte[] { 0x10, 0x20 }),
                "RX activity must survive the wrapping");
        }

        [Test]
        public void Dispose_StopsForwardingBothTxAndRx()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            int tx = 0;
            int rx = 0;
            h.OnByteOutput += _ => tx++;
            ((IConsoleInputActivity)h).OnByteInput += _ => rx++;

            h.Dispose();

            inner.EmitByteToHost(0x41);
            inner.TryWriteByte(0x42);

            Assert.That(tx, Is.EqualTo(0), "TX handler must be unhooked");
            Assert.That(rx, Is.EqualTo(0), "RX handler must be unhooked");
        }

        [Test]
        public void PassesThroughPortIdentity()
        {
            MachineConsole inner = new MachineConsole("ttya", ConsoleKind.Serial, baudRate: 9600);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            // CharacterDeviceManager registers by Name — the wrapper must not
            // rename the port or `console.attach ttya ...` stops resolving.
            Assert.That(h.Name, Is.EqualTo("ttya"));
            Assert.That(h.Kind, Is.EqualTo(ConsoleKind.Serial));
            Assert.That(h.BaudRate, Is.EqualTo(9600));
            Assert.That(h.Inner, Is.SameAs(inner));
        }

        [Test]
        public void CountersTrackEmittedAndRejectedBytes()
        {
            MachineConsole inner = new MachineConsole("p", ConsoleKind.Serial, bufferSize: 8);
            HistoryBufferedConsole h = new HistoryBufferedConsole(inner);

            inner.EmitByteToHost(0x41);
            inner.EmitByteToHost(0x42);
            Assert.That(h.TotalBytesEmitted, Is.EqualTo(2));

            int accepted = 0;
            for (int i = 0; i < 100; i++)
            {
                if (h.TryWriteByte((byte)i)) accepted++;
                else break;
            }

            Assert.That(h.TotalBytesAccepted, Is.EqualTo(accepted));
            Assert.That(h.TotalBytesRejected, Is.GreaterThan(0), "the write that filled the queue");
        }
    }
}
