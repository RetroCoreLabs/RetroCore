//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Dragon.Keyboard;

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Verifies the Dragon keyboard ignores a physically-held Shift key so
    /// layout-resolved punctuation is not double-shifted.
    /// </summary>
    /// <remarks>
    /// On a non-US host layout the character <c>/</c> is produced by pressing
    /// physical <c>Shift+7</c>. SDL delivers the finished character <c>/</c>, and the
    /// matrix synthesises the right shift from its own tables (<c>/</c> = unshifted
    /// cell, <c>?</c> = shifted cell). If the forwarded physical Shift also held the
    /// matrix Shift cell, the guest ROM would decode <c>Shift+/</c> = <c>?</c>. The
    /// Dragon sets <c>PhysicalShiftReachesMatrix = false</c> to prevent that; this
    /// fixture locks the behaviour in.
    /// </remarks>
    [TestFixture]
    public sealed class Dragon64KeyboardShiftTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        /// <summary>
        /// A physically-held Shift key must NOT press the Dragon matrix Shift cell —
        /// otherwise it double-shifts characters injected via the layout-resolved
        /// text path (the <c>/</c> → <c>?</c> regression).
        /// </summary>
        [Test]
        public void PhysicalShift_DoesNotHoldMatrixShiftCell()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            DragonKeyboardMatrix kb = machine.Keyboard;

            kb.KeyDown(HostKey.LeftShift);
            Assert.That(kb.IsPressed(HostKey.LeftShift), Is.False,
                "Physical LeftShift must not press the Dragon matrix Shift cell.");

            kb.KeyDown(HostKey.RightShift);
            Assert.That(kb.IsPressed(HostKey.RightShift), Is.False,
                "Physical RightShift must not press the Dragon matrix Shift cell.");
        }

        /// <summary>
        /// In RAW MATRIX mode (text input off) the physical Shift key MUST reach the
        /// matrix — that mode delivers raw keys, so the native layout's shifted keys
        /// (e.g. the Dragon's Shift+7 = ') have to work. The text-mode suppression
        /// applies only while text input is active.
        /// </summary>
        [Test]
        public void PhysicalShift_ReachesMatrix_InRawMatrixMode()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            DragonKeyboardMatrix kb = machine.Keyboard;

            // Host switched to raw matrix mode.
            ((RetroCore.Machines.Base.IInputMachine)machine).SetTextInputMode(false);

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
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            DragonKeyboardMatrix kb = machine.Keyboard;

            kb.KeyDown(HostKey.D7);
            Assert.That(kb.IsPressed(HostKey.D7), Is.True, "The '7' key must still register.");
        }
    }
}
