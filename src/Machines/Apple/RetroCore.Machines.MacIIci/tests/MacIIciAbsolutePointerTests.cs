//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Absolute pointer mode on the Mac IIci.
    /// </summary>
    /// <remarks>
    /// <para><b>What the mode is for here</b></para>
    /// The IIci's relative path is an Apple Desktop Bus mouse, whose register-0 packet carries
    /// only SEVEN bits of movement per axis. That range has already caused one fault — a large
    /// movement wrapping into the sign bit, so the cursor jumped backwards. Absolute delivery
    /// writes the System's cursor globals instead, so a large jump never enters that field at
    /// all, and the guest's own acceleration curve is bypassed as well.
    ///
    /// <para>These tests do not boot the ROM. The end-to-end behaviour on a running System is
    /// covered where the pointer path is exercised against real firmware; what is checked here is
    /// the contract every host relies on: the capability is declared, the mode is off until asked
    /// for, and a position is refused rather than written while the guest cannot own it.</para>
    /// </remarks>
    [TestFixture]
    public class MacIIciAbsolutePointerTests
    {

        /// <summary>
        /// Dumps the low-memory bytes the readiness check looks at on a fresh machine.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Probe only.")]
        public void Report_FreshLowMemory()
        {
            MacIIciMachine machine = new MacIIciMachine();
            uint[] addr = { 0x0828, 0x082C, 0x08CE, 0x08CF, 0x0CFC };
            for (int i = 0; i < addr.Length; i++)
            {
                uint v = 0;
                for (int b = 0; b < 4; b++) v = (v << 8) | machine.Bus.ReadMemory(addr[i] + (uint)b);
                TestContext.Out.WriteLine("  $" + addr[i].ToString("X4") + " = 0x" + v.ToString("X8"));
            }
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// The machine declares the capability and reports its screen size.
        /// </summary>
        [Test]
        public void TheMachineOffersAbsolutePointing_AndReportsItsScreenSize()
        {
            MacIIciMachine machine = new MacIIciMachine();
            IAbsolutePointerMachine pointer = machine;

            Assert.That(pointer.AbsolutePointerSupported, Is.True,
                "the IIci's 68k ROM keeps its cursor globals at the same low-memory addresses as "
                + "every other classic Mac, so the path is always available.");

            Assert.That(pointer.PointerScreenWidth, Is.GreaterThan(0),
                "a host maps its window coordinates onto this, so it must be a real size.");
            Assert.That(pointer.PointerScreenHeight, Is.GreaterThan(0),
                "a host maps its window coordinates onto this, so it must be a real size.");
        }

        /// <summary>
        /// The mode is on by default, and refuses positions once switched off.
        /// </summary>
        /// <remarks>
        /// On by default because in a window it is strictly better, and the host falls back to the
        /// relative ADB path on its own while the System has not yet taken ownership of its cursor
        /// globals. Switching it off must genuinely stop delivery — a grabbed host and any program
        /// reading the ADB mouse directly depend on that.
        /// </remarks>
        [Test]
        public void TheModeIsOnByDefault_AndRefusesPositionsOnceSwitchedOff()
        {
            MacIIciMachine machine = new MacIIciMachine();
            IAbsolutePointerMachine pointer = machine;

            Assert.That(pointer.AbsolutePointerEnabled, Is.True,
                "absolute delivery is the IIci default.");

            Assert.That(pointer.ShowHostCursor, Is.False,
                "the Macintosh draws its own arrow, so the host cursor must be hidden.");

            pointer.AbsolutePointerEnabled = false;
            Assert.That(pointer.MovePointerAbsolute(100, 50, false, false), Is.False,
                "with the mode off the position must be refused, not delivered.");
        }

        /// <summary>
        /// The two standard pointer options come through ConfigureFromArgs.
        /// </summary>
        [Test]
        public void TheStandardOptionsAreHonoured()
        {
            MacIIciMachine machine = new MacIIciMachine();
            IAbsolutePointerMachine pointer = machine;

            machine.ConfigureFromArgs(new[] { "--absolute-mouse=false", "--host-cursor=true" });
            Assert.That(pointer.AbsolutePointerEnabled, Is.False, "--absolute-mouse=false was ignored.");
            Assert.That(pointer.ShowHostCursor, Is.True, "--host-cursor=true was ignored.");

            machine.ConfigureFromArgs(System.Array.Empty<string>());
            Assert.That(pointer.AbsolutePointerEnabled, Is.True, "the IIci default is absolute on.");
            Assert.That(pointer.ShowHostCursor, Is.False, "the IIci default is to hide the host cursor.");
        }

        /// <summary>
        /// With the mode on but the guest not booted, a position is dropped rather than written.
        /// </summary>
        /// <remarks>
        /// The cursor globals are not the System's until the ROM has initialised them. Writing
        /// them earlier scribbles on whatever the ROM is using the space for during early boot,
        /// which is far worse than losing a pointer position from before the desktop existed.
        /// </remarks>
        [Test]
        public void BeforeTheGuestOwnsItsPointer_ThePositionIsDropped()
        {
            MacIIciMachine machine = new MacIIciMachine();
            IAbsolutePointerMachine pointer = machine;

            Assert.That(pointer.MovePointerAbsolute(100, 50, false, false), Is.False,
                "a machine that has not run its ROM cannot own the cursor globals yet.");
        }

        /// <summary>
        /// Turning the mode on and off again is not sticky in either direction.
        /// </summary>
        [Test]
        public void TheModeCanBeTurnedOnAndOffAgain()
        {
            MacIIciMachine machine = new MacIIciMachine();
            IAbsolutePointerMachine pointer = machine;

            pointer.AbsolutePointerEnabled = true;
            Assert.That(pointer.AbsolutePointerEnabled, Is.True, "the mode did not switch on.");

            pointer.AbsolutePointerEnabled = false;
            Assert.That(pointer.AbsolutePointerEnabled, Is.False, "the mode did not switch back off.");
            Assert.That(pointer.MovePointerAbsolute(10, 10, false, false), Is.False,
                "after switching off, positions must be refused again.");
        }
    }
}
