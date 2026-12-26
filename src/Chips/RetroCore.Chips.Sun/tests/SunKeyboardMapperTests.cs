//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies <see cref="SunKeyboardMapper"/> produces the documented Sun
    /// scancodes for every key in the legacy mapping table, plus key-up bit
    /// handling and the L1-A abort detection.
    /// </summary>
    [TestFixture]
    public class SunKeyboardMapperTests
    {
        [TestCase(HostKey.A, (byte)77)]
        [TestCase(HostKey.S, (byte)78)]
        [TestCase(HostKey.D, (byte)79)]
        [TestCase(HostKey.Z, (byte)100)]
        [TestCase(HostKey.M, (byte)106)]
        public void Letters_MapToDocumentedSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.D1, (byte)30)]
        [TestCase(HostKey.D5, (byte)34)]
        [TestCase(HostKey.D0, (byte)39)]
        public void NumberRow_MapToDocumentedSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.F1, (byte)5)]
        [TestCase(HostKey.F2, (byte)6)]
        [TestCase(HostKey.F3, (byte)8)]
        [TestCase(HostKey.F4, (byte)10)]
        [TestCase(HostKey.F5, (byte)12)]
        [TestCase(HostKey.F6, (byte)14)]
        [TestCase(HostKey.F7, (byte)16)]
        [TestCase(HostKey.F8, (byte)17)]
        [TestCase(HostKey.F9, (byte)18)]
        public void FunctionKeys_MapToSunLeftStripScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.Left, (byte)24)]
        [TestCase(HostKey.Up, (byte)20)]
        [TestCase(HostKey.Right, (byte)26)]
        [TestCase(HostKey.Down, (byte)27)]
        public void Arrows_MapToSunRSeriesScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.Return, (byte)89)]
        [TestCase(HostKey.Escape, (byte)29)]
        [TestCase(HostKey.Back, (byte)43)]
        [TestCase(HostKey.Tab, (byte)53)]
        [TestCase(HostKey.Space, (byte)121)]
        [TestCase(HostKey.Delete, (byte)66)]
        public void ControlKeys_MapToDocumentedSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.LeftCtrl, (byte)76)]
        [TestCase(HostKey.RightCtrl, (byte)76)]
        [TestCase(HostKey.LeftShift, (byte)99)]
        // 110, not 111: the Sun-2 and Sun-3 boot PROM translation tables decode 110 as a shift
        // key and 111 as Line Feed (0x0A).
        [TestCase(HostKey.RightShift, (byte)110)]
        public void Modifiers_MapToSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        // Sun-2 keyboard arrows sit on the right function pad (R8/R10/R12/R14). Codes taken from
        // the translation table in the Sun-2 boot PROMs, which marks exactly these four
        // positions with its arrow actions.
        [TestCase(HostKey.Up, (byte)69)]
        [TestCase(HostKey.Left, (byte)91)]
        [TestCase(HostKey.Right, (byte)93)]
        [TestCase(HostKey.Down, (byte)113)]
        public void Sun2Arrows_MapToRightPadScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun2(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.A, (byte)77)]
        [TestCase(HostKey.D1, (byte)30)]
        [TestCase(HostKey.Return, (byte)89)]
        [TestCase(HostKey.RightShift, (byte)110)]
        public void Sun2NonArrowKeys_MatchTheSharedTable(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun2(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.NumPadEnter, (byte)89)]
        [TestCase(HostKey.Subtract, (byte)40)]
        [TestCase(HostKey.NumPadEquals, (byte)41)]
        [TestCase(HostKey.NumPadBackspace, (byte)43)]
        public void Keypad_MapToDocumentedSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [TestCase(HostKey.OemMinus, (byte)40)]
        [TestCase(HostKey.OemPlus, (byte)41)]
        [TestCase(HostKey.Oem4, (byte)64)]
        [TestCase(HostKey.Oem6, (byte)65)]
        [TestCase(HostKey.Oem5, (byte)88)]
        [TestCase(HostKey.Oem1, (byte)86)]
        [TestCase(HostKey.Oem7, (byte)87)]
        [TestCase(HostKey.Oem3, (byte)42)]
        [TestCase(HostKey.OemComma, (byte)107)]
        [TestCase(HostKey.OemPeriod, (byte)108)]
        [TestCase(HostKey.Oem2, (byte)109)]
        public void Punctuation_MapToDocumentedSunScancodes(HostKey key, byte expected)
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(key), Is.EqualTo(expected));
        }

        [Test]
        public void UnmappedKey_ReturnsZero()
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.BrowserHome), Is.EqualTo((byte)0));
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.None), Is.EqualTo((byte)0));
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.MediaPlayPause), Is.EqualTo((byte)0));
        }

        [Test]
        public void KeyDown_ProducesMakeCode_WithoutKeyUpBit()
        {
            byte code = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: true);
            Assert.That(code, Is.EqualTo((byte)77));
            Assert.That(code & SunKeyboardMapper.KEY_UP_BIT, Is.EqualTo(0));
        }

        [Test]
        public void KeyUp_OrsKeyUpBitIntoMakeCode()
        {
            byte code = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: false);
            Assert.That(code & 0x7F, Is.EqualTo((byte)77), "lower 7 bits == make code");
            Assert.That(code & SunKeyboardMapper.KEY_UP_BIT, Is.EqualTo(SunKeyboardMapper.KEY_UP_BIT));
        }

        [Test]
        public void KeyUp_ForUnmappedKey_StillReturnsZero()
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.None, isKeyDown: false),
                Is.EqualTo((byte)0));
        }

        [Test]
        public void IsAbortKey_F11_IsTrue()
        {
            // F11 is the PC-side binding for Sun L1 (Stop). F12 is the
            // retrocore-cli overlay toggle and must NOT trigger the abort
            // sequence.
            Assert.That(SunKeyboardMapper.IsAbortKey(HostKey.F11), Is.True);
        }

        [Test]
        public void F11_MapsToSunL1_Scancode1()
        {
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.F11),
                Is.EqualTo(SunKeyboardMapper.SUN_KEY_L1));
        }

        [TestCase(HostKey.F12)]
        [TestCase(HostKey.F1)]
        [TestCase(HostKey.A)]
        [TestCase(HostKey.Escape)]
        [TestCase(HostKey.None)]
        public void IsAbortKey_AnyOtherKey_IsFalse(HostKey key)
        {
            Assert.That(SunKeyboardMapper.IsAbortKey(key), Is.False);
        }

        [Test]
        public void Constants_MatchLegacyValues()
        {
            Assert.That(SunKeyboardMapper.SUN_KEY_IDLE, Is.EqualTo((byte)0x7F));
            Assert.That(SunKeyboardMapper.SUN_KEY_L1, Is.EqualTo((byte)1));
            Assert.That(SunKeyboardMapper.SUN_KEY_A, Is.EqualTo((byte)77));
            Assert.That(SunKeyboardMapper.KEY_UP_BIT, Is.EqualTo((byte)0x80));
        }

        [Test]
        public void L1Plus_A_FormsExpectedAbortPair()
        {
            // The L1-A abort sequence is documented in the legacy header as
            // "sends scancode 1 + 77". This test pins the constants together to
            // catch any accidental drift.
            Assert.That(SunKeyboardMapper.SUN_KEY_L1, Is.EqualTo((byte)1));
            Assert.That(SunKeyboardMapper.MapHostKeyToSun(HostKey.A), Is.EqualTo(SunKeyboardMapper.SUN_KEY_A));
        }
    }
}
