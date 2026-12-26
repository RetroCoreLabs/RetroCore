//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Host-side LCD hit-testing: clicking the app name rendered on the built-in menu launches that
    /// application. The prototype has no real touchscreen, so this exercises the front-end launcher
    /// that maps an LCD pixel to the on-screen menu text and fresh-launches the resolved app.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdHitTestTests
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

        [Test]
        public void ClickingBasicOnTheMenu_LaunchesBasic()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the clock. The picker draws a LIVE clock, and its digit changes jitter the
            // keyboard-scan phase - the same flake the typing tests already pin against. It
            // matters more now that the RTC and the keyboard run at their true rates instead
            // of a quarter of them: this test failed once in a full run on 10 September 2026
            // and passed on its own three times, which is exactly what a clock race looks like.
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Menu);

            // The app picker renders "BASIC" as one of its choices — find that cell.
            Assert.That(TryFindWord(machine, "BASIC", out int row, out int col), Is.True,
                "The built-in menu did not render the BASIC app name.");

            // Click the centre of that cell — the host delivers an LCD pixel.
            int charW = CommodoreLcdDisplay.ScreenWidth / 80;
            int charH = CommodoreLcdDisplay.ScreenHeight / 16;
            bool launched = machine.TryLaunchAppAtPixel(col * charW + charW / 2, row * charH + charH / 2);

            // A click QUEUES the launch now instead of running it inside the click. Drive the
            // machine the way the host does until the queue drains.
            CommodoreLcdPump.SettleAfterClick(machine);

            Assert.That(launched, Is.True, "Clicking the BASIC cell did not launch an app.");
            Assert.That(ScreenContains(machine, "COMMODORE LCD BASIC"), Is.True,
                "BASIC banner did not appear after clicking its menu cell.");
            Assert.That(ScreenContains(machine, "READY"), Is.True, "BASIC did not reach READY.");
        }

        [Test]
        public void ClickingEmptySpace_LaunchesNothing()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the clock. The picker draws a LIVE clock, and its digit changes jitter the
            // keyboard-scan phase - the same flake the typing tests already pin against. It
            // matters more now that the RTC and the keyboard run at their true rates instead
            // of a quarter of them: this test failed once in a full run on 10 September 2026
            // and passed on its own three times, which is exactly what a clock race looks like.
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Menu);

            // Far bottom-left of the panel is blank on the menu — no app name there.
            bool launched = machine.TryLaunchAppAtPixel(0, CommodoreLcdDisplay.ScreenHeight - 1);

            Assert.That(launched, Is.False, "A click on empty screen space should not launch an app.");
        }

        [Test]
        public void ResolveAppAtTextCell_MapsKnownNames()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the clock. The picker draws a LIVE clock, and its digit changes jitter the
            // keyboard-scan phase - the same flake the typing tests already pin against. It
            // matters more now that the RTC and the keyboard run at their true rates instead
            // of a quarter of them: this test failed once in a full run on 10 September 2026
            // and passed on its own three times, which is exactly what a clock race looks like.
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Menu);

            Assert.That(TryFindWord(machine, "BASIC", out int br, out int bc), Is.True);
            Assert.That(machine.ResolveAppAtTextCell(br, bc), Is.EqualTo(CommodoreLcdApp.Basic));

            Assert.That(TryFindWord(machine, "TERMINAL", out int tr, out int tc), Is.True);
            Assert.That(machine.ResolveAppAtTextCell(tr, tc), Is.EqualTo(CommodoreLcdApp.Terminal));

            Assert.That(TryFindWord(machine, "MEMOPAD", out int mr, out int mc), Is.True);
            Assert.That(machine.ResolveAppAtTextCell(mr, mc), Is.EqualTo(CommodoreLcdApp.MemoPad));

            Assert.That(TryFindWord(machine, "CALCSHEET", out int sr, out int sc), Is.True);
            Assert.That(machine.ResolveAppAtTextCell(sr, sc), Is.EqualTo(CommodoreLcdApp.CalcSheet));
        }

        [Test]
        public void ClickingTheBottomSoftKeyBar_PressesTheFunctionKey()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the RTC so the boot/scan timing is deterministic (live DateTime.Now jitters it).
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);   // BASIC shows the F1-F8 soft-key bar; F3 = DIRECTORY

            // F3 is the third 10-column field (cols 20-29) on the bottom soft-key row (row 15).
            // 80x16 text over the 480x128 panel → 6x8 px per cell.
            int charW = CommodoreLcdDisplay.ScreenWidth / 80;
            int charH = CommodoreLcdDisplay.ScreenHeight / 16;
            bool handled = Tap(machine, 22 * charW, 15 * charH);
            machine.Run(6_000_000);

            Assert.That(handled, Is.True, "A click on the soft-key bar row must be handled.");
            Assert.That(ScreenContains(machine, "VIRTUAL 1541"), Is.True,
                "Clicking the DIRECTORY (F3) soft-key must list the V1541, exactly like pressing F3.");
        }

        [Test]
        public void ClickingAPopupMenuOption_MovesTheHighlight()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the RTC so the boot/scan timing is deterministic (live DateTime.Now jitters it).
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Menu);

            int charW = CommodoreLcdDisplay.ScreenWidth / 80;
            int charH = CommodoreLcdDisplay.ScreenHeight / 16;
            // Open the SYSTEM pop-up: F7 = the 7th 10-column soft-key field (cols 60-69) on row 15.
            Tap(machine, 65 * charW, 15 * charH);
            machine.Run(6_000_000);

            // The pop-up lists the AUTO-OFF options with one highlighted (DISABLE, at the top).
            int before = HighlightedOptionRow(machine);
            Assert.That(before, Is.GreaterThan(0), "The SYSTEM pop-up did not open with a highlighted option.");

            // Click an option three rows down (col 3 is inside the pop-up box).
            int target = before + 3;
            Tap(machine, 3 * charW, target * charH);
            machine.Run(6_000_000);

            int after = HighlightedOptionRow(machine);
            Assert.That(after, Is.EqualTo(target),
                $"Clicking a pop-up option must move the highlight onto it (before={before}, after={after}).");
        }

        // The reverse-video option row inside the SYSTEM pop-up box (content cells in cols 1-7, rows 4-14).
        private static int HighlightedOptionRow(CommodoreLcdMachine machine)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 4; r <= 14; r++)
            {
                for (int c = 1; c <= 7; c++)
                {
                    byte raw = ram[(scanBase + r * 128 + c) & (ram.Length - 1)];
                    if ((raw & 0x80) != 0 && (raw & 0x7F) > 0x20) return r;
                }
            }
            return -1;
        }

        // ── helpers ────────────────────────────────────────────────────────

        /// <summary>
        /// Taps a guest pixel through the standard absolute-pointer contract: press then release.
        /// </summary>
        /// <param name="machine">
        /// Machine to tap.
        /// </param>
        /// <param name="pixelX">
        /// Horizontal guest pixel.
        /// </param>
        /// <param name="pixelY">
        /// Vertical guest pixel.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the machine accepted the position.
        /// </returns>
        /// <remarks>
        /// The release is not optional. The LCD acts on the press EDGE, so leaving the button
        /// latched down would mean the NEXT tap produced no edge and silently did nothing.
        /// </remarks>
        private static bool Tap(CommodoreLcdMachine machine, int pixelX, int pixelY)
        {
            IAbsolutePointerMachine pointer = machine;
            bool accepted = pointer.MovePointerAbsolute(pixelX, pixelY, true, false);
            pointer.MovePointerAbsolute(pixelX, pixelY, false, false);
            CommodoreLcdPump.SettleAfterClick(machine);
            return accepted;
        }


        // Find the first visible text cell that starts the given uppercase word; returns its row/col.
        private static bool TryFindWord(CommodoreLcdMachine machine, string word, out int row, out int col)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < 16; r++)
            {
                for (int c = 0; c <= 80 - word.Length; c++)
                {
                    bool match = true;
                    for (int k = 0; k < word.Length; k++)
                    {
                        byte code = (byte)(ram[(scanBase + r * 128 + c + k) & (ram.Length - 1)] & 0x7F);
                        char ch = code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1) : ' ';
                        if (ch != word[k]) { match = false; break; }
                    }
                    if (match) { row = r; col = c; return true; }
                }
            }
            row = -1;
            col = -1;
            return false;
        }

        // True when the decoded visible screen contains the given uppercase text on any row.
        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < 16; r++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' ' : (code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1) : (code >= 0x30 && code <= 0x3F ? (char)code : (code >= 32 && code < 127 ? (char)code : ' ')));
                    line.Append(ch);
                }
                if (line.ToString().Contains(text)) return true;
            }
            return false;
        }
    }
}
