//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Terminal.FontBitmaps;
using RetroCore.Chips.Terminal.Terminals;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>Round-trip tests for the ANSI terminal character grid.</summary>
    [TestFixture]
    public class TerminalAnsiTests
    {
        [Test]
        public void PrintHello_LandsInCharacterGrid()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("HELLO\r\n");

            Assert.That(t.consoleBuffer[0, 0], Is.EqualTo((byte)'H'), "Cell 0,0 should be H");
            Assert.That(t.consoleBuffer[1, 0], Is.EqualTo((byte)'E'));
            Assert.That(t.consoleBuffer[4, 0], Is.EqualTo((byte)'O'));
            Assert.That(t.consoleY, Is.EqualTo(1), "LF should advance Y to next row");
            Assert.That(t.consoleX, Is.EqualTo(0), "CR should home X");
        }

        [Test]
        public void Backspace_ErasesPreviousCell()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("AB\b");

            Assert.That(t.consoleX, Is.EqualTo(1));
            Assert.That(t.consoleBuffer[1, 0], Is.EqualTo((byte)0));
        }

        [Test]
        public void EraseScreen_2J_ClearsAllCells()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("XYZ");
            t.StringReceived("\x1b[2J");

            Assert.That(t.consoleBuffer[0, 0], Is.EqualTo((byte)0));
            Assert.That(t.consoleBuffer[1, 0], Is.EqualTo((byte)0));
            Assert.That(t.consoleBuffer[2, 0], Is.EqualTo((byte)0));
        }

        // ECMA-48 (5th edition) 5.6 and 8.3.89: an operating system command is a control string,
        // ESC ] then its text, ended by ST (ESC \). Nothing in it is shown.
        [Test]
        public void OperatingSystemCommand_EndedBySt_ShowsNothing()
        {
            TerminalAnsi t = NewTerminal();

            t.StringReceived("A\x1b]104\x1b\\B");

            Assert.That(t.consoleBuffer[0, 0], Is.EqualTo((byte)'A'));
            Assert.That(t.consoleBuffer[1, 0], Is.EqualTo((byte)'B'), "the string's text must not land on the screen");
            Assert.That(t.consoleX, Is.EqualTo(2));
        }

        // The exact bytes Debian 13's systemd sends to ttyS0 before its login banner (captured
        // from riscv64-debian on 2026-10-29): a soft reset, an operating system command ended by
        // BEL (the form terminals that understand these commands also accept), and cursor moves.
        // The screen used to show "104" from it, twice.
        [Test]
        public void SystemdTerminalReset_LeavesNoText()
        {
            TerminalAnsi t = NewTerminal();

            t.StringReceived("\x1b[!p\x1b]104\x07\x1b[?7h\x1b[6n\x1b[32766;32766H\x1b[6n\x1b[!p\x1b]104\x07\x1b[?7h\x1b[6n\x1b[32766;32766H\x1b[6n\r\r\n");
            for (int y = 0; y < t.consoleHeight; y++)
            {
                for (int x = 0; x < t.consoleWidth; x++)
                {
                    byte b = t.consoleBuffer[x, y];
                    Assert.That(b == 0 || b == (byte)' ', Is.True, "stray character '" + (char)b + "' at " + x + "," + y);
                }
            }
        }

        // ECMA-48 8.3.27 (DCS), 8.3.2 (APC), 8.3.94 (PM) and 8.3.128 (SOS) are control strings too.
        [Test]
        public void OtherControlStrings_ShowNothing()
        {
            TerminalAnsi t = NewTerminal();

            t.StringReceived("\x1bPdcs\x1b\\\x1b_apc\x1b\\\x1b^pm\x1b\\\x1bXsos\x1b\\Z");

            Assert.That(t.consoleBuffer[0, 0], Is.EqualTo((byte)'Z'));
            Assert.That(t.consoleX, Is.EqualTo(1));
        }

        // CAN and SUB end a control string early (DEC terminals and ECMA-48's use of them as
        // cancel characters); the text after them is shown again.
        [Test]
        public void CancelInsideAControlString_EndsIt()
        {
            TerminalAnsi t = NewTerminal();

            t.StringReceived("\x1b]0;title\x18OK");

            Assert.That(t.consoleBuffer[0, 0], Is.EqualTo((byte)'O'));
            Assert.That(t.consoleBuffer[1, 0], Is.EqualTo((byte)'K'));
        }

        private static TerminalAnsi NewTerminal()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);
            return t;
        }
    }
}
