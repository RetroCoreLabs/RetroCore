//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Buses.Econet;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// End-to-end Econet integration: two BBC machines on one <see cref="EconetBus"/>
    /// exchange a frame through their MC6854 ADLCs (driven at the SHEILA register level,
    /// no ROM needed). Proves the chip ↔ controller ↔ bus wiring works both ways.
    /// </summary>
    [TestFixture]
    public class BbcEconetTests
    {
        // ADLC registers behind SHEILA at $FEA0.
        private const uint Cr1 = 0xFEA0;   // write CR1 / read SR1
        private const uint Cr2 = 0xFEA1;   // write CR2 (AC=0)
        private const uint Fifo = 0xFEA2;  // Tx continue / Rx
        private const uint FifoLast = 0xFEA3; // Tx last (AC=0) → close frame

        private const byte Sr1Rda = 0x01;
        private const byte Cr2Rts = 0x80;

        /// <summary>Drive an ADLC (via SHEILA) to transmit one frame, closing it on the last byte.</summary>
        private static void TransmitFrame(BBCMicroMachine m, byte[] frame)
        {
            m.Bus.WriteMemory(Cr1, 0x00);     // CR1 = 0 → clear Rx/Tx reset, AC = 0
            m.Bus.WriteMemory(Cr2, Cr2Rts);   // CR2 = RTS → transmitter ready
            for (int i = 0; i < frame.Length - 1; i++)
                m.Bus.WriteMemory(Fifo, frame[i]);
            m.Bus.WriteMemory(FifoLast, frame[frame.Length - 1]);   // last byte → close + send
        }

        [Test]
        public void TwoMachines_OnSharedBus_ExchangeAFrame()
        {
            BBCMicroMachine a = new BBCMicroMachine();
            BBCMicroMachine b = new BBCMicroMachine();
            a.EconetStation.StationNumber = 1;
            b.EconetStation.StationNumber = 2;

            EconetBus bus = new EconetBus();
            bus.AddDevice(a.EconetStation);
            bus.AddDevice(b.EconetStation);

            // Enable B's receiver (clear the power-on Rx reset) before the frame arrives.
            b.Bus.WriteMemory(Cr1, 0x00);

            // A sends a scout-style frame addressed to station 2.
            byte[] frame = { 2, 0, 1, 0, 0x80, 0x99 };   // dest-stn, dest-net, src-stn, src-net, control, port
            TransmitFrame(a, frame);

            // B's ADLC received it: RDA asserts, and the bytes read back intact.
            Assert.That((b.Bus.ReadMemory(Cr1) & Sr1Rda), Is.Not.EqualTo(0), "station 2's ADLC has data available");
            byte[] got = new byte[frame.Length];
            for (int i = 0; i < frame.Length; i++) got[i] = b.Bus.ReadMemory(Fifo);
            Assert.That(got, Is.EqualTo(frame), "the whole frame crossed the bus intact");

            // The sender did not receive its own frame.
            Assert.That((a.Bus.ReadMemory(Cr1) & Sr1Rda), Is.EqualTo(0), "the sender's receiver stays empty");
        }

        /// <summary>
        /// The bus trace records a frame two BBCs exchange through their ADLCs: who sent it to
        /// whom, its length, and its control and port bytes.
        /// </summary>
        [Test]
        public void TwoMachines_FrameOnTheBus_IsInTheBusTrace()
        {
            BBCMicroMachine a = new BBCMicroMachine();
            BBCMicroMachine b = new BBCMicroMachine();
            a.EconetStation.StationNumber = 1;
            b.EconetStation.StationNumber = 2;
            EconetBus bus = new EconetBus();
            bus.AddDevice(a.EconetStation);
            bus.AddDevice(b.EconetStation);
            RetroCore.Abstractions.Diagnostics.IBusTraceSource trace = bus.GetBusTrace("Econet", null);
            trace.SetTracing(true);
            b.Bus.WriteMemory(Cr1, 0x00);

            TransmitFrame(a, new byte[] { 2, 0, 1, 0, 0x80, 0x99 });

            Assert.That(trace.Recorder.Count, Is.EqualTo(1));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Is.EqualTo("station 1 to station 2: scout, 6 bytes, control 80h, port 99h"));
        }

        [Test]
        public void Broadcast_ReachesEveryOtherStation()
        {
            BBCMicroMachine a = new BBCMicroMachine();
            BBCMicroMachine b = new BBCMicroMachine();
            BBCMicroMachine c = new BBCMicroMachine();
            a.EconetStation.StationNumber = 1;
            b.EconetStation.StationNumber = 2;
            c.EconetStation.StationNumber = 3;

            EconetBus bus = new EconetBus();
            bus.AddDevice(a.EconetStation);
            bus.AddDevice(b.EconetStation);
            bus.AddDevice(c.EconetStation);

            b.Bus.WriteMemory(Cr1, 0x00);   // enable receivers
            c.Bus.WriteMemory(Cr1, 0x00);

            TransmitFrame(a, new byte[] { 255, 0, 1, 0, 0x80, 0x99 });   // broadcast

            Assert.That((b.Bus.ReadMemory(Cr1) & Sr1Rda), Is.Not.EqualTo(0), "broadcast reached station 2");
            Assert.That((c.Bus.ReadMemory(Cr1) & Sr1Rda), Is.Not.EqualTo(0), "broadcast reached station 3");
        }

        [Test]
        public void InboundFrame_RaisesAdlcIrq_WhenReceiveInterruptEnabled()
        {
            BBCMicroMachine a = new BBCMicroMachine();
            BBCMicroMachine b = new BBCMicroMachine();
            a.EconetStation.StationNumber = 1;
            b.EconetStation.StationNumber = 2;

            EconetBus bus = new EconetBus();
            bus.AddDevice(a.EconetStation);
            bus.AddDevice(b.EconetStation);

            // B: clear resets AND enable the receive interrupt (CR1 bit 1 = RIE).
            b.Bus.WriteMemory(Cr1, 0x02);

            TransmitFrame(a, new byte[] { 2, 0, 1, 0, 0x80, 0x99 });

            Assert.That(b.Adlc.IrqAsserted, Is.True, "an inbound frame with RIE asserts the ADLC IRQ");
        }

        /// <summary>
        /// End-to-end over REAL UDP: two machines, each joined to the network with an
        /// <see cref="EconetUdpLink"/> on its own loopback port (BeebEm raw mode — the format a
        /// BeebEm peer in native mode speaks). A frame one machine's ADLC transmits to the other
        /// goes out as a UDP datagram and is injected into the remote ADLC. This is the host
        /// wiring that makes Econet usable off-box (point a peer's map entry at a BeebEm host).
        /// </summary>
        [Test]
        [Timeout(20_000)]
        public void TwoMachines_ExchangeFrame_OverRealUdp_BeebEmRawMode()
        {
            BBCMicroMachine a = new BBCMicroMachine();
            BBCMicroMachine b = new BBCMicroMachine();
            a.EconetStation.StationNumber = 1;
            b.EconetStation.StationNumber = 2;

            using EconetUdpLink linkA = new EconetUdpLink(a.EconetStation, 0, EconetWireFormat.BeebEmRaw);
            using EconetUdpLink linkB = new EconetUdpLink(b.EconetStation, 0, EconetWireFormat.BeebEmRaw);
            linkA.MapStation(2, new AunEndpoint("127.0.0.1", linkB.LocalPort));
            linkB.MapStation(1, new AunEndpoint("127.0.0.1", linkA.LocalPort));

            // Enable B's receiver before the frame arrives.
            b.Bus.WriteMemory(Cr1, 0x00);

            // A transmits a frame addressed to (remote) station 2 → out over UDP.
            byte[] frame = { 2, 0, 1, 0, 0x80, 0x99 };
            TransmitFrame(a, frame);

            // Pump both links until B's ADLC reports data available, or time out.
            bool received = false;
            for (int i = 0; i < 1000 && !received; i++)
            {
                linkA.Poll();
                linkB.Poll();
                if ((b.Bus.ReadMemory(Cr1) & Sr1Rda) != 0) received = true;
                else Thread.Sleep(2);
            }

            Assert.That(received, Is.True, "the frame reached station 2 over real UDP (BeebEm raw mode)");
            byte[] got = new byte[frame.Length];
            for (int i = 0; i < frame.Length; i++) got[i] = b.Bus.ReadMemory(Fifo);
            Assert.That(got, Is.EqualTo(frame), "the whole frame crossed the UDP link intact");
        }
    }
}
