//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Amd.Tests
{
    /// <summary>
    /// The parts of the Am7990 LANCE a host board chooses or listens to: the byte order of the
    /// register ports, the form of a sent frame, the station address, the receive event, the
    /// receive counters, and what a reset and a transmit demand do to the lines the board sees.
    /// </summary>
    [TestFixture]
    public class Am7990LanceHostWiringTests
    {
        // CSR0 flag values, encoded numerically — the chip's enums are internal.
        const ushort CSR0_INIT = 0x0001;
        const ushort CSR0_STRT = 0x0002;
        const ushort CSR0_STOP = 0x0004;
        const ushort CSR0_TDMD = 0x0008;
        const ushort CSR0_INEA = 0x0040;
        const ushort CSR0_IDON = 0x0100;

        const uint LANCE_BASE = 0x120000;
        const uint InitBlockAddr = 0x1000;
        const uint TxRingAddr = 0x2000;
        const uint RxRingAddr = 0x3000;
        const uint TxBufAddr = 0x4000;
        const uint RxBufAddr = 0x5000;

        // Backing RAM for the LANCE DMA callbacks.
        byte[] _ram = null!;
        Am7990Lance _lance = null!;

        [SetUp]
        public void SetUp()
        {
            _ram = new byte[256 * 1024];
            _lance = new Am7990Lance(LANCE_BASE, 4, "LANCE Test");
            _lance.DmaIn = DmaRead;
            _lance.DmaOut = DmaWrite;
        }

        // ── DMA helpers (16-bit word, little-endian inside the RAM array) ──

        private ushort DmaRead(uint addr)
            => (ushort)(_ram[addr & 0x3FFFF] | (_ram[(addr + 1) & 0x3FFFF] << 8));

        private void DmaWrite(uint addr, ushort val)
        {
            _ram[addr & 0x3FFFF] = (byte)(val & 0xFF);
            _ram[(addr + 1) & 0x3FFFF] = (byte)(val >> 8);
        }

        // ── CSR access, little-endian host: even address = low byte ──

        private void WriteRDP(ushort value)
        {
            _lance.Write(LANCE_BASE + 0, (byte)(value & 0xFF));
            _lance.Write(LANCE_BASE + 1, (byte)(value >> 8));
        }

        private ushort ReadRDP()
        {
            byte lo = _lance.Read(LANCE_BASE + 0);
            byte hi = _lance.Read(LANCE_BASE + 1);
            return (ushort)((hi << 8) | lo);
        }

        private void SelectCSR(int csrNum)
        {
            _lance.Write(LANCE_BASE + 2, (byte)(csrNum & 0xFF));
            _lance.Write(LANCE_BASE + 3, 0);
        }

        // Init block with the station address, one receive and one transmit descriptor, then
        // INIT and STRT: receiver and transmitter on.
        private void BringUpRxTx(byte[] mac)
        {
            DmaWrite(InitBlockAddr + 0x00, 0);
            DmaWrite(InitBlockAddr + 0x02, (ushort)(mac[0] | (mac[1] << 8)));
            DmaWrite(InitBlockAddr + 0x04, (ushort)(mac[2] | (mac[3] << 8)));
            DmaWrite(InitBlockAddr + 0x06, (ushort)(mac[4] | (mac[5] << 8)));
            DmaWrite(InitBlockAddr + 0x10, (ushort)(RxRingAddr & 0xFFFF));
            DmaWrite(InitBlockAddr + 0x12, (ushort)((RxRingAddr >> 16) & 0xFF));
            DmaWrite(InitBlockAddr + 0x14, (ushort)(TxRingAddr & 0xFFFF));
            DmaWrite(InitBlockAddr + 0x16, (ushort)((TxRingAddr >> 16) & 0xFF));

            // RX descriptor: OWN=1, 256-byte buffer.
            DmaWrite(RxRingAddr + 0, (ushort)(RxBufAddr & 0xFFFF));
            DmaWrite(RxRingAddr + 2, (ushort)(0x8000 | ((RxBufAddr >> 16) & 0xFF)));
            DmaWrite(RxRingAddr + 4, unchecked((ushort)((-256) & 0x0FFF | 0xF000)));
            DmaWrite(RxRingAddr + 6, 0x0000);

            // TX descriptor: OWN=0.
            DmaWrite(TxRingAddr + 0, (ushort)(TxBufAddr & 0xFFFF));
            DmaWrite(TxRingAddr + 2, (ushort)((TxBufAddr >> 16) & 0xFF));
            DmaWrite(TxRingAddr + 4, unchecked((ushort)((-64) & 0x0FFF | 0xF000)));
            DmaWrite(TxRingAddr + 6, 0x0000);

            SelectCSR(0); WriteRDP(CSR0_STOP);
            SelectCSR(1); WriteRDP((ushort)(InitBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((InitBlockAddr >> 16) & 0xFF));
            SelectCSR(3); WriteRDP(0x0000);
            SelectCSR(0); WriteRDP(CSR0_INIT);
            Assert.That(ReadRDP() & CSR0_IDON, Is.Not.EqualTo(0), "set-up: INIT must reach IDON");
            WriteRDP(CSR0_IDON);
            WriteRDP(CSR0_STRT);
        }

        private static byte[] FrameTo(byte[] destination, int length)
        {
            byte[] frame = new byte[length];
            for (int i = 0; i < 6; i++) frame[i] = destination[i];
            for (int i = 0; i < 6; i++) frame[6 + i] = (byte)(0x10 + i);
            frame[12] = 0x08; frame[13] = 0x00;
            for (int i = 14; i < length; i++) frame[i] = (byte)i;
            return frame;
        }

        // ── Byte order of the register ports ──

        /// <summary>
        /// With the byte lanes swapped (a big-endian host such as a 68000), the byte at the even
        /// address is the high byte of the register word, on write and on read.
        /// </summary>
        [Test]
        public void SwapByteLanes_EvenAddressCarriesTheHighByte()
        {
            _lance.SwapByteLanes = true;

            // RAP = 0x0001 as a 68000 MOVE.W writes it: high byte at the even address.
            _lance.Write(LANCE_BASE + 2, 0x00);
            _lance.Write(LANCE_BASE + 3, 0x01);
            // CSR1 = 0x1234 the same way (the chip is stopped, so CSR1 can be written).
            _lance.Write(LANCE_BASE + 0, 0x12);
            _lance.Write(LANCE_BASE + 1, 0x34);

            Assert.That(_lance.PeekIndirectRegister16(0, 1), Is.EqualTo(0x1234), "CSR1 holds the word as written");
            Assert.That(_lance.Read(LANCE_BASE + 0), Is.EqualTo(0x12), "even address reads the high byte");
            Assert.That(_lance.Read(LANCE_BASE + 1), Is.EqualTo(0x34), "odd address reads the low byte");
        }

        /// <summary>
        /// Without the swap (the default) the same four writes select CSR0, not CSR1: the default
        /// is the little-endian order.
        /// </summary>
        [Test]
        public void SwapByteLanes_DefaultIsOff_EvenAddressCarriesTheLowByte()
        {
            Assert.That(_lance.SwapByteLanes, Is.False);

            SelectCSR(1);
            WriteRDP(0x1234);

            Assert.That(_lance.PeekIndirectRegister16(0, 1), Is.EqualTo(0x1234));
            Assert.That(_lance.Read(LANCE_BASE + 0), Is.EqualTo(0x34), "even address reads the low byte");
            Assert.That(_lance.Read(LANCE_BASE + 1), Is.EqualTo(0x12), "odd address reads the high byte");
        }

        // ── Reset and the interrupt line ──

        /// <summary>
        /// A STOP written while the interrupt line is up drops the line and tells the board, so
        /// the board does not keep its CPU level asserted.
        /// </summary>
        [Test]
        public void Stop_WhileTheInterruptLineIsUp_TellsTheBoardTheLineDropped()
        {
            DmaWrite(InitBlockAddr + 0x00, 0x0002); // MODE = DTX
            SelectCSR(1); WriteRDP((ushort)(InitBlockAddr & 0xFFFF));
            SelectCSR(2); WriteRDP((ushort)((InitBlockAddr >> 16) & 0xFF));
            SelectCSR(0); WriteRDP(CSR0_INIT);
            WriteRDP(CSR0_IDON);
            WriteRDP(CSR0_INEA);

            List<bool> lineStates = new List<bool>();
            _lance.OnLANCEIRQ += () => lineStates.Add(_lance.IsInterruptActive);

            _lance.SimulateMemoryError();
            Assert.That(lineStates, Is.EqualTo(new[] { true }), "set-up: the memory error raises the line once");

            WriteRDP(CSR0_STOP);

            Assert.That(lineStates, Is.EqualTo(new[] { true, false }), "the STOP reports the line going down");
        }

        // ── Transmit demand ──

        /// <summary>
        /// TDMD written to a stopped chip reads back clear.
        /// </summary>
        /// <remarks>
        /// Am79C90 data sheet (AMD, publication 17881), CSR0 bit 03: "TDMD is WRITE WITH ONE ONLY
        /// and is cleared by the microcode after it is used. ... It is also cleared by RESET or by
        /// setting the STOP bit."
        /// </remarks>
        [Test]
        public void Tdmd_WrittenToAStoppedChip_ReadsBackClear()
        {
            SelectCSR(0);
            Assert.That(ReadRDP() & CSR0_STOP, Is.Not.EqualTo(0), "set-up: the chip is stopped");

            WriteRDP(CSR0_TDMD);

            Assert.That(ReadRDP() & CSR0_TDMD, Is.EqualTo(0));
        }

        // ── The form of a sent frame ──

        private int SendFortyBytes()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x77, 0x88, 0x99 };
            BringUpRxTx(mac);
            for (int i = 0; i < 40; i++) _ram[TxBufAddr + i] = (byte)(0x30 + i);
            DmaWrite(TxRingAddr + 2, (ushort)(0x8000 | 0x0300 | ((TxBufAddr >> 16) & 0xFF)));
            DmaWrite(TxRingAddr + 4, unchecked((ushort)((-40) & 0x0FFF | 0xF000)));

            int sentLength = -1;
            _lance.OnPacketTransmit += (pkt, len) => sentLength = len;
            SelectCSR(0); WriteRDP(CSR0_TDMD);
            _lance.Tick();
            return sentLength;
        }

        /// <summary>
        /// By default the transmit event carries the frame with the FCS the chip appended.
        /// </summary>
        [Test]
        public void TransmitEvent_ByDefault_CarriesTheFrameWithItsFcs()
        {
            Assert.That(_lance.TransmitEventIncludesFcs, Is.True);
            Assert.That(SendFortyBytes(), Is.EqualTo(44), "40 byte frame + 4 byte FCS");
        }

        /// <summary>
        /// With the option off the transmit event carries the frame without the appended FCS.
        /// </summary>
        [Test]
        public void TransmitEvent_WithFcsOff_CarriesTheFrameWithoutTheFcs()
        {
            _lance.TransmitEventIncludesFcs = false;
            Assert.That(SendFortyBytes(), Is.EqualTo(40), "the 40 bytes of the frame only");
        }

        // ── Station address ──

        /// <summary>
        /// Loading the init block reports the new station address; a STOP reports it cleared.
        /// </summary>
        [Test]
        public void StationAddress_IsReported_WhenTheInitBlockLoadsIt_AndWhenAStopClearsIt()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            byte[] none = new byte[6];
            List<byte[]> before = new List<byte[]>();
            List<byte[]> after = new List<byte[]>();
            _lance.OnPhysicalAddressChanged += (oldAddress, newAddress) => { before.Add(oldAddress); after.Add(newAddress); };

            Assert.That(_lance.GetPhysicalAddress(), Is.EqualTo(none), "no address before the guest loads one");

            BringUpRxTx(mac);

            Assert.That(after.Count, Is.EqualTo(1), "one report for the init block");
            Assert.That(before[0], Is.EqualTo(none));
            Assert.That(after[0], Is.EqualTo(mac));
            Assert.That(_lance.GetPhysicalAddress(), Is.EqualTo(mac));

            SelectCSR(0); WriteRDP(CSR0_STOP);

            Assert.That(after.Count, Is.EqualTo(2), "one more report for the STOP");
            Assert.That(before[1], Is.EqualTo(mac));
            Assert.That(after[1], Is.EqualTo(none));
        }

        /// <summary>
        /// Loading the same station address again reports nothing.
        /// </summary>
        [Test]
        public void StationAddress_LoadedAgainUnchanged_IsNotReported()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            BringUpRxTx(mac);
            int reports = 0;
            _lance.OnPhysicalAddressChanged += (oldAddress, newAddress) => reports++;

            // INIT again without a STOP in between is refused by the chip, so stop first: that
            // is one report (address cleared), and the same address loaded again is the second.
            SelectCSR(0); WriteRDP(CSR0_STOP);
            BringUpRxTx(mac);

            Assert.That(reports, Is.EqualTo(2), "cleared by the STOP, loaded by the INIT; nothing else");
        }

        // ── Receive event and counters ──

        /// <summary>
        /// A frame handed to the chip by a network is reported as it was delivered, before the
        /// address filter and before the chip appends the FCS.
        /// </summary>
        [Test]
        public void ReceiveEvent_CarriesTheFrameAsTheNetworkDeliveredIt()
        {
            byte[] other = { 0x02, 0x00, 0x00, 0x00, 0x00, 0x99 };
            byte[] frame = FrameTo(other, 60);
            byte[]? seen = null;
            int seenLength = -1;
            _lance.OnPacketReceive += (data, length) => { seen = data; seenLength = length; };

            _lance.EnqueueReceivedPacket(frame, frame.Length);

            Assert.That(seen, Is.SameAs(frame));
            Assert.That(seenLength, Is.EqualTo(60));
        }

        /// <summary>
        /// The four receive counters: receiver off, accepted, filtered out, and no buffer.
        /// </summary>
        [Test]
        public void ReceiveCounters_CountReceiverOff_Accepted_Filtered_AndMissed()
        {
            byte[] mac = { 0x08, 0x00, 0x20, 0x11, 0x22, 0x33 };
            byte[] other = { 0x02, 0x00, 0x00, 0x00, 0x00, 0x99 };

            // Receiver off: the chip is stopped.
            _lance.EnqueueReceivedPacket(FrameTo(mac, 60), 60);
            TakeOneFrame();
            Assert.That(_lance.RxDroppedRxOff, Is.EqualTo(1), "receiver off");

            BringUpRxTx(mac);

            // For this station, and the one receive descriptor is the chip's: accepted.
            _lance.EnqueueReceivedPacket(FrameTo(mac, 60), 60);
            TakeOneFrame();
            Assert.That(_lance.RxAccepted, Is.EqualTo(1), "accepted");

            // For another station: filtered out.
            _lance.EnqueueReceivedPacket(FrameTo(other, 60), 60);
            TakeOneFrame();
            Assert.That(_lance.RxFiltered, Is.EqualTo(1), "filtered");

            // For this station again, but the one descriptor now belongs to the host: missed.
            _lance.EnqueueReceivedPacket(FrameTo(mac, 60), 60);
            TakeOneFrame();
            Assert.That(_lance.RxMissed, Is.EqualTo(1), "missed");

            Assert.That(_lance.RxDroppedRxOff, Is.EqualTo(1));
            Assert.That(_lance.RxAccepted, Is.EqualTo(1));
            Assert.That(_lance.RxFiltered, Is.EqualTo(1));
        }

        // The chip takes the waiting frame on the first clock. The next one waits until this one has
        // passed on the cable: 8 bytes of preamble, its 60 bytes, 4 check bytes, and 96 clocks of space.
        private void TakeOneFrame()
        {
            const int ClocksPerFrame = ((8 + 60 + 4) * 8) + 96;
            for (int i = 0; i < ClocksPerFrame; i++)
            {
                _lance.Tick();
            }
        }
    }
}
