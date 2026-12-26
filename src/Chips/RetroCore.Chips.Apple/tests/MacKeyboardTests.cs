//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Apple.Keyboard;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Behavioural tests for the Apple Macintosh keyboard (M0110 / M0110A).
    /// Covers the host poll protocol (INQUIRY / GET_MODEL), the key event
    /// queue, scancode mapping from <see cref="HostKey"/>, reset, and the
    /// delay-tick timing model. Tests exercise behaviour the legacy actually
    /// implements; commands stubbed only in this port (INSTANT, TEST) are
    /// marked <c>[Ignore]</c>.
    /// </summary>
    [TestFixture]
    public class MacKeyboardTests
    {
        // Tick count used to push the keyboard past DELAY_TICKS_LIMIT (4000).
        private const int TicksToFlush = 4001;

        // Encode a Mac scancode the way the wire protocol does:
        //   byte = (scancode << 1) | 1, plus bit 7 for release.
        private static byte EncodeKey(byte scancode, bool release)
        {
            int enc = (scancode << 1) | 0x01;
            if (release) enc |= 0x80;
            return (byte)enc;
        }

        // Drive the chip until any pending command has been processed.
        private static byte? PollOnce(MacKeyboard kbd, byte cmd)
        {
            byte? captured = null;
            void Handler(byte b) { captured = b; }
            kbd.OnByteSent += Handler;

            kbd.ReceiveByte(cmd);
            for (int i = 0; i < TicksToFlush; i++)
                kbd.Tick();

            kbd.OnByteSent -= Handler;
            return captured;
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Construction_DefaultName_IsMacKeyboard()
        {
            MacKeyboard kbd = new MacKeyboard();
            Assert.That(kbd.Name, Is.EqualTo("MacKeyboard"));
        }

        [Test]
        public void Construction_CustomName_IsApplied()
        {
            MacKeyboard kbd = new MacKeyboard("kbd-test");
            Assert.That(kbd.Name, Is.EqualTo("kbd-test"));
        }

        // ─────────────────────────────────────────────────────────────────
        // Command protocol
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Inquiry_NoPendingEvent_SendsNull()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? response = PollOnce(kbd, 0x10);

            Assert.That(response.HasValue, Is.True);
            Assert.That(response!.Value, Is.EqualTo((byte)0x7B));
        }

        [Test]
        public void Inquiry_WithPendingKeyDown_SendsEncodedScancode()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.A); // MacScanCode.A = 0x00

            byte? response = PollOnce(kbd, 0x10);

            Assert.That(response.HasValue, Is.True);
            Assert.That(response!.Value, Is.EqualTo(EncodeKey(0x00, false)));
        }

        [Test, Ignore("Legacy stub — INSTANT (0x14) command is not implemented in the legacy MacKeyboard.cs")]
        public void Instant_WithPendingKeyDown_SendsImmediately()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.A);

            byte? response = PollOnce(kbd, 0x14);

            Assert.That(response.HasValue, Is.True);
            Assert.That(response!.Value, Is.EqualTo(EncodeKey(0x00, false)));
        }

        [Test]
        public void GetModel_RespondsWithModelByte()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? response = PollOnce(kbd, 0x16);

            // Response is MODEL (0x0A) | ACK (0x01) = 0x0B.
            Assert.That(response.HasValue, Is.True);
            Assert.That(response!.Value, Is.EqualTo((byte)0x0B));
        }

        [Test, Ignore("Legacy stub — TEST (0x36) command is not implemented in the legacy MacKeyboard.cs")]
        public void Test_RespondsWithAck()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? response = PollOnce(kbd, 0x36);

            Assert.That(response.HasValue, Is.True);
            Assert.That(response!.Value, Is.EqualTo((byte)0x01));
        }

        [Test]
        public void UnknownCommand_IsIgnored_NoByteSent()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? response = PollOnce(kbd, 0xAB);

            Assert.That(response.HasValue, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Key event queue
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void SendKeyDown_ThenInquiry_DeliversScancode()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.S); // MacScanCode.S = 0x01

            byte? response = PollOnce(kbd, 0x10);

            Assert.That(response!.Value, Is.EqualTo(EncodeKey(0x01, false)));
        }

        [Test]
        public void SendKeyUp_ThenInquiry_DeliversScancodeWithReleaseBit()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyUp(HostKey.A); // MacScanCode.A = 0x00

            byte? response = PollOnce(kbd, 0x10);

            Assert.That(response!.Value, Is.EqualTo(EncodeKey(0x00, true)));
            // Release bit (bit 7) must be set.
            Assert.That((response.Value & 0x80) != 0, Is.True);
        }

        [Test]
        public void AfterDelivery_QueueIsEmpty_NextInquiryReturnsNull()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.A);

            byte? first = PollOnce(kbd, 0x10);
            byte? second = PollOnce(kbd, 0x10);

            Assert.That(first!.Value, Is.EqualTo(EncodeKey(0x00, false)));
            Assert.That(second!.Value, Is.EqualTo((byte)0x7B));
        }

        [Test, Ignore("Legacy stub — pending_event is a single int, holds at most one event (no FIFO queue).")]
        public void MultipleQueuedEvents_DeliverInFifoOrder()
        {
            // The legacy MacKeyboard stores only one pending event in pending_event (int).
            // A real FIFO would require a queue, which legacy doesn't have.
            Assert.Fail("Not applicable until legacy gains an event queue.");
        }

        [Test]
        public void LatestKeyEvent_OverwritesPreviousPending()
        {
            // Legacy behaviour: pending_event is a single slot, so a second
            // event before the host polls overwrites the first.
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.A); // 0x00
            kbd.SendKeyDown(HostKey.S); // 0x01

            byte? response = PollOnce(kbd, 0x10);
            Assert.That(response!.Value, Is.EqualTo(EncodeKey(0x01, false)));
        }

        // ─────────────────────────────────────────────────────────────────
        // Scancode mapping (representative spread)
        // ─────────────────────────────────────────────────────────────────

        [TestCase(HostKey.A, (byte)0x00)]
        [TestCase(HostKey.S, (byte)0x01)]
        [TestCase(HostKey.D, (byte)0x02)]
        [TestCase(HostKey.F, (byte)0x03)]
        [TestCase(HostKey.J, (byte)0x26)]
        [TestCase(HostKey.K, (byte)0x28)]
        [TestCase(HostKey.L, (byte)0x25)]
        [TestCase(HostKey.Q, (byte)0x0C)]
        [TestCase(HostKey.Z, (byte)0x06)]
        [TestCase(HostKey.M, (byte)0x2E)]
        [TestCase(HostKey.OemComma, (byte)0x2B)]
        [TestCase(HostKey.OemPeriod, (byte)0x2F)]
        [TestCase(HostKey.Oem2, (byte)0x2C)] // '/'
        [TestCase(HostKey.Oem1, (byte)0x29)] // ';'
        [TestCase(HostKey.Return, (byte)0x24)]
        [TestCase(HostKey.Space, (byte)0x31)]
        [TestCase(HostKey.Back, (byte)0x33)]
        [TestCase(HostKey.Tab, (byte)0x30)]
        [TestCase(HostKey.Escape, (byte)0x35)]
        [TestCase(HostKey.LeftShift, (byte)0x38)]
        [TestCase(HostKey.RightShift, (byte)0x38)]
        [TestCase(HostKey.CapsLock, (byte)0x39)]
        [TestCase(HostKey.LeftAlt, (byte)0x3A)]   // Option
        [TestCase(HostKey.LeftCtrl, (byte)0x3B)]  // Control
        [TestCase(HostKey.LWin, (byte)0x37)]      // Command (Apple)
        [TestCase(HostKey.Left, (byte)0x7B)]
        [TestCase(HostKey.Right, (byte)0x7C)]
        [TestCase(HostKey.Down, (byte)0x7D)]
        [TestCase(HostKey.Up, (byte)0x7E)]
        [TestCase(HostKey.NumPad0, (byte)0x52)]
        [TestCase(HostKey.NumPad1, (byte)0x53)]
        [TestCase(HostKey.NumPadEnter, (byte)0x4C)]
        [TestCase(HostKey.Decimal, (byte)0x41)]
        [TestCase(HostKey.Divide, (byte)0x4B)]
        [TestCase(HostKey.Multiply, (byte)0x43)]
        public void HostKey_MapsToExpectedMacScancode(HostKey key, byte expectedScancode)
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(key);

            byte? response = PollOnce(kbd, 0x10);

            Assert.That(response.HasValue, Is.True, $"Keyboard sent no byte for {key}");
            Assert.That(response!.Value, Is.EqualTo(EncodeKey(expectedScancode, false)));
        }

        [Test]
        public void UnmappedHostKey_DoesNotEnqueue()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();
            kbd.SendKeyDown(HostKey.BrowserBack); // not on the Mac keyboard

            Assert.That(kbd.HasPendingEvent, Is.False);

            byte? response = PollOnce(kbd, 0x10);
            // No event queued, so Inquiry returns NULL.
            Assert.That(response!.Value, Is.EqualTo((byte)0x7B));
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsPendingEvent()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.SendKeyDown(HostKey.A);
            Assert.That(kbd.HasPendingEvent, Is.True);

            kbd.Reset();
            Assert.That(kbd.HasPendingEvent, Is.False);
        }

        [Test]
        public void Reset_ClearsPendingCommand()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.ReceiveByte(0x10);
            Assert.That(kbd.HasPendingCommand, Is.True);

            kbd.Reset();
            Assert.That(kbd.HasPendingCommand, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Tick / timing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Inquiry_DoesNotRespondBeforeDelayElapses()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? captured = null;
            kbd.OnByteSent += b => { captured = b; };

            kbd.ReceiveByte(0x10);
            // Tick a few times — well below DELAY_TICKS_LIMIT (4000).
            for (int i = 0; i < 10; i++)
                kbd.Tick();

            Assert.That(captured.HasValue, Is.False);
            Assert.That(kbd.HasPendingCommand, Is.True);
        }

        [Test]
        public void Inquiry_RespondsAfterDelayElapses()
        {
            MacKeyboard kbd = new MacKeyboard();
            kbd.Reset();

            byte? captured = null;
            kbd.OnByteSent += b => { captured = b; };

            kbd.ReceiveByte(0x10);
            for (int i = 0; i < TicksToFlush; i++)
                kbd.Tick();

            Assert.That(captured.HasValue, Is.True);
            Assert.That(captured!.Value, Is.EqualTo((byte)0x7B));
            Assert.That(kbd.HasPendingCommand, Is.False);
        }
    }
}
