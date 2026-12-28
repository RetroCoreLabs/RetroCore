//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The bytes a Sun keyboard sends: one make per press, one break per release, IDLE when the
    /// last key is up, and never a second press of a held key.
    /// </summary>
    /// <remarks>
    /// SunOS flips shift on every Shift press and release (sys/sundev/kbd.c,
    /// <c>k_shiftmask ^= shiftbit</c>), so a second Shift press turns shift off. That is what made
    /// Shift+W type "w" at the SunOS shell on 2026-10-28.
    /// </remarks>
    [TestFixture]
    public class SunKeyboardKeysTests
    {
        private const byte LeftShift = SunKeyboardMapper.SUN_KEY_LEFT_SHIFT;
        private const byte RightShift = SunKeyboardMapper.SUN_KEY_RIGHT_SHIFT;
        private const byte Up = SunKeyboardMapper.KEY_UP_BIT;
        private const byte Idle = SunKeyboardKeys.Idle;

        /// <summary>The Sun W key.</summary>
        private static readonly byte W = SunKeyboardMapper.MapCharToSun('w', out _);

        /// <summary>The Sun = key (unshifted =, shifted +).</summary>
        private static readonly byte EqualsKey = SunKeyboardMapper.MapCharToSun('=', out _);

        private List<byte> _sent = null!;
        private SunKeyboardKeys _keys = null!;

        [SetUp]
        public void SetUp()
        {
            _sent = new List<byte>();
            _keys = new SunKeyboardKeys(b => { _sent.Add(b); return true; });
        }

        [Test]
        public void PressAndRelease_SendMakeBreakThenIdle()
        {
            _keys.Press(W);
            _keys.Release(W);

            Assert.That(_sent, Is.EqualTo(new byte[] { W, (byte)(W | Up), Idle }));
        }

        [Test]
        public void HeldKeyPressedAgain_SendsNothing()
        {
            // Windows repeats key-down for a held Shift. Each repeat used to reach SunOS and
            // flip shift off and on.
            _keys.Press(LeftShift);
            _keys.Press(LeftShift);
            _keys.Press(LeftShift);
            _keys.Release(LeftShift);

            Assert.That(_sent, Is.EqualTo(new byte[] { LeftShift, (byte)(LeftShift | Up), Idle }));
        }

        [Test]
        public void ReleaseOfAKeyNotDown_SendsNothing()
        {
            _keys.Release(W);

            Assert.That(_sent, Is.Empty);
        }

        [Test]
        public void IdleOnlyAfterTheLastKeyComesUp()
        {
            _keys.Press(LeftShift);
            _keys.Press(W);
            _keys.Release(W);
            _keys.Release(LeftShift);

            Assert.That(_sent, Is.EqualTo(new byte[] { LeftShift, W, (byte)(W | Up), (byte)(LeftShift | Up), Idle }));
        }

        [Test]
        public void ShiftedCharacter_NoShiftHeld_WrapsInLeftShift()
        {
            _keys.Type(W, needsShift: true);

            Assert.That(_sent, Is.EqualTo(new byte[] { LeftShift, W, (byte)(W | Up), (byte)(LeftShift | Up), Idle }));
        }

        [Test]
        public void ShiftedCharacter_LeftShiftHeld_IsNotShiftedAgain()
        {
            // The reported case: Shift held in the window, "W" arrives as text.
            _keys.Press(LeftShift);
            _sent.Clear();

            _keys.Type(W, needsShift: true);

            Assert.That(_sent, Is.EqualTo(new byte[] { W, (byte)(W | Up) }));
            Assert.That(_keys.IsDown(LeftShift), Is.True);
        }

        [Test]
        public void ShiftedCharacter_RightShiftHeld_IsNotShiftedAgain()
        {
            _keys.Press(RightShift);
            _sent.Clear();

            _keys.Type(W, needsShift: true);

            Assert.That(_sent, Is.EqualTo(new byte[] { W, (byte)(W | Up) }));
        }

        [Test]
        public void UnshiftedCharacter_ShiftHeld_LiftsShiftForTheKey()
        {
            // Nordic Shift+0 gives "=", which is the unshifted = key on a Sun keyboard.
            _keys.Press(LeftShift);
            _sent.Clear();

            _keys.Type(EqualsKey, needsShift: false);

            Assert.That(_sent, Is.EqualTo(new byte[]
            {
                (byte)(LeftShift | Up), Idle, EqualsKey, (byte)(EqualsKey | Up), Idle, LeftShift,
            }));
            Assert.That(_keys.IsDown(LeftShift), Is.True, "the user still holds Shift");
        }

        [Test]
        public void Clear_ForgetsHeldKeysWithoutSending()
        {
            _keys.Press(LeftShift);
            _sent.Clear();

            _keys.Clear();
            _keys.Release(LeftShift);

            Assert.That(_sent, Is.Empty);
            Assert.That(_keys.IsDown(LeftShift), Is.False);
        }

        [Test]
        public void CodeZero_IsIgnored()
        {
            _keys.Press(0);
            _keys.Type(0, needsShift: true);

            Assert.That(_sent, Is.Empty);
        }
    }
}
