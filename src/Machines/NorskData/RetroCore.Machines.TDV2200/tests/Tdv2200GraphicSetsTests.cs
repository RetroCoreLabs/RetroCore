//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Chips.TexasInstruments;
using NUnit.Framework;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// ESC A to ESC L followed by a character 20h-5Fh, run through the real 9 S firmware, must
    /// draw the character generator U63 picture bank x 100h + quarter + (character - 20h), where
    /// ESC A-D are bank 1, ESC E-H bank 2, ESC I-L bank 3, and the quarter is 00h, 40h, 80h, C0h.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where the rule comes from (checked 13 December 2026): the TDV 2200/9 S User's Guide,
    /// section 10.1 "The Character Generator" (scan pages 32-33), prints every character of every
    /// set with its code; compared with the U63 dots (965115 -2-) every sample matched, for
    /// example ESC A 20h = picture 100h '#', ESC B 20h = 140h A grave, ESC H 24h = 2C4h filled
    /// heart, ESC L 20h = 3C0h the "not assigned" dot grid. The firmware stores the cell as
    /// code (character - 20h) + quarter with the bank in attribute bits 6-7 (U93 2996-2A16).
    /// </para>
    /// <para>
    /// The test checks both halves: the cell the firmware stored, and every dot the display drew
    /// for it, against the U63 bytes. One boot.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Tdv2200GraphicSetsTests
    {
        private const int FirstCharacter = 0x20;
        private const int CharactersPerSet = 0x40;
        private const int Sets = 12;

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.GraphicSetsTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        [Test]
        public void EscAToEscL_DrawTheCharacterGeneratorPicturesTheUsersGuideShows()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);

            // EM (19h) erases the screen and homes the cursor, as the spec generator does.
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            // One set per screen row: 64 characters, then CR LF, so no row reaches the last column
            // (what the firmware does at column 80 is a separate question).
            byte[] host = new byte[Sets * ((CharactersPerSet * 3) + 2)];
            int n = 0;
            for (int set = 0; set < Sets; set++)
            {
                for (int c = 0; c < CharactersPerSet; c++)
                {
                    host[n++] = 0x1B;
                    host[n++] = (byte)('A' + set);
                    host[n++] = (byte)(FirstCharacter + c);
                }
                host[n++] = 0x0D;
                host[n++] = 0x0A;
            }
            rig.SendFromHost(host);
            rig.RunUntilQuiet();

            Tdv2200ScreenState state = rig.Snapshot();
            TdvDisplay display = rig.Machine.Display;
            uint[] pixels = display.GetDisplayBuffer()!;
            Tms9927 vtc = rig.Machine.Vtc;
            int scans = vtc.ScansPerDataRow;
            byte[] u63 = Tdv2200TestRoms.U63;

            for (int set = 0; set < Sets; set++)
            {
                int bank = (set / 4) + 1;
                int quarter = (set % 4) * 0x40;
                char letter = (char)('A' + set);
                for (int c = 0; c < CharactersPerSet; c++)
                {
                    int row = set;
                    int column = c;
                    int index = (row * Tdv2200SpecRig.Columns) + column;
                    string what = "ESC " + letter + " " + (FirstCharacter + c).ToString("X2") + "h (row " + row + ", column " + column + ")";

                    int code = quarter + c;
                    Assert.That(state.Characters[index], Is.EqualTo((byte)code), what + ": stored character");
                    Assert.That(state.Attributes[index] >> 6, Is.EqualTo(bank), what + ": bank in attribute bits 6-7");

                    int picture = (bank * 0x100) + code;
                    for (int scan = 0; scan < scans; scan++)
                    {
                        byte expected = u63[(picture * 16) + (scan & 0x0F)];
                        byte drawn = Dots(pixels, row, column, scan, scans);
                        Assert.That(drawn, Is.EqualTo(expected),
                            what + ": U63 picture " + picture.ToString("X3") + "h, scan " + scan);
                    }
                }
            }
        }

        // The eight dots of one cell's scan line as drawn (bit 7 = left dot).
        private static byte Dots(uint[] pixels, int row, int column, int scan, int scans)
        {
            int value = 0;
            int y = (row * scans) + scan;
            for (int x = 0; x < TdvDisplay.CellWidth; x++)
            {
                uint p = pixels[(y * TdvDisplay.PixelWidth) + (column * TdvDisplay.CellWidth) + x];
                if (p != TdvDisplay.BackgroundColour)
                {
                    value |= 0x80 >> x;
                }
            }
            return (byte)value;
        }
    }
}
