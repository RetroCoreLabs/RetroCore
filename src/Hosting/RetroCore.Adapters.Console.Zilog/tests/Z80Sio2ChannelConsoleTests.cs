//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SIO;
using NUnit.Framework;

namespace RetroCore.Adapters.Console.Zilog.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="Z80Sio2ChannelConsole"/> — the IMachineConsole adapter wrapping
    /// one channel of a Z80 SIO/DART. Verifies the bridge re-raises <c>OnByteOutput</c> for the right
    /// channel's chip TX, forwards <c>TryWriteByte</c> into the chip RX while announcing it via
    /// <c>OnByteInput</c>, and detaches cleanly on Dispose.
    /// </summary>
    [TestFixture]
    public class Z80Sio2ChannelConsoleTests
    {
        // SIO constructed at base 0 so Write(offset) decodes directly: channel A data = 0, channel B data = 2.
        private const uint AddrChAData = 0;
        private const uint AddrChBData = 2;

        private static Z80SIO2 NewSio() => new Z80SIO2(0x00, "sio-test");

        [Test]
        public void Identity_properties_reflect_constructor_arguments()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0", ConsoleKind.Serial, baudRate: 9600, encoding: Encoding.ASCII);

            Assert.That(console.Name, Is.EqualTo("serial0"));
            Assert.That(console.Kind, Is.EqualTo(ConsoleKind.Serial));
            Assert.That(console.BaudRate, Is.EqualTo(9600));
            Assert.That(console.Encoding, Is.EqualTo(Encoding.ASCII));
            Assert.That(console.IsChannelA, Is.True);
            Assert.That(console.Sio, Is.SameAs(sio));
            Assert.That(console.CanAcceptInput, Is.True);
            Assert.That(console is IConsoleInputActivity, Is.True, "the adapter must expose RX activity for LEDs");
        }

        [Test]
        public void Chip_transmit_on_channelA_fires_OnByteOutput_with_correct_payload()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            byte? observed = null;
            int fires = 0;
            console.OnByteOutput += b => { observed = b; fires++; };

            sio.Write(AddrChAData, 0x48); // 'H' on channel A — data_write fires OnTransmitData(0, 0x48)

            Assert.That(fires, Is.EqualTo(1), "OnByteOutput must fire exactly once per chip TX on this channel");
            Assert.That(observed, Is.EqualTo((byte)0x48));
        }

        [Test]
        public void Channel_B_console_ignores_channelA_transmissions()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole chB = new Z80Sio2ChannelConsole(sio, channelA: false, "serial1");

            int fires = 0;
            chB.OnByteOutput += _ => fires++;

            sio.Write(AddrChAData, 0x55); // TX on channel A — must NOT fire serial1's event

            Assert.That(fires, Is.EqualTo(0), "channel-B port must not observe channel-A transmissions");
        }

        [Test]
        public void Channel_A_console_ignores_channelB_transmissions()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole chA = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            int fires = 0;
            chA.OnByteOutput += _ => fires++;

            sio.Write(AddrChBData, 0x55); // TX on channel B — must NOT fire serial0's event

            Assert.That(fires, Is.EqualTo(0), "channel-A port must not observe channel-B transmissions");
        }

        [Test]
        public void Both_channels_route_their_own_bytes_independently()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole chA = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            Z80Sio2ChannelConsole chB = new Z80Sio2ChannelConsole(sio, channelA: false, "serial1");

            List<byte> a = new List<byte>();
            List<byte> b = new List<byte>();
            chA.OnByteOutput += x => a.Add(x);
            chB.OnByteOutput += x => b.Add(x);

            sio.Write(AddrChAData, 0x10);
            sio.Write(AddrChBData, 0x20);
            sio.Write(AddrChAData, 0x11);

            Assert.That(a, Is.EqualTo(new byte[] { 0x10, 0x11 }));
            Assert.That(b, Is.EqualTo(new byte[] { 0x20 }));
        }

        [Test]
        public void TryWriteByte_returns_true_and_raises_OnByteInput()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            byte? rx = null;
            int fires = 0;
            console.OnByteInput += b => { rx = b; fires++; };

            bool accepted = console.TryWriteByte(0x41); // 'A'

            Assert.That(accepted, Is.True, "the port ring has room, so the write is accepted");
            Assert.That(fires, Is.EqualTo(1), "OnByteInput must fire once per accepted RX byte (for the RX LED)");
            Assert.That(rx, Is.EqualTo((byte)0x41));
        }

        [Test]
        public void TryWriteByte_only_queues_until_the_machine_thread_delivers()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.TryWriteByte(0x42), Is.True);
            Assert.That(console.PendingInputCount, Is.EqualTo(2), "the bytes wait in the port, not in the chip");
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.EqualTo(0), "nothing may reach the chip from the writer's thread");

            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(2));

            Assert.That(console.PendingInputCount, Is.EqualTo(0));
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.EqualTo(2), "delivery hands the bytes to the SIO");
            Assert.That(sio.PendingReceiveCount(CHANNEL.B), Is.EqualTo(0), "channel B stays untouched");
        }

        /// <summary>
        /// While the line is looped back, nothing the host sent reaches the chip. The bytes are
        /// held, not dropped, and arrive once the loop-back ends.
        /// </summary>
        /// <remarks>
        /// A terminal that loops its transmitter into its own receiver for a self test is not
        /// connected to the line while it does so. Delivering a host byte into the receiver there
        /// makes the firmware read someone else's character where it expects the one it just sent,
        /// and the self test fails. The TDV-2215 does this in its power-on test, driven by /BAC.
        /// </remarks>
        [Test]
        public void LineLoopback_holds_host_bytes_out_of_the_chip_and_releases_them_afterwards()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            console.LineLoopback = true;

            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.TryWriteByte(0x42), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0), "nothing is delivered while the line is looped back");
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.EqualTo(0), "the chip's receiver stays empty");
            Assert.That(console.PendingInputCount, Is.EqualTo(2), "and the bytes are held, not dropped");

            console.LineLoopback = false;

            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(2), "the held bytes arrive once the line is back");
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.EqualTo(2));
        }

        /// <summary>
        /// While the line is looped back, what the chip transmits does not leave the machine: it is
        /// looped into the machine's own receiver instead, which is the machine's job to wire.
        /// </summary>
        [Test]
        public void LineLoopback_keeps_transmitted_bytes_off_the_line()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            List<byte> sent = new List<byte>();
            console.OnByteOutput += b => sent.Add(b);

            console.LineLoopback = true;
            sio.Write(AddrChAData, 0x55);
            Assert.That(sent, Is.Empty, "the byte is looped back inside the machine, not put on the line");

            console.LineLoopback = false;
            sio.Write(AddrChAData, 0x2A);
            Assert.That(sent, Is.EqualTo(new List<byte> { 0x2A }), "and the line carries bytes again afterwards");
        }

        [Test]
        public void TryWriteByte_returns_false_only_when_the_port_ring_is_full()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            int accepted = 0;
            for (int i = 0; i < 100_000; i++)
            {
                if (console.TryWriteByte((byte)i)) accepted++;
                else break;
            }

            Assert.That(accepted, Is.GreaterThan(1000));
            Assert.That(console.CanAcceptInput, Is.False);
            Assert.That(console.TryWriteByte(0xFF), Is.False, "a full ring is the only back-pressure the writer sees");
        }

        [Test]
        public void TryWriteBytes_raises_OnByteInput_per_byte_in_order()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: false, "serial1");

            List<byte> rx = new List<byte>();
            console.OnByteInput += b => rx.Add(b);

            bool ok = console.TryWriteBytes(new byte[] { 0x01, 0x02, 0x03 });

            Assert.That(ok, Is.True);
            Assert.That(rx, Is.EqualTo(new byte[] { 0x01, 0x02, 0x03 }));
        }

        [Test]
        public void Dispose_unsubscribes_from_chip_transmit_event()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            int fires = 0;
            console.OnByteOutput += _ => fires++;

            sio.Write(AddrChAData, 0x11);
            Assert.That(fires, Is.EqualTo(1));

            console.Dispose();
            sio.Write(AddrChAData, 0x22);

            Assert.That(fires, Is.EqualTo(1), "after Dispose the port must not observe further chip TX events");
        }

        [Test]
        public void Dispose_is_idempotent()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            Assert.DoesNotThrow(() => { console.Dispose(); console.Dispose(); });
        }

        /// <summary>
        /// A host writing faster than the emulated line carries must not have its surplus pushed
        /// inside the chip, where the chip's own queue drops it with no counter reporting the
        /// loss. The backlog stays in the port, so the port can say it is full.
        /// </summary>
        [Test]
        public void DeliverQueuedInput_LeavesTheBacklogInThePort_RatherThanBuryingItInTheChip()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            for (int i = 0; i < 200; i++)
            {
                Assert.That(console.TryWriteByte((byte)('A' + (i % 26))), Is.True);
            }

            int delivered = console.DeliverQueuedInput();

            Assert.That(delivered, Is.LessThan(200), "the chip is not handed the whole burst");
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.LessThanOrEqualTo(16), "only a few bytes sit inside the chip");
            Assert.That(console.PendingInputCount, Is.EqualTo(200 - delivered), "the rest is still in the port, where it can be counted");
            Assert.That(delivered + console.PendingInputCount, Is.EqualTo(200), "and nothing was lost on the way");
        }

        /// <summary>
        /// A machine whose firmware uses DTR as its "ready to receive" signal releases DTR when its
        /// own buffer is filling. The port then holds what it has been given rather than pushing it
        /// into a chip that cannot take it, and hands it over when DTR comes back.
        /// </summary>
        [Test]
        public void HoldInputWhileDtrReleased_KeepsBytesBackUntilTheMachineIsReadyAgain()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            console.HoldInputWhileDtrReleased = true;

            // Nothing has driven DTR yet, so the hold must not bite: a machine that never uses the
            // signal would otherwise never be given anything.
            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "no DTR seen yet, so nothing is held back");

            // WR5 on channel A with DTR (bit 7) asserted, then released.
            sio.Write(1, 0x05);
            sio.Write(1, 0x80);
            Assert.That(console.GetSignal(ConsoleSignal.Dtr), Is.True);
            sio.Write(1, 0x05);
            sio.Write(1, 0x00);
            Assert.That(console.GetSignal(ConsoleSignal.Dtr), Is.False, "the machine says it is not ready");

            Assert.That(console.TryWriteByte(0x42), Is.True, "the port still takes the byte from the host");
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0), "but keeps it out of the chip");
            Assert.That(console.PendingInputCount, Is.EqualTo(1), "it waits in the port");

            sio.Write(1, 0x05);
            sio.Write(1, 0x80);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "and goes in once the machine is ready again");
            Assert.That(console.PendingInputCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A machine whose firmware uses XON/XOFF sends XOFF when its own buffer is filling. The
        /// port then holds what it has been given, so bytes already on their way cannot overflow
        /// the machine, and hands them over after XON. The XOFF still goes out to the host.
        /// </summary>
        [Test]
        public void HoldInputAfterXoff_KeepsBytesBackUntilXon()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            console.HoldInputAfterXoff = true;
            List<byte> sent = new List<byte>();
            console.OnByteOutput += b => sent.Add(b);

            sio.Write(AddrChAData, 0x13);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x13 }), "the XOFF still reaches the host");
            Assert.That(console.TryWriteByte(0x41), Is.True, "the port still takes the byte from the host");
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0), "but keeps it out of the chip");
            Assert.That(console.PendingInputCount, Is.EqualTo(1), "it waits in the port");

            sio.Write(AddrChAData, 0x11);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "and goes in after XON");
            Assert.That(console.PendingInputCount, Is.EqualTo(0));
        }

        /// <summary>
        /// With the hold off (the default), an XOFF from the machine holds nothing back.
        /// </summary>
        [Test]
        public void Xoff_HoldsNothingBack_WhenTheHoldIsOff()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");

            sio.Write(AddrChAData, 0x13);
            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1));
        }

        /// <summary>
        /// Turning the XOFF hold off lets waiting bytes go, so a host that goes away leaves no
        /// terminal stuck behind an XOFF nobody will answer.
        /// </summary>
        [Test]
        public void HoldInputAfterXoff_TurnedOff_ReleasesTheHold()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            console.HoldInputAfterXoff = true;
            sio.Write(AddrChAData, 0x13);
            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0));

            console.HoldInputAfterXoff = false;
            console.HoldInputAfterXoff = true;
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "the old XOFF is forgotten");
        }

        /// <summary>
        /// A machine whose firmware uses RTS as its "ready to receive" signal releases RTS when its
        /// buffer is filling; the port holds bytes back until RTS is asserted again.
        /// </summary>
        [Test]
        public void HoldInputWhileRtsReleased_KeepsBytesBackUntilTheMachineIsReadyAgain()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            console.HoldInputWhileRtsReleased = true;

            Assert.That(console.TryWriteByte(0x41), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "no RTS seen yet, so nothing is held back");

            // WR5 on channel A with RTS (bit 1) asserted, then released.
            sio.Write(1, 0x05);
            sio.Write(1, 0x02);
            Assert.That(console.GetSignal(ConsoleSignal.Rts), Is.True);
            sio.Write(1, 0x05);
            sio.Write(1, 0x00);
            Assert.That(console.GetSignal(ConsoleSignal.Rts), Is.False);

            Assert.That(console.TryWriteByte(0x42), Is.True);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0), "held while RTS is released");

            sio.Write(1, 0x05);
            sio.Write(1, 0x02);
            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(1), "and given once RTS is back");
        }

        [Test]
        public void TheHandOffRing_IsAsBigAsTheMachineAskedFor()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0", bufferSize: 4000);

            int accepted = 0;
            while (console.TryWriteByte(0x41))
            {
                accepted++;
                if (accepted > 8192) break;
            }

            // MachineConsole rounds the size up to a power of two, so 4000 becomes 4096.
            Assert.That(accepted, Is.EqualTo(4096), "the port holds what it was built to hold");
            Assert.That(console.CanAcceptInput, Is.False, "and then says it is full");
        }

        // RR0 of channel A. The chip latches RR0's external bits at the first input change until
        // the CPU issues "reset external/status interrupts" (WR0 command 0x10), so do what the
        // firmware's handler does before reading.
        private static byte ReadRR0A(Z80SIO2 sio)
        {
            sio.Write(1, 0x10);
            return sio.Read(1);
        }
        private const byte Rr0Dcd = 0x08;
        private const byte Rr0Cts = 0x20;

        [Test]
        public void SetSignal_only_queues_until_the_machine_thread_delivers_then_moves_DCD_and_CTS_into_the_chip()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            List<string> changes = new List<string>();
            console.OnSignalChanged += (signal, asserted) => changes.Add(signal + "=" + asserted);

            console.SetSignal(ConsoleSignal.Dcd, false);
            console.SetSignal(ConsoleSignal.Cts, false);
            Assert.That(changes, Is.Empty, "a request is parked until the machine thread delivers");
            console.DeliverQueuedInput();
            Assert.That(ReadRR0A(sio) & (Rr0Dcd | Rr0Cts), Is.EqualTo(0), "both inputs inactive in RR0");
            Assert.That(console.GetSignal(ConsoleSignal.Dcd), Is.False);
            Assert.That(console.GetSignal(ConsoleSignal.Cts), Is.False);
            changes.Clear();

            console.SetSignal(ConsoleSignal.Dcd, true);
            console.SetSignal(ConsoleSignal.Cts, true);
            Assert.That(ReadRR0A(sio) & (Rr0Dcd | Rr0Cts), Is.EqualTo(0), "still nothing in the chip before delivery");
            console.DeliverQueuedInput();
            Assert.That(ReadRR0A(sio) & (Rr0Dcd | Rr0Cts), Is.EqualTo(Rr0Dcd | Rr0Cts), "both active in RR0 after delivery");
            Assert.That(changes, Is.EqualTo(new[] { "Cts=True", "Dcd=True" }), "CTS is applied before DCD");
            Assert.That(console.GetSignal(ConsoleSignal.Dcd), Is.True);
            Assert.That(console.GetSignal(ConsoleSignal.Cts), Is.True);

            Assert.That(console.DeliverQueuedInput(), Is.EqualTo(0), "a delivery with nothing new changes nothing");
            Assert.That(changes.Count, Is.EqualTo(2));
        }

        [Test]
        public void SetSignal_ignores_what_is_not_a_chip_input()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole console = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            int fires = 0;
            console.OnSignalChanged += (signal, asserted) => fires++;
            console.SetSignal(ConsoleSignal.Dtr, true);
            console.SetSignal(ConsoleSignal.Dsr, true);
            console.SetSignal(ConsoleSignal.Ri, true);
            console.DeliverQueuedInput();
            Assert.That(fires, Is.EqualTo(0));
            Assert.That(console.GetSignal(ConsoleSignal.Dsr), Is.False);
            Assert.That(console.GetSignal(ConsoleSignal.Ri), Is.False);
        }

        [Test]
        public void OnSignalChanged_reports_the_chips_DTR_and_RTS_outputs_for_this_channel_only()
        {
            Z80SIO2 sio = NewSio();
            Z80Sio2ChannelConsole chA = new Z80Sio2ChannelConsole(sio, channelA: true, "serial0");
            Z80Sio2ChannelConsole chB = new Z80Sio2ChannelConsole(sio, channelA: false, "serial1");
            List<string> changesA = new List<string>();
            List<string> changesB = new List<string>();
            chA.OnSignalChanged += (signal, asserted) => changesA.Add(signal + "=" + asserted);
            chB.OnSignalChanged += (signal, asserted) => changesB.Add(signal + "=" + asserted);

            // WR5 on channel A: DTR (bit 7) and RTS (bit 1) asserted.
            sio.Write(1, 0x05);
            sio.Write(1, 0x82);
            Assert.That(chA.GetSignal(ConsoleSignal.Dtr), Is.True);
            Assert.That(chA.GetSignal(ConsoleSignal.Rts), Is.True);
            Assert.That(changesA, Does.Contain("Dtr=True").And.Contain("Rts=True"));
            Assert.That(changesB, Is.Empty, "channel B's port does not see channel A's pins");

            // Drop DTR only.
            changesA.Clear();
            sio.Write(1, 0x05);
            sio.Write(1, 0x02);
            Assert.That(chA.GetSignal(ConsoleSignal.Dtr), Is.False);
            Assert.That(chA.GetSignal(ConsoleSignal.Rts), Is.True);
            Assert.That(changesA, Is.EqualTo(new[] { "Dtr=False" }));
        }
    }
}
