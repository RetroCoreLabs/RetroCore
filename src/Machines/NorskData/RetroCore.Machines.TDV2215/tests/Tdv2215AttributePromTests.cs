//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Machines.TDV2215.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The attribute generator is the U55 lookup PROM, and the display reads it the way the board
    /// wires it: BLKFRQ, the attribute, the underline scan, the cursor with CEN, VON from VOF, and
    /// BKCUR. These tests hold what that wiring gives on the screen, control port 2 bits included.
    /// </summary>
    /// <remarks>
    /// The wiring is from sheet 3 of the KiCad redraw of the mainboard schematic; the meanings
    /// below are what the fitted dump (961127) contains at those addresses. Control port 2 is
    /// written with 0xF2 as the firmware does at boot (CEN on, VOF off, BKCUR off, the three
    /// active-low selects high), and bits are changed from there.
    /// </remarks>
    [TestFixture]
    public class Tdv2215AttributePromTests
    {
        private const uint VtcPort = 0x30;
        private const int Scans = 14;

        /// <summary>
        /// The firmware's boot value for control port 2: CEN set, VOF clear, BKCUR clear.
        /// </summary>
        private const byte Port2Boot = 0xF2;
        private const byte Port2Vof = 0x08;
        private const byte Port2Cen = 0x10;
        private const byte Port2Bkcur = 0x04;

        private static (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) NewDisplay(int cursorColumn, int cursorRow)
        {
            Tms9927 vtc = new Tms9927(VtcPort);
            IIODevice io = vtc;
            io.WritePort(VtcPort + 0x0, 0x6F);
            io.WritePort(VtcPort + 0x1, 0x6F);
            io.WritePort(VtcPort + 0x2, 0x6D);
            io.WritePort(VtcPort + 0x3, 0x18);
            io.WritePort(VtcPort + 0x4, 0x49);
            io.WritePort(VtcPort + 0x5, 0x20);
            io.WritePort(VtcPort + 0x6, 0x18);
            io.WritePort(VtcPort + 0xE, 0x00);
            io.WritePort(VtcPort + 0xC, (byte)cursorColumn);
            io.WritePort(VtcPort + 0xD, (byte)cursorRow);
            TdvControlPorts ports = new TdvControlPorts();
            ports.WritePort(0x60, Port2Boot);
            TdvDisplay display = new TdvDisplay(vtc, Tdv2215Roms.U63, Tdv2215Roms.U55, ports);
            display.Reset();
            return (vtc, display, ports);
        }

        private static int CountColour(uint[] pixels, int column, int row, int scanFrom, int scanTo, uint colour)
        {
            int n = 0;
            for (int scan = scanFrom; scan <= scanTo; scan++)
            {
                int y = row * Scans + scan;
                for (int x = 0; x < TdvDisplay.CellWidth; x++)
                {
                    if (pixels[y * TdvDisplay.PixelWidth + column * TdvDisplay.CellWidth + x] == colour) n++;
                }
            }
            return n;
        }

        private static int LitAnywhere(uint[] pixels)
        {
            int n = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != TdvDisplay.BackgroundColour) n++;
            }
            return n;
        }

        private static void TickTo(TdvDisplay display, bool blinkPhase)
        {
            int guard = 0;
            while (display.BlinkPhase != blinkPhase && guard++ < TdvDisplay.BlinkPeriodFrames)
            {
                display.Tick();
            }
            Assert.That(display.BlinkPhase, Is.EqualTo(blinkPhase), "the divider reaches the phase within a period");
        }

        [Test]
        public void TheDumpIsTheSizeOfAn82S131_WithFourBitValues()
        {
            Assert.That(Tdv2215Roms.U55.Length, Is.EqualTo(512));
            for (int i = 0; i < Tdv2215Roms.U55.Length; i++)
            {
                Assert.That(Tdv2215Roms.U55[i], Is.LessThan(16), $"entry {i:X3} is a nibble");
            }
        }

        /// <summary>
        /// VON low (A7 = 0) selects the same value for every other input: the dot stream stopped.
        /// That half of the PROM is what VOF and blanking show.
        /// </summary>
        [Test]
        public void WithVideoOff_EveryEntryStopsTheDotStream()
        {
            for (int address = 0; address < 512; address++)
            {
                if ((address & 0x80) != 0) continue;
                Assert.That(Tdv2215Roms.U55[address], Is.EqualTo(0x8), $"entry {address:X3}: normal intensity, invisible, not inverted, not elongated");
            }
        }

        [Test]
        public void Vof_BlanksTheWholePicture_AndClearingItBringsItBack()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(79, 24);
            for (int c = 0; c < 80; c++) display.WriteCharacter((uint)c, (byte)'#', 0x0);
            display.WriteCharacter(0x100, (byte)'#', TdvDisplay.AttributeInverse);
            Assert.That(LitAnywhere(display.GetDisplayBuffer()!), Is.GreaterThan(0), "precondition: something is lit with the video on");

            ports.WritePort(0x60, Port2Boot | Port2Vof);
            Assert.That(ports.Vof, Is.True);
            Assert.That(LitAnywhere(display.GetDisplayBuffer()!), Is.EqualTo(0), "VOF: not a pixel lit, the inverse cell and the cursor included");

            ports.WritePort(0x60, Port2Boot);
            Assert.That(LitAnywhere(display.GetDisplayBuffer()!), Is.GreaterThan(0), "VOF clear: the picture is back");
        }

        [Test]
        public void Cen_Clear_LeavesNoCursor_LineOrBlock()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(3, 2);
            TickTo(display, false);
            uint[] withCursor = display.GetDisplayBuffer()!;
            Assert.That(CountColour(withCursor, 3, 2, TdvDisplay.UnderlineScan, TdvDisplay.UnderlineScan, TdvDisplay.ForegroundColour),
                Is.EqualTo(TdvDisplay.CellWidth), "precondition: the line cursor is on the underline scan of its cell");

            ports.WritePort(0x60, Port2Boot & ~Port2Cen);
            Assert.That(ports.Cen, Is.False);
            Assert.That(LitAnywhere(display.GetDisplayBuffer()!), Is.EqualTo(0), "CEN clear: no line cursor on an empty page");

            ports.WritePort(0x60, (Port2Boot & ~Port2Cen) | Port2Bkcur);
            Assert.That(LitAnywhere(display.GetDisplayBuffer()!), Is.EqualTo(0), "CEN clear: no block cursor either");
        }

        /// <summary>
        /// The line cursor is the cell's underline scan inverted, shown while BLKFRQ is low.
        /// </summary>
        [Test]
        public void LineCursor_IsOnTheUnderlineScan_AndBlinks()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(3, 2);
            int line = TdvDisplay.UnderlineScan;

            TickTo(display, false);
            uint[] shown = display.GetDisplayBuffer()!;
            Assert.That(CountColour(shown, 3, 2, line, line, TdvDisplay.ForegroundColour), Is.EqualTo(TdvDisplay.CellWidth), "BLKFRQ low: the line is lit");
            Assert.That(CountColour(shown, 3, 2, 0, line - 1, TdvDisplay.ForegroundColour), Is.EqualTo(0), "nothing above the line in an empty cell");
            Assert.That(CountColour(shown, 3, 2, line + 1, Scans - 1, TdvDisplay.ForegroundColour), Is.EqualTo(0), "nothing below it");

            TickTo(display, true);
            uint[] hidden = display.GetDisplayBuffer()!;
            Assert.That(CountColour(hidden, 3, 2, 0, Scans - 1, TdvDisplay.ForegroundColour), Is.EqualTo(0), "BLKFRQ high: the line cursor is off");
        }

        /// <summary>
        /// The block cursor is the whole cell inverted, and it does not blink.
        /// </summary>
        [Test]
        public void BlockCursor_CoversTheCell_AndIsSteady()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(3, 2);
            ports.WritePort(0x60, Port2Boot | Port2Bkcur);
            display.WriteCharacter(0x200 + 3, (byte)'A', 0x0);
            int cell = Scans * TdvDisplay.CellWidth;

            TickTo(display, false);
            int lowPhaseLit = CountColour(display.GetDisplayBuffer()!, 3, 2, 0, Scans - 1, TdvDisplay.ForegroundColour);
            TickTo(display, true);
            int highPhaseLit = CountColour(display.GetDisplayBuffer()!, 3, 2, 0, Scans - 1, TdvDisplay.ForegroundColour);

            Assert.That(lowPhaseLit, Is.EqualTo(highPhaseLit), "steady across the blink");
            Assert.That(lowPhaseLit, Is.GreaterThan(cell / 2), "the paper is lit: the cell is inverted");
            Assert.That(lowPhaseLit, Is.LessThan(cell), "and the A shows through it in the background colour");
        }

        /// <summary>
        /// Attribute 0xC: the character stays, the underline blinks.
        /// </summary>
        [Test]
        public void BlinkingUnderline_KeepsTheCharacter_AndBlinksTheLine()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(79, 24);
            display.WriteCharacter(5, (byte)'H', (byte)(TdvDisplay.AttributeBlink | TdvDisplay.AttributeUnderline));
            int line = TdvDisplay.UnderlineScan;

            TickTo(display, false);
            uint[] low = display.GetDisplayBuffer()!;
            int glyphLow = CountColour(low, 5, 0, 0, line - 1, TdvDisplay.ForegroundColour);
            Assert.That(glyphLow, Is.GreaterThan(0), "the H is drawn in the low phase");
            Assert.That(CountColour(low, 5, 0, line, line, TdvDisplay.ForegroundColour), Is.EqualTo(0), "no line in the low phase");

            TickTo(display, true);
            uint[] high = display.GetDisplayBuffer()!;
            Assert.That(CountColour(high, 5, 0, 0, line - 1, TdvDisplay.ForegroundColour), Is.EqualTo(glyphLow), "the H is drawn the same in the high phase");
            Assert.That(CountColour(high, 5, 0, line, line, TdvDisplay.ForegroundColour), Is.EqualTo(TdvDisplay.CellWidth), "the line is lit in the high phase");
        }

        /// <summary>
        /// Attribute 0x9, blink with inverse: the cell alternates between normal and inverse
        /// video rather than between shown and hidden.
        /// </summary>
        [Test]
        public void BlinkWithInverse_AlternatesNormalAndInverse()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(79, 24);
            display.WriteCharacter(5, (byte)'H', (byte)(TdvDisplay.AttributeBlink | TdvDisplay.AttributeInverse));
            display.WriteCharacter(6, (byte)'H', 0x0);
            display.WriteCharacter(7, (byte)'H', TdvDisplay.AttributeInverse);
            int line = TdvDisplay.UnderlineScan;

            TickTo(display, false);
            uint[] low = display.GetDisplayBuffer()!;
            int normalInk = CountColour(low, 6, 0, 0, line - 1, TdvDisplay.ForegroundColour);
            int inverseInk = CountColour(low, 7, 0, 0, line - 1, TdvDisplay.ForegroundColour);
            Assert.That(normalInk, Is.Not.EqualTo(inverseInk), "precondition: normal and inverse are told apart by their lit count");
            Assert.That(CountColour(low, 5, 0, 0, line - 1, TdvDisplay.ForegroundColour), Is.EqualTo(normalInk), "low phase: normal video");

            TickTo(display, true);
            uint[] high = display.GetDisplayBuffer()!;
            Assert.That(CountColour(high, 5, 0, 0, line - 1, TdvDisplay.ForegroundColour), Is.EqualTo(inverseInk), "high phase: inverse video");
        }

        /// <summary>
        /// The block cursor over an invisible cell (0xF) is a solid block: invisible and inverted.
        /// </summary>
        [Test]
        public void BlockCursor_OverAnInvisibleCell_IsASolidBlock()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(3, 2);
            ports.WritePort(0x60, Port2Boot | Port2Bkcur);
            display.WriteCharacter(0x200 + 3, (byte)'A', TdvDisplay.AttributeInvisible);
            int cell = Scans * TdvDisplay.CellWidth;
            Assert.That(CountColour(display.GetDisplayBuffer()!, 3, 2, 0, Scans - 1, TdvDisplay.ForegroundColour), Is.EqualTo(cell));
        }

        /// <summary>
        /// Low intensity keeps its dimmer ink for its underline, but the block cursor is drawn at
        /// full intensity whatever the cell's attribute: every block-cursor entry in the dump has
        /// the intensity output high.
        /// </summary>
        [Test]
        public void LowIntensity_UnderlineIsDim_ButTheBlockCursorIsFullBrightness()
        {
            (Tms9927 vtc, TdvDisplay display, TdvControlPorts ports) = NewDisplay(3, 2);
            ports.WritePort(0x60, Port2Boot | Port2Bkcur);
            display.WriteCharacter(5, (byte)' ', (byte)(TdvDisplay.AttributeLowIntensity | TdvDisplay.AttributeUnderline));
            display.WriteCharacter(0x200 + 3, (byte)' ', TdvDisplay.AttributeLowIntensity);
            uint[] pixels = display.GetDisplayBuffer()!;
            int line = TdvDisplay.UnderlineScan;
            Assert.That(CountColour(pixels, 5, 0, line, line, TdvDisplay.LowIntensityColour), Is.EqualTo(TdvDisplay.CellWidth), "a dim underline");
            Assert.That(CountColour(pixels, 5, 0, line, line, TdvDisplay.ForegroundColour), Is.EqualTo(0));
            Assert.That(CountColour(pixels, 3, 2, 0, Scans - 1, TdvDisplay.ForegroundColour), Is.EqualTo(Scans * TdvDisplay.CellWidth), "a full-brightness block cursor over a low-intensity cell");
        }
    }
}
