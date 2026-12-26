//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The setup screen past its header. On entering setup the firmware asks the keyboard for its
    /// layout ID (command 0x2F) and waits for the six-character answer before it draws the menu.
    /// The keyboard ACIA holds one received byte, so the answer must arrive one byte per character
    /// time; delivered as one burst, five characters are lost and the screen stops at the header.
    /// </summary>
    [TestFixture]
    public class Tdv2215SetupMenuTests
    {
        private static void Chord(TDV2215Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftAlt);
        }

        private static string Screen(TDV2215Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        [Test]
        public void Keyboard_PacesABurst_OneBytePerCharacterTime()
        {
            TdvKeyboard keyboard = new TdvKeyboard();
            List<byte> sent = new List<byte>();
            keyboard.OnTransmit += sent.Add;

            // Command 0x2F: send the layout ID, six characters.
            keyboard.ProcessCommand(0x2F);
            Assert.That(sent, Is.EqualTo(new byte[] { (byte)'1' }), "the first byte goes out at once, the rest wait for the line");
            Assert.That(keyboard.PendingTransmitCount, Is.EqualTo(5));

            keyboard.Tick();
            Assert.That(sent, Is.EqualTo(new byte[] { (byte)'1', (byte)'2' }), "one byte per character time");

            for (int i = 0; i < 4; i++)
            {
                keyboard.Tick();
            }
            Assert.That(sent, Is.EqualTo(new byte[] { (byte)'1', (byte)'2', (byte)'9', (byte)'9', (byte)'0', (byte)'3' }));
            Assert.That(keyboard.PendingTransmitCount, Is.EqualTo(0));

            // The line goes idle after one more character time; a key then goes out at once again.
            keyboard.Tick();
            keyboard.KeyDown(HostKey.A);
            Assert.That(sent[sent.Count - 1], Is.EqualTo(0x61));
        }

        [Test]
        public void ModeTwice_ShowsTheSetupMenu_NotJustTheHeader()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);

            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);

            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);

            int rowsWithText = 0;
            for (int row = 0; row < 25; row++)
            {
                if (machine.Display.GetRowText(row).TrimEnd('.').Length > 0)
                {
                    rowsWithText++;
                }
            }

            Assert.That(machine.Display.GetRowText(2), Does.Contain("T D V   2 2 1 5"), screen);
            Assert.That(machine.Display.GetRowText(4), Does.Contain("Rev. Lev."), screen);
            Assert.That(rowsWithText, Is.GreaterThan(2),
                "only the header rows are on screen: the firmware is still waiting for the keyboard's layout ID reply\n" + screen);
        }
    }
}
