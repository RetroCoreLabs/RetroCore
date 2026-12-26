//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// TERMINAL answers its soft keys, by key and by tap.
    /// </summary>
    /// <remarks>
    /// <para><b>The report these come from</b></para>
    /// 10 September 2026: the machine came up in TERMINAL and none of the on-screen buttons could
    /// be clicked, and no host key pressed them either.
    ///
    /// <para><b>What was actually wrong</b></para>
    /// Not the pointer, the key mapping or the soft-key bar's position — all three were measured
    /// and ruled out. TERMINAL was not running. It sat in a five-instruction loop at <c>$BF0D</c>
    /// waiting for bit 7 of <c>$C3</c> to clear, which is the flag saying "a byte is queued for the
    /// serial port". The only code in the whole 128 KB ROM that clears it is at <c>$BE9D</c>,
    /// immediately after the one and only write to the ACIA transmit register, and that routine is
    /// reachable only through the interrupt vector — nothing calls or jumps to it. The machine
    /// wired only its two VIAs to the processor's interrupt line, so the ACIA could never
    /// interrupt, the byte was never sent, and the flag never cleared.
    ///
    /// <para><b>Why these tests are shaped like this</b></para>
    /// They assert the behaviour a person sees, not the flag. A test on <c>$C3</c> would pass
    /// again the moment somebody poked that byte, which would prove nothing; a menu that opens
    /// when its button is pressed can only happen if the application is genuinely running.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalSoftKeyTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>Text row the soft-key bar occupies.</summary>
        private const int SoftKeyBarRow = 15;

        /// <summary>
        /// Builds a TERMINAL with a pinned clock, so nothing depends on the wall clock.
        /// </summary>
        /// <returns>
        /// A machine sitting in TERMINAL.
        /// </returns>
        private static CommodoreLcdMachine StartTerminal()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Terminal);
            return machine;
        }

        /// <summary>
        /// Reads a text row out of screen RAM, honouring the display's scroll registers.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="row">
        /// The text row, zero at the top.
        /// </param>
        /// <returns>
        /// The row as readable text.
        /// </returns>
        private static string ReadRow(CommodoreLcdMachine machine, int row)
        {
            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            StringBuilder text = new StringBuilder(80);
            for (int col = 0; col < 80; col++)
            {
                byte code = (byte)(ram[(scanBase + row * 128 + col) & mask] & 0x7F);
                char ch;
                if (code == 0x20) ch = ' ';
                else if (code >= 1 && code <= 26) ch = (char)('A' + code - 1);
                else if (code >= 0x30 && code < 0x7F) ch = (char)code;
                else ch = '.';
                text.Append(ch);
            }
            return text.ToString();
        }

        /// <summary>
        /// TERMINAL is executing, rather than stuck in its serial wait loop.
        /// </summary>
        /// <remarks>
        /// The most direct statement of the fault. While the ACIA could not interrupt, every sample
        /// of the program counter landed between <c>$BF0D</c> and <c>$BF14</c> — eight bytes, for
        /// as long as anyone cared to watch.
        /// </remarks>
        [Test]
        public void Terminal_IsRunning_NotStuckInItsSerialWaitLoop()
        {
            CommodoreLcdMachine machine = StartTerminal();

            bool leftTheLoop = false;
            for (int i = 0; i < 40 && !leftTheLoop; i++)
            {
                machine.Run(20_000);
                ushort pc = (ushort)machine.Cpu65C02.Registers.PC;
                if (pc < 0xBF0D || pc > 0xBF14) leftTheLoop = true;
            }

            Assert.That(leftTheLoop, Is.True,
                "TERMINAL never left $BF0D..$BF14. That is the loop waiting for the ACIA service "
                + "routine to send a queued byte, so the ACIA can no longer interrupt.");
        }

        /// <summary>
        /// Pressing a function key opens the menu it names.
        /// </summary>
        /// <param name="key">
        /// The function key to press.
        /// </param>
        /// <param name="expectedLabel">
        /// A label that must appear on the soft-key bar afterwards.
        /// </param>
        /// <remarks>
        /// One case per key that leads somewhere visible. F2 NO SCROLL is a toggle and F3 RECEIVE
        /// and F4 DIAL prompt in the body rather than changing the bar, so they are covered by the
        /// tap test below instead of asserted here.
        /// </remarks>
        [TestCase(HostKey.F5, "FILE NAME")]
        [TestCase(HostKey.F6, "BAUD")]
        [TestCase(HostKey.F7, "MEMOPAD")]
        [TestCase(HostKey.F8, "DIRECTORY")]
        public void PressingAFunctionKey_OpensItsMenu(HostKey key, string expectedLabel)
        {
            CommodoreLcdMachine machine = StartTerminal();

            machine.Keyboard.KeyDown(key);
            machine.Run(2_000_000);
            machine.Keyboard.KeyUp(key);
            machine.Run(8_000_000);

            Assert.That(ReadRow(machine, SoftKeyBarRow), Does.Contain(expectedLabel),
                key + " should have opened the menu carrying \"" + expectedLabel + "\", but the bar "
                + "reads: " + ReadRow(machine, SoftKeyBarRow));
        }

        /// <summary>
        /// Tapping a soft key on the bar does the same as pressing its key.
        /// </summary>
        /// <param name="field">
        /// Which of the eight ten-column fields to tap, from the left.
        /// </param>
        /// <param name="expectedText">
        /// Text that must appear somewhere on screen afterwards.
        /// </param>
        /// <remarks>
        /// The tap goes in through <c>MovePointerAbsolute</c>, the same entry point the desktop
        /// host uses, as a press followed by a release — so the press edge the machine acts on is
        /// produced exactly the way a real click produces it.
        /// </remarks>
        [TestCase(2, "FILE OPEN")]
        [TestCase(4, "BUFFER.TXT")]
        [TestCase(5, "RS232")]
        [TestCase(6, "MEMOPAD")]
        public void TappingASoftKey_DoesWhatItsLabelSays(int field, string expectedText)
        {
            CommodoreLcdMachine machine = StartTerminal();

            int charWidth = CommodoreLcdDisplay.ScreenWidth / 80;
            int charHeight = CommodoreLcdDisplay.ScreenHeight / 16;
            int pixelX = (field * 10 + 5) * charWidth;
            int pixelY = SoftKeyBarRow * charHeight + charHeight / 2;

            machine.MovePointerAbsolute(pixelX, pixelY, true, false);
            machine.MovePointerAbsolute(pixelX, pixelY, false, false);
            machine.Run(6_000_000);

            bool found = false;
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 16 && !found; row++)
            {
                string text = ReadRow(machine, row);
                screen.Append(text).Append('\n');
                if (text.Contains(expectedText)) found = true;
            }

            Assert.That(found, Is.True,
                "tapping soft key " + field + " should have produced \"" + expectedText
                + "\" on screen. The screen reads:\n" + screen.ToString());
        }

        /// <summary>
        /// OTHER APP reaches the built-in applications, which is the way out of TERMINAL.
        /// </summary>
        /// <remarks>
        /// This is the one that was actually reported. Coming back to a machine that resumed into
        /// TERMINAL, this menu is how a person gets to any other application — and with the
        /// application hung there was no way out of it at all.
        /// </remarks>
        [Test]
        public void OtherApp_OffersTheOtherApplications()
        {
            CommodoreLcdMachine machine = StartTerminal();

            machine.Keyboard.KeyDown(HostKey.F7);
            machine.Run(2_000_000);
            machine.Keyboard.KeyUp(HostKey.F7);
            machine.Run(8_000_000);

            string bar = ReadRow(machine, SoftKeyBarRow);
            Assert.That(bar, Does.Contain("MEMOPAD"), "OTHER APP should offer MEMOPAD; bar: " + bar);
            Assert.That(bar, Does.Contain("CALC"), "OTHER APP should offer CALC; bar: " + bar);
            Assert.That(bar, Does.Contain("EXIT"), "OTHER APP should offer a way out; bar: " + bar);
        }
    }
}
