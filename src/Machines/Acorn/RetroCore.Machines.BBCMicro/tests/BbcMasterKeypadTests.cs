//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the Master 128 numeric keypad — the extra matrix columns 10-12 (Advanced
    /// Reference Manual, page 40) that only the Master has, and that a host keypad key reaches the
    /// matrix cell so the OS scans it.
    /// </summary>
    [TestFixture]
    public class BbcMasterKeypadTests
    {
        [Test]
        public void Master_HasKeypadColumns_ModelBDoesNot()
        {
            Assert.That(new BbcMaster128Machine().Keyboard.Columns, Is.EqualTo(13),
                "the Master keypad lives on matrix columns 10-12");
            Assert.That(new BBCMicroMachine("b").Keyboard.Columns, Is.EqualTo(10),
                "the Model B keyboard has no keypad");
        }

        [TestCase(HostKey.NumPad7, 11, 1)]
        [TestCase(HostKey.NumPad8, 10, 2)]
        [TestCase(HostKey.NumPad0, 10, 6)]
        [TestCase(HostKey.NumPad5, 11, 7)]
        [TestCase(HostKey.NumPad2, 12, 7)]
        [TestCase(HostKey.Add, 10, 3)]
        [TestCase(HostKey.Divide, 10, 4)]
        [TestCase(HostKey.Multiply, 11, 5)]
        [TestCase(HostKey.Subtract, 11, 3)]
        [TestCase(HostKey.NumPadEnter, 12, 3)]
        public void Master_KeypadKeys_AreAtTheCorrectMatrixCell(HostKey key, int col, int row)
        {
            MatrixKey? cell = new BbcMaster128Machine().Keyboard.GetKey(key);
            Assert.That(cell, Is.Not.Null, $"{key} should be a Master keypad key");
            Assert.That(cell!.Column, Is.EqualTo(col));
            Assert.That(cell.Row, Is.EqualTo(row));
        }

        [Test]
        public void ModelB_HasNoKeypadKeys()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            Assert.That(m.Keyboard.GetKey(HostKey.NumPad5), Is.Null);
            Assert.That(m.Keyboard.GetKey(HostKey.NumPadEnter), Is.Null);
        }

        [Test]
        public void Master_VirtualKeyboard_IncludesTheKeypad()
        {
            // The keypad keys are part of the Master's matrix, so the on-screen keyboard
            // built from it must show all 19 keypad keys (the Model B layout has none).
            KeyboardLayout master = ((IVirtualKeyboardMachine)new BbcMaster128Machine()).GetKeyboardLayout();
            KeyboardLayout modelB = ((IVirtualKeyboardMachine)new BBCMicroMachine("b")).GetKeyboardLayout();

            Assert.That(CountKeys(master), Is.EqualTo(CountKeys(modelB) + 19),
                "the 19 numeric-keypad keys must appear automatically in the Master virtual keyboard");
        }

        private static int CountKeys(KeyboardLayout layout)
        {
            int n = 0;
            for (int s = 0; s < layout.Sections.Count; s++) n += layout.Sections[s].Keys.Count;
            return n;
        }

        [Test]
        public void Master_KeypadKeyDown_PressesTheMatrixCell()
        {
            BbcMaster128Machine m = new BbcMaster128Machine();
            IInputMachine input = m;

            // NumPad7 is at matrix column 11, row 1.
            input.KeyDown(HostKey.NumPad7);
            Assert.That(m.Keyboard.PeekKey(11, 1), Is.True, "the keypad key must press its matrix cell");
            Assert.That(m.Keyboard.IsPressed(HostKey.NumPad7), Is.True);

            // KeyUp defers the release until a scan observes the press (generic
            // anti-ghosting behaviour), so use ForceKeyUp for an immediate clear here.
            m.Keyboard.ForceKeyUp(HostKey.NumPad7);
            Assert.That(m.Keyboard.PeekKey(11, 1), Is.False, "releasing the keypad key clears the cell");
        }
    }
}
