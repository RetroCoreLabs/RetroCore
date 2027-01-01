//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// End-to-end keyboard test: a character queued through the host text-input
    /// path (<see cref="IMatrixKeyboardMachine.QueueChar"/>) must reach the booted
    /// OS and be echoed onto the MODE 7 screen — the same path the SDL / Avalonia
    /// host drives when the user types.
    /// </summary>
    [TestFixture]
    public class BbcKeyboardEchoTests
    {
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;

        [Test]
        [Timeout(60_000)]
        public void TypedCharacters_EchoToTheScreen()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }
            m.Reset();

            // Boot to the BASIC ">" prompt.
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);

            // Type characters that do NOT appear in the sign-on banner
            // ("BBC Computer 32K" / "BASIC" / ">"), so finding them proves echo.
            IMatrixKeyboardMachine kb = m;
            kb.QueueChar('Z');
            kb.QueueChar('X');
            kb.QueueChar('Q');

            // Let the OS scan the keyboard and echo the characters.
            for (int frame = 0; frame < 120; frame++) m.Run(40_000);

            string screen = ScanMode7Text(m);
            Assert.That(screen, Does.Contain("ZXQ"),
                "characters queued via QueueChar must be echoed by the booted OS onto the screen");
        }

        /// <summary>
        /// The real operating system drives the CAPS LOCK lamp: it starts with CAPS LOCK on and the lamp lit, and the
        /// key turns both off and on again.
        /// </summary>
        [Test]
        public void CapsLockLamp_FollowsTheOperatingSystem()
        {
            RetroCore.Testing.TestRoms.Require(typeof(BBCMicroMachine));
            BBCMicroMachine m = new BBCMicroMachine("b");
            m.Reset();
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);
            Assert.That(CapsLockLamp(m), Is.True, "on at the start");

            for (int press = 0; press < 2; press++)
            {
                ((IInputMachine)m).KeyDown(HostKey.CapsLock);
                for (int frame = 0; frame < 10; frame++) m.Run(40_000);
                ((IInputMachine)m).KeyUp(HostKey.CapsLock);
                for (int frame = 0; frame < 10; frame++) m.Run(40_000);
                Assert.That(CapsLockLamp(m), Is.EqualTo(press == 1), "after press " + (press + 1));
            }
        }

        private static bool CapsLockLamp(IVirtualKeyboardMachine machine)
        {
            Assert.That(machine.TryGetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, out bool lit), Is.True);
            return lit;
        }

        private static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder();
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }
    }
}
