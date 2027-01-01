//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Atari.IKBD;

namespace RetroCore.Chips.Atari.Tests.IKBD
{
    /// <summary>
    /// The mouse modes, the clock, the reset and the memory commands of the keyboard, checked against Atari Corp.'s
    /// "Intelligent Keyboard (ikbd) Protocol" of 26 February 1985. The section numbers are its own.
    /// </summary>
    [TestFixture]
    public sealed class IKBDProtocolTests
    {
        private const int TicksPerSecond = 500_000;
        private const int Scan = 5_000;

        private IKBDController _ikbd = null!;
        private List<byte> _sent = null!;

        /// <summary>
        /// A keyboard after a reset that sends into a list.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _ikbd = new IKBDController("TestIKBD");
            _sent = new List<byte>();
            _ikbd.OnSendByte += b => _sent.Add(b);
            _ikbd.Reset();
        }

        // ── 9.1: reset ──

        /// <summary>
        /// The version code comes "within 300 mS", and a key that is down then gives its break code without a make code.
        /// </summary>
        [Test]
        public void Reset_SendsTheVersion_ThenTheBreakCodesOfStuckKeys()
        {
            _ikbd.SendKeyDown(0x1E);
            RunBytes(1);
            _sent.Clear();

            Command(0x80, 0x01);
            Run(3 * TicksPerSecond / 10);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF1, 0x9E }));
        }

        /// <summary>
        /// "Any byte following an 0x80 command byte other than 0x01 is ignored (and causes the 0x80 to be ignored)."
        /// </summary>
        [Test]
        public void Reset_WithAnotherSecondByte_DoesNothing()
        {
            Command(0x80, 0x12);
            _ikbd.SendMousePacket(1, 1, false, false);
            Run(TicksPerSecond);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF8, 1, 1 }), "no version code, and the mouse is not disabled");
        }

        /// <summary>
        /// The reset puts the settings back and "does not affect the time-of-day clock".
        /// </summary>
        [Test]
        public void Reset_PutsTheDefaultsBack_ButNotTheClock()
        {
            Command(0x1B, 0x87, 0x06, 0x15, 0x10, 0x20, 0x30);
            Command(0x0B, 5, 6);
            Command(0x80, 0x01);
            Run(3 * TicksPerSecond / 10);
            _sent.Clear();

            Command(0x8B);
            Command(0x1C);
            RunBytes(15);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF6, 0x0B, 1, 1, 0, 0, 0, 0, 0xFC, 0x87, 0x06, 0x15, 0x10, 0x20, 0x30 }));
        }

        // ── 9.2 to 9.11: mouse ──

        /// <summary>
        /// Movement below the threshold waits and is then reported whole (4.1: "all bits of resolution are returned").
        /// </summary>
        [Test]
        public void Threshold_HoldsMovementBack_WithoutLosingIt()
        {
            Command(0x0B, 5, 5);
            _ikbd.AccumulateMouse(4, 0, false, false);
            Run(4 * Scan);
            Assert.That(_sent, Is.Empty);

            _ikbd.AccumulateMouse(3, 1, false, false);
            Run(Scan);
            RunBytes(3);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF8, 7, 1 }));
        }

        /// <summary>
        /// A click that is over before the next scan gives both records.
        /// </summary>
        [Test]
        public void ShortClick_IsReportedAsPressAndRelease()
        {
            _ikbd.AccumulateMouse(0, 0, leftBtn: true, rightBtn: false);
            _ikbd.AccumulateMouse(0, 0, leftBtn: false, rightBtn: false);
            Run(Scan);
            RunBytes(6);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFA, 0, 0, 0xF8, 0, 0 }));
        }

        /// <summary>
        /// Absolute positioning: the scale divides the clicks, the position stays between 0 and the maximum, and the
        /// BUTTONS byte tells what happened since the last report (9.4, 9.7, 9.8, 9.9).
        /// </summary>
        [Test]
        public void AbsoluteMode_KeepsThePosition()
        {
            Command(0x09, 0x01, 0x40, 0x00, 0xC8);      // 320 by 200
            Command(0x0C, 2, 3);
            Command(0x0E, 0, 0x00, 0x64, 0x00, 0x32);   // to 100, 50
            _ikbd.AccumulateMouse(21, -9, false, false);
            Command(0x0D);
            RunBytes(6);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF7, 0, 0x00, 110, 0x00, 47 }));

            _sent.Clear();
            _ikbd.SendMouseButtons(true, false);
            _ikbd.SendMouseButtons(false, true);
            _ikbd.AccumulateMouse(5000, 5000, false, true);
            Command(0x0D);
            RunBytes(6);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF7, 0x0D, 0x01, 0x40, 0x00, 0xC8 }), "left down and up, right down; at the maximum");

            _sent.Clear();
            Command(0x0D);
            RunBytes(6);
            Assert.That(_sent[1], Is.EqualTo((byte)0), "the buttons are reported once");
        }

        /// <summary>
        /// Button action bit 0 reports the position on a press, bit 1 on a release (9.2).
        /// </summary>
        /// <param name="action">
        /// The parameter of SET MOUSE BUTTON ACTION.
        /// </param>
        /// <param name="reports">
        /// The BUTTONS bytes of the reports for one press and release of the right button.
        /// </param>
        [TestCase(0, new byte[] { })]
        [TestCase(1, new byte[] { 1 })]
        [TestCase(2, new byte[] { 3 })]
        [TestCase(3, new byte[] { 1, 2 })]
        public void AbsoluteMode_ReportsOnTheButtonsAskedFor(byte action, byte[] reports)
        {
            Command(0x09, 0, 100, 0, 100);
            Command(0x07, action);
            _ikbd.SendMouseButtons(false, true);
            _ikbd.SendMouseButtons(false, false);
            RunBytes(12);

            Assert.That(_sent, Has.Count.EqualTo(6 * reports.Length));
            for (int i = 0; i < reports.Length; i++) Assert.That(_sent[(6 * i) + 1], Is.EqualTo(reports[i]));
        }

        /// <summary>
        /// Button action 4 makes the buttons keys $74 and $75 (9.2, 4.3).
        /// </summary>
        [Test]
        public void ButtonAction4_MakesTheButtonsKeys()
        {
            Command(0x07, 4);
            _ikbd.SendMouseButtons(true, false);
            _ikbd.SendMouseButtons(false, true);
            RunBytes(3);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x74, 0xF4, 0x75 }));
        }

        /// <summary>
        /// Keycode mode: a make and break pair of a cursor key for each step, whatever the Y origin (9.5).
        /// </summary>
        /// <param name="dx">
        /// Clicks to the right.
        /// </param>
        /// <param name="dy">
        /// Clicks towards the user.
        /// </param>
        /// <param name="key">
        /// The cursor key.
        /// </param>
        [TestCase(-10, 0, 0x4B)]
        [TestCase(10, 0, 0x4D)]
        [TestCase(0, -10, 0x48)]
        [TestCase(0, 10, 0x50)]
        public void KeycodeMode_GivesCursorKeys(int dx, int dy, byte key)
        {
            Command(0x0F);
            Command(0x0A, 5, 5);
            _ikbd.AccumulateMouse(dx, dy, false, false);
            Run(Scan);
            RunBytes(4);
            Assert.That(_sent, Is.EqualTo(new byte[] { key, (byte)(key | 0x80), key, (byte)(key | 0x80) }));
        }

        /// <summary>
        /// While the output is paused the movement adds up "to produce the minimum number of packets", and a button
        /// queues what there is (9.14).
        /// </summary>
        [Test]
        public void Pause_AddsTheMovementUp()
        {
            Command(0x13);
            for (int i = 0; i < 5; i++)
            {
                _ikbd.AccumulateMouse(10, 0, false, false);
                Run(Scan);
            }

            _ikbd.AccumulateMouse(1, 0, true, false);
            Run(Scan);
            _ikbd.AccumulateMouse(7, 0, true, false);
            Run(Scan);
            Assert.That(_sent, Is.Empty);

            Command(0x11);
            Run(2 * Scan);
            RunBytes(6);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFA, 51, 0, 0xFA, 7, 0 }));
        }

        // ── 9.22, 9.23: time of day ──

        /// <summary>
        /// The clock counts seconds and carries through to the year.
        /// </summary>
        [Test]
        public void Clock_CarriesFromTheSecondToTheYear()
        {
            Command(0x1B, 0x99, 0x12, 0x31, 0x23, 0x59, 0x58);
            Run(2 * TicksPerSecond);
            Command(0x1C);
            RunBytes(7);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFC, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00 }));
        }

        /// <summary>
        /// "Any digit that is not a valid BCD digit should be treated as a don't care and not alter that particular
        /// field."
        /// </summary>
        [Test]
        public void Clock_FieldsThatAreNotBcd_StayAsTheyAre()
        {
            Command(0x1B, 0x86, 0x03, 0x04, 0x05, 0x06, 0x07);
            Command(0x1B, 0xFF, 0xFF, 0x20, 0x1A, 0xFF, 0x30);
            Command(0x1C);
            RunBytes(7);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFC, 0x86, 0x03, 0x20, 0x05, 0x06, 0x30 }));
        }

        // ── 9.24, 9.25: memory ──

        /// <summary>
        /// What MEMORY LOAD writes, MEMORY READ gives back in one report of six bytes.
        /// </summary>
        [Test]
        public void Memory_LoadAndRead()
        {
            Command(0x20, 0x00, 0xA0, 3, 0x80, 0x01, 0x12);
            Command(0x21, 0x00, 0x9F);
            RunBytes(8);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xF6, 0x20, 0, 0x80, 0x01, 0x12, 0, 0 }));
        }

        // ── 9.27: status ──

        /// <summary>
        /// Each inquiry is answered with the command that sets the same state.
        /// </summary>
        [Test]
        public void StatusInquiries_GiveBackTheSettings()
        {
            Command(0x09, 1, 2, 3, 4);
            Command(0x0C, 7, 8);
            Command(0x0F);
            Command(0x88);
            Command(0x8C);
            Command(0x90);
            Command(0x12);
            Command(0x92);
            RunBytes(32);
            Assert.That(_sent, Is.EqualTo(new byte[]
            {
                0xF6, 0x09, 1, 2, 3, 4, 0, 0,
                0xF6, 0x0C, 7, 8, 0, 0, 0, 0,
                0xF6, 0x0F, 0, 0, 0, 0, 0, 0,
                0xF6, 0x12, 0, 0, 0, 0, 0, 0,
            }));
        }

        private void Command(params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) _ikbd.ReceiveFromHost(bytes[i]);
        }

        private void RunBytes(int count) => Run((count * IKBDController.TicksPerByte) + 1);

        private void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++) _ikbd.Tick();
        }
    }
}
