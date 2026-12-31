//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Input;

using RetroCore.Abstractions.Input;
using RetroCore.Desktop.Input;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Verifies the Avalonia key-to-host-key map and US-layout character synthesis.
    /// </summary>
    [TestFixture]
    public sealed class AvaloniaKeyMapTests
    {
        /// <summary>
        /// Letters, control keys, navigation, and function keys map to their host equivalents.
        /// </summary>
        [Test]
        public void Translate_MapsCommonKeys()
        {
            Assert.That(AvaloniaKeyMap.Translate(Key.A), Is.EqualTo(HostKey.A));
            Assert.That(AvaloniaKeyMap.Translate(Key.Z), Is.EqualTo(HostKey.Z));
            Assert.That(AvaloniaKeyMap.Translate(Key.D5), Is.EqualTo(HostKey.D5));
            Assert.That(AvaloniaKeyMap.Translate(Key.Enter), Is.EqualTo(HostKey.Return));
            Assert.That(AvaloniaKeyMap.Translate(Key.Back), Is.EqualTo(HostKey.Back));
            Assert.That(AvaloniaKeyMap.Translate(Key.Up), Is.EqualTo(HostKey.Up));
            Assert.That(AvaloniaKeyMap.Translate(Key.F1), Is.EqualTo(HostKey.F1));
            Assert.That(AvaloniaKeyMap.Translate(Key.Space), Is.EqualTo(HostKey.Space));
        }

        /// <summary>
        /// An unmapped key returns <see cref="HostKey.None"/>.
        /// </summary>
        [Test]
        public void Translate_UnmappedKey_ReturnsNone()
        {
            Assert.That(AvaloniaKeyMap.Translate(Key.Print), Is.EqualTo(HostKey.None));
        }

        /// <summary>
        /// Pause/Break reaches the machine, also with Ctrl, when the computer calls it Cancel: it is BREAK on
        /// the BBC Micro and RESET on the Apple II.
        /// </summary>
        [Test]
        public void Translate_PauseBreak_IsOneKeyWithAndWithoutCtrl()
        {
            Assert.That(AvaloniaKeyMap.Translate(Key.Pause), Is.EqualTo(HostKey.Pause));
            Assert.That(AvaloniaKeyMap.Translate(Key.Cancel), Is.EqualTo(HostKey.Pause));
        }

        /// <summary>
        /// Char-producing keys map to host keys the classifier reports as char-producing, so the
        /// host suppresses them on the key path and lets the layout-correct TextInput deliver them.
        /// </summary>
        [Test]
        public void Translate_CharKeys_AreClassifiedCharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(AvaloniaKeyMap.Translate(Key.A)), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(AvaloniaKeyMap.Translate(Key.D1)), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(AvaloniaKeyMap.Translate(Key.Space)), Is.True);

            // Control / navigation keys are not char-producing — they flow through the key path.
            Assert.That(HostKeyClassification.IsCharProducing(AvaloniaKeyMap.Translate(Key.Enter)), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(AvaloniaKeyMap.Translate(Key.Up)), Is.False);
        }
    }
}
