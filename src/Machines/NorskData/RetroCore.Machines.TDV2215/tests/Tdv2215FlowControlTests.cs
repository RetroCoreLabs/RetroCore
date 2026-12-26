//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Adapters.Console.Zilog;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// How the terminal asks a host to stop sending, and what the host line's buffer does while it
    /// has not been asked.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the terminal's DTR comes from</b></para>
    /// The firmware drives DTR and RTS together through the routine at ROM 0x0E8C, reached by the
    /// vector at 0x00DC, and the only caller is the line-state code in U33 at 0x4057: it passes
    /// the DTR and RTS bits out of the state table at 0x387E. So DTR is whatever the terminal's
    /// line state says it should be, and its setup memory is one of the inputs to that state.
    /// <para><b>Why the port honours it whenever a host is attached</b></para>
    /// The pin is the terminal saying whether it can take more, and it only means that while there
    /// is a host on the line to be told. With nothing attached the terminal drives DTR for its own
    /// reasons and must still be given whatever is written to it, so the hold follows the cable
    /// rather than a preference: on when carrier comes up, off when it goes away.
    /// <para><b>The terminal also has XON/XOFF</b></para>
    /// ROM 0x02F2 transmits XOFF once 190 characters are waiting and 0x0F3F transmits XON when it
    /// has caught up, when the Communication Handshake switch is on.
    /// </remarks>
    [TestFixture]
    public class Tdv2215FlowControlTests
    {
        /// <summary>
        /// RAM holding the handshake setting the setup menu writes. Non-zero enables XON/XOFF.
        /// </summary>
        private const ushort HandshakeCell = 0x5F13;

        /// <summary>
        /// The RAM cell the firmware compares against 190 at ROM 0x02F9 before it transmits XOFF.
        /// Printed by the test below as a diagnostic. What it counts has not been verified here,
        /// so nothing asserts on its value.
        /// </summary>
        private const ushort ReceiveCountCell = 0x5D2E;

        private const byte Xon = 0x11;
        private const byte Xoff = 0x13;

        private static TDV2215Machine Booted()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(6_000_000);
            return machine;
        }

        [Test]
        public void TheHostLineBuffer_HoldsTheFourThousandBytesItWasBuiltFor()
        {
            TDV2215Machine machine = Booted();
            Z80Sio2ChannelConsole port = (Z80Sio2ChannelConsole)((IConsoleHost)machine).PrimaryConsole;

            int accepted = 0;
            while (port.TryWriteByte((byte)'x'))
            {
                accepted++;
                if (accepted > 20_000) break;
            }

            // 4000 is rounded up to a power of two by the ring, and the chip is holding a few.
            Assert.That(accepted, Is.InRange(4000, 4104), "the host line holds about 4000 bytes");
            Assert.That(port.CanAcceptInput, Is.False, "and then says so rather than losing what comes next");
        }

        [Test]
        public void AFullBuffer_RefusesRatherThanLosingBytes()
        {
            TDV2215Machine machine = Booted();
            Z80Sio2ChannelConsole port = (Z80Sio2ChannelConsole)((IConsoleHost)machine).PrimaryConsole;
            while (port.TryWriteByte((byte)'x'))
            {
                // fill it
            }

            Assert.That(port.TryWriteByte((byte)'!'), Is.False,
                "a refusal is what tells a transport to wait; a silent true would lose the byte");
        }

        /// <summary>
        /// While a host is on the line the port feeds the terminal only when its DTR says it can
        /// take more. That is what the buffer is for: the surplus waits in it rather than being
        /// pushed at a terminal that has said no.
        /// </summary>
        [Test]
        public void WithAHostOnTheLine_ThePortFeedsTheTerminalOnlyWhileItHoldsDtr()
        {
            TDV2215Machine machine = Booted();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            Z80Sio2ChannelConsole port = (Z80Sio2ChannelConsole)line;
            // What the machine does for itself once carrier is up; done here directly so the test
            // is about the gate rather than about the cable's timing.
            port.HoldInputWhileDtrReleased = true;

            // WR5 on channel A: assert DTR, then release it.
            machine.Sio.Write(1, 0x05);
            machine.Sio.Write(1, 0x80);
            Assert.That(port.GetSignal(ConsoleSignal.Dtr), Is.True);
            machine.Sio.Write(1, 0x05);
            machine.Sio.Write(1, 0x00);
            Assert.That(port.GetSignal(ConsoleSignal.Dtr), Is.False);

            Assert.That(line.TryWriteByte((byte)'A'), Is.True, "the port still takes it from the host");
            Assert.That(port.DeliverQueuedInput(), Is.EqualTo(0), "but keeps it out of the chip");

            machine.Sio.Write(1, 0x05);
            machine.Sio.Write(1, 0x80);
            Assert.That(port.DeliverQueuedInput(), Is.EqualTo(1), "and hands it over when DTR comes back");
        }
        /// <summary>
        /// The terminal never asks the host to stop, because it is never behind. Its own line
        /// carries bytes at the speed its setup selects and the emulated SIO releases them at
        /// exactly that speed, so the firmware keeps up by construction: its receive buffer stays
        /// near empty, never reaches the 190 characters that would make it transmit XOFF, and it
        /// never releases DTR either.
        /// </summary>
        /// <remarks>
        /// This is the measurement that explains the whole thing. A host at 115200 into a terminal
        /// whose line runs at 9600 does not make the terminal complain; the surplus never reaches
        /// the terminal at all, it piles up in the host line's buffer here. So nothing the terminal
        /// can say will slow that host down. The host has to be slowed at the wire: set it to the
        /// terminal's speed, or open the port with rtscts so the driver stops it
        /// (serial:COM11:115200:7E1:rtscts).
        /// </remarks>
        [Test]
        public void FedFasterThanItsLine_TheSurplusWaitsInTheBuffer_AndTheTerminalNeverComplains()
        {
            TDV2215Machine machine = Booted();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            Z80Sio2ChannelConsole port = (Z80Sio2ChannelConsole)line;

            // The Communication Handshake switch on, so the firmware would send XOFF if it could.
            machine.MemoryMap.WriteByte(HandshakeCell, 1);
            bool dtrAtStart = port.GetSignal(ConsoleSignal.Dtr);

            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            // A burst far past the firmware's 190-character threshold, handed over at once.
            for (int i = 0; i < 2000; i++)
            {
                line.TryWriteByte((byte)('A' + (i % 26)));
            }
            int waitingAtOnce = port.PendingInputCount;
            machine.Run(200_000);

            TestContext.Out.WriteLine("waiting in the port: " + waitingAtOnce
                + ", still waiting: " + port.PendingInputCount
                + ", RAM 0x5D2E reads 0x" + machine.MemoryMap.PeekByte(ReceiveCountCell).ToString("X2")
                + ", terminal sent: " + sent.ToString());

            Assert.That(waitingAtOnce, Is.GreaterThan(1000), "the burst waits in the host line's buffer");
            Assert.That(port.PendingInputCount, Is.GreaterThan(0),
                "and is still waiting after the machine has run, because the line only carries so much");
            Assert.That(sent.ToString(), Does.Not.Contain(Xoff.ToString("X2")),
                "so it never transmits XOFF, and no host can be slowed by it");
            Assert.That(port.GetSignal(ConsoleSignal.Dtr), Is.EqualTo(dtrAtStart),
                "and it never releases DTR either: this firmware has no DTR flow control");
        }
    }
}
