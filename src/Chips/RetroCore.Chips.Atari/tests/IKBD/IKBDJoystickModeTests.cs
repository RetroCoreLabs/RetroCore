//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Atari.IKBD;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.IKBD
{
    /// <summary>
    /// The IKBD joystick modes and the shared mouse port, checked against Atari Corp.'s
    /// "Intelligent Keyboard (ikbd) Protocol" of 26 February 1985 (section numbers in each test).
    /// </summary>
    /// <remarks>
    /// The joystick byte handed to the IKBD has the direction switches in bits 0 to 3 (up 0x01,
    /// down 0x02, left 0x04, right 0x08) and the fire button in bit 7; see
    /// <see cref="IKBDController.SetJoystick"/>. The IKBD runs at 500 000 ticks a second.
    /// </remarks>
    [TestFixture]
    public class IKBDJoystickModeTests
    {
        // Time for a record of three bytes to go over the line.
        private const int Packet = 3 * IKBDController.TicksPerByte + 1;

        // One scan of the mouse and the joysticks (10 ms at 500 kHz).
        private const int Scan = 5_000;

        private IKBDController _ikbd = null!;
        private List<byte> _sent = null!;

        [SetUp]
        public void SetUp()
        {
            _ikbd = new IKBDController("TestIKBD");
            _sent = new List<byte>();
            _ikbd.OnSendByte += b => _sent.Add(b);
            _ikbd.Reset();
        }

        // ── Section 8: after a reset port 0 is a mouse and joystick 1 reports ──

        [Test]
        public void AfterReset_Joystick1Fire_IsTheRightMouseButton()
        {
            // "joystick event reporting mode for joystick 1, with both buttons being logically
            // assigned to the mouse": the fire button gives a mouse record with the right button
            // (bit 0 of %111110xx), not a joystick record.
            _ikbd.SetJoystick(1, 0x80);
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF9, 0x00, 0x00 }));
        }

        [Test]
        public void AfterReset_Joystick1Directions_AreReportedWithoutTheButton()
        {
            _ikbd.SetJoystick(1, 0x84);   // left and fire
            Run(Scan + 2 * Packet);

            // The direction is a joystick 1 event; the fire button went to the mouse.
            Assert.That(_sent, Does.Contain((byte)0xFF));
            int at = _sent.IndexOf(0xFF);
            Assert.That(_sent[at + 1], Is.EqualTo((byte)0x04), "trigger bit clear: the button is the mouse's");
            Assert.That(_sent, Does.Contain((byte)0xF9), "right mouse button record");
        }

        [Test]
        public void AfterReset_Port0_IsNotReadAsAJoystick()
        {
            _ikbd.SetJoystick(0, 0x01);
            Run(3 * Scan);

            Assert.That(_sent, Is.Empty, "no 0xFE record while port 0 is a mouse");
        }

        [Test]
        public void JoystickCommand_MakesPort0AJoystick_WithItsOwnFireButton()
        {
            // "After any joystick command, the ikbd assumes that joysticks are connected to both
            // Joystick0 and Joystick1."
            _ikbd.ReceiveFromHost(0x14);
            Assert.That(_ikbd.Port0IsMouse, Is.False);

            _ikbd.SetJoystick(0, 0x81);   // up and fire
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFE, 0x81 }));
        }

        [Test]
        public void MouseCommand_AfterAJoystickCommand_MakesPort0AMouseAgain()
        {
            // "Any mouse command (except MOUSE DISABLE) then causes port 0 to again be scanned as
            // if it were a mouse".
            _ikbd.ReceiveFromHost(0x14);
            _ikbd.ReceiveFromHost(0x08);
            Assert.That(_ikbd.Port0IsMouse, Is.True);

            _ikbd.SetJoystick(0, 0x01);
            _ikbd.AccumulateMouse(3, 0, false, false);
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF8, 0x03, 0x00 }), "mouse record only, no 0xFE record");
        }

        [Test]
        public void MouseDisable_WhilePort0IsAMouse_GivesTheButtonToJoystick1()
        {
            // "If a mouse disable command is received while port 0 is presumed to be a mouse, the
            // button is logically assigned to Joystick1".
            _ikbd.ReceiveFromHost(0x12);
            _ikbd.SetJoystick(1, 0x80);
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFF, 0x80 }));
        }

        [Test]
        public void Port0AsJoystick_HostMouseMovementIsNotRead_ButTheLeftButtonIsJoystick0Fire()
        {
            // Port 0 pin 6 is the left mouse button and joystick 0's fire button (one wire).
            _ikbd.ReceiveFromHost(0x14);
            _ikbd.AccumulateMouse(20, 20, leftBtn: true, rightBtn: false);
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFE, 0x80 }));
        }

        // ── 9.16, 9.17: interrogation ──

        [Test]
        public void Interrogate_NotAnsweredWhileJoysticksAreDisabled()
        {
            _ikbd.ReceiveFromHost(0x1A);
            _ikbd.ReceiveFromHost(0x16);
            Run(Scan + Packet);

            Assert.That(_sent, Is.Empty);
        }

        [Test]
        public void Interrogate_AfterADisable_IsAnsweredOnlyAfterAModeCommand()
        {
            // "Any valid joystick mode command resumes joystick monitoring" (9.21).
            _ikbd.ReceiveFromHost(0x1A);
            _ikbd.ReceiveFromHost(0x15);
            _ikbd.SetJoystick(1, 0x02);
            _ikbd.ReceiveFromHost(0x16);
            Run(Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFD, 0x00, 0x02 }));
        }

        [Test]
        public void HeldStick_SurvivesAReset()
        {
            _ikbd.SetJoystick(1, 0x08);
            _ikbd.Reset();
            _ikbd.ReceiveFromHost(0x16);
            Run(Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFD, 0x00, 0x08 }));
        }

        // ── 9.18: joystick monitoring ──

        [Test]
        public void Monitoring_SendsTwoByteSamplesAtTheRate()
        {
            // rate 2 = every 2/100 s = 10 000 ticks. "%000000xy" (x joystick 0 fire, y joystick 1
            // fire) then "%nnnnmmmm" (nnnn joystick 0, mmmm joystick 1).
            _ikbd.SetJoystick(0, 0x81);   // up and fire
            _ikbd.SetJoystick(1, 0x08);   // right
            _ikbd.ReceiveFromHost(0x17);
            _ikbd.ReceiveFromHost(0x02);

            Run(9_990);
            Assert.That(_sent, Is.Empty, "no sample before the interval");

            Run(Packet);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x02, 0x18 }));

            Run(10_000);
            Assert.That(_sent, Has.Count.EqualTo(4), "the next sample one interval later");
        }

        [Test]
        public void Monitoring_KeysAreNotReported()
        {
            // "Sets the ikbd to do nothing but monitor the serial command line, maintain the
            // time-of-day clock, and monitor the joystick."
            _ikbd.ReceiveFromHost(0x17);
            _ikbd.ReceiveFromHost(0x64);
            _ikbd.SendKeyDown(0x1E);
            Run(Packet);

            Assert.That(_sent, Is.Empty);
        }

        [Test]
        public void Monitoring_StatusInquiriesAreNotAnswered()
        {
            _ikbd.ReceiveFromHost(0x17);
            _ikbd.ReceiveFromHost(0x64);
            _ikbd.ReceiveFromHost(0x94);
            Run(Packet);

            Assert.That(_sent, Is.Empty, "STATUS INQUIRY commands are not valid in JOYSTICK MONITORING mode");
        }

        [Test]
        public void Monitoring_RateZero_IsNotModelled()
        {
            _ikbd.ReceiveFromHost(0x17);
            Assert.Throws<NotSupportedException>(() => _ikbd.ReceiveFromHost(0x00));
        }

        // ── 9.19: fire button monitoring ──

        [Test]
        public void FireButtonMonitoring_PacksEightSamples_FirstSampleInTheMsb()
        {
            // 7812.5 baud: 8/10 of it is 6250 samples a second, one every 80 ticks.
            _ikbd.ReceiveFromHost(0x18);
            _ikbd.SetJoystick(1, 0x80);
            Run(4 * 80);
            _ikbd.SetJoystick(1, 0x00);
            Run(4 * 80 + IKBDController.TicksPerByte + 1);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF0 }));
        }

        // ── 9.20: keycode mode ──

        [Test]
        public void Keycode_StickGivesCursorKeyPairs_AtTheVelocityRate()
        {
            // RX=RY=0 switch the breakpoint off, so only VX/VY count: 2 tenths = 100 000 ticks.
            SendKeycodeMode(0, 0, 0, 0, 2, 2);
            _ikbd.SetJoystick(0, 0x04);   // left
            Run(Scan + Packet);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x4B, 0xCB }), "make and break of the left arrow on closure");

            Run(100_000);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x4B, 0xCB, 0x4B, 0xCB }), "another pair after VX tenths");
        }

        [Test]
        public void Keycode_BeforeTheBreakpoint_UsesTheSlowRate()
        {
            // RY=10 tenths: up to then pairs every TY=5 tenths, after it every VY=1 tenth.
            SendKeycodeMode(0, 10, 0, 5, 0, 1);
            _ikbd.SetJoystick(0, 0x01);   // up
            Run(Scan + Packet);
            Assert.That(_sent, Has.Count.EqualTo(2), "pair on closure");

            Run(250_000);   // 5 tenths
            Assert.That(_sent, Has.Count.EqualTo(4), "one pair after TY");

            Run(250_000);   // 10 tenths held: the breakpoint
            Run(50_000 * 3); // three more tenths at VY
            Assert.That(_sent.Count, Is.GreaterThanOrEqualTo(10), "pairs every VY tenth after the breakpoint");
            Assert.That(_sent[0], Is.EqualTo((byte)0x48), "up arrow");
        }

        [Test]
        public void Keycode_FireButtonsAreKeys0x74And0x75()
        {
            SendKeycodeMode(0, 0, 0, 0, 1, 1);
            _ikbd.SetJoystick(0, 0x80);
            Run(Scan + Packet);
            _ikbd.SetJoystick(0, 0x00);
            _ikbd.SetJoystick(1, 0x80);
            Run(Scan + Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0x74, 0xF4, 0x75 }));
        }

        // ── 9.27: status inquiries ──

        [Test]
        public void StatusInquiry_JoystickMode_ReturnsTheSetCommand_PaddedToEightBytes()
        {
            _ikbd.ReceiveFromHost(0x15);
            _ikbd.ReceiveFromHost(0x94);
            Run(8 * IKBDController.TicksPerByte + 1);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF6, 0x15, 0, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void StatusInquiry_KeycodeMode_ReturnsItsParameters()
        {
            SendKeycodeMode(1, 2, 3, 4, 5, 6);
            _ikbd.ReceiveFromHost(0x99);
            Run(8 * IKBDController.TicksPerByte + 1);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF6, 0x19, 1, 2, 3, 4, 5, 6 }));
        }

        [Test]
        public void StatusInquiry_JoystickEnable_Returns0x1AWhenDisabled()
        {
            _ikbd.ReceiveFromHost(0x9A);
            _ikbd.ReceiveFromHost(0x1A);
            _ikbd.ReceiveFromHost(0x9A);
            Run(16 * IKBDController.TicksPerByte + 1);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF6, 0x00, 0, 0, 0, 0, 0, 0, 0xF6, 0x1A, 0, 0, 0, 0, 0, 0 }));
        }

        // ── 9.12, 9.14: pause and resume ──

        [Test]
        public void Pause_FinishesTheRecordInFlight_ThenHolds_UntilAnyCommand()
        {
            _ikbd.SendMousePacket(1, 2, false, false);
            _ikbd.SendKeyDown(0x1E);
            _ikbd.Tick();                     // the first byte of the mouse record is on the line
            _ikbd.ReceiveFromHost(0x13);      // pause in the middle of the record
            Run(Packet);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF8, 0x01, 0x02 }), "the record is finished, the key waits");

            _ikbd.ReceiveFromHost(0x00);      // any command resumes (a NOP here)
            Run(Packet);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF8, 0x01, 0x02, 0x1E }));
        }

        [Test]
        public void Pause_EventReportingRecordsAreQueued()
        {
            _ikbd.ReceiveFromHost(0x14);
            _ikbd.ReceiveFromHost(0x13);
            _ikbd.SetJoystick(1, 0x08);
            Run(Scan + Packet);
            Assert.That(_sent, Is.Empty);

            _ikbd.ReceiveFromHost(0x11);
            Run(Packet);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFF, 0x08 }));
        }

        // ── Helpers ──

        private void SendKeycodeMode(byte rx, byte ry, byte tx, byte ty, byte vx, byte vy)
        {
            _ikbd.ReceiveFromHost(0x19);
            _ikbd.ReceiveFromHost(rx);
            _ikbd.ReceiveFromHost(ry);
            _ikbd.ReceiveFromHost(tx);
            _ikbd.ReceiveFromHost(ty);
            _ikbd.ReceiveFromHost(vx);
            _ikbd.ReceiveFromHost(vy);
        }

        private void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                _ikbd.Tick();
            }
        }
    }
}
