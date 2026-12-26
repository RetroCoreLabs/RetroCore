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
    /// <summary>SGR colour-code coverage tests.</summary>
    [TestFixture]
    public class TerminalAnsiSgrTests
    {
        [Test]
        public void Sgr_31_SetsRedForeground()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("\x1b[31m");

            // ANSI red = 0xFFAA0000
            Assert.That(t.foregroundColor, Is.EqualTo(unchecked((int)0xFFAA0000)));
        }

        [Test]
        public void Sgr_44_SetsBlueBackground()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("\x1b[44m");

            Assert.That(t.backgroundColor, Is.EqualTo(unchecked((int)0xFF0000AA)));
        }

        [Test]
        public void Sgr_0_ResetsToHostDefault()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.OrangeOnBlack);

            int defaultFg = t.foregroundColor;

            t.StringReceived("\x1b[31m");
            Assert.That(t.foregroundColor, Is.Not.EqualTo(defaultFg));

            t.StringReceived("\x1b[0m");
            Assert.That(t.foregroundColor, Is.EqualTo(defaultFg));
        }

        [Test]
        public void Sgr_92_SetsBrightGreenForeground()
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = 80;
            t.consoleHeight = 25;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);

            t.StringReceived("\x1b[92m");

            Assert.That(t.foregroundColor, Is.EqualTo(unchecked((int)0xFF55FF55)));
        }
    }
}
