//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.Atari.IKBD;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.IKBD
{
    /// <summary>
    /// Tests for the IKBD (Intelligent Keyboard) protocol emulator —
    /// reset sequence, key press / release scancode encoding, mouse packet
    /// format, and joystick interrogate response.
    /// </summary>
    [TestFixture]
    public class IKBDControllerTests
    {
        private IKBDController _ikbd = null!;
        private List<byte> _sentBytes = null!;

        [SetUp]
        public void SetUp()
        {
            _ikbd = new IKBDController("TestIKBD");
            _sentBytes = new List<byte>();
            _ikbd.OnSendByte += b => _sentBytes.Add(b);
            _ikbd.Reset();
        }

        // ── Drain helper — Tick repeatedly until the queue is empty (or a cap). ─────

        private void Drain(int maxTicks = 1000)
        {
            for (int i = 0; i < maxTicks && _sentBytes.Count == 0; i++)
            {
                _ikbd.Tick();
            }
        }

        // Runs until so many bytes had time to go over the line.
        private void RunBytes(int count)
        {
            for (int i = 0; i <= count * IKBDController.TicksPerByte; i++) _ikbd.Tick();
        }

        /// <summary>
        /// The keyboard line runs at 7812.5 baud (Atari ST Internals 2.1) with ten bits for a byte:
        /// 640 ticks of 500 kHz, or 1.28 ms.
        /// </summary>
        [Test]
        public void Bytes_ArriveAtTheSpeedOfTheLine()
        {
            List<int> arrived = new List<int>();
            int tick = 0;
            _ikbd.OnSendByte += b => arrived.Add(tick);
            _ikbd.SendMousePacket(1, 2, false, false);

            for (tick = 0; tick < 2_000; tick++) _ikbd.Tick();

            Assert.That(arrived, Is.EqualTo(new int[] { 640, 1280, 1920 }));
        }

        // ── Key press / release encoding ────────────────────────────────────

        [Test]
        public void SendKeyDown_EmitsScancodeWithBit7Clear()
        {
            _ikbd.SendKeyDown(0x42);
            RunBytes(1);
            Assert.That(_sentBytes, Has.Count.EqualTo(1));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0x42));
        }

        [Test]
        public void SendKeyUp_EmitsScancodeWithBit7Set()
        {
            _ikbd.SendKeyUp(0x42);
            RunBytes(1);
            Assert.That(_sentBytes, Has.Count.EqualTo(1));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xC2));
        }

        // ── Mouse packets ───────────────────────────────────────────────────

        [Test]
        public void SendMousePacket_LeftButton_EncodesHeaderAndDeltas()
        {
            _ikbd.SendMousePacket(dx: 5, dy: -3, leftBtn: true, rightBtn: false);

            // 3 bytes: 0xF8 | 0x02, dx=5, dy=-3 (0xFD).
            RunBytes(3);

            Assert.That(_sentBytes, Has.Count.EqualTo(3));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFA));   // 0xF8 | left button (0x02)
            Assert.That(_sentBytes[1], Is.EqualTo((byte)0x05));
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0xFD));   // -3 as signed byte
        }

        [Test]
        public void SendMousePacket_DisabledMouse_EmitsNothing()
        {
            // Send command 0x12 to disable the mouse.
            _ikbd.ReceiveFromHost(0x12);
            _ikbd.SendMousePacket(1, 1, false, false);

            RunBytes(3);
            Assert.That(_sentBytes, Has.Count.EqualTo(0));
        }

        [Test]
        public void SendMousePacket_DeltasClampedToSignedByteRange()
        {
            _ikbd.SendMousePacket(500, -500, false, false);
            RunBytes(3);

            Assert.That(_sentBytes[1], Is.EqualTo((byte)127));
            Assert.That(_sentBytes[2], Is.EqualTo((byte)128));   // -128 as unsigned
        }

        // ── Accumulate-and-report (the canonical "receive" model, like ADB) ──

        [Test]
        public void AccumulateMouse_CoalescesMovement_ReportsAtScanRate()
        {
            // Several small host movements between scans accumulate into one packet.
            _ikbd.AccumulateMouse(2, 0, leftBtn: true, rightBtn: false);
            _ikbd.AccumulateMouse(3, -1, leftBtn: true, rightBtn: false); // total dx=5, dy=-1

            // Nothing emitted before the scan interval elapses.
            for (int i = 0; i < 100; i++) _ikbd.Tick();
            Assert.That(_sentBytes, Has.Count.EqualTo(0), "no packet before the scan interval");

            // Advance past the scan interval — one coalesced packet appears + drains.
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();
            Assert.That(_sentBytes, Has.Count.EqualTo(3), "exactly one coalesced 3-byte packet");
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFA), "$F8 | left button");
            Assert.That(_sentBytes[1], Is.EqualTo((byte)5), "coalesced dx = 2+3");
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0xFF), "coalesced dy = -1");
        }

        [Test]
        public void AccumulateMouse_NoMovementNoButtonChange_EmitsNothing()
        {
            // A scan with no pending movement and no button change is silent.
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();
            Assert.That(_sentBytes, Has.Count.EqualTo(0));
        }

        [Test]
        public void AccumulateMouse_LargeMovement_ChunkedIntoSignedBytePackets()
        {
            // 300 px right in one scan → 127 + 127 + 46 across three packets.
            _ikbd.AccumulateMouse(300, 0, leftBtn: false, rightBtn: false);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();

            Assert.That(_sentBytes, Has.Count.EqualTo(9), "three 3-byte packets");
            Assert.That(_sentBytes[1], Is.EqualTo((byte)127));
            Assert.That(_sentBytes[4], Is.EqualTo((byte)127));
            Assert.That(_sentBytes[7], Is.EqualTo((byte)46));
        }

        // ── Multi-byte command parsing (parameter consumption) ──────────────

        [Test]
        public void MultiByteCommand_ParameterBytesNotMisparsedAsCommands()
        {
            // 0x1B SET-CLOCK takes 6 parameter bytes. Embed 0x12 (MOUSE-OFF) as
            // one of them: the old parser mis-executed it and disabled the mouse;
            // the correct parser consumes it as a clock digit, mouse stays enabled.
            _ikbd.ReceiveFromHost(0x1B);
            _ikbd.ReceiveFromHost(0x12);   // would be MOUSE-OFF if mis-parsed
            _ikbd.ReceiveFromHost(0x00);
            _ikbd.ReceiveFromHost(0x00);
            _ikbd.ReceiveFromHost(0x00);
            _ikbd.ReceiveFromHost(0x00);
            _ikbd.ReceiveFromHost(0x00);

            _ikbd.SendMousePacket(3, 0, false, false);
            RunBytes(3);

            Assert.That(_sentBytes, Has.Count.EqualTo(3),
                "mouse still enabled — 0x12 was a SET-CLOCK parameter, not a command");
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xF8));
            Assert.That(_sentBytes[1], Is.EqualTo((byte)3));
        }

        [Test]
        public void ThresholdCommand_0x0B_ConsumesTwoParameters()
        {
            // The exact EmuTOS init fragment: REL-MOUSE-MODE, threshold(1,1),
            // Y-AXIS-UP, button-action(0). After it, the mouse must be enabled and
            // a positive-dy packet must report a POSITIVE dy (Y=0 at top default).
            _ikbd.ReceiveFromHost(0x08);                 // relative mouse mode
            _ikbd.ReceiveFromHost(0x0B);                 // set threshold
            _ikbd.ReceiveFromHost(0x01);                 //   x threshold
            _ikbd.ReceiveFromHost(0x01);                 //   y threshold
            _ikbd.ReceiveFromHost(0x10);                 // Y=0 at top
            _ikbd.ReceiveFromHost(0x07);                 // set button action
            _ikbd.ReceiveFromHost(0x00);                 //   action mask

            _ikbd.SendMousePacket(0, 4, false, false);
            RunBytes(3);

            Assert.That(_sentBytes, Has.Count.EqualTo(3));
            Assert.That(_sentBytes[2], Is.EqualTo((byte)4), "Y=0 at top → dy reported as-is");
        }

        // ── Y-axis origin (commands 0x0F / 0x10) ────────────────────────────

        [Test]
        public void SetYAxisDown_0x0F_InvertsReportedDy_And_0x10_Restores()
        {
            // 0x0F = Y origin at bottom → dy is inverted before being reported.
            _ikbd.ReceiveFromHost(0x0F);
            _ikbd.SendMousePacket(0, 5, false, false);
            RunBytes(3);
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0xFB), "dy = -5 (0xFB) after Y-axis-down");

            // 0x10 = Y origin at top (default) → dy reported as-is.
            _sentBytes.Clear();
            _ikbd.ReceiveFromHost(0x10);
            _ikbd.SendMousePacket(0, 5, false, false);
            RunBytes(3);
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0x05), "dy = +5 after Y-axis-up");
        }

        // ── Reset sequence ──────────────────────────────────────────────────

        [Test]
        public void ResetSequence_0x80_0x01_QueuesResetResponseAfterDelay()
        {
            _ikbd.ReceiveFromHost(0x80);
            _ikbd.ReceiveFromHost(0x01);

            // No bytes during delay window.
            Assert.That(_sentBytes, Has.Count.EqualTo(0));

            // Tick through the reset delay (~400_000 ticks).
            for (int i = 0; i < 500_000; i++)
            {
                _ikbd.Tick();
                if (_sentBytes.Count > 0) break;
            }

            Assert.That(_sentBytes, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xF1));   // reset-complete = IKBD ROM version 0xF1
        }

        // ── Joystick interrogate ────────────────────────────────────────────

        [Test]
        public void Cmd_0x16_JoystickInterrogate_QueuesThreeByteResponse()
        {
            _ikbd.ReceiveFromHost(0x16);

            RunBytes(3);

            Assert.That(_sentBytes, Has.Count.EqualTo(3));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFD));   // joystick header
            Assert.That(_sentBytes[1], Is.EqualTo((byte)0x00));   // joy 0 state
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0x00));   // joy 1 state
        }

        [Test]
        public void Cmd_0x16_Interrogate_ReturnsCurrentJoystickState()
        {
            // RIGHT (0x08) + FIRE (0x80) on port 1, LEFT (0x04) on port 0.
            _ikbd.SetJoystick(1, 0x88);
            _ikbd.SetJoystick(0, 0x04);

            _ikbd.ReceiveFromHost(0x16);
            RunBytes(3);

            Assert.That(_sentBytes, Has.Count.EqualTo(3));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFD));
            Assert.That(_sentBytes[1], Is.EqualTo((byte)0x04), "joy 0 state");
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0x88), "joy 1 state");
        }

        // ── Joystick auto-report (default mode, command 0x14) ───────────────

        [Test]
        public void Joystick_AutoReport_EmitsPacketOnStateChange()
        {
            // Event reporting after a joystick command (0x14): both fire buttons then belong to
            // the joysticks (ikbd protocol, section 8). Push a state change on port 1
            // (RIGHT + FIRE) and advance past one scan interval.
            _ikbd.ReceiveFromHost(0x14);
            _ikbd.SetJoystick(1, 0x88);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();

            Assert.That(_sentBytes, Has.Count.EqualTo(2), "header + state byte");
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFF), "port 1 header");
            Assert.That(_sentBytes[1], Is.EqualTo((byte)0x88));
        }

        [Test]
        public void Joystick_AutoReport_Port0UsesFEHeader()
        {
            // Port 0 is read as a joystick only after a joystick command (section 8).
            _ikbd.ReceiveFromHost(0x14);
            _ikbd.SetJoystick(0, 0x01);   // UP on port 0
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();

            Assert.That(_sentBytes, Has.Count.EqualTo(2));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFE), "port 0 header (shared with mouse)");
            Assert.That(_sentBytes[1], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void Joystick_AutoReport_OnlyEmitsOnChange()
        {
            _ikbd.SetJoystick(1, 0x08);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();
            int after1 = _sentBytes.Count;
            Assert.That(after1, Is.EqualTo(2));

            // Same state again — no new packet next scan.
            _ikbd.SetJoystick(1, 0x08);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();
            Assert.That(_sentBytes.Count, Is.EqualTo(after1), "unchanged state emits nothing");
        }

        [Test]
        public void Joystick_Disable_0x1A_SuppressesAutoReport()
        {
            _ikbd.ReceiveFromHost(0x1A);          // disable joysticks
            _ikbd.SetJoystick(1, 0x08);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();

            Assert.That(_sentBytes, Has.Count.EqualTo(0), "no auto packets while disabled");
        }

        [Test]
        public void Joystick_InterrogateMode_0x15_SuppressesAutoReport()
        {
            _ikbd.ReceiveFromHost(0x15);          // interrogation mode (poll only)
            _ikbd.SetJoystick(1, 0x08);
            for (int i = 0; i < 80_000 + 3 * IKBDController.TicksPerByte; i++) _ikbd.Tick();
            Assert.That(_sentBytes, Has.Count.EqualTo(0), "no auto packets in interrogate mode");

            // ...but 0x16 still returns the state.
            _ikbd.ReceiveFromHost(0x16);
            RunBytes(3);
            Assert.That(_sentBytes, Has.Count.EqualTo(3));
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xFD));
            Assert.That(_sentBytes[2], Is.EqualTo((byte)0x08), "joy 1 state on poll");
        }

        // ── Status inquiry ──────────────────────────────────────────────────

        [Test]
        public void Cmd_0x87_StatusInquiry_GivesTheMouseButtonAction()
        {
            _ikbd.ReceiveFromHost(0x07);   // SET MOUSE BUTTON ACTION
            _ikbd.ReceiveFromHost(0x04);   // buttons act like keys
            _ikbd.ReceiveFromHost(0x87);
            RunBytes(9);

            Assert.That(_sentBytes, Is.EqualTo(new byte[] { 0xF6, 0x07, 0x04, 0, 0, 0, 0, 0 }));
        }

        // ── Mouse buttons (no movement) ─────────────────────────────────────

        [Test]
        public void SendMouseButtons_OnlyEmitsOnChange()
        {
            _ikbd.SendMouseButtons(false, false);
            RunBytes(3);
            int after1 = _sentBytes.Count;

            // Same state — should NOT emit a second packet.
            _ikbd.SendMouseButtons(false, false);
            RunBytes(3);
            Assert.That(_sentBytes.Count, Is.EqualTo(after1));

            // Now press the left button — should emit one new packet (3 bytes).
            _ikbd.SendMouseButtons(true, false);
            RunBytes(3);
            Assert.That(_sentBytes.Count, Is.EqualTo(after1 + 3));
        }

        // ── Command lengths ("Intelligent Keyboard (ikbd) Protocol", section 9) ──

        /// <summary>
        /// A command takes as many bytes as the document gives it. The mouse button inquiry (0x87) sent
        /// after it is answered only when the command took neither fewer nor more; the parameters are
        /// 0x87 too, so a byte too few would give answers of its own.
        /// </summary>
        /// <param name="command">The command byte.</param>
        /// <param name="parameters">The number of parameter bytes.</param>
        [TestCase(0x07, 1, TestName = "Length_9_2_SetMouseButtonAction")]
        [TestCase(0x08, 0, TestName = "Length_9_3_RelativeMouse")]
        [TestCase(0x09, 4, TestName = "Length_9_4_AbsoluteMouse")]
        [TestCase(0x0A, 2, TestName = "Length_9_5_MouseKeycode")]
        [TestCase(0x0B, 2, TestName = "Length_9_6_MouseThreshold")]
        [TestCase(0x0C, 2, TestName = "Length_9_7_MouseScale")]
        [TestCase(0x0E, 5, TestName = "Length_9_9_LoadMousePosition")]
        [TestCase(0x0F, 0, TestName = "Length_9_10_YZeroAtBottom")]
        [TestCase(0x10, 0, TestName = "Length_9_11_YZeroAtTop")]
        [TestCase(0x11, 0, TestName = "Length_9_12_Resume")]
        [TestCase(0x12, 0, TestName = "Length_9_13_DisableMouse")]
        [TestCase(0x14, 0, TestName = "Length_9_15_JoystickEvents")]
        [TestCase(0x15, 0, TestName = "Length_9_16_JoystickInterrogationMode")]
        [TestCase(0x19, 6, TestName = "Length_9_20_JoystickKeycode")]
        [TestCase(0x1A, 0, TestName = "Length_9_21_DisableJoysticks")]
        [TestCase(0x1B, 6, TestName = "Length_9_22_SetClock")]
        [TestCase(0x22, 2, TestName = "Length_9_26_ControllerExecute")]
        [TestCase(0x33, 0, TestName = "Length_9_NotSpecified")]
        public void Command_TakesTheBytesOfTheDocument(int command, int parameters)
        {
            _ikbd.ReceiveFromHost((byte)command);
            for (int i = 0; i < parameters; i++) _ikbd.ReceiveFromHost(0x87);
            RunBytes(20);
            Assert.That(_sentBytes, Is.Empty, "the parameters are not commands");

            _ikbd.ReceiveFromHost(0x87);
            RunBytes(20);
            Assert.That(_sentBytes, Is.Not.Empty, "the byte after the parameters is a command");
            Assert.That(_sentBytes[0], Is.EqualTo((byte)0xF6));
        }

        /// <summary>
        /// Section 9.24, MEMORY LOAD: address, a count, and that many data bytes, which are not commands.
        /// </summary>
        [Test]
        public void MemoryLoad_DataBytesAreNotCommands()
        {
            byte[] load = { 0x20, 0x00, 0x80, 0x03, 0x87, 0x87, 0x87 };
            for (int i = 0; i < load.Length; i++) _ikbd.ReceiveFromHost(load[i]);
            RunBytes(20);
            Assert.That(_sentBytes, Is.Empty);

            _ikbd.ReceiveFromHost(0x87);
            RunBytes(20);
            Assert.That(_sentBytes, Has.Count.EqualTo(8));
        }
    }
}
