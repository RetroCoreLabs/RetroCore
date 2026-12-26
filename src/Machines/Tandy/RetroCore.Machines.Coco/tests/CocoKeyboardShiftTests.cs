//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Coco.Keyboard;

using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Verifies the CoCo keyboard ignores a physically-held Shift key so
    /// layout-resolved punctuation is not double-shifted (the CoCo 1/2/3 share this
    /// matrix, so the fix covers all three).
    /// </summary>
    /// <remarks>
    /// Same root cause as the Dragon: on a non-US host layout the character
    /// <c>/</c> is produced by physical <c>Shift+7</c>. SDL delivers the finished
    /// character <c>/</c>, and the matrix synthesises shift from its own tables
    /// (<c>/</c> = unshifted cell at (7,5), <c>?</c> = shifted cell). If the
    /// forwarded physical Shift also held the matrix Shift cell, the guest ROM would
    /// decode <c>Shift+/</c> = <c>?</c>. <see cref="CocoKeyboardMatrix"/> sets
    /// <c>PhysicalShiftReachesMatrix = false</c> to prevent that.
    /// </remarks>
    [TestFixture]
    public sealed class CocoKeyboardShiftTests
    {
        /// <summary>
        /// A physically-held Shift key must NOT press the CoCo matrix Shift cell —
        /// otherwise it double-shifts characters injected via the layout-resolved
        /// text path (the <c>/</c> → <c>?</c> regression).
        /// </summary>
        [Test]
        public void PhysicalShift_DoesNotHoldMatrixShiftCell()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();

            kb.KeyDown(HostKey.LeftShift);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False,
                "Physical LeftShift must not press the CoCo matrix Shift cell.");

            kb.KeyDown(HostKey.RightShift);
            Assert.That(kb.IsPressed(HostKey.RightShift), Is.False,
                "Physical RightShift must not press the CoCo matrix Shift cell.");
        }

        /// <summary>
        /// In RAW MATRIX mode (text input off) the physical Shift key MUST reach the
        /// matrix so the native layout's shifted keys work. The text-mode suppression
        /// applies only while text input is active.
        /// </summary>
        [Test]
        public void PhysicalShift_ReachesMatrix_InRawMatrixMode()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();
            kb.TextInputActive = false;   // host switched to raw matrix mode

            kb.KeyDown(HostKey.LeftShift);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.True,
                "In raw matrix mode the physical Shift must reach the matrix.");
        }

        /// <summary>
        /// Only the physical Shift cell is suppressed — ordinary keys still register
        /// in the matrix exactly as before.
        /// </summary>
        [Test]
        public void NonModifierKey_StillRegisters()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();

            kb.KeyDown(HostKey.D7);
            Assert.That(kb.IsPressed(HostKey.D7), Is.True, "The '7' key must still register.");
        }
    }
}
