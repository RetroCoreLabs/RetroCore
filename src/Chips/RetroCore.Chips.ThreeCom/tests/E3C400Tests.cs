//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.ThreeCom.Tests
{
    /// <summary>
    /// Functional tests for <see cref="E3C400"/> — CSR semantics, AROM/ARAM,
    /// transmit, receive (buffer arbitration + filtering + interrupts),
    /// IMemoryDevice surface and MachineBuilder integration.
    ///
    /// Tests <c>CSR_*</c>, <c>AROM_*</c>, <c>ARAM_*</c>, <c>Transmit_*</c>,
    /// and <c>Receive_*</c> are direct ports of the legacy
    /// <c>Emulated.Tests\Ethernet\E3C400Tests.cs</c> suite.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class E3C400Tests
    {
        static readonly byte[] TestMAC = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
        static readonly byte[] BroadcastMAC = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        static readonly byte[] OtherMAC = { 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01 };

        // Sun-2 multibus base for the 3C400 (verbatim from legacy MachineSun2Memory.cs).
        const uint Sun2E3C400Base = 0xE0000;

        static E3C400 CreateChip() => new E3C400(TestMAC);

        // Helper: build a minimal Ethernet frame (14-byte header + payload)
        static byte[] BuildFrame(byte[] dstMac, byte[] srcMac, byte[] payload)
        {
            byte[] frame = new byte[14 + payload.Length];
            Array.Copy(dstMac, 0, frame, 0, 6);
            Array.Copy(srcMac, 0, frame, 6, 6);
            frame[12] = 0x08; frame[13] = 0x00; // EtherType = IP
            Array.Copy(payload, 0, frame, 14, payload.Length);
            return frame;
        }

        // ── CSR Tests ──

        [Test]
        public void CSR_InitialValue_IsZero()
        {
            E3C400 chip = CreateChip();
            Assert.That(chip.CSR, Is.EqualTo(0));
        }

        [Test]
        public void CSR_LowByte_FreelyWritable()
        {
            E3C400 chip = CreateChip();
            // Write PA=7, TINT=1 → 0x27
            chip.Write(1, 0x27);
            Assert.That(chip.CSR & 0xFF, Is.EqualTo(0x27));

            // Clear back to 0
            chip.Write(1, 0x00);
            Assert.That(chip.CSR & 0xFF, Is.EqualTo(0x00));
        }

        [Test]
        public void CSR_HighByte_SetOnly()
        {
            E3C400 chip = CreateChip();
            // Set ABSW (0x40 in high byte)
            chip.Write(0, 0x40);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Not.Zero);

            // Try to clear it by writing 0 — should NOT clear
            chip.Write(0, 0x00);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Not.Zero, "ABSW is set-only, cannot be cleared by write");
        }

        [Test]
        public void CSR_Reset_ClearsEverything()
        {
            E3C400 chip = CreateChip();
            // Set various bits
            chip.Write(0, 0xC0); // BBSW + ABSW
            chip.Write(1, 0xF7); // all interrupt enables + PA=7
            Assert.That(chip.CSR, Is.Not.EqualTo(0));

            // Write RESET (bit 8 = 0x01 in high byte)
            chip.Write(0, 0x01);
            Assert.That(chip.CSR, Is.EqualTo(0), "Reset should clear entire CSR");
        }

        [Test]
        public void CSR_Reset_ReadsAsZero()
        {
            E3C400 chip = CreateChip();
            // RESET bit always reads as 0
            byte hi = chip.Read(0);
            Assert.That(hi & 0x01, Is.EqualTo(0), "RESET bit should always read as 0");
        }

        /// <summary>
        /// Writing 1 clears JAM (manual p. 4-5), so it can never set it. The board alone sets RBBA, and bit 9 is not used (p. 4-3).
        /// </summary>
        [Test]
        public void CSR_WritingTheBoardsOwnBits_SetsNone()
        {
            E3C400 chip = CreateChip();
            bool interrupt = false;
            chip.OnInterrupt += state => interrupt |= state;
            chip.Write(1, 0x10); // JINTEN
            chip.Write(0, 0x16); // JAM, RBBA and bit 9
            Assert.That(chip.CSR, Is.EqualTo(0x10));
            Assert.That(interrupt, Is.False, "no collision, so no interrupt");
        }

        // ── MAC Address Tests ──

        [Test]
        public void AROM_ReturnsFactoryMAC()
        {
            E3C400 chip = CreateChip();
            for (int i = 0; i < 6; i++)
                Assert.That(chip.Read(0x400 + i), Is.EqualTo(TestMAC[i]));
        }

        [Test]
        public void AROM_IsReadOnly()
        {
            E3C400 chip = CreateChip();
            chip.Write(0x400, 0xFF); // try to write
            Assert.That(chip.Read(0x400), Is.EqualTo(TestMAC[0]), "AROM should be read-only");
        }

        [Test]
        public void ARAM_ReadWrite()
        {
            E3C400 chip = CreateChip();
            // Initially matches factory MAC
            for (int i = 0; i < 6; i++)
                Assert.That(chip.Read(0x600 + i), Is.EqualTo(TestMAC[i]));

            // Write new MAC
            chip.Write(0x600, 0xAA);
            Assert.That(chip.Read(0x600), Is.EqualTo(0xAA));
        }

        // ── Transmit Tests ──

        [Test]
        public void Transmit_ClearsTBSW_And_FiresEvent()
        {
            E3C400 chip = CreateChip();
            byte[]? sentPacket = null;
            int sentLen = 0;
            chip.OnPacketTransmit += (pkt, off, len) => { sentPacket = pkt; sentLen = len; };

            // Write a small packet at end of TBUF
            // Status word: first byte offset = 0x7F0 (packet starts at 0x7F0, length = 2048 - 0x7F0 = 16)
            int firstByte = 0x7F0;
            chip.Write(0x800, (byte)(firstByte >> 8));  // status hi
            chip.Write(0x801, (byte)(firstByte & 0xFF)); // status lo

            // Write 16 bytes of packet data at TBUF + 0x7F0
            for (int i = 0; i < 16; i++)
                chip.Write(0x800 + firstByte + i, (byte)(0x40 + i));

            // Set TBSW to trigger transmit
            chip.Write(0, 0x20); // TBSW = bit 13 = 0x20 in high byte

            Assert.That(chip.CSR & (ushort)E3C400CsrBits.TransmitBufferInUse, Is.Zero, "TBSW should be cleared after transmit");
            Assert.That(sentPacket, Is.Not.Null, "Packet should have been transmitted");
            Assert.That(sentLen, Is.EqualTo(16));
            Assert.That(sentPacket![0], Is.EqualTo(0x40));
        }

        [Test]
        public void Transmit_TINT_FiresInterrupt()
        {
            E3C400 chip = CreateChip();
            bool irqFired = false;
            chip.OnInterrupt += state => { if (state) irqFired = true; };

            // Enable TINT
            chip.Write(1, 0x20); // TINT = bit 5

            // Write minimal packet and set TBSW
            chip.Write(0x800, 0x07); chip.Write(0x801, 0xFE); // firstByte = 0x7FE, len = 2
            chip.Write(0, 0x20); // TBSW

            Assert.That(irqFired, Is.True, "TINT should fire interrupt when transmit completes");
        }

        // ── Receive Tests ──

        [Test]
        public void Receive_IntoBufferA_WhenABSW()
        {
            E3C400 chip = CreateChip();
            // Set ABSW (buffer A available) + PA=7 (normal mode)
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x07); // PA=7

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Zero, "ABSW should be cleared after receive");

            // Check status word in ABUF
            int statusHi = chip.Read(0x1000);
            int statusLo = chip.Read(0x1001);
            int status = (statusHi << 8) | statusLo;
            Assert.That(status & (ushort)E3C400ReceiveStatusBits.NotStationAddress, Is.Zero, "0 = the destination is the station address (manual p. 4-6)");
            Assert.That(status & (ushort)E3C400ReceiveStatusBits.NotBroadcast, Is.Not.Zero, "1 = not a broadcast (p. 4-7)");
            Assert.That(status & (ushort)E3C400ReceiveStatusBits.FirstFreeByte, Is.GreaterThan(2), "DOFF should indicate data present");
        }

        [Test]
        public void Receive_IntoBufferB_WhenOnlyBBSW()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x80); // BBSW only
            chip.Write(1, 0x07);

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Zero, "BBSW should be cleared after receive");
        }

        [Test]
        public void Receive_Dropped_WhenNoBuffer()
        {
            E3C400 chip = CreateChip();
            // Don't set ABSW or BBSW — no buffers available
            chip.Write(1, 0x07);

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.False, "Packet should be dropped when no buffers available");
        }

        [Test]
        public void Receive_Broadcast_Accepted()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x07); // PA=7

            byte[] frame = BuildFrame(BroadcastMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True, "Broadcast should be accepted in PA=7 mode");

            int statusHi = chip.Read(0x1000);
            int statusLo = chip.Read(0x1001);
            int status = (statusHi << 8) | statusLo;
            Assert.That(status & (ushort)E3C400ReceiveStatusBits.NotBroadcast, Is.Zero, "0 = a broadcast (manual p. 4-7)");
            Assert.That(status & (ushort)E3C400ReceiveStatusBits.NotStationAddress, Is.Not.Zero, "1 = not the station address (p. 4-6)");
        }

        [Test]
        public void Receive_OtherMAC_Rejected_PA7()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x07); // PA=7 (normal filtering)

            byte[] frame = BuildFrame(OtherMAC, OtherMAC, new byte[46]); // dst = other, not ours
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.False, "PA=7 should reject packets not addressed to us");
        }

        [Test]
        public void Receive_Promiscuous_AcceptsAll()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x00); // PA=0 (promiscuous)

            byte[] frame = BuildFrame(OtherMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True, "PA=0 should accept all packets");
        }

        /// <summary>
        /// The packet classes of the PA field, manual p. 4-8: 0 to 2 all, 3 to 5 mine and multicast,
        /// 6 to 8 mine and broadcast. "Broadcast is a special case of multicast" (note 2, p. 4-7).
        /// </summary>
        [Test]
        public void Receive_PacketClasses([Range(0, 8)] int pa)
        {
            byte[] multicast = { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 };
            Assert.That(Accepts(pa, TestMAC), Is.True, "mine");
            Assert.That(Accepts(pa, BroadcastMAC), Is.True, "broadcast");
            Assert.That(Accepts(pa, multicast), Is.EqualTo(pa <= 5), "multicast");
            Assert.That(Accepts(pa, new byte[] { 0x08, 0x00, 0x20, 0x09, 0x09, 0x09 }), Is.EqualTo(pa <= 2), "another station");
        }

        private static bool Accepts(int pa, byte[] destination)
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40);
            chip.Write(1, (byte)pa);
            byte[] frame = BuildFrame(destination, OtherMAC, new byte[46]);
            return chip.ReceivePacket(frame, 0, frame.Length);
        }

        /// <summary>
        /// "The received packet minus the preamble starts immediately after the buffer header" (p. 4-5),
        /// so the four check bytes stay, and the header gives the offset of the first free byte after them.
        /// </summary>
        [Test]
        public void Receive_KeepsTheFrameCheckSequence()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40);
            chip.Write(1, 0x07);
            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            chip.ReceivePacket(frame, 0, frame.Length);

            int free = ((chip.Read(0x1000) << 8) | chip.Read(0x1001)) & (ushort)E3C400ReceiveStatusBits.FirstFreeByte;
            Assert.That(free, Is.EqualTo(2 + 60 + 4));
            // A CRC-32 run over a frame and its own check bytes, low byte first, always ends in this value.
            uint crc = 0xFFFFFFFF;
            for (int i = 2; i < free; i++)
            {
                crc ^= chip.Read(0x1000 + i);
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
            }
            Assert.That(crc, Is.EqualTo(0xDEBB20E3));
        }

        /// <summary>
        /// The address ROM and RAM are the first six bytes of an eight byte block, repeated through
        /// their region; a read of the backoff counter gives the control register (p. 4-9).
        /// </summary>
        [Test]
        public void Regions_RepeatAsTheManualSays()
        {
            E3C400 chip = CreateChip();
            chip.Write(0x601, 0x5A);
            chip.Write(1, 0x07);
            for (int i = 0; i < 6; i++)
                Assert.That(chip.Read(0x5F8 + i), Is.EqualTo(TestMAC[i]), "address ROM byte " + i);
            Assert.That(chip.Read(0x7F9), Is.EqualTo(0x5A), "address RAM, last block");
            Assert.That((chip.Read(2) << 8) | chip.Read(3), Is.EqualTo(chip.CSR), "MEBACK reads as MECSR");
        }

        [Test]
        public void Receive_AINT_FiresInterrupt()
        {
            E3C400 chip = CreateChip();
            bool irqFired = false;
            chip.OnInterrupt += state => { if (state) irqFired = true; };

            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x47); // AINT + PA=7

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(irqFired, Is.True, "AINT should fire when buffer A receives a packet");
        }

        [Test]
        public void Receive_NoInterrupt_WhenAINTDisabled()
        {
            E3C400 chip = CreateChip();
            bool irqFired = false;
            chip.OnInterrupt += state => { if (state) irqFired = true; };

            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x07); // PA=7, NO interrupt enables

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(irqFired, Is.False, "No interrupt should fire when AINT is disabled");
        }

        [Test]
        public void Receive_BothBuffers_AlternatesAB()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0xC0); // ABSW + BBSW
            chip.Write(1, 0x07);

            byte[] frame1 = BuildFrame(TestMAC, OtherMAC, new byte[] { 0x01 });
            byte[] frame2 = BuildFrame(TestMAC, OtherMAC, new byte[] { 0x02 });

            // First packet should go to A (A first when both are free: what the board does then is not in the manual)
            chip.ReceivePacket(frame1, 0, frame1.Length);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Zero, "First packet to A");
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Not.Zero, "B still available");

            // Second packet should go to B
            chip.ReceivePacket(frame2, 0, frame2.Length);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Zero, "Second packet to B");
        }

        [Test]
        public void Receive_FrameData_Correct()
        {
            E3C400 chip = CreateChip();
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x00); // PA=0 (promiscuous)

            byte[] payload = { 0xCA, 0xFE, 0xBA, 0xBE };
            byte[] frame = BuildFrame(TestMAC, OtherMAC, payload);
            chip.ReceivePacket(frame, 0, frame.Length);

            // Frame data starts at ABUF + 2 (after status word)
            // First 6 bytes = dst MAC
            for (int i = 0; i < 6; i++)
                Assert.That(chip.Read(0x1000 + 2 + i), Is.EqualTo(TestMAC[i]), $"Dst MAC byte {i}");
            // Next 6 bytes = src MAC
            for (int i = 0; i < 6; i++)
                Assert.That(chip.Read(0x1000 + 2 + 6 + i), Is.EqualTo(OtherMAC[i]), $"Src MAC byte {i}");
            // Payload at offset 14
            Assert.That(chip.Read(0x1000 + 2 + 14), Is.EqualTo(0xCA));
            Assert.That(chip.Read(0x1000 + 2 + 15), Is.EqualTo(0xFE));
        }

        // ── Reset / Construction (NuGet additions) ────────────────────────

        [Test]
        public void Construct_ShortMAC_Throws()
        {
            Assert.Throws<ArgumentException>(() => new E3C400(new byte[] { 0x01, 0x02 }));
        }

        [Test]
        public void Reset_ClearsCSR_And_DeassertsInterrupt()
        {
            E3C400 chip = CreateChip();
            bool? lastIrq = null;
            chip.OnInterrupt += state => { lastIrq = state; };

            // Drive an interrupt assertion first
            chip.Write(0, 0x40); // ABSW
            chip.Write(1, 0x47); // AINT + PA=7
            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(lastIrq, Is.True);

            chip.Reset();
            Assert.That(chip.CSR, Is.EqualTo(0));
            Assert.That(lastIrq, Is.False, "Reset must de-assert the interrupt line");
        }

        [Test]
        public void MacAddressROM_MatchesConstructorMAC()
        {
            E3C400 chip = CreateChip();
            ReadOnlySpan<byte> rom = chip.MacAddressROM;
            Assert.That(rom.Length, Is.EqualTo(6));
            for (int i = 0; i < 6; i++)
                Assert.That(rom[i], Is.EqualTo(TestMAC[i]));
        }

        // ── IMemoryDevice surface ─────────────────────────────────────────

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice chip = new E3C400(TestMAC, Sun2E3C400Base);
            Assert.That(chip.StartAddress, Is.EqualTo(Sun2E3C400Base));
            Assert.That(chip.EndAddress, Is.EqualTo(Sun2E3C400Base + 0x1FFFu));
            Assert.That(chip.Size, Is.EqualTo(0x2000u));
            Assert.That(chip.IsMappedAddress(Sun2E3C400Base), Is.True);
            Assert.That(chip.IsMappedAddress(Sun2E3C400Base - 1), Is.False);
            Assert.That(chip.IsMappedAddress(chip.EndAddress), Is.True);
            Assert.That(chip.IsMappedAddress(chip.EndAddress + 1), Is.False);
        }

        [Test]
        public void IMemoryDevice_Size_Matches_AddressRange()
        {
            IMemoryDevice chip = new E3C400(TestMAC, Sun2E3C400Base);
            Assert.That(chip.Size, Is.EqualTo(chip.EndAddress - chip.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_MemoryType_RoundTrips()
        {
            IMemoryDevice chip = new E3C400(TestMAC, Sun2E3C400Base);
            chip.MemoryType = 0x1234;
            Assert.That(chip.MemoryType, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void IMemoryDevice_ReadWriteByte_TranslatesAddressToOffset()
        {
            E3C400 chip = new E3C400(TestMAC, Sun2E3C400Base);
            IMemoryDevice mem = chip;

            // ARAM byte 0 sits at chip-local offset 0x600 → bus address base + 0x600.
            // Initially equals factory MAC byte 0.
            Assert.That(mem.ReadByte(Sun2E3C400Base + 0x600), Is.EqualTo(TestMAC[0]));

            // Overwrite via bus and read back.
            mem.WriteByte(Sun2E3C400Base + 0x600, 0x55);
            Assert.That(mem.ReadByte(Sun2E3C400Base + 0x600), Is.EqualTo((byte)0x55));

            // AROM read via bus.
            Assert.That(mem.ReadByte(Sun2E3C400Base + 0x400), Is.EqualTo(TestMAC[0]));
        }

        // ── MachineBuilder integration ────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadWritesHitTheChip()
        {
            E3C400 chip = new E3C400(TestMAC, Sun2E3C400Base);

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(chip);

            // AROM through the bus.
            Assert.That(bus.ReadMemory(Sun2E3C400Base + 0x400), Is.EqualTo(TestMAC[0]));

            // Write ARAM through the bus, read back through both surfaces.
            bus.WriteMemory(Sun2E3C400Base + 0x600, 0xAB);
            Assert.That(bus.ReadMemory(Sun2E3C400Base + 0x600), Is.EqualTo((byte)0xAB));
            Assert.That(chip.Read(0x600), Is.EqualTo((byte)0xAB));

            // Drive a CSR low-byte write through the bus and confirm the chip
            // latched the PA + interrupt-enable bits.
            bus.WriteMemory(Sun2E3C400Base + 0x001, 0x27);
            Assert.That(chip.CSR & 0xFF, Is.EqualTo(0x27));
        }

        // ── Writes to memory the board has (manual p. 4-3, 4-4 and 4-5) ────

        // The first and the last byte of a region, and one in between. The address RAM is one block of
        // eight bytes that repeats (p. 4-9), so its four offsets are four different bytes of the block.
        private static readonly int[] AddressRamOffsets = { 0x600, 0x605, 0x7F9, 0x7FC };
        private static readonly int[] TransmitBufferOffsets = { 0x800, 0x801, 0xC00, 0xFFF };
        private static readonly int[] BufferAOffsets = { 0x1000, 0x1001, 0x1400, 0x17FF };
        private static readonly int[] BufferBOffsets = { 0x1800, 0x1801, 0x1C00, 0x1FFF };

        private const byte HighAmsw = (byte)((ushort)E3C400CsrBits.AddressRamInUse >> 8);
        private const byte HighTbsw = (byte)((ushort)E3C400CsrBits.TransmitBufferInUse >> 8);
        private const byte HighAbsw = (byte)((ushort)E3C400CsrBits.BufferAInUse >> 8);
        private const byte HighBbsw = (byte)((ushort)E3C400CsrBits.BufferBInUse >> 8);
        private const byte HighReset = (byte)((ushort)E3C400CsrBits.Reset >> 8);

        private static void WriteAll(E3C400 chip, int[] offsets, byte first)
        {
            for (int i = 0; i < offsets.Length; i++)
                chip.Write(offsets[i], (byte)(first + i));
        }

        private static void AssertAll(E3C400 chip, int[] offsets, byte first, string what)
        {
            for (int i = 0; i < offsets.Length; i++)
                Assert.That(chip.Read(offsets[i]), Is.EqualTo((byte)(first + i)), what + ", offset 0x" + offsets[i].ToString("X"));
        }

        /// <summary>
        /// "Software must write the station address into the RAM" (p. 4-3): with AMSW 0 the write is done.
        /// </summary>
        [Test]
        public void AddressRam_AmswZero_WriteIsDone()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, AddressRamOffsets, 0x51);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.AddressRamInUse, Is.Zero);
            AssertAll(chip, AddressRamOffsets, 0x51, "AMSW 0");
            Assert.That(chip.ReadRaw(0x601), Is.EqualTo(0x53), "0x7F9 is byte 1 of the block that repeats (p. 4-9)");
            Assert.That(chip.ReadRaw(0x604), Is.EqualTo(0x54), "0x7FC is byte 4 of the block that repeats (p. 4-9)");
        }

        /// <summary>
        /// After a 1 in AMSW "Any further references to the address memory are ignored until reset" (p. 4-3).
        /// </summary>
        [Test]
        public void AddressRam_AmswOne_WriteIsDropped_UntilReset()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, AddressRamOffsets, 0x51);
            chip.Write(0, HighAmsw);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.AddressRamInUse, Is.Not.Zero);

            WriteAll(chip, AddressRamOffsets, 0xA1);
            AssertAll(chip, AddressRamOffsets, 0x51, "AMSW 1");
            Assert.That(chip.MacAddressRAM.ToArray(), Is.EqualTo(new byte[] { 0x51, 0x53, TestMAC[2], TestMAC[3], 0x54, 0x52 }),
                "the address the board compares with is unchanged");

            // The other regions are not the address memory.
            WriteAll(chip, TransmitBufferOffsets, 0x21);
            WriteAll(chip, BufferAOffsets, 0x31);
            WriteAll(chip, BufferBOffsets, 0x41);
            AssertAll(chip, TransmitBufferOffsets, 0x21, "transmit buffer with AMSW 1");
            AssertAll(chip, BufferAOffsets, 0x31, "buffer A with AMSW 1");
            AssertAll(chip, BufferBOffsets, 0x41, "buffer B with AMSW 1");

            chip.Write(0, HighReset);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.AddressRamInUse, Is.Zero);
            AssertAll(chip, AddressRamOffsets, 0x51, "the reset bit leaves the memories (p. 4-12)");
            WriteAll(chip, AddressRamOffsets, 0xA1);
            AssertAll(chip, AddressRamOffsets, 0xA1, "after the reset");
        }

        /// <summary>
        /// With TBSW 0 "the transmit buffer is available to software" (p. 4-4): the write is done.
        /// </summary>
        [Test]
        public void TransmitBuffer_TbswZero_WriteIsDone()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, TransmitBufferOffsets, 0x21);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.TransmitBufferInUse, Is.Zero);
            AssertAll(chip, TransmitBufferOffsets, 0x21, "TBSW 0");
            for (int i = 0; i < TransmitBufferOffsets.Length; i++)
                Assert.That(chip.ReadRaw(TransmitBufferOffsets[i]), Is.EqualTo((byte)(0x21 + i)));
        }

        /// <summary>
        /// "As long as TBSW remains one, the transmit buffer is busy and belongs to the controller; (any
        /// reference to it is ignored)" (p. 4-4). TBSW is 1 only while the packet is handed to the network.
        /// </summary>
        [Test]
        public void TransmitBuffer_TbswOne_WriteIsDropped()
        {
            E3C400 chip = CreateChip();
            // Header 0x07FC: a packet of the last four bytes of the buffer.
            chip.Write(0x800, 0x07);
            chip.Write(0x801, 0xFC);
            chip.Write(0xC00, 0x23);
            for (int i = 0; i < 4; i++)
                chip.Write(0xFFC + i, (byte)(0x60 + i));

            int calls = 0;
            ushort csrWhileSending = 0;
            byte[]? sent = null;
            chip.OnPacketTransmit += (packet, offset, length) =>
            {
                calls++;
                csrWhileSending = chip.CSR;
                WriteAll(chip, TransmitBufferOffsets, 0xA1);
                // The other regions are not the transmit buffer.
                WriteAll(chip, AddressRamOffsets, 0x51);
                WriteAll(chip, BufferAOffsets, 0x31);
                WriteAll(chip, BufferBOffsets, 0x41);
                sent = new byte[length];
                Array.Copy(packet, offset, sent, 0, length);
            };
            chip.Write(0, HighTbsw);

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(csrWhileSending & (ushort)E3C400CsrBits.TransmitBufferInUse, Is.Not.Zero, "TBSW is 1 while the packet is sent");
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.TransmitBufferInUse, Is.Zero, "TBSW is 0 when the packet is sent");
            Assert.That(sent, Is.EqualTo(new byte[] { 0x60, 0x61, 0x62, 0x63 }));
            Assert.That(chip.Read(0x800), Is.EqualTo(0x07), "header, high byte");
            Assert.That(chip.Read(0x801), Is.EqualTo(0xFC), "header, low byte");
            Assert.That(chip.Read(0xC00), Is.EqualTo(0x23), "middle of the buffer");
            Assert.That(chip.Read(0xFFF), Is.EqualTo(0x63), "last byte of the buffer");
            AssertAll(chip, AddressRamOffsets, 0x51, "address RAM with TBSW 1");
            AssertAll(chip, BufferAOffsets, 0x31, "buffer A with TBSW 1");
            AssertAll(chip, BufferBOffsets, 0x41, "buffer B with TBSW 1");

            // The buffer belongs to the software again.
            WriteAll(chip, TransmitBufferOffsets, 0xB1);
            AssertAll(chip, TransmitBufferOffsets, 0xB1, "TBSW 0 again");
        }

        /// <summary>
        /// With ABSW 0 buffer A "belongs to the software" (p. 4-5): the write is done.
        /// </summary>
        [Test]
        public void ReceiveBufferA_AbswZero_WriteIsDone()
        {
            E3C400 chip = CreateChip();
            // B is with the board, A is not.
            chip.Write(0, HighBbsw);
            WriteAll(chip, BufferAOffsets, 0x31);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Zero);
            AssertAll(chip, BufferAOffsets, 0x31, "ABSW 0");
            for (int i = 0; i < BufferAOffsets.Length; i++)
                Assert.That(chip.ReadRaw(BufferAOffsets[i]), Is.EqualTo((byte)(0x31 + i)));
        }

        /// <summary>
        /// "While ABSW remains a one, any reference to A will be ignored" (p. 4-5).
        /// </summary>
        [Test]
        public void ReceiveBufferA_AbswOne_WriteIsDropped_UntilAPacketIsIn()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, BufferAOffsets, 0x31);
            chip.Write(0, HighAbsw);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Not.Zero);

            WriteAll(chip, BufferAOffsets, 0xA1);
            AssertAll(chip, BufferAOffsets, 0x31, "ABSW 1");

            // The other regions are not buffer A.
            WriteAll(chip, AddressRamOffsets, 0x51);
            WriteAll(chip, TransmitBufferOffsets, 0x21);
            WriteAll(chip, BufferBOffsets, 0x41);
            AssertAll(chip, AddressRamOffsets, 0x51, "address RAM with ABSW 1");
            AssertAll(chip, TransmitBufferOffsets, 0x21, "transmit buffer with ABSW 1");
            AssertAll(chip, BufferBOffsets, 0x41, "buffer B with ABSW 1");

            // "when ABSW becomes zero the buffer contains a packet and belongs to the software" (p. 4-5).
            byte[] frame = BuildFrame(BroadcastMAC, OtherMAC, new byte[46]);
            Assert.That(chip.ReceivePacket(frame, 0, frame.Length), Is.True);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Zero);
            Assert.That(chip.Read(0x1002), Is.EqualTo(0xFF), "the board itself did write the packet");
            WriteAll(chip, BufferAOffsets, 0xB1);
            AssertAll(chip, BufferAOffsets, 0xB1, "ABSW 0 again");
        }

        /// <summary>
        /// The reset bit gives buffer A back, "reseting TBSW, ABSW, and BBSW" (p. 4-12), so a write is done again.
        /// </summary>
        [Test]
        public void ReceiveBuffers_AfterTheResetBit_WriteIsDone()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, BufferAOffsets, 0x31);
            WriteAll(chip, BufferBOffsets, 0x41);
            chip.Write(0, (byte)(HighAbsw | HighBbsw));
            WriteAll(chip, BufferAOffsets, 0xA1);
            WriteAll(chip, BufferBOffsets, 0xC1);
            AssertAll(chip, BufferAOffsets, 0x31, "ABSW 1");
            AssertAll(chip, BufferBOffsets, 0x41, "BBSW 1");

            chip.Write(0, HighReset);
            AssertAll(chip, BufferAOffsets, 0x31, "the reset bit leaves the memories (p. 4-12)");
            AssertAll(chip, BufferBOffsets, 0x41, "the reset bit leaves the memories (p. 4-12)");
            WriteAll(chip, BufferAOffsets, 0xA1);
            WriteAll(chip, BufferBOffsets, 0xC1);
            AssertAll(chip, BufferAOffsets, 0xA1, "after the reset");
            AssertAll(chip, BufferBOffsets, 0xC1, "after the reset");
        }

        /// <summary>
        /// With BBSW 0 buffer B belongs to the software (p. 4-5, "similarly" to A): the write is done.
        /// </summary>
        [Test]
        public void ReceiveBufferB_BbswZero_WriteIsDone()
        {
            E3C400 chip = CreateChip();
            // A is with the board, B is not.
            chip.Write(0, HighAbsw);
            WriteAll(chip, BufferBOffsets, 0x41);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Zero);
            AssertAll(chip, BufferBOffsets, 0x41, "BBSW 0");
            for (int i = 0; i < BufferBOffsets.Length; i++)
                Assert.That(chip.ReadRaw(BufferBOffsets[i]), Is.EqualTo((byte)(0x41 + i)));
        }

        /// <summary>
        /// "To receive a packet in B, the software manipulates BBSW similarly" (p. 4-5), so what the page
        /// says of A, "While ABSW remains a one, any reference to A will be ignored", holds for B and BBSW.
        /// </summary>
        [Test]
        public void ReceiveBufferB_BbswOne_WriteIsDropped_UntilAPacketIsIn()
        {
            E3C400 chip = CreateChip();
            WriteAll(chip, BufferBOffsets, 0x41);
            chip.Write(0, HighBbsw);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Not.Zero);

            WriteAll(chip, BufferBOffsets, 0xA1);
            AssertAll(chip, BufferBOffsets, 0x41, "BBSW 1");

            // The other regions are not buffer B.
            WriteAll(chip, AddressRamOffsets, 0x51);
            WriteAll(chip, TransmitBufferOffsets, 0x21);
            WriteAll(chip, BufferAOffsets, 0x31);
            AssertAll(chip, AddressRamOffsets, 0x51, "address RAM with BBSW 1");
            AssertAll(chip, TransmitBufferOffsets, 0x21, "transmit buffer with BBSW 1");
            AssertAll(chip, BufferAOffsets, 0x31, "buffer A with BBSW 1");

            byte[] frame = BuildFrame(BroadcastMAC, OtherMAC, new byte[46]);
            Assert.That(chip.ReceivePacket(frame, 0, frame.Length), Is.True);
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Zero);
            Assert.That(chip.Read(0x1802), Is.EqualTo(0xFF), "the board itself did write the packet");
            WriteAll(chip, BufferBOffsets, 0xB1);
            AssertAll(chip, BufferBOffsets, 0xB1, "BBSW 0 again");
        }

        /// <summary>
        /// A write that comes over the bus is dropped the same way: the bus hands it to the board, and the
        /// board leaves its memory as it is (p. 4-5).
        /// </summary>
        [Test]
        public void ReceiveBufferA_AbswOne_WriteOverTheBusIsDropped()
        {
            E3C400 chip = new E3C400(TestMAC, Sun2E3C400Base);
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(chip);

            bus.WriteMemory(Sun2E3C400Base + 0x1400, 0x31);
            bus.WriteMemory(Sun2E3C400Base, HighAbsw);
            bus.WriteMemory(Sun2E3C400Base + 0x1400, 0xA1);
            Assert.That(bus.ReadMemory(Sun2E3C400Base + 0x1400), Is.EqualTo((byte)0x31));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Targeted gap coverage (audit 2026-05-16). See:
        //   DOCS/Worklog_2026-05-15_Wave3_Chips.md
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void CSR_BINT_FiresInterrupt_WhenBINTEnabled_AndReceiveIntoB()
        {
            // BINT must fire when (a) BINT enable bit is set AND (b) BBSW is
            // clear (buffer B handed to host). The path is symmetric to AINT
            // but had no test coverage. Run with only BBSW available so the
            // chip picks buffer B, then verify the IRQ asserted and BBSW=0.
            E3C400 chip = CreateChip();
            bool irqFired = false;
            chip.OnInterrupt += state => { if (state) irqFired = true; };

            chip.Write(0, 0x80);          // BBSW only (no ABSW)
            chip.Write(1, 0x87);          // BINT (0x80) + PA=7

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            bool accepted = chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True, "frame addressed to our MAC must be accepted");
            Assert.That(chip.CSR & (ushort)E3C400CsrBits.BufferBInUse, Is.Zero, "BBSW must be cleared after receive into B");
            Assert.That(irqFired, Is.True, "BINT must fire interrupt when buffer B receives a packet");
        }

        [Test, Ignore("JAM (collision) bit is never set by the emulator — no virtual collision domain. JINT therefore never fires. Real 3C400 raises JAM on a transmit collision; implement when collision modelling is added.")]
        public void CSR_JINT_AssertedOnTransmitCollision_FiresInterrupt()
        {
            Assert.Fail("Implement when JAM/JINT path is wired.");
        }

        [Test, Ignore("Receive status word never sets RX_FCSERR — the emulator does not compute or verify the Ethernet FCS on inbound frames. Real chip flips RX_FCSERR on a CRC mismatch. Implement when FCS verification is wired.")]
        public void Receive_BadFCS_SetsRX_FCSERR_Bit()
        {
            Assert.Fail("Implement when FCS verification is wired into ReceivePacket.");
        }

        [Test, Ignore("Receive status word never sets RX_RGERR — runts are rejected outright by the length<14 check in ShouldAcceptPacket (returns false), so they never reach the status-word generation path. Real chip would accept the runt and flag RX_RGERR. Implement when short-frame handling is reworked.")]
        public void Receive_ShortFrame_SetsRX_RGERR_Bit()
        {
            Assert.Fail("Implement when runts are accepted with RX_RGERR instead of being dropped.");
        }
    }
}
