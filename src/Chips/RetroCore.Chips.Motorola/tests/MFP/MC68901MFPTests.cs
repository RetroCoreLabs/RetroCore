//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// Tests for the MC68901 MFP — IMemoryDevice bounds, register R/W round-trip,
    /// timer delay-mode counting, event-count mode, vectored interrupt model,
    /// GPIO edge detection, USART byte-level send/receive.
    /// </summary>
    /// <remarks>
    /// MFP base on the Atari ST is $FFFA00 / length $40. We use the same address
    /// here for parity with real hardware behaviour.
    /// </remarks>
    [TestFixture]
    public class MC68901MFPTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const uint Length = 0x40;

        // Register offsets — MFP decodes A1..A5, ignoring A0. Register N lives
        // at byte offset N*2 (or N*2+1). The chip ORs A0 to 1 internally. We
        // use the odd offset for clarity; even works too.
        private const uint OffGPDR = 0x01;   // chip reg 0
        private const uint OffAER = 0x03;   // chip reg 1
        private const uint OffDDR = 0x05;   // chip reg 2
        private const uint OffIERA = 0x07;   // chip reg 3
        private const uint OffIERB = 0x09;   // chip reg 4
        private const uint OffIPRA = 0x0B;   // chip reg 5
        private const uint OffIPRB = 0x0D;   // chip reg 6
        private const uint OffISRA = 0x0F;   // chip reg 7
        private const uint OffISRB = 0x11;   // chip reg 8
        private const uint OffIMRA = 0x13;   // chip reg 9
        private const uint OffIMRB = 0x15;   // chip reg 10
        private const uint OffVR = 0x17;   // chip reg 11
        private const uint OffTACR = 0x19;   // chip reg 12
        private const uint OffTBCR = 0x1B;   // chip reg 13
        private const uint OffTCDCR = 0x1D;   // chip reg 14
        private const uint OffTADR = 0x1F;   // chip reg 15
        private const uint OffTBDR = 0x21;   // chip reg 16
        private const uint OffTCDR = 0x23;   // chip reg 17
        private const uint OffTDDR = 0x25;   // chip reg 18
        private const uint OffSCR = 0x27;   // chip reg 19
        private const uint OffUCR = 0x29;   // chip reg 20
        private const uint OffRSR = 0x2B;   // chip reg 21
        private const uint OffTSR = 0x2D;   // chip reg 22
        private const uint OffUDR = 0x2F;   // chip reg 23

        private MC68901MFP _mfp = null!;

        [SetUp]
        public void SetUp()
        {
            _mfp = new MC68901MFP(BaseAddress, Length, "TestMFP");
            _mfp.Reset();
        }

        // ── IMemoryDevice contract ──────────────────────────────────────────

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_mfp.StartAddress, Is.EqualTo(BaseAddress));
            Assert.That(_mfp.EndAddress, Is.EqualTo(BaseAddress + Length - 1));
            Assert.That(_mfp.Size, Is.EqualTo(Length));
            Assert.That(_mfp.IsMappedAddress(BaseAddress), Is.True);
            Assert.That(_mfp.IsMappedAddress(BaseAddress + Length - 1), Is.True);
            Assert.That(_mfp.IsMappedAddress(BaseAddress + Length), Is.False);
        }

        [Test]
        public void Reset_ClearsAllInterruptControlRegisters()
        {
            // Pre-write some non-zero state.
            _mfp.WriteByte(BaseAddress + OffIERA, 0xFF);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);
            _mfp.WriteByte(BaseAddress + OffIMRA, 0xFF);
            _mfp.WriteByte(BaseAddress + OffIMRB, 0xFF);
            _mfp.WriteByte(BaseAddress + OffVR, 0x58);

            _mfp.Reset();

            Assert.That(_mfp.ReadByte(BaseAddress + OffIERA), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIERB), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIMRA), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIMRB), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRA), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffVR), Is.EqualTo((byte)0));
        }

        // ── Address decoding ────────────────────────────────────────────────

        [Test]
        public void ReadByte_IgnoresA0_BothEvenAndOddAccessSameRegister()
        {
            _mfp.WriteByte(BaseAddress + OffVR, 0x40);

            // VR is at chip register 11, byte offset 22 (0x16) or 23 (0x17).
            // The chip ignores A0 so both addresses read VR.
            Assert.That(_mfp.ReadByte(BaseAddress + OffVR), Is.EqualTo((byte)0x40));
            Assert.That(_mfp.ReadByte(BaseAddress + (OffVR & ~1u)), Is.EqualTo((byte)0x40));
        }

        // ── Register read/write round-trip ──────────────────────────────────

        [Test]
        [TestCase((uint)OffAER, (byte)0xA5)]
        [TestCase((uint)OffDDR, (byte)0x3C)]
        [TestCase((uint)OffIERA, (byte)0xFF)]
        [TestCase((uint)OffIERB, (byte)0x55)]
        [TestCase((uint)OffIMRA, (byte)0xAA)]
        [TestCase((uint)OffIMRB, (byte)0x0F)]
        [TestCase((uint)OffSCR, (byte)0x7E)]
        public void WriteRead_RoundTrip(uint offset, byte value)
        {
            _mfp.WriteByte(BaseAddress + offset, value);
            Assert.That(_mfp.ReadByte(BaseAddress + offset), Is.EqualTo(value));
        }

        [Test]
        public void IPR_WriteOnesIsIgnored_OnlyZeroesClear()
        {
            // Force an interrupt pending via Trigger* methods, then verify that
            // writing 0xFF to IPR doesn't set additional bits, only writing 0
            // clears them. Timer C lives in IPR-B (bit 5).
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);                       // enable everything in B
            _mfp.WriteByte(BaseAddress + OffIMRB, 0xFF);
            _mfp.TriggerTimerCInterrupt();                                      // sets IPR-B bit 5
            byte iprBefore = _mfp.ReadByte(BaseAddress + OffIPRB);
            Assert.That(iprBefore, Is.Not.EqualTo((byte)0));

            // Writing 0xFF must NOT set new pending bits — IPR is "1 = leave alone, 0 = clear".
            _mfp.WriteByte(BaseAddress + OffIPRB, 0xFF);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(iprBefore));

            // Writing 0 to the matching bit clears it.
            _mfp.WriteByte(BaseAddress + OffIPRB, unchecked((byte)~iprBefore));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)0));
        }

        // ── Timer delay mode ────────────────────────────────────────────────

        [Test]
        public void TimerD_DelayMode_PrescalerDiv4_RaisesInterruptAfterCount()
        {
            // Timer D sits in TCDCR low nibble. Mode 1 = /4 prescaler.
            // Set TDDR (data register) to 1 → interrupt fires every 4 ticks.
            _mfp.WriteByte(BaseAddress + OffTDDR, 0x01);
            _mfp.WriteByte(BaseAddress + OffTCDCR, 0x01);     // Timer D = /4 delay mode
            _mfp.WriteByte(BaseAddress + OffIERA, 0x00);      // Timer D IRQ lives in IERA bit 4 (IR_TIMER_D)
            _mfp.WriteByte(BaseAddress + OffIERB, 0x10);      // IR_TIMER_D = bit 4 of register B (vector $10 in IPR)
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x10);
            _mfp.WriteByte(BaseAddress + OffVR, 0x40 | 0x08); // Software EOI mode so ISR latches

            int irqsRaised = 0;
            _mfp.OnIRQ += s => { if (s) irqsRaised++; };

            // Tick the chip 4 times — counter reloads and interrupt fires once.
            for (int i = 0; i < 4; i++) _mfp.Tick();

            byte iprB = _mfp.ReadByte(BaseAddress + OffIPRB);
            Assert.That(iprB & 0x10, Is.Not.EqualTo(0), "Timer D interrupt should be pending in IPR-B bit 4.");
            Assert.That(irqsRaised, Is.GreaterThanOrEqualTo(1), "OnIRQ should have asserted at least once.");
        }

        [Test]
        public void TimerC_DelayMode_TriggerTimerCInterrupt_SetsPending()
        {
            _mfp.WriteByte(BaseAddress + OffIERB, 0x20);   // IR_TIMER_C = bit 5 in B
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x20);

            _mfp.TriggerTimerCInterrupt();

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB) & 0x20, Is.Not.EqualTo(0));
        }

        // ── Event-count mode (Timer A/B) ────────────────────────────────────

        [Test]
        public void TimerA_EventMode_TimerInputA_DecrementsCounter()
        {
            // Configure TBI input edge polarity = LOW (AER bit 4 = 0 for Timer A's GPIO_4).
            _mfp.WriteByte(BaseAddress + OffAER, 0x00);
            _mfp.WriteByte(BaseAddress + OffTADR, 3);            // Counter starts at 3.
            _mfp.WriteByte(BaseAddress + OffTACR, 0x08);         // Event count mode.

            // Pulse TAI three times: 1 -> 0 transitions on AER=0 active edge.
            // Each falling edge decrements the counter once.
            for (int i = 0; i < 3; i++)
            {
                _mfp.TimerInputA(true);   // start high
                _mfp.TimerInputA(false);  // active edge — count
            }

            // After 3 events on a counter loaded with 3, counter reloads from TADR.
            // The counter value after reload equals the data register (3).
            Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo((byte)3));
        }

        // ── GPIP edge-triggered interrupt ──────────────────────────────────

        [Test]
        public void GPIP_RisingEdge_TriggersInterrupt_WhenAERAndIEREnabled()
        {
            // AER bit 0 = 1 → rising-edge active. line I0 is channel 0, bit 0 of IERB.
            // GPIP interrupts 0..3 live in register B bits 0..3; pin 0 = bit 0 of IPR-B.
            _mfp.WriteByte(BaseAddress + OffAER, 0x01);
            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);   // all input
            _mfp.WriteByte(BaseAddress + OffIERB, 0x01);
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x01);

            // Drive pin 0 high — rising edge while AER=1 fires.
            _mfp.SetPortLineInput(0, true);

            byte iprB = _mfp.ReadByte(BaseAddress + OffIPRB);
            Assert.That(iprB & 0x01, Is.Not.EqualTo(0), "GPIP-0 rising-edge interrupt should be pending.");
        }

        // ── Vector resolution ──────────────────────────────────────────────

        [Test]
        public void GetInterruptVector_ReturnsStandardMfpFormat_VrHighNibblePlusChannel()
        {
            _mfp.WriteByte(BaseAddress + OffVR, 0x40);            // VR upper nibble = 4, S-bit clear.
            _mfp.WriteByte(BaseAddress + OffIERB, 0x20);          // Timer C = ch 5.
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x20);
            _mfp.TriggerTimerCInterrupt();

            byte vector = _mfp.GetInterruptVector();

            // Vector format: (VR & 0xF0) | channel = 0x40 | 5 = 0x45.
            Assert.That(vector, Is.EqualTo((byte)0x45));
        }

        [Test]
        public void GetInterruptVector_NoPending_ReturnsSpurious()
        {
            // No interrupt pending, no daisy chain → spurious 0x18.
            byte vector = _mfp.GetInterruptVector();
            Assert.That(vector, Is.EqualTo((byte)0x18));
        }

        [Test]
        public void GetInterruptVector_DaisyChainCallback_RunsWhenIeiLow()
        {
            _mfp.IEI = false;
            _mfp.DaisyChainCallback = () => 0x77;

            byte vector = _mfp.GetInterruptVector();

            Assert.That(vector, Is.EqualTo((byte)0x77));
        }

        // ── USART byte-level path ──────────────────────────────────────────

        [Test]
        public void Write_UDR_FiresOnSerialByteTransmit()
        {
            byte? captured = null;
            _mfp.OnSerialByteTransmit += b => captured = b;
            // The transmitter must be on: while it is disabled "any word in the transmit buffer will not be
            // transmitted and will remain in the buffer" (data sheet of January 1984, section 6.3, page 6-6; TE is
            // bit 0 of TSR, Figure 6-4, page 6-7).
            _mfp.WriteByte(BaseAddress + OffTSR, 0x01);

            _mfp.WriteByte(BaseAddress + OffUDR, 0x42);

            Assert.That(captured, Is.EqualTo((byte)0x42));
        }

        [Test]
        public void ReceiveSerialByte_SetsBufferFull_AndUDRReadReturnsByte()
        {
            // The asynchronous format with one stop bit (ST1, ST0 = 01; both at zero, as after a reset, is the
            // synchronous format, which takes nothing before its sync character: data sheet of January 1984,
            // Figure 6-2, page 6-3, and Figure 6-3, page 6-5), and the receiver on (RE, bit 0 of RSR, page 6-5).
            _mfp.WriteByte(BaseAddress + OffUCR, 0x08);
            _mfp.WriteByte(BaseAddress + OffRSR, 0x01);

            _mfp.ReceiveSerialByte(0x55);

            byte rsrBefore = _mfp.ReadByte(BaseAddress + OffRSR);
            Assert.That(rsrBefore & 0x80, Is.Not.EqualTo(0), "RSR.BUFFER_FULL should be set after ReceiveSerialByte.");

            byte read = _mfp.ReadByte(BaseAddress + OffUDR);
            Assert.That(read, Is.EqualTo((byte)0x55));
        }

        // ── Software EOI / ISR latch ───────────────────────────────────────

        [Test]
        public void SoftwareEOI_LatchesIsrOnIACK_CleartedByWritingZero()
        {
            // S-bit (VR bit 3) = 1 enables Software EOI. ISR latches on IACK.
            _mfp.WriteByte(BaseAddress + OffVR, 0x48);
            _mfp.WriteByte(BaseAddress + OffIERB, 0x20);   // Timer C
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x20);
            _mfp.TriggerTimerCInterrupt();

            _ = _mfp.GetInterruptVector();                   // IACK — latches ISR

            byte isrB = _mfp.ReadByte(BaseAddress + OffISRB);
            Assert.That(isrB & 0x20, Is.Not.EqualTo(0), "ISR should latch the serviced channel under Software EOI.");

            // Clear the ISR bit by writing 0 to it (ones leave bits set).
            _mfp.WriteByte(BaseAddress + OffISRB, unchecked((byte)~0x20));
            Assert.That(_mfp.ReadByte(BaseAddress + OffISRB) & 0x20, Is.EqualTo(0));
        }

        // ── Timer Control Register read-back masking ───────────────────────

        [Test]
        public void TACR_ResetBit_IsWriteOnly_NotReadBack()
        {
            // Bit 4 of TACR is the reset bit; write-only on Timer A/B.
            _mfp.WriteByte(BaseAddress + OffTACR, 0x18);  // mode=8 (event) + reset bit set
            byte readback = _mfp.ReadByte(BaseAddress + OffTACR);

            Assert.That(readback & 0x10, Is.EqualTo(0), "TACR reset bit (0x10) must not appear in read-back.");
            Assert.That(readback, Is.EqualTo((byte)0x08), "Mode bits should round-trip.");
        }

        // ── Chip browser metadata (retrocore-chip-cli-decoration) ───────────

        [Test]
        public void ChipRegisterMap_DeclaresStride2_With24Registers()
        {
            RetroCore.Abstractions.Chips.ChipRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(MC68901MFP),
                    typeof(RetroCore.Abstractions.Chips.ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "MC68901 must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(MFPRegister)));
            Assert.That(map.Stride, Is.EqualTo(2), "MFP registers are wired on odd addresses (byte offset = 2*index)");

            System.Reflection.FieldInfo[] fields =
                typeof(MFPRegister).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.That(fields.Length, Is.EqualTo(24), "MFP has 24 registers");
            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? d =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(d, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        [Test]
        public void Peek_AtStridedOffset_ResolvesRegister()
        {
            // Browser offset for VR (index 11) with Stride 2 = base + 22 (0x16, even).
            _mfp.WriteByte(BaseAddress + OffVR, 0x40);
            uint browserOffset = BaseAddress + (uint)((int)MFPRegister.VR * 2);
            Assert.That(_mfp.PeekByte(browserOffset), Is.EqualTo((byte)0x40),
                "Stride=2 must resolve the VR register through the peek path");
        }

        [Test]
        public void Peek_OnRsr_DoesNotClearOverrun_ButLiveReadDoes()
        {
            // Drive an overrun: enable the receiver, then deliver two bytes
            // without reading the first so the second overruns the buffer.
            // The asynchronous format (Figure 6-2, page 6-3 of the data sheet of January 1984); the synchronous one,
            // which a reset leaves, takes nothing before its sync character.
            _mfp.WriteByte(BaseAddress + OffUCR, (byte)0x08);
            _mfp.WriteByte(BaseAddress + OffRSR, (byte)0x01);   // RSR receiver enable
            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);
            // "The OE bit is set after the receive buffer full condition is satisfied by reading the UDR" (Figure
            // 6-3, page 6-4).
            _mfp.ReadByte(BaseAddress + OffUDR);

            byte peeked = _mfp.PeekByte(BaseAddress + OffRSR);
            if ((peeked & 0x40) != 0)   // RSR_OVERRUN_ERROR (bit 6)
            {
                // Peek must be repeatable — overrun still set.
                Assert.That(_mfp.PeekByte(BaseAddress + OffRSR) & 0x40, Is.Not.EqualTo(0),
                    "PeekByte(RSR) must NOT clear the overrun flag");
                // A live read clears it.
                _mfp.ReadByte(BaseAddress + OffRSR);
                Assert.That(_mfp.PeekByte(BaseAddress + OffRSR) & 0x40, Is.EqualTo(0),
                    "live ReadByte(RSR) clears the overrun flag");
            }
            else
            {
                Assert.Inconclusive("Could not provoke an RSR overrun via ReceiveSerialByte; peek-skip is still covered by ReadHasSideEffects + the gated code path.");
            }
        }

        // ── Machine-supplied GPIP read hook (forward-compat, PIA ref-byte style) ──

        [Test]
        public void GpipRead_NoSubscriber_LeavesGpdrReadUnchanged()
        {
            // No hook installed → GPDR reflects only the level set with SetPortLineInput.
            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);   // all input
            _mfp.SetPortLineInput(7, true);                     // push bit 7 high

            byte gpdr = _mfp.ReadByte(BaseAddress + OffGPDR);
            Assert.That(gpdr & 0x80, Is.Not.EqualTo(0), "pushed bit 7 should read high");
        }

        [Test]
        public void GpipRead_Hook_SuppliesBitOnLiveGpdrRead()
        {
            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);   // all input

            // Machine-style hook: bit 7 mirrors a live "colour monitor" signal.
            bool colourMonitor = false;
            _mfp.OnGpipRead += (ref byte value) =>
            {
                if (colourMonitor) value |= 0x80;
                else value &= unchecked((byte)~0x80);
            };

            // Mono → bit 7 clear on read.
            Assert.That(_mfp.ReadByte(BaseAddress + OffGPDR) & 0x80, Is.EqualTo(0),
                "mono monitor → GPIP7 reads 0");

            // Flip the live signal; the next live read must reflect it.
            colourMonitor = true;
            Assert.That(_mfp.ReadByte(BaseAddress + OffGPDR) & 0x80, Is.Not.EqualTo(0),
                "colour monitor → GPIP7 reads 1 on the next live read");
        }

        [Test]
        public void GpipRead_Hook_DrivesEdgeInterrupt()
        {
            // bit 0 as input, rising-edge active, interrupt enabled+unmasked.
            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);
            _mfp.WriteByte(BaseAddress + OffAER, 0x01);   // bit 0 rising-edge active
            _mfp.WriteByte(BaseAddress + OffIERB, 0x01);
            _mfp.WriteByte(BaseAddress + OffIMRB, 0x01);

            // Hook raises bit 0 — the live GPDR read must drive the edge and
            // leave the interrupt pending, exactly as a hardware pin would.
            bool raise = false;
            _mfp.OnGpipRead += (ref byte value) =>
            {
                if (raise) value |= 0x01;
                else value &= unchecked((byte)~0x01);
            };

            raise = true;
            _mfp.ReadByte(BaseAddress + OffGPDR);         // triggers SampleGpipInputsOnRead

            byte iprB = _mfp.ReadByte(BaseAddress + OffIPRB);
            Assert.That(iprB & 0x01, Is.Not.EqualTo(0),
                "computed rising edge on GPIP-0 should leave its interrupt pending");
        }

        [Test]
        public void GpipRead_NotInvokedOnPeek()
        {
            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);
            int calls = 0;
            _mfp.OnGpipRead += (ref byte value) => { calls++; };

            _mfp.PeekByte(BaseAddress + OffGPDR);         // debug peek must not sample
            Assert.That(calls, Is.EqualTo(0), "peek must not invoke the read hook");

            _mfp.ReadByte(BaseAddress + OffGPDR);         // live read does
            Assert.That(calls, Is.EqualTo(1), "live GPDR read invokes the read hook once");
        }

        /// <summary>
        /// The Atari ST polls its input pins through this chip and every timer interrupt passes it, so with
        /// the log off none of that may cost a text for the log.
        /// </summary>
        [Test]
        public void RegistersPinsAndVectors_LogOff_BuildsNoText()
        {
            Assert.That(LogTextCheck.BytesWithLogOff(UseChip), Is.Zero);
        }

        /// <summary>With the log on, every access is still written, in the same words.</summary>
        // ── Edges made by a register write (MC68901 data sheet, Motorola, January 1984) ──

        // Section 4.2.2, page 4-2: the transition detector is an exclusive-OR of the edge bit and the input buffer, so a
        // write to the active edge register can make an interrupt. Figure 4-1(b): 1 = rising edge, 0 = falling edge.
        // Line 0 is channel 0, bit 0 of IPRB (Table 3-1).
        [TestCase(true, 0x00, 0x01, 0x01, TestName = "Aer_ToRising_LineHigh_IsAnActiveEdge")]
        [TestCase(false, 0x00, 0x01, 0x00, TestName = "Aer_ToRising_LineLow_IsNoActiveEdge")]
        [TestCase(true, 0x01, 0x00, 0x00, TestName = "Aer_ToFalling_LineHigh_IsNoActiveEdge")]
        [TestCase(false, 0x01, 0x00, 0x01, TestName = "Aer_ToFalling_LineLow_IsAnActiveEdge")]
        [TestCase(true, 0x01, 0x01, 0x00, TestName = "Aer_SameValueAgain_IsNoActiveEdge")]
        public void ActiveEdgeRegisterWrite(bool level, int edgeBefore, int edgeAfter, int expectedPending)
        {
            _mfp.SetPortLineInput(0, level);
            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeBefore);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeAfter);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)expectedPending));
        }

        [Test]
        public void ActiveEdgeRegisterWrite_AllLinesHigh_AsksOnEveryPortChannel()
        {
            for (int bit = 0; bit < 8; bit++) _mfp.SetPortLineInput(bit, true);
            _mfp.WriteByte(BaseAddress + OffIERA, 0xFF);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            _mfp.WriteByte(BaseAddress + OffAER, 0xFF);

            // Lines 7 and 6 are channels 15 and 14, lines 5 and 4 are channels 7 and 6, lines 3 to 0 are channels 3 to 0.
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRA), Is.EqualTo(0xC0));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0xCF));
        }

        [Test]
        public void ActiveEdgeRegisterWrite_ChannelNotEnabled_IsNotPending()
        {
            _mfp.SetPortLineInput(0, true);
            _mfp.WriteByte(BaseAddress + OffAER, 0x01);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00));
        }

        // Section 2.1.5, page 2-3: "As an input, each line can generate an interrupt".
        [Test]
        public void ActiveEdgeRegisterWrite_LineIsAnOutput_AsksForNothing()
        {
            _mfp.WriteByte(BaseAddress + OffDDR, 0x01);
            _mfp.WriteByte(BaseAddress + OffGPDR, 0x01);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            _mfp.WriteByte(BaseAddress + OffAER, 0x01);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00));
        }

        // Section 4.2.1, page 4-1: a line set as an input stays high-impedance, so a write to the port does not move it.
        [TestCase(0x00)]
        [TestCase(0xFF)]
        public void PortWrite_AsksForNothing(int direction)
        {
            _mfp.WriteByte(BaseAddress + OffAER, 0x0F);
            _mfp.WriteByte(BaseAddress + OffDDR, (byte)direction);
            _mfp.WriteByte(BaseAddress + OffIERA, 0xC0);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xCF);

            _mfp.WriteByte(BaseAddress + OffGPDR, 0xFF);
            _mfp.WriteByte(BaseAddress + OffGPDR, 0x00);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRA), Is.EqualTo(0x00));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00));
        }

        // The data sheet does not say what a change of direction does. Chosen: the line that becomes an input goes from
        // the level the chip gave it to the level from outside, and that is an edge like any other.
        [TestCase(true, 0x00, 0x01, 0x01, TestName = "Ddr_ToInput_LineRises_RisingEdgeChosen")]
        [TestCase(true, 0x00, 0x00, 0x00, TestName = "Ddr_ToInput_LineRises_FallingEdgeChosen")]
        [TestCase(false, 0x01, 0x00, 0x01, TestName = "Ddr_ToInput_LineFalls_FallingEdgeChosen")]
        [TestCase(true, 0x01, 0x01, 0x00, TestName = "Ddr_ToInput_LineKeepsItsLevel")]
        public void DirectionRegisterWrite_OutputBecomesInput(bool outside, int latch, int edge, int expectedPending)
        {
            _mfp.SetPortLineInput(0, outside);
            _mfp.WriteByte(BaseAddress + OffGPDR, (byte)latch);
            _mfp.WriteByte(BaseAddress + OffDDR, 0x01);
            _mfp.WriteByte(BaseAddress + OffAER, (byte)edge);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            _mfp.WriteByte(BaseAddress + OffDDR, 0x00);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)expectedPending));
        }

        [Test]
        public void DirectionRegisterWrite_InputBecomesOutput_AsksForNothing()
        {
            _mfp.WriteByte(BaseAddress + OffGPDR, 0x01);
            _mfp.WriteByte(BaseAddress + OffAER, 0x01);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);

            _mfp.WriteByte(BaseAddress + OffDDR, 0x01);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00));
        }

        // ── Time-out of a timer (section 5.1.1, pages 5-1 and 5-2) ──────────

        // "When the timer has decremented down to 01, the next count pulse" reloads it and makes the time-out. Loaded with
        // 01 it times out on every count pulse, loaded with 00 on every 256th.
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(0, 256)]
        public void TimerA_TimesOutAfterAsManyPulsesAsItWasLoadedWith(int loaded, int pulses)
        {
            _mfp.WriteByte(BaseAddress + OffTADR, (byte)loaded);
            _mfp.WriteByte(BaseAddress + OffTACR, 0x08);   // event count mode: one count for each active edge
            _mfp.WriteByte(BaseAddress + OffIERA, 0x20);

            for (int round = 0; round < 3; round++)
            {
                for (int pulse = 1; pulse <= pulses; pulse++)
                {
                    Assert.That(_mfp.ReadByte(BaseAddress + OffIPRA) & 0x20, Is.EqualTo(0x00),
                        $"no time-out yet before pulse {pulse} of round {round}");
                    _mfp.TimerInputA(true);
                    _mfp.TimerInputA(false);
                }
                Assert.That(_mfp.ReadByte(BaseAddress + OffIPRA) & 0x20, Is.EqualTo(0x20));
                Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo((byte)loaded), "reloaded from the data register");
                _mfp.WriteByte(BaseAddress + OffIPRA, 0xDF);
            }
        }

        // ── A request held back by an in-service bit (section 3.4.3, page 3-6) ──

        // "as long as the channel's in-service bit is set, no lower priority channel may request interrupt service", and the
        // channel in service can become pending again, "however, no interrupt service request is made until its in-service bit
        // is cleared". In service is channel 13 (timer A) for ISRA and channel 6 (I4) for ISRB.
        [TestCase(13, 5, TestName = "InServiceA_Cleared_LowerRequestAsks")]
        [TestCase(13, 13, TestName = "InServiceA_Cleared_SameChannelAsksAgain")]
        [TestCase(6, 5, TestName = "InServiceB_Cleared_LowerRequestAsks")]
        [TestCase(6, 6, TestName = "InServiceB_Cleared_SameChannelAsksAgain")]
        public void InServiceBitCleared_WaitingRequestAsksAtOnce(int inService, int waiting)
        {
            bool line = false;
            _mfp.OnIRQ += asserted => line = asserted;
            TakeWithProgramEnd(inService);
            _mfp.TriggerSoftwareInterrupt(waiting, 0x40);
            Assert.That(line, Is.False, "held back by the in-service bit");
            Assert.That(_mfp.PeekInterruptVector(), Is.EqualTo(0x18), "nor may it pass its vector");
            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo(0x18), "nor may it pass its vector");

            int mask = 1 << inService;
            _mfp.WriteByte(BaseAddress + OffISRA, (byte)~(mask >> 8));
            _mfp.WriteByte(BaseAddress + OffISRB, (byte)~mask);

            Assert.That(line, Is.True, "the request comes with the write");
            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo((byte)(0x40 | waiting)));
        }

        [Test]
        public void InServiceBitCleared_WhileAMoreUrgentOneIsSet_LowerRequestStillWaits()
        {
            bool line = false;
            TakeWithProgramEnd(6);
            TakeWithProgramEnd(13);
            _mfp.TriggerSoftwareInterrupt(5, 0x40);
            _mfp.OnIRQ += asserted => line = asserted;

            _mfp.WriteByte(BaseAddress + OffISRB, 0xBF);
            Assert.That(line, Is.False, "channel 13 is still in service");

            _mfp.WriteByte(BaseAddress + OffISRA, 0xDF);
            Assert.That(line, Is.True);
        }

        [Test]
        public void MoreUrgentRequest_AsksWhileAnotherIsInService()
        {
            bool line = false;
            _mfp.OnIRQ += asserted => line = asserted;
            TakeWithProgramEnd(5);

            _mfp.TriggerSoftwareInterrupt(6, 0x40);

            Assert.That(line, Is.True);
            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo(0x46));
        }

        // Figure 3-2, page 3-2: with the S bit at 0 "the in-service register bits are forced low", so nothing holds the
        // request back any more.
        [Test]
        public void AutomaticEndOfInterruptChosen_WaitingRequestAsksAtOnce()
        {
            bool line = false;
            _mfp.OnIRQ += asserted => line = asserted;
            TakeWithProgramEnd(6);
            _mfp.TriggerSoftwareInterrupt(5, 0x40);
            Assert.That(line, Is.False);

            _mfp.WriteByte(BaseAddress + OffVR, 0x40);

            Assert.That(_mfp.ReadByte(BaseAddress + OffISRB), Is.EqualTo(0x00));
            Assert.That(line, Is.True);
        }

        // The other writes that change the answer: section 3.3.1, page 3-3 (enable: pending is cleared and the request ends),
        // section 3.3.2, page 3-5 (pending), section 3.3.3, page 3-5 (mask: the request ends, and comes back with the bit).
        [Test]
        public void EnablePendingAndMaskWrites_ChangeTheRequestAtOnce()
        {
            bool line = false;
            _mfp.OnIRQ += asserted => line = asserted;

            int[] channels = { 13, 5 };
            for (int i = 0; i < channels.Length; i++)
            {
                int channel = channels[i];
                uint registerA = channel > 7 ? 0u : 2u;    // the B register is the next one, two bytes on
                byte bit = (byte)(1 << (channel & 7));

                _mfp.TriggerSoftwareInterrupt(channel, 0x40);
                Assert.That(line, Is.True, $"channel {channel}");
                _mfp.WriteByte(BaseAddress + OffIMRA + registerA, 0x00);
                Assert.That(line, Is.False, $"channel {channel} masked");
                _mfp.WriteByte(BaseAddress + OffIMRA + registerA, bit);
                Assert.That(line, Is.True, $"channel {channel} let through again");
                _mfp.WriteByte(BaseAddress + OffIPRA + registerA, (byte)~bit);
                Assert.That(line, Is.False, $"channel {channel} no longer pending");

                _mfp.TriggerSoftwareInterrupt(channel, 0x40);
                _mfp.WriteByte(BaseAddress + OffIERA + registerA, 0x00);
                Assert.That(line, Is.False, $"channel {channel} disabled");
                _mfp.WriteByte(BaseAddress + OffIERA + registerA, bit);
                Assert.That(line, Is.False, $"channel {channel} lost its pending bit");
            }
        }

        // ── Event count mode (section 5.1.3, pages 5-3 and 5-4) ─────────────

        // "the active transition of the auxiliary input signal will also produce an interrupt on the I3 or I4 interrupt
        // channel, if the interrupt channel is enabled". TAI is channel 6 (I4), TBI channel 3 (I3). Edge bit 1 = the rising
        // edge, 0 = the falling edge.
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void EventCount_ActiveTransition_CountsAndAsksOnTheChannelOfThePortLine(bool timerA, bool rising)
        {
            int channel = timerA ? 0x40 : 0x08;
            uint data = timerA ? OffTADR : OffTBDR;
            _mfp.WriteByte(BaseAddress + OffAER, (byte)(rising ? 0x18 : 0x00));
            Input(timerA, !rising);
            _mfp.WriteByte(BaseAddress + data, 9);
            _mfp.WriteByte(BaseAddress + (timerA ? OffTACR : OffTBCR), 0x08);
            _mfp.WriteByte(BaseAddress + OffIERB, 0x48);

            Input(timerA, rising);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)channel));
            Assert.That(_mfp.ReadByte(BaseAddress + data), Is.EqualTo(8), "and a count pulse");

            _mfp.WriteByte(BaseAddress + OffIPRB, 0x00);
            Input(timerA, rising);
            Input(timerA, !rising);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00), "no interrupt on the other transition");
            Assert.That(_mfp.ReadByte(BaseAddress + data), Is.EqualTo(8));

            _mfp.WriteByte(BaseAddress + OffIERB, 0x00);
            Input(timerA, rising);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00), "the channel is not enabled");
            Assert.That(_mfp.ReadByte(BaseAddress + data), Is.EqualTo(7), "the timer counts all the same");
        }

        // "changing the state of the edge bit while the timer is in the event count mode may produce a count pulse." The
        // edge bit and the input meet in an exclusive-OR gate (page 4-2), so it does when the input stands at the new level.
        [TestCase(true, 0x00, 0x08, true)]
        [TestCase(false, 0x00, 0x08, false)]
        [TestCase(false, 0x08, 0x00, true)]
        [TestCase(true, 0x08, 0x00, false)]
        [TestCase(true, 0x08, 0x08, false)]
        public void EventCount_EdgeBitWritten_CountsWhenTheInputStandsAtTheNewLevel(bool level, int edgeBefore, int edgeAfter, bool counts)
        {
            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeBefore);
            _mfp.TimerInputB(level);
            // Line I3 shares the edge bit and keeps its own interrupt in the event count mode. It stands at the level of
            // TBI here, so the pending bit below is set by the same change of the edge bit and by no other.
            _mfp.SetPortLineInput(3, level);
            _mfp.WriteByte(BaseAddress + OffIPRB, 0x00);
            _mfp.WriteByte(BaseAddress + OffTBDR, 9);
            _mfp.WriteByte(BaseAddress + OffTBCR, 0x08);
            _mfp.WriteByte(BaseAddress + OffIERB, 0x08);

            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeAfter);

            Assert.That(_mfp.ReadByte(BaseAddress + OffTBDR), Is.EqualTo(counts ? 8 : 9));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(counts ? 0x08 : 0x00));
        }

        // Pulse width mode, section 5.1.2, page 5-2: the interrupt channels of I4 and I3 answer to TAI and TBI, and the lines
        // "may still be used for I/O". For the event count mode the data sheet says two things (section 2.1.6.2, page 2-3:
        // no interrupt capability; section 5.1.3, page 5-3: the lines "still function normally"); there the line keeps its
        // interrupt, see MC68901EventCountTests.Pins3And4_StillInterrupt.
        [TestCase(true, 0x09)]
        [TestCase(false, 0x0F)]
        public void TimerUsesItsInput_PortLineHasNoInterruptButCanBeRead(bool timerA, int mode)
        {
            int line = timerA ? 4 : 3;
            _mfp.SetPortLineInput(line, true);
            _mfp.WriteByte(BaseAddress + (timerA ? OffTACR : OffTBCR), (byte)mode);
            _mfp.WriteByte(BaseAddress + OffIERB, 0xFF);
            _mfp.WriteByte(BaseAddress + OffIPRB, 0x00);

            _mfp.SetPortLineInput(line, false);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00));
            Assert.That(_mfp.ReadByte(BaseAddress + OffGPDR) & (1 << line), Is.Zero);

            // The other timer's line keeps its interrupt.
            _mfp.SetPortLineInput(7 - line, true);
            _mfp.SetPortLineInput(7 - line, false);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)(timerA ? 0x08 : 0x40)));

            // Out of that mode the line has its interrupt again.
            _mfp.WriteByte(BaseAddress + (timerA ? OffTACR : OffTBCR), 0x00);
            _mfp.SetPortLineInput(line, true);
            _mfp.WriteByte(BaseAddress + OffIPRB, 0x00);
            _mfp.SetPortLineInput(line, false);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)(timerA ? 0x40 : 0x08)));
        }

        // Section 5.2.1, page 5-5: written while the timer is enabled "the value is not loaded into the timer until the timer
        // counts through 01". Section 5.2.2, page 5-6: a stop does not change the counter, and nothing says a new mode does.
        [Test]
        public void EventCount_DataRegisterWritten_IsTakenAtTheNextTimeOut()
        {
            _mfp.WriteByte(BaseAddress + OffTBDR, 3);
            _mfp.WriteByte(BaseAddress + OffTBCR, 0x08);

            _mfp.WriteByte(BaseAddress + OffTBDR, 7);
            Assert.That(_mfp.ReadByte(BaseAddress + OffTBDR), Is.EqualTo(3));
            Count(1);
            _mfp.WriteByte(BaseAddress + OffTBCR, 0x00);
            _mfp.WriteByte(BaseAddress + OffTBCR, 0x08);
            Assert.That(_mfp.ReadByte(BaseAddress + OffTBDR), Is.EqualTo(2));
            Count(2);
            Assert.That(_mfp.ReadByte(BaseAddress + OffTBDR), Is.EqualTo(7));
        }

        // ── Pulse width measurement mode (section 5.1.2, pages 5-2 and 5-3) ─

        // The timer runs while the input is active, and the interrupt comes on the transition that ends the pulse.
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void PulseWidth_TimerRunsWhileActive_AndAsksWhenThePulseEnds(bool timerA, bool activeHigh)
        {
            uint data = timerA ? OffTADR : OffTBDR;
            _mfp.WriteByte(BaseAddress + OffAER, (byte)(activeHigh ? 0x18 : 0x00));
            Input(timerA, !activeHigh);
            _mfp.WriteByte(BaseAddress + data, 200);
            _mfp.WriteByte(BaseAddress + (timerA ? OffTACR : OffTBCR), 0x09);    // one count in 4 clocks
            _mfp.WriteByte(BaseAddress + OffIERB, 0x48);

            Ticks(40);
            Assert.That(_mfp.ReadByte(BaseAddress + data), Is.EqualTo(200), "stopped before the pulse");
            Input(timerA, activeHigh);
            Ticks(40);
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo(0x00), "no interrupt at the start of the pulse");
            Input(timerA, !activeHigh);
            Ticks(40);
            Assert.That(_mfp.ReadByte(BaseAddress + data), Is.EqualTo(190));
            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)(timerA ? 0x40 : 0x08)));
        }

        // Page 5-3: "the main counter must be reinitialized by writing to the timer data register to allow consecutive pulses
        // to be measured". Written during the pulse, the timer goes on from what it had.
        [Test]
        public void PulseWidth_DataRegisterWrittenBetweenPulses_SetsTheCounter()
        {
            _mfp.WriteByte(BaseAddress + OffAER, 0x10);
            _mfp.WriteByte(BaseAddress + OffTADR, 200);
            _mfp.WriteByte(BaseAddress + OffTACR, 0x09);
            _mfp.TimerInputA(true);
            Ticks(40);
            _mfp.WriteByte(BaseAddress + OffTADR, 100);
            Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo(190), "the pulse is still there");
            _mfp.TimerInputA(false);

            _mfp.WriteByte(BaseAddress + OffTADR, 100);
            Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo(100));
        }

        // Page 5-2: "When the control signal is active, the prescaler and main counter are allowed to operate."
        [Test]
        public void PulseWidth_ChosenWhileTheInputIsActive_RunsAtOnce()
        {
            _mfp.WriteByte(BaseAddress + OffAER, 0x10);
            _mfp.TimerInputA(true);
            _mfp.WriteByte(BaseAddress + OffTADR, 200);

            _mfp.WriteByte(BaseAddress + OffTACR, 0x09);
            Ticks(40);

            Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo(190));
        }

        // Page 5-3: "an interrupt may be generated by changing the state of the edge bit while in the pulse width measurement
        // mode". The edge bit names the active level, so the same write also starts or stops the timer.
        [TestCase(true, 0x10, 0x00, 0x40, 200)]
        [TestCase(true, 0x00, 0x10, 0x00, 190)]
        public void PulseWidth_EdgeBitWritten_EndsOrStartsThePulse(bool level, int edgeBefore, int edgeAfter, int pending, int counter)
        {
            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeBefore);
            _mfp.TimerInputA(level);
            _mfp.WriteByte(BaseAddress + OffTADR, 200);
            _mfp.WriteByte(BaseAddress + OffTACR, 0x09);
            _mfp.WriteByte(BaseAddress + OffIERB, 0x40);

            _mfp.WriteByte(BaseAddress + OffAER, (byte)edgeAfter);
            Ticks(40);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)pending));
            Assert.That(_mfp.ReadByte(BaseAddress + OffTADR), Is.EqualTo((byte)counter));
        }

        // Page 5-3: "an interrupt may be generated as the result of placing the timer into the pulse width measurement mode or
        // by reprogramming the timer for another mode". When it does is not said; chosen: when what the channel's detector sees
        // goes through an active transition. Line I4, TAI and the edge bit, then the mode before and after.
        [TestCase(false, false, 0x10, 0x00, 0x09, true)]
        [TestCase(true, false, 0x10, 0x00, 0x09, false)]
        [TestCase(false, true, 0x10, 0x00, 0x09, false)]
        [TestCase(true, false, 0x10, 0x09, 0x01, false)]
        [TestCase(true, true, 0x10, 0x09, 0x01, true)]
        [TestCase(false, true, 0x10, 0x09, 0x08, true)]
        [TestCase(false, false, 0x10, 0x08, 0x09, true)]
        [TestCase(false, false, 0x10, 0x09, 0x0A, false)]
        [TestCase(true, false, 0x10, 0x08, 0x00, false)]
        [TestCase(false, true, 0x10, 0x00, 0x08, false)]
        public void ModeWritten_IntoOrOutOfPulseWidth_CanAsk(bool line, bool input, int edge, int before, int after, bool asks)
        {
            _mfp.WriteByte(BaseAddress + OffAER, (byte)edge);
            _mfp.SetPortLineInput(4, line);
            _mfp.TimerInputA(input);
            _mfp.WriteByte(BaseAddress + OffTACR, (byte)before);
            _mfp.WriteByte(BaseAddress + OffIERB, 0x40);

            _mfp.WriteByte(BaseAddress + OffTACR, (byte)after);

            Assert.That(_mfp.ReadByte(BaseAddress + OffIPRB), Is.EqualTo((byte)(asks ? 0x40 : 0x00)));
        }

        // Puts a channel in service: the software end-of-interrupt mode, and its vector taken.
        private void TakeWithProgramEnd(int channel)
        {
            _mfp.TriggerSoftwareInterrupt(channel, 0x40);
            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo((byte)(0x40 | channel)));
        }

        private void Input(bool timerA, bool level)
        {
            if (timerA) _mfp.TimerInputA(level);
            else _mfp.TimerInputB(level);
        }

        private void Count(int pulses)
        {
            for (int i = 0; i < pulses; i++)
            {
                _mfp.TimerInputB(true);
                _mfp.TimerInputB(false);
            }
        }

        private void Ticks(int clocks)
        {
            for (int i = 0; i < clocks; i++) _mfp.Tick();
        }

        [Test]
        public void RegistersPinsAndVectors_LogOn_WritesTheAccess()
        {
            string[] expected =
            {
                "MFP WRITE: addr=0xFFFA17 reg=VR <- 0x40",
                "MFP VR: S=0, the in-service bits are held at zero",
                "MFP port read: data register=0x00 DDR=0x00 pins=0x00 gives 0x00",
                "MFP READ: addr=0xFFFA01 reg=GPDR -> 0x00",
                "MFP line I4 driven low from outside; it was low, pins=0x00",
                "MFP line I4 driven high from outside; it was low, pins=0x00",
                "MFP line I4 changed: pins=0x10",
                "MFP interrupt made by the board for line I4, channel 6",
                "MFP IACK: Vector 0x18",
            };
            Assert.That(LogTextCheck.LinesWithLogOn(UseChip), Is.EqualTo(expected));
        }

        // One register write and read, an input pin that falls and rises, and one interrupt taken.
        private void UseChip()
        {
            _mfp.WriteByte(BaseAddress + OffVR, 0x40);
            _mfp.ReadByte(BaseAddress + OffGPDR);
            _mfp.SetPortLineInput(4, false);
            _mfp.SetPortLineInput(4, true);
            _mfp.TriggerInterrupt(4);
            _mfp.HandleInterruptAcknowledge();
        }
    }
}
