//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Shift held with a key that types no character (Tab, the arrows, the F keys), while the
    /// host is in its normal typing mode.
    /// </summary>
    /// <remarks>
    /// In typing mode the PC/AT drops the real Shift key, because every typed character brings
    /// its own Shift. Keys that type no character never come through that path, so before this
    /// fix Shift+Tab reached the PC as a plain Tab, and Windows 3.11 Setup could not move back
    /// between its buttons (reported 2026-11-09).
    /// </remarks>
    [TestFixture]
    public class PcAtShiftedKeyTests
    {
        [Test]
        public void ShiftTab_InTypingMode_ReachesThePcWithShiftHeld()
        {
            PcAt286Machine machine = new PcAt286Machine();
            PcAtKeyboardLine.SetCommandByteAsTheAtBios(machine);
            IInputMachine input = machine;
            input.SetTextInputMode(true);

            input.KeyDown(HostKey.LeftShift);
            input.KeyDown(HostKey.Tab);
            input.KeyUp(HostKey.Tab);
            input.KeyUp(HostKey.LeftShift);

            // Right Shift make 36h, Tab make 0Fh, Tab break 8Fh, right Shift break B6h.
            Assert.That(Drain(machine), Is.EqualTo(new byte[] { 0x36, 0x0F, 0x8F, 0xB6 }));
        }

        [Test]
        public void ShiftHeld_ThenALetter_ThenTab_KeepsShiftForTheTab()
        {
            PcAt286Machine machine = new PcAt286Machine();
            PcAtKeyboardLine.SetCommandByteAsTheAtBios(machine);
            IInputMachine input = machine;
            input.SetTextInputMode(true);

            input.KeyDown(HostKey.LeftShift);
            input.TextInput('A');           // its own Shift make and break around the A
            input.KeyDown(HostKey.Tab);
            input.KeyUp(HostKey.Tab);
            input.KeyUp(HostKey.LeftShift);

            Assert.That(Drain(machine), Is.EqualTo(new byte[] { 0x36, 0x1E, 0x9E, 0xB6, 0x36, 0x0F, 0x8F, 0xB6 }));
        }

        [Test]
        public void ShiftAlone_InTypingMode_SendsNothing()
        {
            PcAt286Machine machine = new PcAt286Machine();
            PcAtKeyboardLine.SetCommandByteAsTheAtBios(machine);
            IInputMachine input = machine;
            input.SetTextInputMode(true);

            input.KeyDown(HostKey.LeftShift);
            input.KeyUp(HostKey.LeftShift);

            Assert.That(Drain(machine), Is.Empty, "a Shift with nothing pressed under it changes nothing on the PC");
        }

        // Every byte the keyboard sends, in order, read the way the BIOS reads them.
        private static byte[] Drain(PcAt286Machine machine)
        {
            List<byte> bytes = new List<byte>();
            while (PcAtKeyboardLine.WaitForByte(machine))
            {
                bytes.Add(machine.Bus.ReadIO(0x60));
            }
            return bytes.ToArray();
        }
    }
}
