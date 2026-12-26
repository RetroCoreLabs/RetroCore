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
    /// <summary>
    /// Tests for the terminal scrollback ring — the row-ring that replaced the
    /// old destructive ScrollBufferUp() memmove. These lock in that scrolled-off
    /// lines survive, that the ANSI layer keeps writing to the LIVE screen while
    /// the user is scrolled back, and that the ring wraps correctly.
    /// </summary>
    [TestFixture]
    public class TerminalScrollbackTests
    {
        private const int Rows = 25;
        private const int Cols = 80;

        /// <summary>Build a terminal with an explicit scrollback depth.</summary>
        /// <param name="scrollback">Lines of scrollback to retain.</param>
        /// <returns>An initialised terminal.</returns>
        private static TerminalAnsi NewTerminal(int scrollback)
        {
            TerminalAnsi t = new TerminalAnsi();
            t.consoleWidth = Cols;
            t.consoleHeight = Rows;
            t.ScrollbackLines = scrollback;
            t.InitiateTerminal(FontStyle.VT100, ColorStyle.GreenOnBlack);
            return t;
        }

        /// <summary>Emit numbered lines "L0".."L{count-1}", each followed by CR LF.</summary>
        /// <param name="t">Target terminal.</param>
        /// <param name="count">How many lines to emit.</param>
        private static void EmitLines(TerminalAnsi t, int count)
        {
            for (int i = 0; i < count; i++)
            {
                t.StringReceived("L" + i + "\r\n");
            }
        }

        [Test]
        public void DefaultScrollbackIs500Lines()
        {
            TerminalAnsi t = new TerminalAnsi();
            Assert.That(t.ScrollbackLines, Is.EqualTo(TerminalBase.DefaultScrollbackLines));
            Assert.That(TerminalBase.DefaultScrollbackLines, Is.EqualTo(500),
                "The user-facing requirement is at least 500 lines of scrollback.");
        }

        [Test]
        public void NoScrollYet_NothingToScrollBackThrough()
        {
            TerminalAnsi t = NewTerminal(500);

            // Only 5 lines on a 25-row screen — nothing has left the top yet.
            EmitLines(t, 5);

            Assert.That(t.ScrollbackAvailable, Is.EqualTo(0));
            Assert.That(t.IsScrolledToLive, Is.True);

            // Scrolling up must be a no-op, not a jump into never-written rows.
            t.ScrollViewUp(10);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(0));
            Assert.That(t.GetViewLine(0), Is.EqualTo("L0"));
        }

        [Test]
        public void LiveViewShowsMostRecentScreen()
        {
            TerminalAnsi t = NewTerminal(500);

            // 100 lines on a 25-row screen. Each line ends in CR/LF, so after
            // "L99\r\n" the cursor sits on a fresh BLANK 101st line — that blank
            // line occupies row 24, and the 24 rows above it hold L76..L99.
            EmitLines(t, 100);

            Assert.That(t.GetViewLine(0), Is.EqualTo("L76"));
            Assert.That(t.GetViewLine(23), Is.EqualTo("L99"));
            Assert.That(t.GetViewLine(24), Is.EqualTo(string.Empty), "Cursor's own blank line");
        }

        [Test]
        public void ScrolledOffLinesSurvive_AndAreVisibleWhenScrolledBack()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            // 101 lines occupied (L0..L99 + the cursor's blank line), 25 on
            // screen → 76 have scrolled off.
            Assert.That(t.ScrollbackAvailable, Is.EqualTo(76));

            // Go back 10 lines: the top row should now be L66, bottom L90.
            t.ScrollViewUp(10);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(10));
            Assert.That(t.IsScrolledToLive, Is.False);
            Assert.That(t.GetViewLine(0), Is.EqualTo("L66"));
            Assert.That(t.GetViewLine(24), Is.EqualTo("L90"));

            // All the way back — L0 must still be there. This is the whole point:
            // the old implementation destroyed it on the very first scroll.
            t.ScrollViewUp(1000);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(76), "Clamped to retained history");
            Assert.That(t.GetViewLine(0), Is.EqualTo("L0"));
        }

        [Test]
        public void ScrollViewDown_ReturnsTowardsLive_AndClampsAtZero()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            t.ScrollViewUp(40);
            t.ScrollViewDown(15);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(25));

            t.ScrollViewDown(1000);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(0));
            Assert.That(t.IsScrolledToLive, Is.True);
            Assert.That(t.GetViewLine(23), Is.EqualTo("L99"));
        }

        [Test]
        public void PageUpPageDown_MoveByScreenHeightMinusOneLineOverlap()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 200);

            t.ScrollViewPageUp();
            Assert.That(t.ScrollbackOffset, Is.EqualTo(Rows - 1),
                "One line of overlap makes paging readable");

            t.ScrollViewPageUp();
            Assert.That(t.ScrollbackOffset, Is.EqualTo((Rows - 1) * 2));

            t.ScrollViewPageDown();
            Assert.That(t.ScrollbackOffset, Is.EqualTo(Rows - 1));
        }

        [Test]
        public void ScrollViewToLive_PinsBackToBottom()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            t.ScrollViewUp(50);
            t.ScrollViewToLive();

            Assert.That(t.ScrollbackOffset, Is.EqualTo(0));
            Assert.That(t.GetViewLine(23), Is.EqualTo("L99"));
        }

        [Test]
        public void NewOutputSnapsViewBackToLive()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            t.ScrollViewUp(40);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(40));

            // The guest prints something — the user must not be left staring at
            // history while the machine writes to a screen they cannot see.
            t.StringReceived("NEW\r\n");

            Assert.That(t.ScrollbackOffset, Is.EqualTo(0));
            Assert.That(t.IsScrolledToLive, Is.True);
        }

        [Test]
        public void GuestWritesGoToLiveScreen_EvenWhileScrolledBack()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            t.ScrollViewUp(40);

            // Output snaps to live, and the text must have landed on the live
            // screen — NOT into the history rows the user was looking at.
            t.StringReceived("NEW\r\n");

            // "NEW" lands on the cursor's line (row 24), then its own LF scrolls
            // it up to row 23 and leaves a fresh blank row 24 under it.
            Assert.That(t.GetViewLine(23), Is.EqualTo("NEW"));
            Assert.That(t.GetViewLine(22), Is.EqualTo("L99"));

            // And L0 is still intact behind us.
            t.ScrollViewUp(1000);
            Assert.That(t.GetViewLine(0), Is.EqualTo("L0"));
        }

        [Test]
        public void ScrollbackIsCappedAndOldestLinesAreRecycled()
        {
            // Small ring so the wrap happens quickly and deterministically.
            const int Scrollback = 30;
            TerminalAnsi t = NewTerminal(Scrollback);

            // 25 on screen + 30 retained = 55 lines addressable. Emit 200 so the
            // ring wraps several times.
            EmitLines(t, 200);

            Assert.That(t.ScrollbackAvailable, Is.EqualTo(Scrollback),
                "History count must cap at the ring size, never grow past it");

            t.ScrollViewUp(1000);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(Scrollback));

            // Oldest retained line: 201 lines occupied (L0..L199 + the cursor's
            // blank line), so the live top row is L176; 30 further back is L146.
            Assert.That(t.GetViewLine(0), Is.EqualTo("L146"));
        }

        [Test]
        public void RingWrap_DoesNotLeakStaleTextIntoNewlyExposedBottomRow()
        {
            // Regression guard for the ring rotation: the physical row that
            // rotates in at the bottom of the live window still holds the OLDEST
            // scrollback line. If ScrollBufferUp forgets to wipe it, that old
            // text reappears at the bottom of the screen.
            const int Scrollback = 10;
            TerminalAnsi t = NewTerminal(Scrollback);

            EmitLines(t, 100);

            // Bottom row is where the cursor sits after the final CR/LF — blank.
            Assert.That(t.GetViewLine(24), Is.EqualTo(string.Empty),
                "Newly exposed bottom row must be blank, not recycled history");

            // And the row above it is genuinely the last thing printed.
            Assert.That(t.GetViewLine(23), Is.EqualTo("L99"));
        }

        [Test]
        public void ZeroScrollback_StillWorks_AndRetainsNothing()
        {
            TerminalAnsi t = NewTerminal(0);

            EmitLines(t, 100);

            Assert.That(t.ScrollbackAvailable, Is.EqualTo(0));
            t.ScrollViewUp(10);
            Assert.That(t.ScrollbackOffset, Is.EqualTo(0));

            // The live screen must still be correct with a degenerate ring.
            Assert.That(t.GetViewLine(0), Is.EqualTo("L76"));
            Assert.That(t.GetViewLine(23), Is.EqualTo("L99"));
        }

        [Test]
        public void EraseScreen_ClearsOnlyLiveScreen_ScrollbackSurvives()
        {
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            // ED2 — clear entire (live) screen. Scrollback is history; a guest
            // clearing its screen must not erase what already scrolled past.
            t.StringReceived("\x1b[2J");

            Assert.That(t.GetViewLine(0), Is.EqualTo(string.Empty));
            Assert.That(t.GetViewLine(24), Is.EqualTo(string.Empty));

            t.ScrollViewUp(1000);
            Assert.That(t.GetViewLine(0), Is.EqualTo("L0"));
        }

        [Test]
        public void CursorAddressingAfterScrolling_WritesToCorrectLiveRow()
        {
            // The ANSI layer works in LOGICAL rows; after many ring rotations a
            // logical row maps to a very different physical row. This catches a
            // missing PhysRow() mapping in the cursor-addressing path.
            TerminalAnsi t = NewTerminal(500);
            EmitLines(t, 100);

            t.StringReceived("\x1b[1;1H");  // home
            t.StringReceived("TOP");
            t.StringReceived("\x1b[13;1H"); // logical row 12
            t.StringReceived("MID");

            Assert.That(t.GetViewLine(0), Is.EqualTo("TOP"));
            Assert.That(t.GetViewLine(12), Is.EqualTo("MID"));
        }
    }
}
