//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The typed-character side of <see cref="PcScanCodeSet1"/>: a character typed on the host
    /// becomes the key a typist would press on the PC.
    /// </summary>
    [TestFixture]
    public sealed class PcScanCodeSet1Tests
    {
        /// <summary>
        /// The Escape character (1Bh) is the Esc key, set 1 make code 01h (the code the same
        /// class gives HostKey.Escape). Seen 2026-11-22: a typed
        /// Escape had no mapping, so the PC/AT dropped it and NetWare 3.12's install program
        /// never left its "Press ESCAPE To Continue" box.
        /// </summary>
        [Test]
        public void EscapeCharacter_IsTheEscKey_MakeCode01()
        {
            Assert.That(PcScanCodeSet1.TryMapChar((char)0x1B, out byte scan, out bool needsShift), Is.True, "the Escape character has no key");
            Assert.That(scan, Is.EqualTo(0x01));
            Assert.That(needsShift, Is.False);
        }

        /// <summary>
        /// The typed character and the host key give the same code for Esc, as they do for
        /// Enter, Tab and Backspace.
        /// </summary>
        [Test]
        public void EscapeCharacter_MatchesTheEscapeHostKey()
        {
            Assert.That(PcScanCodeSet1.TryMapHostKey(HostKey.Escape, out byte fromKey), Is.True);
            Assert.That(PcScanCodeSet1.TryMapChar((char)0x1B, out byte fromChar, out bool _), Is.True);
            Assert.That(fromChar, Is.EqualTo(fromKey));
        }
    }
}
