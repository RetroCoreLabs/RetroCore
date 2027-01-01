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
    /// Drives a VDC the way a program does, through its two ports, and works out what a text screen
    /// must look like from the description of the registers. Used by the VDC tests; it is not a test.
    /// </summary>
    /// <remarks>
    /// The rules of the picture come from the Commodore 128 Programmer's Reference Guide, chapter 10,
    /// "8563 register descriptions": R9, R12/R13, R20/R21, R23 to R29.
    /// </remarks>
    internal sealed class Vdc8563Bench
    {
        private const uint SelectPort = 0xD600;
        private const uint DataPort = 0xD601;

        /// <summary>
        /// Attribute bit: the second character set.
        /// </summary>
        public const int AttributeAlternateSet = 0x80;

        /// <summary>
        /// Attribute bit: reversed character.
        /// </summary>
        public const int AttributeReverse = 0x40;

        /// <summary>
        /// Attribute bit: underlined character.
        /// </summary>
        public const int AttributeUnderline = 0x20;

        /// <summary>
        /// Attribute bit: blinking character.
        /// </summary>
        public const int AttributeBlink = 0x10;

        /// <summary>
        /// Address of the characters used by <see cref="ProgramScreen"/>.
        /// </summary>
        public const int CharacterBase = 0x2000;

        /// <summary>
        /// Address of the screen used by <see cref="ProgramScreen"/>.
        /// </summary>
        public const int ScreenBase = 0x0000;

        /// <summary>
        /// Address of the attributes used by <see cref="ProgramScreen"/>.
        /// </summary>
        public const int AttributeBase = 0x0800;

        /// <summary>
        /// The chip under test.
        /// </summary>
        public MOS8563 Chip { get; }

        /// <summary>
        /// Characters in a line of the screen.
        /// </summary>
        public int Columns { get; private set; }

        /// <summary>
        /// Scan lines of a character.
        /// </summary>
        public int Lines { get; private set; }

        /// <summary>
        /// Makes a chip that has been reset.
        /// </summary>
        /// <param name="videoRamSize">
        /// Bytes of video memory fitted: 16384 or 65536.
        /// </param>
        public Vdc8563Bench(int videoRamSize)
        {
            Chip = new MOS8563(vramSize: videoRamSize);
            Chip.Reset();
        }

        /// <summary>
        /// Writes one register through the ports.
        /// </summary>
        public void Write(VdcRegister register, int value)
        {
            Chip.Write(SelectPort, (byte)register);
            Chip.Write(DataPort, (byte)value);
        }

        /// <summary>
        /// Reads one register through the ports.
        /// </summary>
        public int Read(VdcRegister register)
        {
            Chip.Write(SelectPort, (byte)register);
            return Chip.Read(DataPort);
        }

        /// <summary>
        /// Writes a register pair, high byte first.
        /// </summary>
        public void WritePair(VdcRegister high, VdcRegister low, int value)
        {
            Write(high, (value >> 8) & 0xFF);
            Write(low, value & 0xFF);
        }

        /// <summary>
        /// Reads a register pair.
        /// </summary>
        public int ReadPair(VdcRegister high, VdcRegister low)
        {
            return (Read(high) << 8) | Read(low);
        }

        /// <summary>
        /// Sets the update address and selects the data register, ready for bytes.
        /// </summary>
        public void OpenMemory(int address)
        {
            WritePair(VdcRegister.UA_HI, VdcRegister.UA_LO, address);
            Chip.Write(SelectPort, (byte)VdcRegister.DR);
        }

        /// <summary>
        /// Writes the next byte of video memory (after <see cref="OpenMemory"/>).
        /// </summary>
        public void WriteNext(int value)
        {
            Chip.Write(DataPort, (byte)value);
        }

        /// <summary>
        /// Reads the next byte of video memory (after <see cref="OpenMemory"/>).
        /// </summary>
        public int ReadNext()
        {
            return Chip.Read(DataPort);
        }

        /// <summary>
        /// Writes one byte of video memory.
        /// </summary>
        public void Poke(int address, int value)
        {
            OpenMemory(address);
            WriteNext(value);
        }

        /// <summary>
        /// Programs a text screen: screen at $0000, attributes at $0800, characters at $2000, no
        /// cursor, slow blink, every scan line shown.
        /// </summary>
        /// <param name="columns">
        /// Characters in a line.
        /// </param>
        /// <param name="rows">
        /// Lines of characters.
        /// </param>
        /// <param name="lines">
        /// Scan lines of a character.
        /// </param>
        /// <param name="useAttributes">
        /// Register 25 bit 6.
        /// </param>
        /// <param name="colours">
        /// Register 26: foreground in the high half, background in the low.
        /// </param>
        public void ProgramScreen(int columns, int rows, int lines, bool useAttributes, int colours)
        {
            Columns = columns;
            Lines = lines;
            Write(VdcRegister.HD, columns);
            Write(VdcRegister.VD, rows);
            Write(VdcRegister.CTV, lines - 1);
            Write(VdcRegister.CDV, lines - 1);
            Write(VdcRegister.CTH, 0x78);
            WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, ScreenBase);
            WritePair(VdcRegister.AA_HI, VdcRegister.AA_LO, AttributeBase);
            Write(VdcRegister.CB, CharacterBase >> 8);
            Write(VdcRegister.VSS, 0x20);
            Write(VdcRegister.HSS, useAttributes ? 0x40 : 0x00);
            Write(VdcRegister.FG, colours);
            Write(VdcRegister.AI, 0);
            Write(VdcRegister.UL, 31);
            Write(VdcRegister.CM, 0x20);
        }

        /// <summary>
        /// Runs the chip for one whole frame, which draws the picture.
        /// </summary>
        public void RunFrame()
        {
            for (int i = 0; i < MOS8563.TicksPerFrame; i++)
            {
                Chip.Tick();
            }
        }

        /// <summary>
        /// One scan line of one character cell, leftmost pixel first.
        /// </summary>
        /// <returns>
        /// The eight colours in the picture.
        /// </returns>
        public uint[] CellLine(int column, int row, int line)
        {
            uint[]? picture = Chip.GetDisplayBuffer();
            Assert.That(picture, Is.Not.Null, "a picture");
            uint[] colours = new uint[8];
            int start = ((((row * Lines) + line) * Columns) + column) * 8;
            for (int i = 0; i < 8; i++)
            {
                colours[i] = picture![start + i];
            }

            return colours;
        }

        /// <summary>
        /// Checks one scan line of one cell against a pattern: a one bit must have the foreground
        /// colour, a zero bit the background colour.
        /// </summary>
        public void ExpectCellLine(int column, int row, int line, int pattern, int foreground, int background, string what)
        {
            uint[] colours = CellLine(column, row, line);
            for (int i = 0; i < 8; i++)
            {
                bool isForeground = (pattern & (0x80 >> i)) != 0;
                uint want = VdcPalette.Colors[isForeground ? foreground : background];
                if (colours[i] != want)
                {
                    Assert.Fail(what + ": cell " + column + "," + row + " scan line " + line + " pixel " + i
                        + " must be " + want.ToString("X8") + ", is " + colours[i].ToString("X8"));
                }
            }
        }

        /// <summary>
        /// The pattern of one scan line of a character after its attributes.
        /// </summary>
        /// <param name="pattern">
        /// The byte of the character definition, or 0 on a line past R23.
        /// </param>
        /// <param name="line">
        /// The scan line.
        /// </param>
        /// <param name="attribute">
        /// The attribute byte, or 0 with attributes off.
        /// </param>
        /// <param name="underlineLine">
        /// Register 29.
        /// </param>
        /// <param name="isScreenReversed">
        /// Register 24 bit 6.
        /// </param>
        /// <returns>
        /// The pattern: a one bit is shown in the foreground colour.
        /// </returns>
        public static int Decorate(int pattern, int line, int attribute, int underlineLine, bool isScreenReversed)
        {
            int result = pattern;
            if ((attribute & AttributeUnderline) != 0 && line == underlineLine)
            {
                result = 0xFF;
            }

            bool isCharacterReversed = (attribute & AttributeReverse) != 0;
            return isCharacterReversed != isScreenReversed ? result ^ 0xFF : result;
        }
    }
}
