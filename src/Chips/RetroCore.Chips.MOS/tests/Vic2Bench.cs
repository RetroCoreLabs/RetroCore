//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// A video chip on a test bench: 16 K of memory, a count of lines and clocks kept beside the chip, and a
    /// record of what the chip read in each half of each clock. Only public members of the chip are used.
    /// </summary>
    /// <remarks>
    /// Clocks count from 1 as in Christian Bauer's "The MOS 6567/6569 video controller (VIC-II) and its
    /// application in the Commodore 64" (called [B] in these tests, edition of 29 September 2024), 3.6.3.
    /// A register access made after <see cref="Tick"/> is one the processor makes in the second half of the clock
    /// just done.
    /// </remarks>
    internal sealed class Vic2Bench
    {
        // Register numbers, from $D000 up ([B] 3.2).
        internal const int SpriteXHigh = 0x10;
        internal const int ControlY = 0x11;
        internal const int Raster = 0x12;
        internal const int PenX = 0x13;
        internal const int PenY = 0x14;
        internal const int SpriteOn = 0x15;
        internal const int ControlX = 0x16;
        internal const int SpriteExpandY = 0x17;
        internal const int Pointers = 0x18;
        internal const int Flags = 0x19;
        internal const int Mask = 0x1A;
        internal const int SpriteBehind = 0x1B;
        internal const int SpriteMulticolour = 0x1C;
        internal const int SpriteExpandX = 0x1D;
        internal const int SpriteHitSprite = 0x1E;
        internal const int SpriteHitGraphics = 0x1F;
        internal const int BorderColour = 0x20;
        internal const int Background = 0x21;
        internal const int SpriteColour01 = 0x25;
        internal const int SpriteColour11 = 0x26;
        internal const int SpriteColour = 0x27;

        /// <summary>
        /// In the record: no read in that half of the clock.
        /// </summary>
        internal const int NoRead = 0xFFFF;

        /// <summary>
        /// In a picture: a colour that is none of the sixteen.
        /// </summary>
        internal const byte NoColour = 0xFF;

        private const uint Base = 0xD000;
        private const int StartLine = 100;

        private readonly ushort[] _first;
        private readonly ushort[] _second;
        private readonly bool[] _ba;
        private readonly int _pictureWidth;
        private readonly int _pictureHeight;
        private int _firstNow;
        private int _secondNow;
        private int _secondBefore;

        /// <summary>
        /// Makes a chip, resets it and runs it to clock 1 of line 100, the clock in which the line number goes up
        /// ([B] 3.6.3, 3.12). All registers are 0 then, but for 25 rows and 40 columns, picture off.
        /// </summary>
        /// <param name="longLine">
        /// True for the chip with 65 clocks and 263 lines, false for 63 and 312.
        /// </param>
        /// <param name="later">
        /// True for the later chip (8562, 8565).
        /// </param>
        internal Vic2Bench(bool longLine = false, bool later = false)
        {
            LongLine = longLine;
            Chip = longLine ? new MOS6567(Base) : new MOS6569(Base);
            ClocksPerLine = longLine ? 65 : 63;
            Lines = longLine ? 263 : 312;
            VicTiming timing = longLine ? VicTiming.Ntsc() : VicTiming.Pal();
            _pictureWidth = timing.VisibleW;
            _pictureHeight = timing.VisibleH;
            _first = new ushort[Lines * ClocksPerLine];
            _second = new ushort[Lines * ClocksPerLine];
            _ba = new bool[Lines * ClocksPerLine];
            Array.Fill(_first, (ushort)NoRead);
            Array.Fill(_second, (ushort)NoRead);
            Chip.Reset();
            Chip.IsLaterChip = later;
            int limit = 2 * Lines * ClocksPerLine;
            for (int i = 0; i < limit && RasterRead == StartLine; i++)
            {
                Chip.Tick();
            }
            for (int i = 0; i < limit && RasterRead != StartLine; i++)
            {
                Chip.Tick();
            }
            Line = StartLine;
            Clock = 1;
            Chip.SetMemoryFetcher(ReadInFirstHalf, ReadInSecondHalf);
            Chip.SetBusCallbacks(IsCharacterRom, ProcessorBus);

            // No document gives the registers after power-on, so no test relies on them.
            for (int register = 0; register <= SpriteColour + 7; register++)
            {
                Write(register, 0);
            }
            Write(ControlY, 0x0B);
            Write(ControlX, 0x08);
            Write(Flags, 0x0F);
        }

        /// <summary>
        /// The chip.
        /// </summary>
        internal Vic2Base Chip { get; }

        /// <summary>
        /// True for the chip with 65 clocks in a line.
        /// </summary>
        internal bool LongLine { get; }

        /// <summary>
        /// Clocks in a line.
        /// </summary>
        internal int ClocksPerLine { get; }

        /// <summary>
        /// Lines in a frame.
        /// </summary>
        internal int Lines { get; }

        /// <summary>
        /// The memory the chip sees: bits 7-0 from the memory, bits 11-8 from the colour RAM.
        /// </summary>
        internal ushort[] Memory { get; } = new ushort[0x4000];

        /// <summary>
        /// The byte on the processor's data bus.
        /// </summary>
        internal byte ProcessorByte { get; set; } = 0xFF;

        /// <summary>
        /// The line of the clock just done, counted here and not by the chip.
        /// </summary>
        internal int Line { get; private set; }

        /// <summary>
        /// The clock just done, 1 to <see cref="ClocksPerLine"/>.
        /// </summary>
        internal int Clock { get; private set; }

        /// <summary>
        /// The first thing found wrong with the reads themselves, or an empty text.
        /// </summary>
        internal string ReadFault { get; private set; } = string.Empty;

        /// <summary>
        /// The line of the picture's first row: the format of the picture, not a property of the chip.
        /// </summary>
        internal int FirstPictureLine => LongLine ? 27 : 15;

        /// <summary>
        /// The line after the picture's last row.
        /// </summary>
        internal int EndPictureLine => FirstPictureLine + _pictureHeight;

        /// <summary>
        /// The line number the chip gives in $D012 and bit 7 of $D011.
        /// </summary>
        internal int RasterRead => Peek(Raster) | ((Peek(ControlY) & 0x80) << 1);

        /// <summary>
        /// Does one clock and keeps what the chip read in it.
        /// </summary>
        internal void Tick()
        {
            _firstNow = NoRead;
            _secondNow = NoRead;
            _secondBefore = NoRead;
            int before = ((Line * ClocksPerLine) + Clock - 1);
            Clock++;
            if (Clock > ClocksPerLine)
            {
                Clock = 1;
                Line = Line + 1 == Lines ? 0 : Line + 1;
            }
            Chip.Tick();
            int now = (Line * ClocksPerLine) + Clock - 1;
            _ba[now] = Chip.BaActive;
            _second[now] = NoRead;

            // A chip may leave a first-half read that nobody needs until it is asked for the byte. The order of
            // the two halves is not known then, but only clocks 15-54 have a pointer read of their own; any other
            // second-half read seen here is the last of the clock before.
            bool asked = _firstNow == NoRead;
            byte data = Chip.FirstHalfByte();
            if (asked && _secondBefore != NoRead && Clock >= 15 && Clock <= 54)
            {
                _secondNow = _secondBefore;
                _secondBefore = NoRead;
            }
            if (_firstNow != NoRead && data != (byte)Memory[_firstNow])
            {
                Fault("the byte of the first half is not the one at $" + _firstNow.ToString("X4"));
            }
            _first[now] = (ushort)_firstNow;
            if (_secondBefore != NoRead)
            {
                if (_second[before] != NoRead)
                {
                    Fault("two reads in the second half of the clock before");
                }
                _second[before] = (ushort)_secondBefore;
            }
            if (_secondNow != NoRead)
            {
                _second[now] = (ushort)_secondNow;
            }
        }

        /// <summary>
        /// Does a number of clocks.
        /// </summary>
        /// <param name="count">
        /// How many.
        /// </param>
        internal void Ticks(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Tick();
            }
        }

        /// <summary>
        /// Runs on until a clock of a line has been done; does nothing if that is the clock just done.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        internal void RunTo(int line, int clock)
        {
            while (Line != line || Clock != clock)
            {
                Tick();
            }
        }

        /// <summary>
        /// Runs to clock 10 of line 0 of the next frame.
        /// </summary>
        internal void NextFrame()
        {
            Tick();
            RunTo(0, 10);
        }

        /// <summary>
        /// Runs through one whole frame and into the next, so that the counters, the display state and the border
        /// are what the registers now make them.
        /// </summary>
        internal void Settle()
        {
            NextFrame();
            NextFrame();
        }

        /// <summary>
        /// Writes a register.
        /// </summary>
        /// <param name="register">
        /// Its number from $D000 up.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        internal void Write(int register, int value)
        {
            Chip.Write(Base + (uint)register, (byte)value);
        }

        /// <summary>
        /// Reads a register as the processor does.
        /// </summary>
        /// <param name="register">
        /// Its number from $D000 up.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        internal byte Read(int register)
        {
            return Chip.Read(Base + (uint)register);
        }

        /// <summary>
        /// Looks at a register without changing anything.
        /// </summary>
        /// <param name="register">
        /// Its number from $D000 up.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        internal byte Peek(int register)
        {
            return Chip.PeekByte(Base + (uint)register);
        }

        /// <summary>
        /// Puts a sprite at a place.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <param name="x">
        /// X, 0 to 511.
        /// </param>
        /// <param name="y">
        /// Y, 0 to 255.
        /// </param>
        internal void PlaceSprite(int sprite, int x, int y)
        {
            Write(2 * sprite, x & 0xFF);
            Write((2 * sprite) + 1, y);
            int high = Peek(SpriteXHigh) & ~(1 << sprite);
            Write(SpriteXHigh, high | ((x >> 8) << sprite));
        }

        /// <summary>
        /// The address read in the first half of a clock when that clock was last done.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// The address, or <see cref="NoRead"/>.
        /// </returns>
        internal int FirstRead(int line, int clock)
        {
            return _first[(line * ClocksPerLine) + clock - 1];
        }

        /// <summary>
        /// The address read in the second half of a clock when that clock was last done. The clock after it must
        /// have been done too.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// The address, or <see cref="NoRead"/>.
        /// </returns>
        internal int SecondRead(int line, int clock)
        {
            return _second[(line * ClocksPerLine) + clock - 1];
        }

        /// <summary>
        /// Whether BA was low in a clock when that clock was last done.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// True for low.
        /// </returns>
        internal bool BaLow(int line, int clock)
        {
            return _ba[(line * ClocksPerLine) + clock - 1];
        }

        /// <summary>
        /// BA in the clocks of a line as text, "-" for low, so that a failure shows the whole line.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// One character for each clock.
        /// </returns>
        internal string BaOfLine(int line)
        {
            Span<char> text = stackalloc char[ClocksPerLine];
            for (int clock = 1; clock <= ClocksPerLine; clock++)
            {
                text[clock - 1] = BaLow(line, clock) ? '-' : 'H';
            }
            return new string(text);
        }

        /// <summary>
        /// Runs one whole frame and gives its picture as colour numbers.
        /// </summary>
        /// <returns>
        /// The picture.
        /// </returns>
        internal Vic2Picture Draw()
        {
            Settle();
            return Finish();
        }

        /// <summary>
        /// Runs to the end of the frame under way and gives its picture as colour numbers.
        /// </summary>
        /// <returns>
        /// The picture.
        /// </returns>
        internal Vic2Picture Finish()
        {
            NextFrame();
            uint[]? dots = Chip.GetDisplayBuffer();
            byte[] colours = new byte[_pictureWidth * _pictureHeight];
            Array.Fill(colours, NoColour);
            if (dots != null && dots.Length == colours.Length)
            {
                for (int i = 0; i < colours.Length; i++)
                {
                    colours[i] = i > 0 && dots[i] == dots[i - 1] ? colours[i - 1] : ColourNumber(dots[i]);
                }
            }
            return new Vic2Picture(colours, _pictureWidth, FirstPictureLine, LongLine ? 512 : 504);
        }

        private static byte ColourNumber(uint dot)
        {
            for (int i = 0; i < 16; i++)
            {
                if (((VicPalette.Colors[i] ^ dot) & 0x00FFFFFF) == 0)
                {
                    return (byte)i;
                }
            }
            return NoColour;
        }

        private ushort ReadInFirstHalf(ushort address)
        {
            if (address >= Memory.Length)
            {
                Fault("an address of more than 14 bits: $" + address.ToString("X4"));
                return 0;
            }
            if (_firstNow != NoRead && _firstNow != address)
            {
                Fault("two reads in the first half: $" + _firstNow.ToString("X4") + " and $" + address.ToString("X4"));
            }
            _firstNow = address;
            return Memory[address];
        }

        private ushort ReadInSecondHalf(ushort address)
        {
            if (address >= Memory.Length)
            {
                Fault("an address of more than 14 bits: $" + address.ToString("X4"));
                return 0;
            }
            if (_firstNow == NoRead)
            {
                _secondBefore = address;
            }
            else
            {
                _secondNow = address;
            }
            return Memory[address];
        }

        private bool IsCharacterRom(ushort address)
        {
            return false;
        }

        private byte ProcessorBus()
        {
            return ProcessorByte;
        }

        private void Fault(string text)
        {
            if (ReadFault.Length == 0)
            {
                ReadFault = "line " + Line + " clock " + Clock + ": " + text;
            }
        }
    }

    /// <summary>
    /// A finished picture as colour numbers, asked by sprite X and raster line.
    /// </summary>
    internal sealed class Vic2Picture
    {
        // The row begins 8 dots before X 0, in the last clock of the X count before ([B] 3.6.3).
        private const int DotsBeforeZero = 8;
        private readonly byte[] _colours;
        private readonly int _width;
        private readonly int _firstLine;
        private readonly int _xValues;

        /// <summary>
        /// Wraps the dots.
        /// </summary>
        /// <param name="colours">
        /// Colour numbers, row by row.
        /// </param>
        /// <param name="width">
        /// Dots in a row.
        /// </param>
        /// <param name="firstLine">
        /// Raster line of the first row.
        /// </param>
        /// <param name="xValues">
        /// Number of X positions that exist: 504 or 512.
        /// </param>
        internal Vic2Picture(byte[] colours, int width, int firstLine, int xValues)
        {
            _colours = colours;
            _width = width;
            _firstLine = firstLine;
            _xValues = xValues;
        }

        /// <summary>
        /// The first X shown, counted down from 0.
        /// </summary>
        internal int Left => -DotsBeforeZero;

        /// <summary>
        /// The X after the last one shown.
        /// </summary>
        internal int Right => _width - DotsBeforeZero;

        /// <summary>
        /// The colour at a dot.
        /// </summary>
        /// <param name="x">
        /// X on the scale of the sprite positions; the dots before 0 are negative.
        /// </param>
        /// <param name="line">
        /// The raster line.
        /// </param>
        /// <returns>
        /// The colour number.
        /// </returns>
        internal int At(int x, int line)
        {
            int column = x >= Right ? x - _xValues + DotsBeforeZero : x + DotsBeforeZero;
            return _colours[((line - _firstLine) * _width) + column];
        }

        /// <summary>
        /// Compares a run of dots with one colour.
        /// </summary>
        /// <param name="line">
        /// The raster line.
        /// </param>
        /// <param name="from">
        /// First X.
        /// </param>
        /// <param name="to">
        /// X after the last.
        /// </param>
        /// <param name="colour">
        /// The colour expected.
        /// </param>
        /// <returns>
        /// An empty text, or the first dot that differs.
        /// </returns>
        internal string Differs(int line, int from, int to, int colour)
        {
            for (int x = from; x < to; x++)
            {
                if (At(x, line) != colour)
                {
                    return "line " + line + " X " + x + ": colour " + At(x, line) + ", expected " + colour + "; ";
                }
            }
            return string.Empty;
        }
    }

    /// <summary>
    /// Numbers that look random and are the same in every run.
    /// </summary>
    internal sealed class Vic2Numbers
    {
        private uint _state;

        /// <summary>
        /// Starts a row of numbers.
        /// </summary>
        /// <param name="seed">
        /// Which row.
        /// </param>
        internal Vic2Numbers(int seed)
        {
            _state = ((uint)seed * 2654435761u) ^ 0x9E3779B9u;
            _state = _state == 0 ? 1 : _state;
        }

        /// <summary>
        /// The next number.
        /// </summary>
        /// <param name="below">
        /// It is smaller than this.
        /// </param>
        /// <returns>
        /// The number, 0 or more.
        /// </returns>
        internal int Next(int below)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)((_state >> 4) % (uint)below);
        }

        /// <summary>
        /// Fills a memory with 12-bit values.
        /// </summary>
        /// <param name="memory">
        /// The memory.
        /// </param>
        internal void Fill(ushort[] memory)
        {
            for (int i = 0; i < memory.Length; i++)
            {
                memory[i] = (ushort)Next(0x1000);
            }
        }
    }
}
