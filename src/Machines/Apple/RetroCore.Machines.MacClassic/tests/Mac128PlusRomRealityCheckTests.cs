//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// HackerCorp Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Does a Macintosh 128K running the Mac Plus ROM actually boot, or paint raw RAM?
    /// </summary>
    /// <remarks>
    /// <para>The legacy emulator runs both the 128K and the 512K on the 128 KB Mac Plus V3 image
    /// (<c>MachineMachintosh.cs:97-146</c>). This port instead demanded a genuine 64 KB ROM, which
    /// exists nowhere, so both models were refused outright.</para>
    /// <para>Lifting that restriction makes the host boot gate pass — but that gate only asks for
    /// 500 pixels of each polarity, and a field of diagonal stripes clears that bar just as easily
    /// as a real screen. So "the gate went green" proves nothing here.</para>
    /// <para>This measures the shape of the picture instead. A booting compact Mac shows a mostly
    /// uniform white screen with a small icon: very few light/dark transitions per row. Raw RAM is
    /// high-frequency noise: transitions everywhere. Comparing the 128K against the Mac Plus, which
    /// is known to boot, gives the answer without anyone having to squint at a screenshot.</para>
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Reports picture statistics; run by name when the compact Macs are in doubt.")]
    public class Mac128PlusRomRealityCheckTests
    {
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        public void ReportPictureShape(string model)
        {
            // The 128K and 512K have the chip path only (their 64 KB ROM has no driver the patch knows).
            MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.EmulatedChip);
            machine.Reset();

            for (int i = 0; i < 30_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            // GetDisplayBuffer(), not the span overload: MacVDC RENDERS inside this call
            // (RendersOnBufferRead = true). Reading the span instead returns a buffer nothing
            // has drawn into, which reports a blank white screen for every model — including
            // the Mac Plus, which demonstrably boots. That false reading nearly became a
            // conclusion about the 128K.
            uint[] fb = machine.Video.GetDisplayBuffer() ?? System.Array.Empty<uint>();

            const int Width = 512;
            int rows = fb.Length / Width;
            if (rows == 0) { TestContext.Out.WriteLine(model + ": no frame"); Assert.Pass("no frame"); return; }

            int setBits = 0;
            int transitions = 0;

            for (int r = 0; r < rows; r++)
            {
                int prev = -1;
                for (int x = 0; x < Width; x++)
                {
                    int cur = (fb[(r * Width) + x] & 0x00FFFFFFu) != 0 ? 1 : 0;
                    if (cur == 1) setBits++;
                    if (prev >= 0 && cur != prev) transitions++;
                    prev = cur;
                }
            }

            int pixels = rows * Width;
            double litPct = pixels > 0 ? (100.0 * setBits / pixels) : 0;
            double transPerRow = rows > 0 ? ((double)transitions / rows) : 0;

            TestContext.Out.WriteLine(model.PadRight(5)
                + "  lit=" + litPct.ToString("F1") + "%"
                + "  transitions/row=" + transPerRow.ToString("F1")
                + "   (a booting Mac is a few per row; raw RAM noise is tens to hundreds)");

            Assert.Pass("Report written to the test output.");
        }
    }
}
