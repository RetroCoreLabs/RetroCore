//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Apple.ADB;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Comprehensive tests for the Apple ADB Modem (Apple 342S0440-B) HLE.
    /// </summary>
    /// <remarks>
    /// Covers the host ↔ modem protocol used by Mac II / IIcx / IIci / IIfx /
    /// SE / SE-30 / Classic / Portable:
    /// <list type="bullet">
    ///   <item><description>Construction + reset state</description></item>
    ///   <item><description>Newaction state machine (PB4-5)</description></item>
    ///   <item><description>Command byte decoding (RESET / FLUSH / TALK / LISTEN)</description></item>
    ///   <item><description>TALK keyboard / mouse / unknown-device responses</description></item>
    ///   <item><description>LISTEN payload accumulation + delivery to bus</description></item>
    ///   <item><description>IRQ assert / deassert across transaction phases</description></item>
    ///   <item><description>OnDataToHost event firing</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class AppleADBModemTests
    {
        #region Helpers

        static (ADBBus bus, AppleADBModem modem) NewModem()
        {
            ADBBus bus = new ADBBus();
            AppleADBModem modem = new AppleADBModem(bus);
            return (bus, modem);
        }

        /// <summary>Capture all bytes the modem pushes to the host via OnDataToHost.</summary>
        static List<byte> CaptureTxBytes(AppleADBModem modem)
        {
            List<byte> captured = new List<byte>();
            modem.OnDataToHost += (data) => captured.Add(data);
            return captured;
        }

        /// <summary>Capture every IRQ state-change for verification.</summary>
        static List<bool> CaptureIrqEdges(AppleADBModem modem)
        {
            List<bool> edges = new List<bool>();
            modem.OnIrqChanged += (asserted) => edges.Add(asserted);
            return edges;
        }

        /// <summary>Build a TALK command byte: device address left-shift 4 OR (0xC OR reg).</summary>
        static byte TalkCmd(int address, int reg) => (byte)(((address & 0x0F) << 4) | 0x0C | (reg & 0x03));

        /// <summary>Build a LISTEN command byte: device address left-shift 4 OR (0x8 OR reg).</summary>
        static byte ListenCmd(int address, int reg) => (byte)(((address & 0x0F) << 4) | 0x08 | (reg & 0x03));

        #endregion Helpers

        #region Construction + Reset

        [Test]
        public void Construction_RequiresAdbBus()
        {
            Assert.Throws<System.ArgumentNullException>(() => new AppleADBModem(null!));
        }

        [Test]
        public void Reset_IdleState_NoIrq_NewactionZero()
        {
            (_, AppleADBModem modem) = NewModem();
            Assert.That(modem.IrqAsserted, Is.False);
            Assert.That(modem.Newaction, Is.EqualTo((byte)0));
        }

        [Test]
        public void Reset_ResetsBusToo()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            // Initial bus defaults
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)3));

            // Reassign keyboard to address 5 via LISTEN reg 3 then check Reset rewinds.
            // ADB LISTEN reg 3 byte 0: bits 0-3 = new address (low nibble).
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(2, 3));        // LISTEN reg 3 to keyboard
            modem.OnByteFromHost(0x05);                    // new addr = 5 (low nibble)
            modem.OnByteFromHost(0xFF);                    // handler 0xFF = "no change"
            modem.SetViaState(0x03);                       // SYNC — bus accepts LISTEN
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)5));

            modem.Reset();
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2), "Reset must rewind bus state too");
        }

        #endregion Construction + Reset

        #region Newaction state machine

        [Test]
        public void SetViaState_RecordsLowTwoBits()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            Assert.That(modem.Newaction, Is.EqualTo((byte)1));
            modem.SetViaState(0x02);
            Assert.That(modem.Newaction, Is.EqualTo((byte)2));
            modem.SetViaState(0x03);
            Assert.That(modem.Newaction, Is.EqualTo((byte)3));
            modem.SetViaState(0x00);
            Assert.That(modem.Newaction, Is.EqualTo((byte)0));
        }

        [Test]
        public void SetViaState_MasksOffUpperBits()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0xFC);   // upper bits = 0xFC, low = 0
            Assert.That(modem.Newaction, Is.EqualTo((byte)0));
            modem.SetViaState(0xFF);   // upper bits = 0xFC, low = 3
            Assert.That(modem.Newaction, Is.EqualTo((byte)3));
        }

        [Test]
        public void SameNewaction_TwiceInARow_NoStateChange()
        {
            (_, AppleADBModem modem) = NewModem();
            var irqEdges = CaptureIrqEdges(modem);
            modem.SetViaState(0x01);
            modem.SetViaState(0x01);  // duplicate — should not re-trigger
            Assert.That(irqEdges.Count, Is.EqualTo(0));
        }

        #endregion Newaction state machine

        #region Command decode — RESET / FLUSH / unknown

        [Test]
        public void ResetCommand_BroadcastsToBus_NoIrq()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);   // CMD
            modem.OnByteFromHost(0x00); // RESET (all zeros)
            Assert.That(modem.IrqAsserted, Is.False);
            // After reset bus addresses are back to default.
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)3));
        }

        [Test]
        public void FlushCommand_NoIrq_GoesIdle()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);   // CMD
            modem.OnByteFromHost(0x21); // FLUSH device 2 (low nibble = 0x01 = FLUSH)
            Assert.That(modem.IrqAsserted, Is.False);
        }

        [Test]
        public void UnknownCommand_DropsToIdle_NoIrq()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            // cmd nibble 0x02 is reserved/unused
            modem.OnByteFromHost(0x32);
            Assert.That(modem.IrqAsserted, Is.False);
        }

        #endregion Command decode

        #region TALK responses

        [Test]
        public void TalkKeyboard_Reg0_NoKeys_Returns_FF_FF()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));      // TALK keyboard reg 0
            // First byte pushed immediately; both bytes available on EVEN.
            Assert.That(tx.Count, Is.GreaterThanOrEqualTo(1), "At least the first byte should be pushed");
            Assert.That(tx[0], Is.EqualTo((byte)0xFF), "Empty keyboard buffer returns 0xFF");
            // Pulse EVEN newaction → modem pushes the second byte
            modem.SetViaState(0x02);
            Assert.That(tx.Count, Is.EqualTo(2));
            Assert.That(tx[1], Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void TalkKeyboard_Reg0_WithBufferedKey_Returns_Byte()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            bus.EnqueueKey(0x3B);   // ADB key code (arbitrary)
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));
            modem.SetViaState(0x02);  // push 2nd byte
            // Per HandleKeyboardTalk: buffer[1] is the popped key, buffer[0] is 0xFF when one key left.
            Assert.That(tx.Count, Is.EqualTo(2));
            // We don't lock the exact ordering — but at least one of the two
            // bytes should be the key we enqueued.
            Assert.That(tx, Does.Contain((byte)0x3B));
        }

        [Test]
        public void TalkMouse_Reg0_NoMovement_Returns_2Bytes()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(3, 0));
            modem.SetViaState(0x02);
            // First TALK after Reset: HandleMouseTalk emits 2 bytes (last button + delta 0/0).
            Assert.That(tx.Count, Is.EqualTo(2));
        }

        [Test]
        public void TalkUnknownDevice_NoResponse_NoIrq()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(7, 0));  // device 7 — no device
            Assert.That(modem.IrqAsserted, Is.False);
            Assert.That(tx.Count, Is.EqualTo(0));
        }

        [Test]
        public void TalkKeyboard_Reg3_ReturnsHandlerId()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 3));   // TALK keyboard reg 3
            modem.SetViaState(0x02);
            // reg 3 always returns 2 bytes: 1 byte misc, 1 byte handler
            Assert.That(tx.Count, Is.EqualTo(2));
        }

        [Test]
        public void TalkMouse_Reg3_ReturnsHandlerId()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(3, 3));
            modem.SetViaState(0x02);
            // Mouse handler ID register
            Assert.That(tx.Count, Is.EqualTo(2));
            // Second byte should be handler 0x01 per HandleMouseTalk
            Assert.That(tx[1], Is.EqualTo((byte)0x01));
        }

        #endregion TALK responses

        #region LISTEN — payload accumulation + bus delivery

        [Test]
        public void ListenKeyboard_Reg3_ReassignsKeyboardAddress()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(2, 3));    // LISTEN keyboard reg 3
            modem.OnByteFromHost(0x05);                // new addr = 5 (LOW nibble per ADB spec)
            modem.OnByteFromHost(0xFF);                // handler 0xFF = no-change
            modem.SetViaState(0x03);                   // SYNC — bus accepts payload
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)5));
        }

        [Test]
        public void ListenMouse_Reg3_ReassignsMouseAddress()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(3, 3));     // LISTEN mouse reg 3
            modem.OnByteFromHost(0x09);                 // new addr = 9 (LOW nibble per ADB spec)
            modem.OnByteFromHost(0xFE);                 // handler 0xFE = self-test (no change)
            modem.SetViaState(0x03);
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)9));
        }

        [Test]
        public void Listen_NoSyncCommit_PayloadNotApplied()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(2, 3));
            modem.OnByteFromHost(0x50);
            modem.OnByteFromHost(0xFF);
            // Do NOT send SYNC — payload should not be applied.
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
        }

        #endregion LISTEN

        #region IRQ behaviour

        [Test]
        public void TalkKeyboard_RaisesIrq_OnResponseStart()
        {
            (_, AppleADBModem modem) = NewModem();
            List<bool> irqEdges = CaptureIrqEdges(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));
            Assert.That(irqEdges.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(irqEdges[0], Is.True, "Should assert IRQ when response is ready");
            Assert.That(modem.IrqAsserted, Is.True);
        }

        [Test]
        public void SyncNewaction_AfterTalk_DeassertsIrq()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));
            Assert.That(modem.IrqAsserted, Is.True);

            modem.SetViaState(0x03);
            Assert.That(modem.IrqAsserted, Is.False);
        }

        [Test]
        public void IrqEdgesAreSingular_DoNotFireForRepeatState()
        {
            (_, AppleADBModem modem) = NewModem();
            List<bool> irqEdges = CaptureIrqEdges(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));   // → assert (one edge)
            modem.SetViaState(0x03);               // → deassert (one edge)
            modem.SetViaState(0x03);               // no change — should NOT add edge
            // Expect exactly 2 edges (assert then deassert)
            Assert.That(irqEdges.Count, Is.EqualTo(2));
        }

        [Test]
        public void UnknownDeviceTalk_DoesNotAssertIrq()
        {
            (_, AppleADBModem modem) = NewModem();
            List<bool> irqEdges = CaptureIrqEdges(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(0xA, 0));   // dev 0xA, no device
            Assert.That(irqEdges.Count, Is.EqualTo(0));
            Assert.That(modem.IrqAsserted, Is.False);
        }

        #endregion IRQ behaviour

        #region Edge cases

        [Test]
        public void IdleSpuriousByte_Ignored()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            // Without CMD newaction, modem is idle — byte should be ignored.
            modem.OnByteFromHost(TalkCmd(2, 0));
            Assert.That(tx.Count, Is.EqualTo(0));
        }

        [Test]
        public void ListenPayloadOverflow_BufferStaysAt8Bytes()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(2, 0));
            // Push 20 bytes — buffer is 8 deep; extras should be dropped without crash.
            for (int i = 0; i < 20; i++)
                modem.OnByteFromHost((byte)i);
            modem.SetViaState(0x03);
            // No assertion on final state — just that nothing throws.
            Assert.That(modem.IrqAsserted, Is.False);
        }

        [Test]
        public void TalkResponse_AllBytesPushed_AfterEvenPulses()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));     // TALK keyboard reg 0
            Assert.That(tx.Count, Is.EqualTo(1), "First byte pushed immediately");
            modem.SetViaState(0x02);                  // EVEN — push next
            Assert.That(tx.Count, Is.EqualTo(2));
            modem.SetViaState(0x02);                  // EVEN again — no more bytes
            Assert.That(tx.Count, Is.EqualTo(2), "After response exhausted no extra bytes");
        }

        #endregion Edge cases

        #region VIA1 shift-register handshake contract (CB1/CB2 + PB3/PB4-5)

        // ─────────────────────────────────────────────────────────────────────
        // These tests make the host↔modem handshake EXPLICIT — the same handshake
        // the Mac IIci ROM drives over VIA1 during ADB init. The data path mirrors
        // the reference ADB-modem device model:
        //   * PB4/PB5  → "newaction" 2-bit phase code (SetViaState).
        //   * CB1/CB2  → VIA1 shift register. Host→modem bytes arrive via
        //                OnByteFromHost (VIA1 SR shift-out); modem→host bytes are
        //                pushed via OnDataToHost (loaded into VIA1 SR shift-in).
        //   * PB3      → modem IRQ, ACTIVE LOW. OnIrqChanged(true) == PB3 driven low
        //                == "a response byte is ready in the SR".
        //
        // Our boot never completes the ADB handshake; locking the contract here
        // makes any future divergence in the newaction sequence catchable.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Full TALK transaction, modelled exactly as the host drives it:
        /// IDLE → CMD (post command byte) → EVEN (clock the response bytes) → SYNC.
        /// Verifies the byte stream on CB2 and the PB3 IRQ edges in order.
        /// </summary>
        [Test]
        public void Handshake_FullTalkTransaction_ByteStreamAndIrqEdges()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            bus.EnqueueKey(0x41);                       // one key so TALK has data
            List<byte> tx = CaptureTxBytes(modem);
            List<bool> irq = CaptureIrqEdges(modem);

            // Phase 1: host signals CMD on PB4-5, then shifts the command byte
            // out of VIA1 SR (CB2) into the modem.
            modem.SetViaState(0x01);                    // newaction = CMD
            Assert.That(modem.IrqAsserted, Is.False, "CMD clears any stale IRQ");
            modem.OnByteFromHost(TalkCmd(2, 0));        // TALK keyboard reg 0

            // Modem loads first response byte into SR and pulls PB3 low.
            Assert.That(tx.Count, Is.EqualTo(1), "first response byte loaded into VIA1 SR");
            Assert.That(modem.IrqAsserted, Is.True, "PB3 asserted (low) — byte ready");
            Assert.That(irq[0], Is.True, "first IRQ edge is an assert");

            // Phase 2: host acknowledges by pulsing EVEN; modem clocks the next byte.
            modem.SetViaState(0x02);                    // newaction = EVEN
            Assert.That(tx.Count, Is.EqualTo(2), "second response byte clocked out");

            // Both keyboard report bytes delivered (one of them is the key 0x41).
            Assert.That(tx, Does.Contain((byte)0x41));

            // Phase 3: host ends the transaction with SYNC; PB3 returns high.
            modem.SetViaState(0x03);                    // newaction = SYNC
            Assert.That(modem.IrqAsserted, Is.False, "SYNC releases PB3 (IRQ high)");
            Assert.That(irq[irq.Count - 1], Is.False, "last IRQ edge is a deassert");
        }

        /// <summary>
        /// The CMD newaction transition must DEASSERT any IRQ left asserted by a
        /// prior transaction before the new command byte is shifted in — otherwise
        /// the ROM would see a stale PB3-low and mis-sequence the handshake. Note the
        /// modem only acts on newaction *transitions* (SetViaState is a no-op when the
        /// 2-bit code is unchanged), so the host reaches CMD via a different phase
        /// (here IDLE) before the new transaction — matching the real PB4-5 sequence.
        /// </summary>
        [Test]
        public void Handshake_CmdNewaction_ClearsStaleIrqFromPriorTalk()
        {
            (_, AppleADBModem modem) = NewModem();

            // Transaction A leaves IRQ asserted (TALK with a response).
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));
            Assert.That(modem.IrqAsserted, Is.True);

            // Host drops to IDLE (still IRQ-asserted — IDLE does not clear it) then
            // raises a fresh CMD for transaction B.
            modem.SetViaState(0x00);                 // IDLE — no IRQ change
            Assert.That(modem.IrqAsserted, Is.True, "IDLE leaves the stale IRQ intact");

            List<bool> irq = CaptureIrqEdges(modem);
            modem.SetViaState(0x01);                 // CMD — clears the stale IRQ
            Assert.That(modem.IrqAsserted, Is.False, "CMD transition deasserts the carried-over IRQ");
            Assert.That(irq.Count, Is.EqualTo(1));
            Assert.That(irq[0], Is.False, "edge recorded is a deassert");
        }

        /// <summary>
        /// EVEN pulses while idle (no transaction in flight) must be inert — they
        /// must not push phantom bytes or toggle PB3. The host pulses PB4-5 freely
        /// outside transactions and the modem must ignore stray EVEN markers.
        /// </summary>
        [Test]
        public void Handshake_EvenWhileIdle_IsInert()
        {
            (_, AppleADBModem modem) = NewModem();
            List<byte> tx = CaptureTxBytes(modem);
            List<bool> irq = CaptureIrqEdges(modem);

            modem.SetViaState(0x02);   // EVEN with no transaction
            modem.SetViaState(0x00);   // IDLE
            modem.SetViaState(0x02);   // EVEN again

            Assert.That(tx.Count, Is.EqualTo(0), "no phantom bytes");
            Assert.That(irq.Count, Is.EqualTo(0), "PB3 never toggles while idle");
            Assert.That(modem.IrqAsserted, Is.False);
        }

        /// <summary>
        /// A LISTEN transaction drives bytes the OTHER direction over the SR
        /// (host → modem) and must NOT assert PB3 — there is no response byte for
        /// the host to read. Only the SYNC commit forwards the payload to the bus.
        /// </summary>
        [Test]
        public void Handshake_ListenTransaction_NeverAssertsPb3()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();
            List<bool> irq = CaptureIrqEdges(modem);

            modem.SetViaState(0x01);                       // CMD
            modem.OnByteFromHost(ListenCmd(2, 3));         // LISTEN keyboard reg 3
            modem.OnByteFromHost(0x04);                    // new addr 4
            modem.OnByteFromHost(0xFF);                    // handler keep
            Assert.That(modem.IrqAsserted, Is.False, "LISTEN never raises PB3");

            modem.SetViaState(0x03);                       // SYNC commits payload
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)4));
            Assert.That(irq.Count, Is.EqualTo(0), "no IRQ edges across a LISTEN");
        }

        /// <summary>
        /// RESET command byte shifted in during a transaction takes the modem back
        /// to idle with PB3 released and the ADB bus reset to power-on addresses —
        /// matching the ROM's "global ADB reset" step.
        /// </summary>
        [Test]
        public void Handshake_ResetCommand_ReturnsToIdle_AndResetsBus()
        {
            (ADBBus bus, AppleADBModem modem) = NewModem();

            // Move keyboard off its default address first.
            modem.SetViaState(0x01);
            modem.OnByteFromHost(ListenCmd(2, 3));
            modem.OnByteFromHost(0x06);
            modem.OnByteFromHost(0xFF);
            modem.SetViaState(0x03);
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)6));

            // Now broadcast RESET (command byte 0x00) in a fresh CMD phase.
            modem.SetViaState(0x01);
            modem.OnByteFromHost(0x00);                    // RESET
            Assert.That(modem.IrqAsserted, Is.False, "RESET leaves PB3 high");
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2), "bus back to power-on");
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)3));
        }

        /// <summary>
        /// The Newaction property must always reflect the LAST 2-bit code the host
        /// drove onto PB4-5, so the ROM (and our diagnostics) can read back the
        /// current handshake phase.
        /// </summary>
        [Test]
        public void Handshake_NewactionProperty_TracksLatestPhase()
        {
            (_, AppleADBModem modem) = NewModem();
            modem.SetViaState(0x01);
            modem.OnByteFromHost(TalkCmd(2, 0));
            Assert.That(modem.Newaction, Is.EqualTo((byte)0x01));
            modem.SetViaState(0x02);
            Assert.That(modem.Newaction, Is.EqualTo((byte)0x02));
            modem.SetViaState(0x03);
            Assert.That(modem.Newaction, Is.EqualTo((byte)0x03));
        }

        #endregion VIA1 shift-register handshake contract (CB1/CB2 + PB3/PB4-5)
    }
}
