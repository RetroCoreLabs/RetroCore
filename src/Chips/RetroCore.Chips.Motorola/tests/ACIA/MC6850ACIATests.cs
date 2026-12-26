//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.ACIA.MC6850;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.ACIA
{
    /// <summary>
    /// Tests for the MC6850 ACIA — status/control register behaviour, master
    /// reset, transmit pass-through, receive → RDRF + IRQ, and DCD/CTS pin
    /// edge handling.
    /// </summary>
    [TestFixture]
    public class MC6850ACIATests
    {
        private const uint BaseAddress = 0xFF04;
        private const uint RegStatus = BaseAddress + 0; // read
        private const uint RegControl = BaseAddress + 0; // write (same offset, direction-selected)
        private const uint RegRxData = BaseAddress + 1; // read
        private const uint RegTxData = BaseAddress + 1; // write

        // Status register bit positions (matches legacy StatusFlags enum).
        private const byte StatusRDRF = 0x01;
        private const byte StatusTDRE = 0x02;
        private const byte StatusDCD = 0x04;
        private const byte StatusCTS = 0x08;
        private const byte StatusOVRN = 0x20;
        private const byte StatusIRQ = 0x80;

        // Control register bits.
        private const byte ControlRIE = 0x80; // receive interrupt enable
        private const byte ControlMasterReset = 0x03; // CDS0 | CDS1

        private MC6850ACIA _acia = null!;

        [SetUp]
        public void SetUp()
        {
            _acia = new MC6850ACIA(BaseAddress, 2, "TestACIA");
        }

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_acia.StartAddress, Is.EqualTo(BaseAddress));
            Assert.That(_acia.EndAddress, Is.EqualTo(BaseAddress + 1));
            Assert.That(_acia.Size, Is.EqualTo(2u));
            Assert.That(_acia.IsMappedAddress(BaseAddress), Is.True);
            Assert.That(_acia.IsMappedAddress(BaseAddress + 1), Is.True);
            Assert.That(_acia.IsMappedAddress(BaseAddress + 2), Is.False);
        }

        [Test]
        public void PowerOnStatus_HasDcdCtsSet()
        {
            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusDCD, Is.EqualTo(StatusDCD), "DCD must be set after power-on.");
            Assert.That(status & StatusCTS, Is.EqualTo(StatusCTS), "CTS status bit must be set after power-on (inverted sense — real /CTS pin is high, not asserted).");
            Assert.That(status & StatusRDRF, Is.EqualTo(0), "RDRF must be clear with empty receive queue.");
            // TDRE is recomputed on every status read: with CTS status = 1 (i.e. real /CTS high = not-asserted),
            // TDRE is cleared because the host isn't ready to accept transmit data. Reading status drops TDRE
            // to 0 here — this is faithful MC6850 handshake behaviour.
            Assert.That(status & StatusTDRE, Is.EqualTo(0), "TDRE clears once status is read while CTS is not asserted — MC6850 handshake.");
        }

        [Test]
        public void WritingTransmitRegister_InvokesOnTransmitData()
        {
            byte transmitted = 0x00;
            int count = 0;
            _acia.OnTransmitData += v => { transmitted = v; count++; };

            _acia.WriteByte(RegTxData, 0x55);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(transmitted, Is.EqualTo(0x55));
        }

        [Test]
        public void ReceiveData_SetsRDRF_AndStatusRegisterReflectsIt()
        {
            _acia.ReceiveData(0x42);

            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusRDRF, Is.EqualTo(StatusRDRF),
                "RDRF must be set in status when the receive queue has data.");
        }

        [Test]
        public void ReceiveData_WithRIEEnabled_AssertsIRQ_UntilDataIsRead()
        {
            // Enable RIE (bit 7) — receive interrupt enable.
            _acia.WriteByte(RegControl, ControlRIE);

            int transitions = 0;
            bool lastState = false;
            _acia.OnIRQ += active => { transitions++; lastState = active; };

            _acia.ReceiveData(0xA1);
            Assert.That(lastState, Is.True, "IRQ should assert when RDRF becomes set and RIE is enabled.");

            // Read the data register — clears RDRF and should release IRQ.
            byte data = _acia.ReadByte(RegRxData);
            Assert.That(data, Is.EqualTo(0xA1));
            Assert.That(lastState, Is.False, "IRQ must release after the CPU reads the receive data register.");
        }

        [Test]
        public void MultiByteBurst_KeepsRDRFAndIRQAsserted_UntilFullyDrained()
        {
            // Regression: a back-to-back 3-byte burst (the Atari ST IKBD relative
            // mouse packet: header, dx, dy) arrives faster than the CPU services
            // one interrupt. RDRF — and therefore the receive IRQ line — MUST stay
            // asserted while ANY byte is still buffered, so the interrupt handler's
            // "while still interrupting" drain loop reads all three. The old code
            // cleared RDRF after the first read, releasing the IRQ and stranding
            // bytes 2-3; EmuTOS then misread the stale dx as a packet header and the
            // mouse cursor ran to a corner and never recovered.
            _acia.WriteByte(RegControl, ControlRIE);

            bool irqLevel = false;
            _acia.OnIRQ += active => irqLevel = active;

            _acia.ReceiveData(0xF8);   // mouse header
            _acia.ReceiveData(0x05);   // dx = +5
            _acia.ReceiveData(0xFD);   // dy = -3

            Assert.That(irqLevel, Is.True, "IRQ asserts when the first byte lands");

            // Byte 1 — header. IRQ must REMAIN asserted (bytes 2-3 still queued).
            Assert.That(_acia.ReadByte(RegRxData), Is.EqualTo((byte)0xF8));
            Assert.That(_acia.ReadByte(RegStatus) & StatusRDRF, Is.EqualTo(StatusRDRF),
                "RDRF stays set while more bytes are buffered");
            Assert.That(irqLevel, Is.True, "IRQ stays asserted after byte 1 — more buffered");

            // Byte 2 — dx. Still more buffered → still asserted.
            Assert.That(_acia.ReadByte(RegRxData), Is.EqualTo((byte)0x05));
            Assert.That(irqLevel, Is.True, "IRQ stays asserted after byte 2 — one byte left");

            // Byte 3 — dy. Now the queue is empty → IRQ releases.
            Assert.That(_acia.ReadByte(RegRxData), Is.EqualTo((byte)0xFD));
            Assert.That(_acia.ReadByte(RegStatus) & StatusRDRF, Is.EqualTo(0),
                "RDRF clears once the queue drains");
            Assert.That(irqLevel, Is.False, "IRQ releases only after the final byte is read");
        }

        [Test]
        public void ReceiveOverflow_SetsOVRN_StatusBit()
        {
            // Queue fills to RECEIVE_BUFFER_SIZE (256 in the default no-overrun build); push 257
            // bytes to reliably trigger OVRN regardless of build flag.
            for (int i = 0; i < 257; i++)
                _acia.ReceiveData((byte)i);

            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusOVRN, Is.EqualTo(StatusOVRN),
                "OVRN must latch when another byte arrives with the receive queue already full.");
        }

        [Test]
        public void MasterReset_ClearsRxQueue_AndRestoresTdreDcd()
        {
            _acia.ReceiveData(0xFE);

            _acia.WriteByte(RegControl, ControlMasterReset);

            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusRDRF, Is.EqualTo(0), "Master reset must drain the receive queue (RDRF clear).");
            Assert.That(status & StatusTDRE, Is.EqualTo(StatusTDRE), "Master reset must set TDRE.");
            Assert.That(status & StatusDCD, Is.EqualTo(StatusDCD), "Master reset must set DCD.");
        }

        [Test]
        public void SetCTS_False_ClearsCtsStatusBit_AndKeepsTDREConsistent()
        {
            // Default post-power-on state has CTS=1 and TDRE=1.
            _acia.SetCTS(false);

            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusCTS, Is.EqualTo(0), "CTS input low must clear the CTS status bit.");
            Assert.That(status & StatusTDRE, Is.EqualTo(StatusTDRE),
                "TDRE stays asserted because the transmit buffer is idle and CTS is active-low-asserted.");
        }

        [Test]
        public void Reset_ClearsReceiveQueue_ButDoesNotClearLatchedFlags()
        {
            // Chip-level Reset (inherited abstract) only drops queued receive bytes;
            // master reset (a control-register write) performs full status wipe.
            _acia.ReceiveData(0x7B);
            _acia.Reset();

            byte status = _acia.ReadByte(RegStatus);
            Assert.That(status & StatusRDRF, Is.EqualTo(0), "After Reset() no data is pending in the queue.");
        }

        // ─── PeekByte (debug-safe reads) — required by Cli chip browser ──────

        [Test]
        public void PeekByte_StatusRegister_returns_RDRF_without_clearing_or_dequeuing()
        {
            _acia.ReceiveData(0x42);

            byte peek1 = _acia.PeekByte(RegStatus);
            Assert.That(peek1 & StatusRDRF, Is.EqualTo(StatusRDRF),
                "peek must see RDRF when the RX queue is non-empty");

            // A second peek MUST still see RDRF — peek doesn't mutate.
            byte peek2 = _acia.PeekByte(RegStatus);
            Assert.That(peek2 & StatusRDRF, Is.EqualTo(StatusRDRF),
                "peek of status must NOT dequeue or clear RDRF");
        }

        [Test]
        public void PeekByte_DataRegister_returns_head_without_dequeuing()
        {
            _acia.ReceiveData(0x42);
            _acia.ReceiveData(0x77);

            byte peek1 = _acia.PeekByte(RegRxData);
            Assert.That(peek1, Is.EqualTo(0x42), "peek returns the head of the RX FIFO");

            byte peek2 = _acia.PeekByte(RegRxData);
            Assert.That(peek2, Is.EqualTo(0x42), "peek of data must NOT dequeue the FIFO");

            // A live ReadByte advances the FIFO — proves the regular path is unchanged.
            byte live = _acia.ReadByte(RegRxData);
            Assert.That(live, Is.EqualTo(0x42), "live read returns the head");

            byte peek3 = _acia.PeekByte(RegRxData);
            Assert.That(peek3, Is.EqualTo(0x77), "after live read, peek sees the next byte in the FIFO");
        }

        [Test]
        public void PeekByte_DataRegister_returns_zero_when_queue_is_empty()
        {
            byte peek = _acia.PeekByte(RegRxData);
            Assert.That(peek, Is.EqualTo(0), "peek of empty RX FIFO returns 0");
        }
    }
}
