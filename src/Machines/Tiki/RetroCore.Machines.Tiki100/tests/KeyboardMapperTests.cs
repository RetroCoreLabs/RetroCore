//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Tiki100.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Functional tests for the <see cref="KeyboardMapper"/> — matrix build,
    /// key lookup, scan-column dispatch, paste-queue timing, and
    /// virtual-keyboard catalogue exposure.
    /// </summary>
    [TestFixture]
    public class KeyboardMapperTests
    {
        [Test]
        public void Construct_BuildsFullMatrix()
        {
            KeyboardMapper kb = new KeyboardMapper();
            Assert.That(kb.Columns, Is.EqualTo(12));
            Assert.That(kb.Rows, Is.EqualTo(8));
            Assert.That(kb.Keys.Count, Is.GreaterThan(80), "Expected ~96 mapped keys.");
        }

        [Test]
        public void KeyDown_SetsExpectedMatrixCell()
        {
            KeyboardMapper kb = new KeyboardMapper();
            kb.KeyDown(HostKey.A);
            // 'a' lives at column 1, row 3. Scan column 1: row-3 bit low (pressed).
            kb.ResetKeyboard();
            kb.ReadKeyboard();           // col 0
            byte col1 = kb.ReadKeyboard(); // col 1
            Assert.That((col1 & (1 << 3)), Is.EqualTo(0), "Row 3 should be low (A pressed).");
        }

        [Test]
        public void KeyUp_ClearsExpectedMatrixCell()
        {
            KeyboardMapper kb = new KeyboardMapper();
            kb.KeyDown(HostKey.A);
            kb.KeyUp(HostKey.A);
            kb.ResetKeyboard();
            kb.ReadKeyboard();
            byte col1 = kb.ReadKeyboard();
            Assert.That(col1, Is.EqualTo((byte)0xFF), "No keys pressed in column 1 → all bits high.");
        }

        [Test]
        public void GetKeyByChar_LocatesMatrixCell()
        {
            KeyboardMapper kb = new KeyboardMapper();
            var cell = kb.GetKey('a');
            Assert.That(cell, Is.Not.Null);
            Assert.That(cell!.Column, Is.EqualTo((byte)1));
            Assert.That(cell.Row, Is.EqualTo((byte)3));
        }

        [Test]
        public void QueueText_DoesNotAffectMatrixUntilScanned()
        {
            KeyboardMapper kb = new KeyboardMapper();
            kb.QueueText("a");
            // No scan yet → the queued key should not be "pressed" in the matrix.
            Assert.That(kb.IsPressed(HostKey.A), Is.False);
            Assert.That(kb.QueuedCount, Is.EqualTo(1));
        }

        [Test]
        public void QueueText_AppliesKeyOnScanAndReleasesAfterHold()
        {
            KeyboardMapper kb = new KeyboardMapper { ScansPerQueuedKey = 2 };
            kb.QueueText("a");
            kb.ResetKeyboard();

            // First scan: queued key 'a' enters the matrix.
            kb.ReadKeyboard();
            Assert.That(kb.IsPressed(HostKey.A), Is.True, "First scan should apply queued key.");

            // After 2 more scans the held key should be released.
            kb.ReadKeyboard();
            kb.ReadKeyboard();
            Assert.That(kb.IsPressed(HostKey.A), Is.False, "Key should release after hold exhausted.");
            Assert.That(kb.QueuedCount, Is.EqualTo(0));
        }

        [Test]
        public void OnColumnScanned_FiresOnEveryKeyboardRead()
        {
            KeyboardMapper kb = new KeyboardMapper();
            int count = 0;
            kb.OnColumnScanned += () => count++;
            kb.ResetKeyboard();
            kb.ReadKeyboard();
            kb.ReadKeyboard();
            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void OnQueueDrained_FiresWhenQueueEmpties()
        {
            KeyboardMapper kb = new KeyboardMapper { ScansPerQueuedKey = 1 };
            kb.QueueText("a");
            bool drained = false;
            kb.OnQueueDrained += () => drained = true;

            kb.ResetKeyboard();
            kb.ReadKeyboard();   // apply 'a'
            kb.ReadKeyboard();   // hold tick -> release, queue empties → drained event
            Assert.That(drained, Is.True);
        }

        [Test]
        public void ReadKeyboardBeyondMatrix_ReturnsAllHigh()
        {
            KeyboardMapper kb = new KeyboardMapper();
            kb.ResetKeyboard();
            for (int i = 0; i < 12; i++) kb.ReadKeyboard();
            byte beyond = kb.ReadKeyboard();
            Assert.That(beyond, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void NordicKeys_MapToExpectedMatrixCells()
        {
            KeyboardMapper kb = new KeyboardMapper();
            Assert.That(kb.GetKey(HostKey.NordicAA)!.AnsiChar, Is.EqualTo((char)0xE5));
            Assert.That(kb.GetKey(HostKey.NordicOE)!.AnsiChar, Is.EqualTo((char)0xF8));
            Assert.That(kb.GetKey(HostKey.NordicAE)!.AnsiChar, Is.EqualTo((char)0xE6));
        }
    }
}
