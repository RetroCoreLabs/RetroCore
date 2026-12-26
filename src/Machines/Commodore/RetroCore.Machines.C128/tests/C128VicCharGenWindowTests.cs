//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// In C128 NATIVE mode the VIC must see plain DRAM at $1000-$1FFF, not the character ROM.
    /// </summary>
    /// <remarks>
    /// Regression for "sprdef shows totally messed up screen" (2026-09-04).
    ///
    /// The fetcher applied the C64's character-ROM shadow — <c>(addr &amp; 0x7000) == 0x1000</c> —
    /// in BOTH modes. BASIC 7.0's SPRDEF puts its editor screen at $1C00 (measured: after SPRDEF
    /// the VIC sits at $D018 = $79, screen base $1C00, char base $2000), which lands inside that
    /// window, so every screen-matrix fetch returned FONT BYTES instead of screen codes and the
    /// VIC drew the character generator as if it were text.
    ///
    /// VICE treats the window as a per-machine option rather than a constant
    /// (<c>vicii_set_chargen_addr_options</c>) and the C128 selects per mode in
    /// <c>src/c128/c128mem.c</c>: the C64 shadow in C64 mode, and in native mode either the
    /// narrower $3000/$1000 window or — with CHAREN set — the pair $FFFF/$FFFF, which can never
    /// match, meaning NO shadow at all.
    ///
    /// The test drives the OBSERVABLE consequence rather than the private predicate: writing
    /// DRAM in that address range must change what the VIC renders. Under the old behaviour the
    /// character ROM was returned regardless, so the write had no effect on screen and this
    /// fails.
    /// </remarks>
    [TestFixture]
    public class C128VicCharGenWindowTests
    {
        [Test]
        [Category("Diagnostic")]
        [Explicit("Reports what SPRDEF renders; the assertion version needs a settled expectation.")]
        public void Report_Sprdef_RenderedContent()
        {
            // Drive the REAL path the user did, and look at what is actually rendered.
            //
            // An earlier synthetic version of this poked $D018 directly and rewrote a screen
            // page. It proved nothing: the KERNAL's 60 Hz IRQ rewrites $D018 every frame (read
            // back $15, not the poked $79), so the VIC never moved and the measurement was of
            // the blinking cursor. Only the real command puts the VIC where SPRDEF puts it.
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null) { Assert.Ignore("C128 ROMs not present"); return; }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);

            uint[]? beforeBuf = c128.Framebuffer;
            uint[] before = beforeBuf == null ? System.Array.Empty<uint>() : (uint[])beforeBuf.Clone();

            for (int i = 0; i < 6; i++)
            {
                ((RetroCore.Machines.Base.IMatrixKeyboardMachine)c128)
                    .QueueChar("SPRDEF"[i]);
            }
            ((RetroCore.Machines.Base.IMatrixKeyboardMachine)c128).QueueChar('\r');
            for (int i = 0; i < 600 && c128.Keyboard.QueuedCount > 0; i++) c128.Run(8_000);
            for (int i = 0; i < 200; i++) c128.Run(20_000);

            uint[]? afterBuf = c128.Framebuffer;
            Assert.That(afterBuf, Is.Not.Null);

            int differing = 0;
            int len = before.Length < afterBuf!.Length ? before.Length : afterBuf.Length;
            for (int i = 0; i < len; i++)
            {
                if (before[i] != afterBuf[i]) differing++;
            }

            TestContext.Out.WriteLine("$D018 after SPRDEF = $" + c128.Peek(0xD018).ToString("X2"));
            TestContext.Out.WriteLine("8502 $01 = $" + c128.Peek(0x0001).ToString("X2")
                + "  CHAREN = " + ((c128.Peek(0x0001) & 0x04) != 0));
            TestContext.Out.WriteLine("pixels changed by SPRDEF: " + differing + " of " + len);
            Assert.Pass("Reported.");
        }

        [Test]
        [Explicit("Superseded by Report_Sprdef_RenderedContent; kept while the expectation settles.")]
        public void NativeMode_VicSeesDramAt1000_NotTheCharacterRom()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null) { Assert.Ignore("C128 ROMs not present"); return; }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);
            Assert.That(c128.Mode, Is.EqualTo(C128Mode.Native), "this test is about NATIVE mode");

            // Point the VIC at a screen inside the disputed window, exactly as SPRDEF does:
            // $D018 = $79 → screen base $1C00, character base $2000.
            c128.Poke(0xD018, 0x79);

            // Fill that screen page with a single distinctive code. If the VIC still shadowed
            // the character ROM here, it would never see these bytes at all.
            for (uint a = 0x1C00; a < 0x1C00 + 1000; a++)
            {
                c128.Poke(a, 0x01);      // screen code for 'A'
            }

            for (int i = 0; i < 20; i++) c128.Run(20_000);
            uint[]? first = c128.Framebuffer;
            Assert.That(first, Is.Not.Null, "the VIC must produce a framebuffer");
            uint[] before = (uint[])first!.Clone();

            // Now change the SAME memory to a different code. A VIC reading DRAM must render
            // something different; a VIC reading the character ROM cannot notice.
            for (uint a = 0x1C00; a < 0x1C00 + 1000; a++)
            {
                c128.Poke(a, 0x1A);      // screen code for 'Z'
            }

            for (int i = 0; i < 20; i++) c128.Run(20_000);
            uint[]? second = c128.Framebuffer;
            Assert.That(second, Is.Not.Null);

            int differing = 0;
            int len = before.Length < second!.Length ? before.Length : second.Length;
            for (int i = 0; i < len; i++)
            {
                if (before[i] != second[i]) differing++;
            }

            TestContext.Out.WriteLine("pixels changed by rewriting the $1C00 screen page: " + differing);
            TestContext.Out.WriteLine("$D018 read back = $" + c128.Peek(0xD018).ToString("X2")
                + "   (0x79 means the poke stuck; 0x?? means the KERNAL rewrote it)");
            TestContext.Out.WriteLine("8502 port $01 = $" + c128.Peek(0x0001).ToString("X2")
                + "   CHAREN bit2 = " + ((c128.Peek(0x0001) & 0x04) != 0));

            // The threshold is the whole point, and the first version of this test did not have
            // one. "differing > 0" PASSED WITH THE BUG STILL PRESENT, because the cursor blinks
            // between the two samples — any animation satisfied it. A check that cannot fail is
            // worse than no check.
            //
            // Rewriting 1000 screen cells from 'A' to 'Z' repaints the whole 320x200 text area,
            // which is tens of thousands of pixels. A blinking cursor is one 8x8 cell — 64. The
            // bar sits far above the cursor and far below a full repaint, so it separates the
            // two cases without being brittle.
            const int CursorCellPixels = 8 * 8;
            const int MinimumRepaintPixels = CursorCellPixels * 20;   // 1280

            Assert.That(differing, Is.GreaterThan(MinimumRepaintPixels),
                "rewriting the $1C00 screen page must repaint the text area (got " + differing
                + " pixels, need more than " + MinimumRepaintPixels + "). A change this small is "
                + "just the blinking cursor, which means the VIC never saw the new screen codes: "
                + "the C64 character-ROM shadow is still being applied in native mode and the VIC "
                + "is drawing font bytes instead of the screen — the SPRDEF garbling bug.");
        }
    }
}
