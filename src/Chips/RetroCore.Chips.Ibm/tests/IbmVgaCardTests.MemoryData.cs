//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// The write and read modes of the Graphics Controller, one row for each rule in IBM's manual.
    /// </summary>
    /// <remarks>
    /// Every expected value is worked out by hand from IBM, Personal System/2 Hardware Interface
    /// Technical Reference, Video Subsystems, 42G2193, September 1992: figures 2-4 and 2-5 (pages
    /// 2-12 and 2-13) and the register pages 2-77 to 2-86.
    /// </remarks>
    public partial class IbmVgaCardTests
    {
        // The four maps of the cell the latches are loaded from, map 0 first. Together they hold
        // every pair of bits, so no logical function can be taken for another.
        private static readonly byte[] LatchedMaps = { 0xF0, 0xCC, 0xAA, 0x3C };

        // What the written cell holds before. It differs from the latches, so a row shows whether a
        // bit came from the latches or stayed in the memory.
        private static readonly byte[] MapsBefore = { 0x11, 0x22, 0x33, 0x44 };

        private const uint LatchedCell = 0x10;
        private const uint WrittenCell = 0x20;

        // Name; write mode; Data Rotate register (bits 3-4 the function); Set/Reset; Enable
        // Set/Reset; Bit Mask; Map Mask; the CPU's byte; then maps 0 to 3 of the cell afterwards.
        private static readonly object[][] WriteRows =
        {
            // Write mode 0 (pages 2-77 to 2-80, 2-83): the CPU's byte, turned right, to every map.
            new object[] { "mode 0, byte as it is", 0, 0x00, 0x00, 0x00, 0xFF, 0x0F, 0x35, 0x35, 0x35, 0x35, 0x35 },
            // B1 = 1011 0001; one place right the last 1 comes round to the front: 1101 1000.
            new object[] { "mode 0, turned right by 1", 0, 0x01, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0xD8, 0xD8, 0xD8, 0xD8 },
            new object[] { "mode 0, turned right by 2", 0, 0x02, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0x6C, 0x6C, 0x6C, 0x6C },
            new object[] { "mode 0, turned right by 3", 0, 0x03, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0x36, 0x36, 0x36, 0x36 },
            new object[] { "mode 0, turned right by 4", 0, 0x04, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0x1B, 0x1B, 0x1B, 0x1B },
            new object[] { "mode 0, turned right by 5", 0, 0x05, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0x8D, 0x8D, 0x8D, 0x8D },
            new object[] { "mode 0, turned right by 6", 0, 0x06, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0xC6, 0xC6, 0xC6, 0xC6 },
            new object[] { "mode 0, turned right by 7", 0, 0x07, 0x00, 0x00, 0xFF, 0x0F, 0xB1, 0x63, 0x63, 0x63, 0x63 },
            // Set/Reset fills a whole map with its bit, only where Enable Set/Reset is 1.
            new object[] { "mode 0, set/reset in maps 0 and 2", 0, 0x00, 0x09, 0x05, 0xFF, 0x0F, 0x35, 0xFF, 0x35, 0x00, 0x35 },
            new object[] { "mode 0, set/reset in all maps", 0, 0x00, 0x06, 0x0F, 0xFF, 0x0F, 0x35, 0x00, 0xFF, 0xFF, 0x00 },
            new object[] { "mode 0, set/reset value without enable", 0, 0x00, 0x0F, 0x00, 0xFF, 0x0F, 0x35, 0x35, 0x35, 0x35, 0x35 },
            new object[] { "mode 0, set/reset beside a turned byte", 0, 0x04, 0x02, 0x02, 0xFF, 0x0F, 0x35, 0x53, 0xFF, 0x53, 0x53 },
            // 35 = 0011 0101 with the latches F0, CC, AA and 3C.
            new object[] { "mode 0, AND", 0, 0x08, 0x00, 0x00, 0xFF, 0x0F, 0x35, 0x30, 0x04, 0x20, 0x34 },
            new object[] { "mode 0, OR", 0, 0x10, 0x00, 0x00, 0xFF, 0x0F, 0x35, 0xF5, 0xFD, 0xBF, 0x3D },
            new object[] { "mode 0, XOR", 0, 0x18, 0x00, 0x00, 0xFF, 0x0F, 0x35, 0xC5, 0xF9, 0x9F, 0x09 },
            // The turn comes before the logical function (page 2-80): 53 is turned to 35 first.
            new object[] { "mode 0, turned and then AND", 0, 0x0C, 0x00, 0x00, 0xFF, 0x0F, 0x53, 0x30, 0x04, 0x20, 0x34 },
            // The function also works on a map filled by set/reset: XOR with FF turns the latch round.
            new object[] { "mode 0, set/reset and XOR", 0, 0x18, 0x05, 0x0F, 0xFF, 0x0F, 0x35, 0x0F, 0xCC, 0x55, 0x3C },
            // A bit position with a 0 in the Bit Mask comes from the latch (page 2-86).
            new object[] { "mode 0, bit mask 0F", 0, 0x00, 0x00, 0x00, 0x0F, 0x0F, 0x35, 0xF5, 0xC5, 0xA5, 0x35 },
            new object[] { "mode 0, bit mask 00", 0, 0x00, 0x00, 0x00, 0x00, 0x0F, 0x35, 0xF0, 0xCC, 0xAA, 0x3C },
            new object[] { "mode 0, bit mask 3C after XOR", 0, 0x18, 0x00, 0x00, 0x3C, 0x0F, 0x35, 0xC4, 0xF8, 0x9E, 0x08 },
            new object[] { "mode 0, the bit mask is not turned", 0, 0x04, 0x00, 0x00, 0x0F, 0x0F, 0x53, 0xF5, 0xC5, 0xA5, 0x35 },
            // A map that the Map Mask keeps out holds what it had (page 2-12).
            new object[] { "mode 0, maps 0 and 2 only", 0, 0x00, 0x00, 0x00, 0xFF, 0x05, 0x35, 0x35, 0x22, 0x35, 0x44 },
            new object[] { "mode 0, no map", 0, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x35, 0x11, 0x22, 0x33, 0x44 },
            // Write mode 1 (page 2-83): the latches, whatever the other registers hold.
            new object[] { "mode 1, latches", 1, 0x00, 0x00, 0x00, 0xFF, 0x0F, 0xFF, 0xF0, 0xCC, 0xAA, 0x3C },
            new object[] { "mode 1, nothing else counts", 1, 0x1B, 0x0F, 0x0F, 0x0F, 0x0F, 0xFF, 0xF0, 0xCC, 0xAA, 0x3C },
            new object[] { "mode 1, maps 1 and 3 only", 1, 0x00, 0x00, 0x00, 0xFF, 0x0A, 0xFF, 0x11, 0xCC, 0x33, 0x3C },
            // Write mode 2 (page 2-83): map n is filled with data bit n.
            new object[] { "mode 2, colour 5", 2, 0x00, 0x00, 0x00, 0xFF, 0x0F, 0x05, 0xFF, 0x00, 0xFF, 0x00 },
            new object[] { "mode 2, colour A, high data bits not used", 2, 0x00, 0x00, 0x00, 0xFF, 0x0F, 0x5A, 0x00, 0xFF, 0x00, 0xFF },
            new object[] { "mode 2, not turned", 2, 0x01, 0x00, 0x00, 0xFF, 0x0F, 0x05, 0xFF, 0x00, 0xFF, 0x00 },
            new object[] { "mode 2, set/reset has no effect", 2, 0x00, 0x0A, 0x0F, 0xFF, 0x0F, 0x05, 0xFF, 0x00, 0xFF, 0x00 },
            new object[] { "mode 2, bit mask 0F", 2, 0x00, 0x00, 0x00, 0x0F, 0x0F, 0x05, 0xFF, 0xC0, 0xAF, 0x30 },
            new object[] { "mode 2, AND", 2, 0x08, 0x00, 0x00, 0xFF, 0x0F, 0x06, 0x00, 0xCC, 0xAA, 0x00 },
            new object[] { "mode 2, OR", 2, 0x10, 0x00, 0x00, 0xFF, 0x0F, 0x06, 0xF0, 0xFF, 0xFF, 0x3C },
            new object[] { "mode 2, XOR", 2, 0x18, 0x00, 0x00, 0xFF, 0x0F, 0x06, 0xF0, 0x33, 0x55, 0x3C },
            new object[] { "mode 2, map 3 only", 2, 0x00, 0x00, 0x00, 0xFF, 0x08, 0x0F, 0x11, 0x22, 0x33, 0xFF },
            // Write mode 3 (page 2-83): Set/Reset in every map where the turned byte AND the Bit Mask is 1.
            new object[] { "mode 3, colour 5 where 3C has a 1", 3, 0x00, 0x05, 0x00, 0xFF, 0x0F, 0x3C, 0xFC, 0xC0, 0xBE, 0x00 },
            new object[] { "mode 3, enable set/reset has no effect", 3, 0x00, 0x05, 0x0A, 0xFF, 0x0F, 0x3C, 0xFC, 0xC0, 0xBE, 0x00 },
            new object[] { "mode 3, byte turned by 4", 3, 0x04, 0x05, 0x00, 0xFF, 0x0F, 0xC3, 0xFC, 0xC0, 0xBE, 0x00 },
            new object[] { "mode 3, byte AND bit mask 0F", 3, 0x00, 0x05, 0x00, 0x0F, 0x0F, 0x3C, 0xFC, 0xC0, 0xAE, 0x30 },
            new object[] { "mode 3, turned byte, bit mask not turned", 3, 0x04, 0x05, 0x00, 0x0F, 0x0F, 0xC3, 0xFC, 0xC0, 0xAE, 0x30 },
            new object[] { "mode 3, byte 00 writes the latches", 3, 0x00, 0x05, 0x00, 0xFF, 0x0F, 0x00, 0xF0, 0xCC, 0xAA, 0x3C },
            new object[] { "mode 3, AND", 3, 0x08, 0x05, 0x00, 0xFF, 0x0F, 0x3C, 0xF0, 0xC0, 0xAA, 0x00 },
            new object[] { "mode 3, OR", 3, 0x10, 0x05, 0x00, 0xFF, 0x0F, 0x3C, 0xFC, 0xCC, 0xBE, 0x3C },
            new object[] { "mode 3, XOR", 3, 0x18, 0x05, 0x00, 0xFF, 0x0F, 0x3C, 0xCC, 0xCC, 0x96, 0x3C },
        };

        // Name; read mode; Read Map Select; Color Compare; Color Don't Care; the byte read.
        private static readonly object[][] ReadRows =
        {
            // Read mode 0 (page 2-13): one map; the colour registers do not count.
            new object[] { "mode 0, map 0", 0, 0, 0x05, 0x03, 0xF0 },
            new object[] { "mode 0, map 1", 0, 1, 0x05, 0x03, 0xCC },
            new object[] { "mode 0, map 2", 0, 2, 0x05, 0x03, 0xAA },
            new object[] { "mode 0, map 3", 0, 3, 0x05, 0x03, 0x3C },
            // Read mode 1 (pages 2-79, 2-85). Map 3 is the highest colour bit, so the eight dots of the
            // latches F0, CC, AA, 3C are, from bit 7 to bit 0, the colours 7, 3, D, 9, E, A, 4 and 0.
            new object[] { "mode 1, colour 7", 1, 0, 0x07, 0x0F, 0x80 },
            new object[] { "mode 1, colour 3", 1, 0, 0x03, 0x0F, 0x40 },
            new object[] { "mode 1, colour D", 1, 0, 0x0D, 0x0F, 0x20 },
            new object[] { "mode 1, colour 9", 1, 0, 0x09, 0x0F, 0x10 },
            new object[] { "mode 1, colour E", 1, 0, 0x0E, 0x0F, 0x08 },
            new object[] { "mode 1, colour A", 1, 0, 0x0A, 0x0F, 0x04 },
            new object[] { "mode 1, colour 4", 1, 0, 0x04, 0x0F, 0x02 },
            new object[] { "mode 1, colour 0", 1, 0, 0x00, 0x0F, 0x01 },
            new object[] { "mode 1, a colour that is not there", 1, 0, 0x05, 0x0F, 0x00 },
            new object[] { "mode 1, only map 0 compared with 1", 1, 0, 0x01, 0x01, 0xF0 },
            new object[] { "mode 1, only map 0 compared with 0", 1, 0, 0x00, 0x01, 0x0F },
            new object[] { "mode 1, colour bits of maps left out do not count", 1, 0, 0x0F, 0x01, 0xF0 },
            new object[] { "mode 1, maps 0 and 1", 1, 0, 0x03, 0x03, 0xC0 },
            new object[] { "mode 1, maps 1 to 3", 1, 0, 0x0D, 0x0E, 0x20 },
            new object[] { "mode 1, only map 3 compared with 0", 1, 0, 0x00, 0x08, 0xC3 },
            new object[] { "mode 1, no map compared", 1, 0, 0x05, 0x00, 0xFF },
            new object[] { "mode 1, read map select has no effect", 1, 2, 0x07, 0x0F, 0x80 },
        };

        [TestCaseSource(nameof(WriteRows))]
        public void Write_gives_the_four_maps_IBMs_manual_describes(string name, int mode, int dataRotate, int setReset,
            int enableSetReset, int bitMask, int mapMask, int value, int map0, int map1, int map2, int map3)
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            CheckWriteRow(card, name, mode, dataRotate, setReset, enableSetReset, bitMask, mapMask, value,
                map0, map1, map2, map3);
        }

        [TestCaseSource(nameof(ReadRows))]
        public void Read_gives_the_byte_IBMs_manual_describes(string name, int mode, int readMap, int colorCompare,
            int colorDontCare, int expected)
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            SeedMaps(card, LatchedCell, LatchedMaps);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, (byte)(mode << 3));
            SetGfx(card, (byte)VgaGraphicsRegister.ReadMapSelect, (byte)readMap);
            SetGfx(card, (byte)VgaGraphicsRegister.ColorCompare, (byte)colorCompare);
            SetGfx(card, (byte)VgaGraphicsRegister.ColorDontCare, (byte)colorDontCare);

            Assert.That(card.PeekByte(AperA000 + LatchedCell), Is.EqualTo((byte)expected), name + ", debugger");
            Assert.That(card.ReadByte(AperA000 + LatchedCell), Is.EqualTo((byte)expected), name);
        }

        /// <summary>
        /// All write rows one after the other on one card: what the card keeps ready from its
        /// registers must follow every change, with nothing left over from the row before.
        /// </summary>
        [Test]
        public void Write_rows_give_the_same_on_one_card_in_both_orders()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            for (int i = 0; i < WriteRows.Length * 2; i++)
            {
                object[] row = WriteRows[i < WriteRows.Length ? i : WriteRows.Length * 2 - 1 - i];
                CheckWriteRow(card, (string)row[0], (int)row[1], (int)row[2], (int)row[3], (int)row[4], (int)row[5],
                    (int)row[6], (int)row[7], (int)row[8], (int)row[9], (int)row[10], (int)row[11]);
            }
        }

        /// <summary>
        /// "These latches are loaded by a system read operation" (page 2-83): a colour compare
        /// read is one too, and loads all four maps.
        /// </summary>
        [Test]
        public void Read_mode_1_loads_the_latches()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            SeedMaps(card, LatchedCell, LatchedMaps);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x09); // read mode 1, write mode 1
            card.ReadByte(AperA000 + LatchedCell);
            card.WriteByte(AperA000 + WrittenCell, 0x00);

            for (int map = 0; map < 4; map++)
            {
                Assert.That(card.ReadPlaneByte(map, WrittenCell), Is.EqualTo(LatchedMaps[map]), "map " + map);
            }
        }

        private static void CheckWriteRow(IbmVgaCard card, string name, int mode, int dataRotate, int setReset,
            int enableSetReset, int bitMask, int mapMask, int value, int map0, int map1, int map2, int map3)
        {
            SeedMaps(card, LatchedCell, LatchedMaps);
            SeedMaps(card, WrittenCell, MapsBefore);
            SetGfx(card, (byte)VgaGraphicsRegister.SetReset, (byte)setReset);
            SetGfx(card, (byte)VgaGraphicsRegister.EnableSetReset, (byte)enableSetReset);
            SetGfx(card, (byte)VgaGraphicsRegister.DataRotate, (byte)dataRotate);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, (byte)mode);
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, (byte)bitMask);
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, (byte)mapMask);

            card.ReadByte(AperA000 + LatchedCell);
            card.WriteByte(AperA000 + WrittenCell, (byte)value);

            Assert.Multiple(() =>
            {
                Assert.That(card.ReadPlaneByte(0, WrittenCell), Is.EqualTo((byte)map0), name + ", map 0");
                Assert.That(card.ReadPlaneByte(1, WrittenCell), Is.EqualTo((byte)map1), name + ", map 1");
                Assert.That(card.ReadPlaneByte(2, WrittenCell), Is.EqualTo((byte)map2), name + ", map 2");
                Assert.That(card.ReadPlaneByte(3, WrittenCell), Is.EqualTo((byte)map3), name + ", map 3");
            });
        }

        private static void SeedMaps(IbmVgaCard card, uint cell, byte[] maps)
        {
            for (int map = 0; map < 4; map++)
            {
                card.WritePlaneByte(map, cell, maps[map]);
            }
        }
    }
}
