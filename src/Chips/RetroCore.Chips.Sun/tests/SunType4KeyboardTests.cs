//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="SunType4Keyboard"/> against the SPARC International Keyboard Specification
    /// 3.2.2: what the keyboard answers to each command the machine sends on SCC channel A.
    /// </summary>
    [TestFixture]
    public class SunType4KeyboardTests
    {
        // SCC default pin layout: channelPin = 0 (A0 high selects channel A), dataCommandPin = 1
        // (A1 high selects data), so the channel A data register is offset 3.
        private const uint ChannelAData = 3;

        private Z8530SCC _scc = null!;
        private SunType4Keyboard _keyboard = null!;

        [SetUp]
        public void SetUp()
        {
            _scc = new Z8530SCC();
            _scc.SetAddressRange(0, 3);
            _keyboard = new SunType4Keyboard(_scc);
        }

        [Test]
        public void Reset_AnswersResetAckType4ThenIdle()
        {
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandReset);

            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFF));
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x04));
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x7F));
        }

        [Test]
        public void Reset_ReleasesEveryHeldKey_WithoutBreakCodes()
        {
            _keyboard.Keys.Press(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT);
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT));

            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandReset);

            Assert.That(_keyboard.Keys.IsDown(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT), Is.False);
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFF), "the reset answer comes next, no break code before it");
        }

        [Test]
        public void KeysTypedFasterThanTheMachineReads_AllArrive_InOrder()
        {
            // Each key is three bytes: make, break, IDLE. The chip's receive queue holds 17.
            const string text = "banner sun keyboard";
            for (int i = 0; i < text.Length; i++)
            {
                _keyboard.Keys.Type(SunKeyboardMapper.MapCharToSun(text[i], out bool shift), shift);
            }

            for (int i = 0; i < text.Length; i++)
            {
                byte make = SunKeyboardMapper.MapCharToSun(text[i], out _);
                Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(make), "make code of character " + i);
                Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(make | 0x80), "break code of character " + i);
                Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x7F), "IDLE after character " + i);
            }
            Assert.That(_scc.DiagChannelA_FifoCount, Is.EqualTo(0), "nothing more is sent");
        }

        [Test]
        public void ResetCommand_DropsTheKeysStillWaiting_AndAnswers()
        {
            // A reset keyboard has nothing left to send but its answer.
            for (int i = 0; i < 20; i++) _keyboard.Keys.Type(SunKeyboardMapper.MapCharToSun('a', out _), false);
            int before = _scc.DiagChannelA_FifoCount;

            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandReset);

            for (int i = 0; i < before; i++) _scc.ReadByte(ChannelAData);
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFF));
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x04));
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x7F));
            Assert.That(_scc.DiagChannelA_FifoCount, Is.EqualTo(0));
        }

        [Test]
        public void ChannelResetWhileKeysWait_TheWaitingKeysStillArrive()
        {
            // WR9 = 0x80 resets channel A and empties its receive queue, so no read frees the room.
            for (int i = 0; i < 7; i++) _keyboard.Keys.Type(SunKeyboardMapper.MapCharToSun('a', out _), false);
            Assert.That(_scc.DiagChannelA_FifoCount, Is.EqualTo(17));

            _scc.WriteByte(1, 9);
            _scc.WriteByte(1, 0x80);

            Assert.That(_scc.DiagChannelA_FifoCount, Is.EqualTo(4), "21 bytes sent, 17 were in the chip");
        }

        [Test]
        public void Layout_AnswersLayoutThenUnitedStates()
        {
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandLayout);

            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFE));
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0x00));
        }

        [Test]
        public void Led_TakesTheNextByteAsTheStatus_NotAsACommand()
        {
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandLed);
            // 0x0F as a command would answer the layout; as the LED status it lights all four LEDs.
            _scc.WriteByte(ChannelAData, 0x0F);
            Assert.That(_keyboard.Leds, Is.EqualTo(0x0F));

            // The next byte is a command again.
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandLayout);
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFE));
        }

        [TestCase(SunType4Keyboard.CommandBellOn)]
        [TestCase(SunType4Keyboard.CommandBellOff)]
        [TestCase(SunType4Keyboard.CommandClickOn)]
        [TestCase(SunType4Keyboard.CommandClickOff)]
        public void BellAndClick_AreNotAnswered(byte command)
        {
            _scc.WriteByte(ChannelAData, command);
            // Nothing was queued, so the layout answer is the first byte the machine reads.
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandLayout);
            Assert.That(_scc.ReadByte(ChannelAData), Is.EqualTo(0xFE));
        }

        [Test]
        public void ACommandNotInTheSpecification_Throws()
        {
            Assert.Throws<NotSupportedException>(() => _scc.WriteByte(ChannelAData, 0x20));
        }

        [Test]
        public void Reset_OfTheDevice_ClearsTheLeds()
        {
            _scc.WriteByte(ChannelAData, SunType4Keyboard.CommandLed);
            _scc.WriteByte(ChannelAData, 0x08);
            _keyboard.Reset();
            Assert.That(_keyboard.Leds, Is.EqualTo(0));
        }
    }
}
