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
    [TestFixture]
    public sealed class HostKeyClassificationTests
    {
        [Test]
        public void All_Letters_Are_CharProducing()
        {
            for (int v = (int)HostKey.A; v <= (int)HostKey.Z; v++)
                Assert.That(HostKeyClassification.IsCharProducing((HostKey)v), Is.True, "letter " + (HostKey)v);
        }

        [Test]
        public void All_Top_Row_Digits_Are_CharProducing()
        {
            for (int v = (int)HostKey.D0; v <= (int)HostKey.D9; v++)
                Assert.That(HostKeyClassification.IsCharProducing((HostKey)v), Is.True, "digit " + (HostKey)v);
        }

        [Test]
        public void Space_Is_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Space), Is.True);
        }

        [Test]
        public void Nordic_Keys_Are_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.NordicAA), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.NordicAE), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.NordicOE), Is.True);
        }

        [Test]
        public void Oem_Punctuation_Is_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Oem1), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Oem8), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.OemPlus), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.OemMinus), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.OemComma), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.OemPeriod), Is.True);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Oem102), Is.True);
        }

        [Test]
        public void Shift_Modifiers_Are_Not_CharProducing()
        {
            // Shift must NOT be char-producing, so the physical Shift key reaches the matrix and
            // its cell is held while the TextInput-derived character plays. Suppressing it made
            // the C64's Shift+A graphic (a spade) collapse to a plain 'A', which is what commit
            // dddc78b2f "physical Shift reaches the matrix" fixed on 2026-06-15.
            //
            // This test asserted the opposite until 2026-09-01 and had been red since that fix: it
            // dated from 2026-05-03, when shift-cell synthesis during paste playback was the
            // intended source of cell-level shifting. The rule changed; the test did not.
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.LeftShift), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.RightShift), Is.False);
        }

        [Test]
        public void Control_Cluster_Is_Not_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Return), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Escape), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Back), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Tab), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Delete), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Home), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.End), Is.False);
        }

        [Test]
        public void Arrows_Are_Not_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Left), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Right), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Up), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Down), Is.False);
        }

        [Test]
        public void Function_Keys_Are_Not_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.F1), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.F12), Is.False);
        }

        [Test]
        public void Ctrl_And_Alt_Are_Not_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.LeftCtrl), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.RightCtrl), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.LeftAlt), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.RightAlt), Is.False);
        }

        [Test]
        public void NumPad_Keys_Are_Not_CharProducing()
        {
            // Documented choice — most retro matrix machines lack a numpad
            // and TEXTINPUT for these is layout-dependent.
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.NumPad0), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.NumPad9), Is.False);
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.Add), Is.False);
        }

        [Test]
        public void None_Key_Is_Not_CharProducing()
        {
            Assert.That(HostKeyClassification.IsCharProducing(HostKey.None), Is.False);
        }
    }
}
