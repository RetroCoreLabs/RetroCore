//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Covers the paste-queue Shift/Ctrl synthesis added alongside the
    /// generic <c>IInputMachine.TextInput</c> → matrix-keyboard route.
    /// </summary>
    [TestFixture]
    public class MatrixKeyboardQueueTests
    {
        /// <summary>
        /// Tiny 4×2 test keyboard. Col 0,Row 0 = 'a'/'A'. Col 1,Row 0 = 'b'
        /// with Ctrl-B mapped to ASCII 0x02. Col 3,Row 1 = Shift, Col 2,Row 1
        /// = Ctrl. ScansPerQueuedKey = 1 so one NotifyScanned press + one
        /// release.
        /// </summary>
        private sealed class TestKeyboard : MatrixKeyboardBase
        {
            public TestKeyboard() : base(columns: 4, rows: 2)
            {
                // ('a' unshifted, 'A' shifted) — no Ctrl char on the letter key.
                AddKey(new MatrixKey(0, 0, HostKey.A, 'a', 'A', '\0', "A", 0, 0, 10));
                // ('b' unshifted, '\0' shifted, 0x02 ctrl).
                AddKey(new MatrixKey(1, 0, HostKey.B, 'b', '\0', (char)0x02, "B", 0, 0, 10));
                // Modifier cells.
                AddKey(new MatrixKey(3, 1, HostKey.LeftShift, '\0', '\0', '\0', "Shift", 0, 0, 10));
                AddKey(new MatrixKey(2, 1, HostKey.LeftCtrl, '\0', '\0', '\0', "Ctrl", 0, 0, 10));
                SetShiftKey(HostKey.LeftShift);
                SetCtrlKey(HostKey.LeftCtrl);
                ScansPerQueuedKey = 1;
            }
        }

        [Test]
        public void QueueChar_UnshiftedLowercase_PressesKeyOnly()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('a');
            kb.NotifyScanned();    // dequeue → press
            Assert.That(kb.IsPressed(HostKey.A), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False);
            Assert.That(kb.IsPressed(HostKey.LeftCtrl), Is.False);
        }

        [Test]
        public void QueueChar_ShiftedUppercase_PressesShiftAlongsideKey()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('A');
            kb.NotifyScanned();    // dequeue → press both cells
            Assert.That(kb.IsPressed(HostKey.A), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftCtrl), Is.False);
        }

        [Test]
        public void QueueChar_SameKeyTwice_InsertsObservableReleaseGap()
        {
            // Two identical consecutive keys (the "oo" in "boot") must be separated by an observed
            // key-up, or the guest reads a single press. ScansPerQueuedKey = 1 in the test keyboard.
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('a');
            kb.QueueChar('a');

            kb.NotifyScanned();    // dequeue + press first 'a'
            Assert.That(kb.IsPressed(HostKey.A), Is.True);

            kb.NotifyScanned();    // hold expires → release first 'a' (same-cell gap armed)
            Assert.That(kb.IsPressed(HostKey.A), Is.False);

            kb.NotifyScanned();    // forced release gap — 'a' MUST still be up (without the fix it re-presses here)
            Assert.That(kb.IsPressed(HostKey.A), Is.False, "no observable key-up between two identical keys");

            kb.NotifyScanned();    // now press the second 'a'
            Assert.That(kb.IsPressed(HostKey.A), Is.True);
        }

        [Test]
        public void QueueChar_CtrlChar_PressesCtrlAlongsideKey()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar((char)0x02);    // Ctrl-B
            kb.NotifyScanned();
            Assert.That(kb.IsPressed(HostKey.B), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftCtrl), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False);
        }

        [Test]
        public void QueuedKey_ReleasesShiftAndCtrlTogether()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('A');
            kb.NotifyScanned();    // dequeue → press
            Assert.That(kb.IsPressed(HostKey.A), Is.True);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.True);

            kb.NotifyScanned();    // hold counter decrements → release
            Assert.That(kb.IsPressed(HostKey.A), Is.False);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False);
        }

        [Test]
        public void ClearQueue_ReleasesActiveModifierCells()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('A');
            kb.NotifyScanned();    // press both cells
            kb.ClearQueue();
            Assert.That(kb.IsPressed(HostKey.A), Is.False);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False);
        }

        [Test]
        public void QueueChar_UnknownChar_IsSilentlyDropped()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.QueueChar('z');   // not in the map
            kb.NotifyScanned();
            Assert.That(kb.QueuedCount, Is.EqualTo(0));
        }

        [Test]
        public void ColumnObservationGate_HoldsUntilOwnColumnScannedNTimes()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.OwnColumnObservationsRequired = 3;
            kb.ScansPerQueuedKey = 1000;    // failsafe — effectively disabled.

            kb.QueueChar('a');              // col 0, row 0
            kb.SetKeyboardColumn(0xFE);     // bit 0 cleared = column 0 strobed
            kb.NotifyScanned();             // press; observation counter reset to 0 at press.
            Assert.That(kb.IsPressed(HostKey.A), Is.True, "press");

            kb.NotifyScanned();             // 1st observation after press
            Assert.That(kb.IsPressed(HostKey.A), Is.True, "still pressed after 1 obs");

            kb.NotifyScanned();             // 2nd observation
            Assert.That(kb.IsPressed(HostKey.A), Is.True, "still pressed after 2 obs");

            kb.NotifyScanned();             // 3rd observation → release condition met
            Assert.That(kb.IsPressed(HostKey.A), Is.False, "released after 3 obs");
        }

        [Test]
        public void ColumnObservationGate_OtherColumnScansDoNotRelease()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.OwnColumnObservationsRequired = 2;
            kb.ScansPerQueuedKey = 1000;

            kb.QueueChar('a');              // col 0
            kb.SetKeyboardColumn(0xFD);     // bit 1 cleared = column 1 strobed — NOT col 0
            kb.NotifyScanned();             // press
            kb.NotifyScanned();
            kb.NotifyScanned();
            kb.NotifyScanned();
            // Col 0 never observed — key must still be held.
            Assert.That(kb.IsPressed(HostKey.A), Is.True);
        }

        [Test]
        public void ColumnObservationGate_FailsafeReleasesIfColumnNeverScanned()
        {
            TestKeyboard kb = new TestKeyboard();
            kb.OwnColumnObservationsRequired = 10;
            kb.ScansPerQueuedKey = 3;       // short failsafe — will trigger first

            kb.QueueChar('a');              // col 0
            kb.SetKeyboardColumn(0xFD);     // wrong column strobed
            kb.NotifyScanned();             // dequeue + press, hold=3
            kb.NotifyScanned();             // hold=2
            kb.NotifyScanned();             // hold=1
            kb.NotifyScanned();             // hold=0 → failsafe release
            Assert.That(kb.IsPressed(HostKey.A), Is.False, "failsafe released despite column never observed");
        }
    }
}
