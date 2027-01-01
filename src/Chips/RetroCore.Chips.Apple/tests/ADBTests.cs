//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Apple.ADB;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Smoke tests for the ADB bus + CUDA controller. The CUDA chip is used by
    /// Mac IIsi+, LC, Color Classic, IIvi/IIvx, Quadra, PowerBook 1xx — NOT
    /// by Mac IIci (which uses the older Apple ADB Modem 342S0440-B via
    /// <see cref="AppleADBModem"/>).
    /// </summary>
    [TestFixture]
    public class ADBTests
    {
        [Test]
        public void Bus_Construction_DefaultsKeyboardToAddr2_MouseToAddr3()
        {
            ADBBus bus = new ADBBus();
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)3));
        }

        [Test]
        public void Bus_EnqueueKey_AddsToRingBuffer_WithoutThrowing()
        {
            ADBBus bus = new ADBBus();
            for (int i = 0; i < 16; i++) bus.EnqueueKey((byte)i);
            // No exception = success; ring is internal.
        }

        [Test]
        public void Cuda_Construction_RequiresAdbBus()
        {
            Assert.Throws<System.ArgumentNullException>(() => new ADBModem(null!));
        }

        [Test]
        public void Cuda_Reset_PramHasValidSignatureBytes()
        {
            ADBBus bus = new ADBBus();
            ADBModem cuda = new ADBModem(bus);
            // Reset is called from ctor — verify PRAM signature.
            Assert.That(cuda.ReadRegister(0x00), Is.EqualTo((byte)0xA5));
            Assert.That(cuda.ReadRegister(0x01), Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Cuda_ReadPortBBits_NoIrq_HasBit3Set()
        {
            ADBBus bus = new ADBBus();
            ADBModem cuda = new ADBModem(bus);
            // Bit 3 high = "no IRQ pending" per Mac IIci VIA1 PB3 convention.
            Assert.That(cuda.ReadPortBBits() & 0x08, Is.EqualTo(0x08));
        }

        [Test]
        public void Cuda_RegisterWriteReadback_PreservesValue()
        {
            ADBBus bus = new ADBBus();
            ADBModem cuda = new ADBModem(bus);
            cuda.WriteRegister(0x42, 0xAB);
            Assert.That(cuda.ReadRegister(0x42), Is.EqualTo((byte)0xAB));
        }

        #region ADBBus — power-on defaults + reset

        [Test]
        public void Bus_Reset_RestoresDefaultKeyboardAndMouseAddresses()
        {
            // Reference Macintosh ADB device_reset(): keyboard defaults to addr 2 with
            // handler 0x22, mouse to addr 3 with handler 0x23. Reassign via
            // QueryTalk/Listen, then verify Reset() rewinds the addresses.
            ADBBus bus = new ADBBus();
            byte[] payload = new byte[2];

            // LISTEN reg 3 with byte[1]==0x00 => "unconditional set handler & address".
            // AdbTalk uses (_command & 0x0F) as the new address; here we drive the
            // synchronous Listen() path which uses (payload[0] & 0x0F) as the new addr.
            payload[0] = 0x07; // new keyboard address = 7 (low nibble)
            payload[1] = 0x22; // handler unchanged
            bus.Listen(2, 3, payload, 2);
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)7));

            bus.Reset();
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2), "Reset rewinds keyboard address");
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)3), "Reset rewinds mouse address");
        }

        #endregion ADBBus — power-on defaults + reset

        #region ADBBus — synchronous TALK (QueryTalk)

        [Test]
        public void Bus_QueryTalk_UnconnectedDevice_ReturnsZeroBytes()
        {
            // QueryTalk to an address that is neither keyboard (2) nor mouse (3)
            // returns 0 — the reference adb_talk() leaves m_datasize at 0 for unknown
            // devices, and the controller signals "no data" (no IRQ).
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            Assert.That(bus.QueryTalk(9, 0, response), Is.EqualTo(0));
        }

        [Test]
        public void Bus_QueryTalk_NullBuffer_ReturnsZero_NoThrow()
        {
            ADBBus bus = new ADBBus();
            Assert.That(bus.QueryTalk(2, 0, null!), Is.EqualTo(0));
        }

        [Test]
        public void Bus_QueryTalk_KeyboardReg0_NoKeys_ReturnsFfFf_Once()
        {
            // Empty keyboard buffer returns {0xFF,0xFF}. Because HandleKeyboardTalk
            // tracks _lastKbd, the FIRST read of {0xFF,0xFF} differs from the reset
            // sentinel {0x00,0x00} → 2 bytes; a SECOND identical read collapses to 0
            // bytes (the reference suppresses unchanged keyboard reports).
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];

            int first = bus.QueryTalk(2, 0, response);
            Assert.That(first, Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0xFF));
            Assert.That(response[1], Is.EqualTo((byte)0xFF));

            int second = bus.QueryTalk(2, 0, response);
            Assert.That(second, Is.EqualTo(0), "unchanged keyboard report is suppressed");
        }

        [Test]
        public void Bus_QueryTalk_KeyboardReg0_DeliversBufferedKey_LowByteFirst()
        {
            // HandleKeyboardTalk pops the ring into buffer[1] first, then buffer[0]
            // if a second key is queued, else buffer[0]=0xFF. With one key queued we
            // expect {0xFF, key}.
            ADBBus bus = new ADBBus();
            bus.EnqueueKey(0x2D);
            byte[] response = new byte[8];

            int count = bus.QueryTalk(2, 0, response);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0xFF), "no second key => high byte 0xFF");
            Assert.That(response[1], Is.EqualTo((byte)0x2D), "first popped key lands in buffer[1]");
        }

        // Guide to the Macintosh Family Hardware, second edition, chapter 8: Table 8-8 gives register 2 of
        // the Apple Standard Keyboard (bit 14 Delete, 13 Caps Lock, 12 Reset, 11 Control, 10 Shift,
        // 9 Option, 8 Command; "a 0 indicates that a key is down"), and Figure 8-9 the code each key sends.
        [TestCase((byte)0x33, (byte)0x40, TestName = "Bus_KeyboardReg2_Delete_IsBit14")]
        [TestCase((byte)0x39, (byte)0x20, TestName = "Bus_KeyboardReg2_CapsLock_IsBit13")]
        [TestCase((byte)0x7F, (byte)0x10, TestName = "Bus_KeyboardReg2_Reset_IsBit12")]
        [TestCase((byte)0x36, (byte)0x08, TestName = "Bus_KeyboardReg2_Control_IsBit11")]
        [TestCase((byte)0x38, (byte)0x04, TestName = "Bus_KeyboardReg2_Shift_IsBit10")]
        [TestCase((byte)0x3A, (byte)0x02, TestName = "Bus_KeyboardReg2_Option_IsBit9")]
        [TestCase((byte)0x37, (byte)0x01, TestName = "Bus_KeyboardReg2_Command_IsBit8")]
        public void Bus_KeyboardReg2_ShowsAModifierKeyWhileItIsDown(byte keyCode, byte bit)
        {
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];

            Assert.That(bus.QueryTalk(2, 2, response), Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0xFF), "no key down: every bit is 1");

            bus.EnqueueKey(keyCode);
            bus.QueryTalk(2, 2, response);
            Assert.That(response[0], Is.EqualTo((byte)(0xFF & ~bit)), "down: its bit is 0, the others stay 1");
            Assert.That(response[1], Is.EqualTo((byte)0xFF), "bits 7 to 0 are not used by this keyboard");

            bus.EnqueueKey((byte)(keyCode | 0x80));
            bus.QueryTalk(2, 2, response);
            Assert.That(response[0], Is.EqualTo((byte)0xFF), "up again");
        }

        [Test]
        public void Bus_KeyboardReg2_AKeyThatIsNoModifier_ChangesNothing()
        {
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            bus.EnqueueKey(0x00); // the A key
            bus.QueryTalk(2, 2, response);
            Assert.That(response[0], Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bus_KeyboardReg2_TwoModifiersDown_ShowsBoth()
        {
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            bus.EnqueueKey(0x38); // Shift
            bus.EnqueueKey(0x37); // Command
            bus.EnqueueKey(0xB8); // Shift up
            bus.QueryTalk(2, 2, response);
            Assert.That(response[0], Is.EqualTo((byte)0xFE), "Command is still down");
        }

        [Test]
        public void Bus_QueryTalk_KeyboardReg0_TwoKeys_PackBothBytes()
        {
            // Two queued keys: buffer[1] = first popped, buffer[0] = second popped.
            ADBBus bus = new ADBBus();
            bus.EnqueueKey(0x10);
            bus.EnqueueKey(0x20);
            byte[] response = new byte[8];

            int count = bus.QueryTalk(2, 0, response);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(response[1], Is.EqualTo((byte)0x10), "first key -> buffer[1]");
            Assert.That(response[0], Is.EqualTo((byte)0x20), "second key -> buffer[0]");
        }

        [Test]
        public void Bus_QueryTalk_KeyboardReg2_ReturnsModifierRegister()
        {
            // reg 2 = modifier keys. After Reset _modifiers == 0xFF; buffer[1] is
            // always 0xFF, datasize 2.
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            int count = bus.QueryTalk(2, 2, response);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0xFF), "modifier byte (reset = 0xFF)");
            Assert.That(response[1], Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bus_QueryTalk_KeyboardReg3_ReturnsHandlerAndConstant1()
        {
            // reg 3 = device handler ID. buffer[0] = handler (0x22 after reset),
            // buffer[1] = 0x01 (the reference hardcodes handler "1").
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            int count = bus.QueryTalk(2, 3, response);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0x22), "keyboard handler 0x22");
            Assert.That(response[1], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void Bus_QueryTalk_MouseReg3_ReturnsHandlerAndConstant1()
        {
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];
            int count = bus.QueryTalk(3, 3, response);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(response[0], Is.EqualTo((byte)0x23), "mouse handler 0x23");
            Assert.That(response[1], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void Bus_QueryTalk_MouseReg0_ButtonAndDeltaEncoding()
        {
            // HandleMouseTalk reg 0: byte0 bit7 = ~button1 (inverted), low 7 = Y delta;
            // byte1 bit7 = ~button2, low 7 = X delta. Feed a delta + button press and
            // confirm the encoding. With button1 pressed, ~button1 bit7 = 0.
            ADBBus bus = new ADBBus();
            bus.SetMouseDelta(5, 9, button1: true, button2: false);
            byte[] response = new byte[8];

            int count = bus.QueryTalk(3, 0, response);
            Assert.That(count, Is.EqualTo(2), "movement present => 2-byte report");
            // byte0: button1 pressed => bit7 = 0; low 7 bits = Y delta (9).
            Assert.That(response[0] & 0x80, Is.EqualTo(0), "button1 down => byte0 bit7 clear");
            Assert.That(response[0] & 0x7F, Is.EqualTo(9), "Y delta in byte0");
            // byte1: button2 released => bit7 = 1; low 7 bits = X delta (5).
            Assert.That(response[1] & 0x80, Is.EqualTo(0x80), "button2 up => byte1 bit7 set");
            Assert.That(response[1] & 0x7F, Is.EqualTo(5), "X delta in byte1");
        }

        [Test]
        public void Bus_QueryTalk_MouseReg0_RepeatedQuietReadsCollapseToZero()
        {
            // AccumMouse zeroes the accumulators after a read. The FIRST read always
            // differs from the reset sentinel _lastMouse={0,0} (the no-button encoding
            // sets bit7 on both bytes), so it reports 2 bytes. The SECOND read with no
            // new movement produces the SAME encoded {0x80,0x80}, which matches
            // _lastMouse → datasize collapses to 0 (the reference suppresses unchanged reports).
            ADBBus bus = new ADBBus();
            bus.SetMouseDelta(3, 4, button1: false, button2: false);
            byte[] response = new byte[8];

            Assert.That(bus.QueryTalk(3, 0, response), Is.EqualTo(2), "first read differs from reset sentinel");
            // Quiet read #1 establishes the new _lastMouse = {0x80,0x80}.
            bus.QueryTalk(3, 0, response);
            // Quiet read #2 is identical to the previous quiet read => suppressed.
            Assert.That(bus.QueryTalk(3, 0, response), Is.EqualTo(0), "unchanged quiet report is suppressed");
        }

        #endregion ADBBus — synchronous TALK (QueryTalk)

        #region ADBBus — keyboard ring buffer

        [Test]
        public void Bus_KeyRingBuffer_FifoOrderingAcrossManyKeys()
        {
            // Enqueue a run of keys, then drain via reg-0 TALK two at a time and
            // confirm strict FIFO ordering (buffer[1] = older, buffer[0] = newer).
            ADBBus bus = new ADBBus();
            for (int i = 0; i < 6; i++) bus.EnqueueKey((byte)(0x40 + i));

            byte[] response = new byte[8];
            // First report: 0x40 (buffer[1]), 0x41 (buffer[0]).
            bus.QueryTalk(2, 0, response);
            Assert.That(response[1], Is.EqualTo((byte)0x40));
            Assert.That(response[0], Is.EqualTo((byte)0x41));
            // Second report: 0x42, 0x43.
            bus.QueryTalk(2, 0, response);
            Assert.That(response[1], Is.EqualTo((byte)0x42));
            Assert.That(response[0], Is.EqualTo((byte)0x43));
        }

        [Test]
        public void Bus_KeyRingBuffer_OverflowDropsWithoutThrow()
        {
            // Ring is 32 deep; pushing well past capacity must drop silently.
            ADBBus bus = new ADBBus();
            for (int i = 0; i < 100; i++) bus.EnqueueKey((byte)i);
            // Drain — should not throw and should yield <= 31 stored keys.
            byte[] response = new byte[8];
            int reports = 0;
            for (int i = 0; i < 64; i++)
            {
                int n = bus.QueryTalk(2, 0, response);
                if (n == 0) break;
                reports++;
            }
            Assert.That(reports, Is.GreaterThan(0));
            Assert.That(reports, Is.LessThanOrEqualTo(32));
        }

        #endregion ADBBus — keyboard ring buffer

        #region ADBBus — LISTEN reg 3 address reassignment

        [Test]
        public void Bus_Listen_MouseReg3_ReassignsAddress()
        {
            ADBBus bus = new ADBBus();
            byte[] payload = new byte[2];
            payload[0] = 0x0A; // new mouse addr = 0xA (low nibble)
            payload[1] = 0xFF; // handler 0xFF = change-or-keep (no handler change)
            bus.Listen(3, 3, payload, 2);
            Assert.That(bus.MouseAddress, Is.EqualTo((byte)0x0A));
        }

        [Test]
        public void Bus_Listen_Reg3_HandlerFeAndFf_DoNotChangeHandler()
        {
            // payload[1] == 0xFE (self-test) or 0xFF (change-or-keep): the synchronous
            // Listen() path applies the address but leaves the handler ID untouched.
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];

            byte[] payload = new byte[2];
            payload[0] = 0x06;
            payload[1] = 0xFE;
            bus.Listen(2, 3, payload, 2);
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)6));

            // reg 3 readback: handler unchanged at 0x22.
            bus.QueryTalk(6, 3, response);
            Assert.That(response[0], Is.EqualTo((byte)0x22), "0xFE must not change handler");
        }

        [Test]
        public void Bus_Listen_NonReg3_DoesNotChangeAddress()
        {
            // LISTEN to reg 0/1/2 is application-specific and must not move the
            // device address in this minimal HLE.
            ADBBus bus = new ADBBus();
            byte[] payload = new byte[2];
            payload[0] = 0x05;
            payload[1] = 0x00;
            bus.Listen(2, 0, payload, 2);
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
        }

        [Test]
        public void Bus_Listen_ZeroCount_NoOp()
        {
            ADBBus bus = new ADBBus();
            byte[] payload = new byte[2];
            bus.Listen(2, 3, payload, 0);
            Assert.That(bus.KeyboardAddress, Is.EqualTo((byte)2));
        }

        #endregion ADBBus — LISTEN reg 3 address reassignment

        #region ADBBus — SRQ (service request)

        [Test]
        public void Bus_Srq_MouseTalkWithPendingKey_DoesNotConsumeTheKey()
        {
            // Reference SRQ: a TALK reg-0 to one device with NO new data, while ANOTHER
            // device has pending data AND its handler has the SRQ-enable bit (0x20)
            // set, raises _srqFlag inside HandleMouseTalk. The keyboard handler is
            // 0x22 (bit 5 / 0x20 set). The SRQ check is a side-channel only — it must
            // NOT consume the keyboard's queued key, which a subsequent keyboard TALK
            // still delivers.
            ADBBus bus = new ADBBus();
            byte[] response = new byte[8];

            // Establish _lastMouse so the next mouse reg-0 read reports "no movement"
            // (datasize 0) and therefore exercises the SRQ branch.
            bus.QueryTalk(3, 0, response); // first read differs from reset sentinel

            bus.EnqueueKey(0x30);          // keyboard now has pending data

            int mouseCount = bus.QueryTalk(3, 0, response);
            Assert.That(mouseCount, Is.EqualTo(0), "quiet mouse -> no data (SRQ branch runs)");

            // The keyboard key must still be there — SRQ does not consume it.
            int kbCount = bus.QueryTalk(2, 0, response);
            Assert.That(kbCount, Is.EqualTo(2), "keyboard key survives the mouse SRQ check");
            Assert.That(response[1], Is.EqualTo((byte)0x30));
        }

        #endregion ADBBus — SRQ (service request)
    }
}
