//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The Commodore LCD is driven through the standard absolute-pointer contract.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// The LCD's touch-style launcher used to have a pointing path of its very own, separate from
    /// the one the Macintosh machines use, so the host carried two ways of turning a click into a
    /// guest pixel. These tests prove the LCD does everything it used to through the shared
    /// <see cref="IAbsolutePointerMachine"/> contract instead, which is what makes retiring the
    /// second path safe rather than hopeful.
    ///
    /// <para>The three behaviours checked are the three the LCD's hit test actually implements:
    /// launching an app by tapping its name, pressing a soft key on the bottom bar, and moving the
    /// highlight inside a pop-up list.</para>
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdAbsolutePointerTests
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

        /// <summary>
        /// Text columns across the panel.
        /// </summary>
        private const int TextColumns = 80;

        /// <summary>
        /// Text rows down the panel.
        /// </summary>
        private const int TextRows = 16;

        /// <summary>
        /// Instructions to settle the machine after an interaction.
        /// </summary>
        private const int SettleInstructions = 6_000_000;

        /// <summary>
        /// Builds an LCD with its clock pinned, so boot and scan timing is repeatable.
        /// </summary>
        /// <returns>
        /// A machine ready to boot.
        /// </returns>
        private static CommodoreLcdMachine NewMachine()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            return machine;
        }

        /// <summary>
        /// Width of one text cell in panel pixels.
        /// </summary>
        private static int CharWidth => CommodoreLcdDisplay.ScreenWidth / TextColumns;

        /// <summary>
        /// Height of one text cell in panel pixels.
        /// </summary>
        private static int CharHeight => CommodoreLcdDisplay.ScreenHeight / TextRows;

        /// <summary>
        /// Clicks a text cell through the absolute-pointer contract: press then release.
        /// </summary>
        /// <param name="machine">
        /// Machine to click.
        /// </param>
        /// <param name="column">
        /// Text column to click.
        /// </param>
        /// <param name="row">
        /// Text row to click.
        /// </param>
        /// <remarks>
        /// The release matters. The LCD acts on the press EDGE, so a test that only ever pressed
        /// would leave the button latched down and the NEXT click would produce no edge at all —
        /// the second interaction would silently do nothing.
        /// </remarks>
        private static void ClickCell(CommodoreLcdMachine machine, int column, int row)
        {
            IAbsolutePointerMachine pointer = machine;
            int x = column * CharWidth;
            int y = row * CharHeight;
            pointer.MovePointerAbsolute(x, y, true, false);
            pointer.MovePointerAbsolute(x, y, false, false);
            CommodoreLcdPump.SettleAfterClick(machine);
        }

        /// <summary>
        /// The machine declares the contract, with the defaults the LCD needs.
        /// </summary>
        [Test]
        public void TheLcdOffersAbsolutePointing_OnByDefault_WithTheHostCursorShown()
        {
            IAbsolutePointerMachine pointer = NewMachine();

            Assert.That(pointer.AbsolutePointerSupported, Is.True);

            Assert.That(pointer.AbsolutePointerEnabled, Is.True,
                "the LCD has no mouse hardware, so pointing at the screen IS its pointing device "
                + "and there is no relative path for this to compete with.");

            Assert.That(pointer.ShowHostCursor, Is.True,
                "the LCD draws no pointer of its own — hiding the host cursor would leave the "
                + "user pointing at nothing.");

            Assert.That(pointer.PointerScreenWidth, Is.EqualTo(CommodoreLcdDisplay.ScreenWidth));
            Assert.That(pointer.PointerScreenHeight, Is.EqualTo(CommodoreLcdDisplay.ScreenHeight));
        }


        /// <summary>
        /// The machine declares the BASE pointer contract, not only the absolute one.
        /// </summary>
        /// <remarks>
        /// <para><b>The regression this pins</b></para>
        /// Reported 2026-09-09: clicking the Commodore LCD did nothing at all. Its only pointer
        /// contract had been a bespoke click interface; when that was retired in favour of the
        /// shared absolute path, nothing declared <see cref="IPointerInputMachine"/> — and the
        /// host's own checks then read the machine as taking no pointer input. The running
        /// program said so in as many words: "does not accept pointer input".
        ///
        /// <para>The two interfaces are complementary, not alternatives. A machine that offers
        /// absolute positions still needs the base contract, because that is what the host routes
        /// pointer input through.</para>
        /// </remarks>
        [Test]
        public void TheLcdDeclaresTheBasePointerContract()
        {
            CommodoreLcdMachine machine = NewMachine();

            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>(),
                "the host routes pointer input through IPointerInputMachine. Without it the "
                + "machine is invisible to every pointer path, however good its absolute one is.");
            Assert.That(machine, Is.InstanceOf<IAbsolutePointerMachine>(),
                "and it still places its pointer absolutely.");
        }

        /// <summary>
        /// A click through the base contract taps where the pointer last was.
        /// </summary>
        /// <remarks>
        /// The base contract carries no position, only a delta this machine cannot use. What it
        /// does carry is the button, so a press acts on the last place the host reported — which
        /// is how a click still works on a machine with no pointing hardware.
        /// </remarks>
        [Test]
        public void AClickThroughTheBaseContract_TapsWhereThePointerLastWas()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Menu);
            machine.Run(SettleInstructions);

            Assert.That(TryFindWord(machine, "BASIC", out int row, out int col), Is.True);

            IAbsolutePointerMachine pointer = machine;
            IPointerInputMachine relative = machine;

            // The host reports where the pointer is with no button held...
            pointer.MovePointerAbsolute(col * CharWidth, row * CharHeight, false, false);
            CommodoreLcdPump.SettleAfterClick(machine);
            // ...then the button goes down, carrying no position of its own.
            relative.MovePointer(0, 0, true, false);
            relative.MovePointer(0, 0, false, false);
            CommodoreLcdPump.SettleAfterClick(machine);
            machine.Run(SettleInstructions);

            Assert.That(ScreenContains(machine, "GRAPHIC"), Is.True,
                "a press with no position must act on the last position the host gave, or a "
                + "click does nothing at all — which is exactly what was reported.");
        }

        /// <summary>
        /// Tapping an app name on the picker launches that app.
        /// </summary>
        [Test]
        public void TappingAnAppName_LaunchesIt()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Menu);
            machine.Run(SettleInstructions);

            Assert.That(TryFindWord(machine, "BASIC", out int row, out int col), Is.True,
                "the app picker must be showing BASIC before it can be tapped.");

            ClickCell(machine, col, row);
            machine.Run(SettleInstructions);

            // BASIC is identified by ITS soft-key bar (GRAPHIC / DLOAD / DIRECTORY / ...), which
            // the picker does not show. Asserting on the app's own screen rather than on a flag
            // means the test fails if the tap reaches the KERNAL but the app does not come up.
            Assert.That(ScreenContains(machine, "GRAPHIC"), Is.True,
                "tapping the BASIC name must launch BASIC, whose soft-key bar starts with GRAPHIC.");
        }

        /// <summary>
        /// Tapping the bottom soft-key bar presses that function key.
        /// </summary>
        [Test]
        public void TappingTheSoftKeyBar_PressesTheFunctionKey()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Basic);   // BASIC shows F1-F8; F3 = DIRECTORY

            // F3 is the third 10-column field (columns 20-29) on the bottom row.
            ClickCell(machine, 22, 15);
            machine.Run(SettleInstructions);

            Assert.That(ScreenContains(machine, "VIRTUAL 1541"), Is.True,
                "tapping the DIRECTORY (F3) soft key must list the V1541, exactly as pressing F3 does.");
        }

        /// <summary>
        /// Tapping an option inside a pop-up list moves the highlight onto it.
        /// </summary>
        [Test]
        public void TappingAPopupOption_MovesTheHighlight()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Menu);

            // F7 = the seventh 10-column soft-key field, which opens the SYSTEM pop-up.
            ClickCell(machine, 65, 15);
            machine.Run(SettleInstructions);

            int before = HighlightedOptionRow(machine);
            Assert.That(before, Is.GreaterThan(0),
                "the SYSTEM pop-up did not open with a highlighted option.");

            int target = before + 3;
            ClickCell(machine, 3, target);
            machine.Run(SettleInstructions);

            Assert.That(HighlightedOptionRow(machine), Is.EqualTo(target),
                "tapping an option three rows down must move the highlight onto it.");
        }

        /// <summary>
        /// Holding the button down while moving does not repeat the tap.
        /// </summary>
        /// <remarks>
        /// The press edge is the whole point. A tap launches an app or presses a soft key, so
        /// acting on every motion event while the button happened to be held would relaunch an
        /// app dozens of times during a single drag across the panel.
        /// </remarks>
        [Test]
        public void DraggingWithTheButtonHeld_DoesNotRepeatTheTap()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Menu);
            machine.Run(SettleInstructions);

            Assert.That(TryFindWord(machine, "BASIC", out int basicRow, out int basicCol), Is.True);
            Assert.That(TryFindWord(machine, "TERMINAL", out int termRow, out int termCol), Is.True);

            IAbsolutePointerMachine pointer = machine;

            // Press on BASIC, then slide onto TERMINAL with the button still held, and release
            // there. This is the discriminating shape: acting on the press EDGE lands in BASIC,
            // while acting on every motion event lands in TERMINAL instead. A drag that merely
            // stayed put could not tell those two apart.
            pointer.MovePointerAbsolute(basicCol * CharWidth, basicRow * CharHeight, true, false);
            pointer.MovePointerAbsolute(termCol * CharWidth, termRow * CharHeight, true, false);
            pointer.MovePointerAbsolute(termCol * CharWidth, termRow * CharHeight, false, false);
            CommodoreLcdPump.SettleAfterClick(machine);
            machine.Run(SettleInstructions);

            Assert.That(ScreenContains(machine, "GRAPHIC"), Is.True,
                "the drag must have launched BASIC on the press and then left it alone. Landing in "
                + "TERMINAL instead means the tap repeated for every motion event, which would "
                + "cold-restart an app under the user mid-drag.");
        }

        /// <summary>
        /// With the mode switched off, a tap does nothing.
        /// </summary>
        [Test]
        public void WithTheModeOff_TapsAreIgnored()
        {
            CommodoreLcdMachine machine = NewMachine();
            machine.BootToApp(CommodoreLcdApp.Menu);
            machine.Run(SettleInstructions);

            Assert.That(TryFindWord(machine, "BASIC", out int row, out int col), Is.True);

            IAbsolutePointerMachine pointer = machine;
            pointer.AbsolutePointerEnabled = false;

            Assert.That(pointer.MovePointerAbsolute(col * CharWidth, row * CharHeight, true, false), Is.False,
                "with the mode off the position must be refused.");

            machine.Run(SettleInstructions);
            Assert.That(ScreenContains(machine, "GRAPHIC"), Is.False,
                "a refused tap must not launch BASIC — its soft-key bar must not be on screen.");
        }

        /// <summary>
        /// The two standard options come through ConfigureFromArgs.
        /// </summary>
        [Test]
        public void TheStandardOptionsAreHonoured()
        {
            CommodoreLcdMachine machine = NewMachine();
            IAbsolutePointerMachine pointer = machine;

            machine.ConfigureFromArgs(new[] { "--absolute-mouse=false", "--host-cursor=false" });
            Assert.That(pointer.AbsolutePointerEnabled, Is.False, "--absolute-mouse=false was ignored.");
            Assert.That(pointer.ShowHostCursor, Is.False, "--host-cursor=false was ignored.");

            machine.ConfigureFromArgs(new[] { "--absolute-mouse=true", "--host-cursor=true" });
            Assert.That(pointer.AbsolutePointerEnabled, Is.True, "--absolute-mouse=true was ignored.");
            Assert.That(pointer.ShowHostCursor, Is.True, "--host-cursor=true was ignored.");

            // An empty argument list must leave the machine's own defaults in place rather than
            // resetting anything to a generic value.
            machine.ConfigureFromArgs(System.Array.Empty<string>());
            Assert.That(pointer.AbsolutePointerEnabled, Is.True, "the LCD's own default is on.");
            Assert.That(pointer.ShowHostCursor, Is.True, "the LCD's own default is to show the cursor.");
        }

        // ── helpers ────────────────────────────────────────────────────────

        /// <summary>
        /// Finds the first visible text cell starting the given uppercase word.
        /// </summary>
        /// <param name="machine">
        /// Machine whose screen to scan.
        /// </param>
        /// <param name="word">
        /// Uppercase word to find.
        /// </param>
        /// <param name="row">
        /// Row the word starts on.
        /// </param>
        /// <param name="col">
        /// Column the word starts at.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the word is on screen.
        /// </returns>
        private static bool TryFindWord(CommodoreLcdMachine machine, string word, out int row, out int col)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < TextRows; r++)
            {
                for (int c = 0; c <= TextColumns - word.Length; c++)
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

        /// <summary>
        /// Reports whether any screen line contains the given text.
        /// </summary>
        /// <param name="machine">
        /// Machine whose screen to scan.
        /// </param>
        /// <param name="text">
        /// Text to look for.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a line contains it.
        /// </returns>
        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < TextRows; r++)
            {
                StringBuilder line = new StringBuilder();
                for (int c = 0; c < TextColumns; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' '
                        : (code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1)
                        : (code >= 0x30 && code <= 0x3F ? (char)code
                        : (code >= 32 && code < 127 ? (char)code : ' ')));
                    line.Append(ch);
                }
                if (line.ToString().Contains(text)) return true;
            }
            return false;
        }

        /// <summary>
        /// Finds the row of the reverse-video highlight inside a pop-up list.
        /// </summary>
        /// <param name="machine">
        /// Machine whose screen to scan.
        /// </param>
        /// <returns>
        /// The highlighted row, or -1 when there is none.
        /// </returns>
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
    }
}
