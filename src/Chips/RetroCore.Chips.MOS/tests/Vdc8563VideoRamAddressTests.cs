//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Which byte of video memory each of the 65536 addresses of the VDC reaches, for 16K and 64K of
    /// memory fitted, with register 28 bit 4 (the kind of memory chip) set to match the memory and
    /// set wrong.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The expected values follow the wires. Commodore 128 Programmer's Reference Guide, chapter 10,
    /// R28(4): the chip sends the address in two halves over eight lines. First the row, address bits
    /// 7 to 0. Then the column: with bit 4 clear (4416 chips) address bits 15, 13, 12, 11, 10, 9, 8, 8
    /// on lines 7 to 0; with bit 4 set (4164 chips) address bits 15 to 8 in order.
    /// </para>
    /// <para>
    /// A 64K memory of 4164 chips takes the column from all eight lines. A 16K memory of 4416 chips
    /// takes it from lines 6 to 1 only (Texas Instruments MOS Memory Data Book 1984, TMS4416,
    /// "address (A0 through A7)": "the six column-address bits are set up on pins A1 through A6").
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Vdc8563VideoRamAddressTests
    {
        private const int Size16K = 16384;
        private const int Size64K = 65536;
        private const int Bit4Clear = 0x20;
        private const int Bit4Set = 0x30;

        private static int Bit(int address, int number)
        {
            return (address >> number) & 1;
        }

        /// <summary>
        /// The cell an address reaches: the row in the low eight bits, the column lines the memory
        /// looks at above it.
        /// </summary>
        /// <param name="address">
        /// Address, 0 to 65535.
        /// </param>
        /// <param name="is64KFitted">
        /// True for 64K of 4164 chips, false for 16K of 4416 chips.
        /// </param>
        /// <param name="isBit4Set">
        /// Register 28 bit 4.
        /// </param>
        /// <returns>
        /// The number of the cell, 0 to 65535.
        /// </returns>
        private static int Cell(int address, bool is64KFitted, bool isBit4Set)
        {
            int row = address & 0xFF;
            int[] columnBits = isBit4Set
                ? new int[] { 8, 9, 10, 11, 12, 13, 14, 15 }
                : new int[] { 8, 8, 9, 10, 11, 12, 13, 15 };
            int firstLine = is64KFitted ? 0 : 1;
            int lastLine = is64KFitted ? 7 : 6;
            int column = 0;
            for (int line = firstLine; line <= lastLine; line++)
            {
                column |= Bit(address, columnBits[line]) << line;
            }

            return (column << 8) | row;
        }

        private static Vdc8563Bench NewBench(int size, bool isBit4Set)
        {
            Vdc8563Bench bench = new Vdc8563Bench(size);
            bench.Write(VdcRegister.CB, isBit4Set ? Bit4Set : Bit4Clear);
            return bench;
        }

        /// <summary>
        /// Two addresses reach the same byte exactly when the wires say so, for all 65536 addresses,
        /// and as many different bytes are reached as the wires allow. Memory fitted and bit 4 that
        /// match reach every byte. 64K with bit 4 clear loses address bit 14 and reaches 32768.
        /// </summary>
        [TestCase(Size16K, false, 16384)]
        [TestCase(Size16K, true, 16384)]
        [TestCase(Size64K, false, 32768)]
        [TestCase(Size64K, true, 65536)]
        public void Map_AddressesMeetAsTheWiresSay(int size, bool isBit4Set, int differentBytes)
        {
            Vdc8563Bench bench = NewBench(size, isBit4Set);
            bool is64KFitted = size == Size64K;
            int[] placeOfCell = new int[65536];
            int[] cellOfPlace = new int[size];
            System.Array.Fill(placeOfCell, -1);
            System.Array.Fill(cellOfPlace, -1);
            int reached = 0;

            for (int address = 0; address < 65536; address++)
            {
                int place = bench.Chip.MapVideoRamAddress(address);
                int cell = Cell(address, is64KFitted, isBit4Set);
                if (place < 0 || place >= size)
                {
                    Assert.Fail("address $" + address.ToString("X4") + " is outside the memory: " + place);
                }

                if (placeOfCell[cell] == -1 && cellOfPlace[place] == -1)
                {
                    placeOfCell[cell] = place;
                    cellOfPlace[place] = cell;
                    reached++;
                }

                if (placeOfCell[cell] != place || cellOfPlace[place] != cell)
                {
                    Assert.Fail("address $" + address.ToString("X4") + " meets the wrong addresses");
                }
            }

            Assert.That(reached, Is.EqualTo(differentBytes), "different bytes reached");
        }

        /// <summary>
        /// A write to any address is seen at every address that meets it and at no other: 65536
        /// writes through the data register, then 65536 reads. Two passes, one with the low half of
        /// the address as the byte and one with the high half, tell all addresses apart.
        /// </summary>
        [Test]
        public void WritesAndReads_ThroughTheRegisters_AllAddresses(
            [Values(Size16K, Size64K)] int size, [Values] bool isBit4Set, [Values] bool isHighHalf)
        {
            Vdc8563Bench bench = NewBench(size, isBit4Set);
            bool is64KFitted = size == Size64K;
            byte[] cells = new byte[65536];

            bench.OpenMemory(0);
            for (int address = 0; address < 65536; address++)
            {
                byte value = (byte)(isHighHalf ? address >> 8 : (address * 7) + (address >> 8));
                bench.WriteNext(value);
                cells[Cell(address, is64KFitted, isBit4Set)] = value;
            }

            Assert.That(bench.ReadPair(VdcRegister.UA_HI, VdcRegister.UA_LO), Is.EqualTo(0), "the update address went round once");
            ExpectMemory(bench, cells, is64KFitted, isBit4Set, "after the writes");
        }

        private static void ExpectMemory(Vdc8563Bench bench, byte[] cells, bool is64KFitted, bool isBit4Set, string what)
        {
            bench.OpenMemory(0);
            for (int address = 0; address < 65536; address++)
            {
                int got = bench.ReadNext();
                int want = cells[Cell(address, is64KFitted, isBit4Set)];
                if (got != want)
                {
                    Assert.Fail(what + ": address $" + address.ToString("X4") + " must read $" + want.ToString("X2")
                        + ", reads $" + got.ToString("X2"));
                }
            }
        }

        /// <summary>
        /// A switch of bit 4 moves no byte in the memory chips; it only changes which address reaches
        /// which byte. Written one way, read the other way, and back.
        /// </summary>
        [Test]
        public void SwitchOfBit4_LeavesTheMemoryAlone_AndChangesTheAddresses(
            [Values(Size16K, Size64K)] int size, [Values] bool isBit4SetFirst)
        {
            Vdc8563Bench bench = NewBench(size, isBit4SetFirst);
            bool is64KFitted = size == Size64K;
            byte[] cells = new byte[65536];
            bench.OpenMemory(0);
            for (int address = 0; address < 65536; address++)
            {
                byte value = (byte)((address * 13) + (address >> 7));
                bench.WriteNext(value);
                cells[Cell(address, is64KFitted, isBit4SetFirst)] = value;
            }

            bench.Write(VdcRegister.CB, isBit4SetFirst ? Bit4Clear : Bit4Set);
            ExpectMemory(bench, cells, is64KFitted, !isBit4SetFirst, "after the switch");
            bench.Write(VdcRegister.CB, isBit4SetFirst ? Bit4Set : Bit4Clear);
            ExpectMemory(bench, cells, is64KFitted, isBit4SetFirst, "after the switch back");
        }

        /// <summary>
        /// Block fill and block copy reach memory through the same wires, byte after byte, also
        /// across the places where address bits 8, 14 and 15 change. The update address (and for a
        /// copy the source address) then stands after the last byte. Checked over the whole memory.
        /// </summary>
        /// <remarks>
        /// Programmer's Reference Guide, chapter 10, R24(7), R30, R32/R33. The copy goes from low to
        /// high addresses one byte at a time.
        /// </remarks>
        [Test]
        public void BlockFillAndCopy_UseTheSameWires(
            [Values(Size16K, Size64K)] int size, [Values] bool isBit4Set, [Values] bool isCopy)
        {
            int[] targets = new int[] { 0x00F0, 0x01FF, 0x3FE1, 0x40C0, 0x7FFF, 0x80F1, 0xBF80, 0xFFC0 };
            int[] sources = new int[] { 0x9123, 0x41F0, 0x00FF, 0xFFF0, 0x2345, 0x6789, 0x3FFE, 0x1000 };
            int[] counts = new int[] { 1, 255, 64, 100, 2, 200, 129, 77 };
            Vdc8563Bench bench = NewBench(size, isBit4Set);
            bool is64KFitted = size == Size64K;
            byte[] cells = new byte[65536];
            bench.OpenMemory(0);
            for (int address = 0; address < 65536; address++)
            {
                byte value = (byte)((address * 11) + (address >> 8));
                bench.WriteNext(value);
                cells[Cell(address, is64KFitted, isBit4Set)] = value;
            }

            for (int i = 0; i < targets.Length; i++)
            {
                int target = targets[i];
                int source = sources[i];
                int count = counts[i];
                string what = (isCopy ? "copy " : "fill ") + count + " to $" + target.ToString("X4");
                if (isCopy)
                {
                    bench.Write(VdcRegister.VSS, 0x80);
                    bench.WritePair(VdcRegister.UA_HI, VdcRegister.UA_LO, target);
                    bench.WritePair(VdcRegister.BA_HI, VdcRegister.BA_LO, source);
                    for (int n = 0; n < count; n++)
                    {
                        cells[Cell((target + n) & 0xFFFF, is64KFitted, isBit4Set)] =
                            cells[Cell((source + n) & 0xFFFF, is64KFitted, isBit4Set)];
                    }

                    bench.Write(VdcRegister.WC, count);
                    Assert.That(bench.ReadPair(VdcRegister.BA_HI, VdcRegister.BA_LO), Is.EqualTo((source + count) & 0xFFFF), what + ": source address after");
                    Assert.That(bench.ReadPair(VdcRegister.UA_HI, VdcRegister.UA_LO), Is.EqualTo((target + count) & 0xFFFF), what + ": update address after");
                }
                else
                {
                    // The first byte goes in through the data register, the count is for the rest.
                    byte value = (byte)(0xE0 + i);
                    bench.Write(VdcRegister.VSS, 0x00);
                    bench.Poke(target, value);
                    for (int n = 0; n <= count; n++)
                    {
                        cells[Cell((target + n) & 0xFFFF, is64KFitted, isBit4Set)] = value;
                    }

                    bench.Write(VdcRegister.WC, count);
                    Assert.That(bench.ReadPair(VdcRegister.UA_HI, VdcRegister.UA_LO), Is.EqualTo((target + count + 1) & 0xFFFF), what + ": update address after");
                }

                ExpectMemory(bench, cells, is64KFitted, isBit4Set, what);
            }
        }

        /// <summary>
        /// The picture is fetched through the same wires as the data register: screen, attributes and
        /// characters written at one set of addresses show the same picture when the start registers
        /// name other addresses that meet them.
        /// </summary>
        [Test]
        public void TextPicture_IsFetchedThroughTheSameWires([Values(Size16K, Size64K)] int size, [Values] bool isBit4Set)
        {
            bool is64KFitted = size == Size64K;
            Vdc8563Bench bench = new Vdc8563Bench(size);
            int lines = 8;
            bench.ProgramScreen(40, 4, lines, true, 0x00);
            // Places far up, where the kind of memory chip matters.
            const int screen = 0x9100;
            const int attributes = 0x4A40;
            const int characters = 0xE000;
            bench.Write(VdcRegister.CB, (characters >> 8) | (isBit4Set ? 0x10 : 0x00));
            bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, screen);
            bench.WritePair(VdcRegister.AA_HI, VdcRegister.AA_LO, attributes);

            byte[] cells = new byte[65536];
            bench.OpenMemory(0);
            for (int address = 0; address < 65536; address++)
            {
                // Low half of every byte only, so that every attribute is a plain colour.
                byte value = (byte)(((address * 5) + (address >> 8) + (address >> 4)) & 0x0F);
                bench.WriteNext(value);
                cells[Cell(address, is64KFitted, isBit4Set)] = value;
            }

            bench.RunFrame();

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 40; column++)
                {
                    int offset = (row * 40) + column;
                    int code = cells[Cell(screen + offset, is64KFitted, isBit4Set)];
                    int colour = cells[Cell(attributes + offset, is64KFitted, isBit4Set)];
                    for (int line = 0; line < lines; line++)
                    {
                        int pattern = cells[Cell(characters + (code * 16) + line, is64KFitted, isBit4Set)];
                        bench.ExpectCellLine(column, row, line, pattern, colour, 0, "picture");
                    }
                }
            }
        }
    }
}
