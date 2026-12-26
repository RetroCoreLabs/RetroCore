//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Adapters.Console.Zilog.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="Z8530ChannelConsole"/> — the
    /// IMachineConsole adapter wrapping a Z8530 channel. Verifies the
    /// bridge fires <c>OnByteOutput</c> for chip TX events, that
    /// <c>TryWriteByte</c> only queues (any thread may call it) and that
    /// <c>DeliverQueuedInput</c>, the machine thread's call, moves the queue
    /// into the channel's RX FIFO without losing a byte when the FIFO is full.
    /// </summary>
    [TestFixture]
    public class Z8530ChannelConsoleTests
    {
        private const uint AddrChAControl = 1;
        private const uint AddrChAData = 3;
        private const uint AddrChBData = 2;

        private static Z8530SCC NewScc()
        {
            // Default address-pin wiring matches Z8530SCCTests: channelPin=0, dataCommandPin=1.
            return new Z8530SCC();
        }

        private static void EnableChannel(Z8530SCC scc, uint controlAddress)
        {
            // WR3 bit 0 = receiver enable; WR5 bit 3 = transmitter enable.
            // The test environment doesn't need a full bring-up — we just
            // need TX writes to fire OnChannelXTransmit, which happens
            // unconditionally on the data-port write path.
            scc.WriteByte(controlAddress, 0x03); // select WR3
            scc.WriteByte(controlAddress, 0x01); // RX enable
            scc.WriteByte(controlAddress, 0x05); // select WR5
            scc.WriteByte(controlAddress, 0x08); // TX enable
        }

        [Test]
        public void Identity_properties_reflect_constructor_arguments()
        {
            Z8530SCC scc = NewScc();
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya", ConsoleKind.Serial, baudRate: 9600, encoding: Encoding.ASCII);

            Assert.That(console.Name, Is.EqualTo("ttya"));
            Assert.That(console.Kind, Is.EqualTo(ConsoleKind.Serial));
            Assert.That(console.BaudRate, Is.EqualTo(9600));
            Assert.That(console.Encoding, Is.EqualTo(Encoding.ASCII));
            Assert.That(console.IsChannelA, Is.True);
            Assert.That(console.Scc, Is.SameAs(scc));
        }

        [Test]
        public void Chip_transmit_on_channelA_fires_OnByteOutput_with_correct_payload()
        {
            Z8530SCC scc = NewScc();
            EnableChannel(scc, AddrChAControl);
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya");

            byte? observed = null;
            int fires = 0;
            console.OnByteOutput += b => { observed = b; fires++; };

            scc.WriteByte(AddrChAData, 0x48); // 'H'

            Assert.That(fires, Is.EqualTo(1), "OnByteOutput must fire exactly once per chip TX event");
            Assert.That(observed, Is.EqualTo((byte)0x48));
        }

        [Test]
        public void Channel_B_console_ignores_channelA_transmissions()
        {
            Z8530SCC scc = NewScc();
            Z8530ChannelConsole chB = new Z8530ChannelConsole(scc, channelA: false, "ttyb");

            int fires = 0;
            chB.OnByteOutput += _ => fires++;

            scc.WriteByte(AddrChAData, 0x55);  // TX on channel A — must NOT fire ttyb's event

            Assert.That(fires, Is.EqualTo(0), "channel-B port must not observe channel-A transmissions");
        }

        [Test]
        public void TryWriteByte_only_queues_until_the_machine_thread_delivers()
        {
            Z8530SCC scc = NewScc();
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya");

            bool accepted = console.TryWriteByte(0x41); // 'A'
            Assert.That(accepted, Is.True);
            Assert.That(console.PendingInputCount, Is.EqualTo(1), "the byte waits in the port, not in the chip");
            Assert.That(scc.ReadByte(AddrChAData), Is.EqualTo((byte)0x00), "nothing may reach the chip from the writer's thread");

            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1));
            Assert.That(console.PendingInputCount, Is.EqualTo(0));

            // Reading the data port returns the delivered byte (channel A data = addr 3).
            Assert.That(scc.ReadByte(AddrChAData), Is.EqualTo((byte)0x41));
        }

        [Test]
        public void DeliverQueuedInput_holds_back_what_the_chip_FIFO_refuses_and_keeps_order()
        {
            Z8530SCC scc = NewScc();
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya");

            // Queue more than the 16-byte FIFO takes. All of it is accepted by the port.
            const int Count = 40;
            for (int i = 0; i < Count; i++)
            {
                Assert.That(console.TryWriteByte((byte)(0x20 + i)), Is.True, "byte " + i);
            }

            int first = console.DeliverQueuedInput();
            Assert.That(first, Is.GreaterThanOrEqualTo(16), "the FIFO takes at least 16 bytes");
            Assert.That(first, Is.LessThan(Count), "the FIFO cannot take the whole burst at once");
            Assert.That(console.PendingInputCount, Is.EqualTo(Count - first), "the rest waits, including the held byte");

            // The guest drains the FIFO, then the machine thread delivers again, and again.
            List<byte> seen = new List<byte>();
            int guard = 0;
            while (seen.Count < Count && guard++ < 100)
            {
                for (int i = 0; i < first; i++)
                {
                    if ((scc.ReadByte(AddrChAControl) & 0x01) == 0) break;   // RR0 bit 0: Rx Character Available
                    seen.Add(scc.ReadByte(AddrChAData));
                }
                console.DeliverQueuedInput();
            }

            Assert.That(seen.Count, Is.EqualTo(Count), "every queued byte must reach the chip eventually");
            for (int i = 0; i < Count; i++)
            {
                Assert.That(seen[i], Is.EqualTo((byte)(0x20 + i)), "order broke at index " + i);
            }
        }

        [Test]
        public void TryWriteByte_returns_false_only_when_the_port_ring_is_full()
        {
            Z8530SCC scc = NewScc();
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya");

            int accepted = 0;
            for (int i = 0; i < 100_000; i++)
            {
                if (console.TryWriteByte((byte)i)) accepted++;
                else break;
            }

            Assert.That(accepted, Is.GreaterThan(1000), "the port ring is far deeper than the chip FIFO");
            Assert.That(console.CanAcceptInput, Is.False);
            Assert.That(console.TryWriteByte(0xFF), Is.False, "a full ring is the only back-pressure the writer sees");
        }

        [Test]
        public void Dispose_unsubscribes_from_chip_transmit_event()
        {
            Z8530SCC scc = NewScc();
            EnableChannel(scc, AddrChAControl);
            Z8530ChannelConsole console = new Z8530ChannelConsole(scc, channelA: true, "ttya");

            int fires = 0;
            console.OnByteOutput += _ => fires++;

            scc.WriteByte(AddrChAData, 0x11);
            Assert.That(fires, Is.EqualTo(1));

            console.Dispose();
            scc.WriteByte(AddrChAData, 0x22);

            Assert.That(fires, Is.EqualTo(1), "after Dispose the port must not observe further chip TX events");
        }
    }
}
