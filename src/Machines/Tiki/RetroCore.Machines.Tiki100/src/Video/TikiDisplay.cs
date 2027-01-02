//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Tiki100.Video
{
    /// <summary>
    /// The screen of the Tiki-100: 32 KB of memory, two counters, a shift register and a palette of 16 colours, all in TTL chips.
    /// </summary>
    /// <remarks>
    /// Source: KONTIKI-100 Teknisk beskrivelse, rev. C, Tiki Data 1984. "Manual" below is its text,
    /// "Drawing" its circuit drawings: page 2.9 (video RAM and its addresses) and page 2.11 (counters,
    /// shift register and palette).
    ///
    /// The beam. The crystal gives 20.01782 MHz (parts list, Manual page 3.7), one period for the smallest dot.
    /// Sixteen dots are one word time. A line is 80 word times, 64 with a picture and 16 dark; a picture is
    /// 312 lines, 256 with a picture and 56 dark (Drawing page 2.11; Manual page 1.34, figure 4.3). The text
    /// on Manual page 1.32 says 65 dark lines, which does not fit the 3.6 ms of the figure nor the drawing.
    ///
    /// Dots. Each word time two bytes go into a shift register, the byte at the even address first, and come
    /// out lowest bit first (Manual page 1.32, Drawing page 2.11). A holding register takes the 4 lowest bits
    /// and its output is the palette entry. The mode says how often it is loaded:
    ///  - 00 and 01: on every dot, 1024 dots on a line
    ///  - 10: on every second dot, 512 on a line
    ///  - 11: on every fourth dot, 256 on a line
    /// It always takes 4 bits. So in the first two modes the next dots give the upper bits of the entry, and a
    /// program that wants 2 or 4 colours has to fill all 16 entries to match. The printed table of modes
    /// on Manual page 1.30 is off by one; the drawing agrees with the correction written beside it.
    ///
    /// Not known from any document: what the palette holds when the power comes on. Here every entry is then FF, black.
    /// </remarks>
    [Chip(50, Name = "TIKI-100 Video Logic", Description = "Discrete TTL graphics logic with 32 kB VRAM, hardware vertical scrolling, 256-colour palette; 1024×256 @1bpp, 512×256 @2bpp, 256×256 @4bpp", Manufacturer = "Tiki Data", PartNumber = "-", Year = 1984)]
    [ChipIndirectRegisterMap(typeof(TikiDisplayRegister))]
    public class TikiDisplay : DisplayChipBase, IIndirectRegisterFile
    {
        private const int DotsPerLine = 1024;
        private const int PictureLines = 256;
        private const int BytesPerLine = 128;
        private const int LineMask = PictureLines - 1;
        private const uint AddressMask = (PictureLines * BytesPerLine) - 1;
        private const int PaletteSize = 16;

        // The beam, counted in word times along a line and in lines down the picture (Drawing page 2.11).
        private const int DotsPerWord = 16;
        private const int PictureWords = 64;
        private const int LinePulseStart = 66;
        private const int LinePulseEnd = 72;
        private const int WordsPerLine = 80;
        private const int PicturePulseStart = PictureLines + 20;
        private const int PicturePulseEnd = PictureLines + 24;
        private const int LinesPerPicture = PictureLines + 56;

        // Tick is called once for each period of the 4 MHz processor clock. In that time the beam moves
        // CrystalHz / ProcessorHz dots. Both numbers are divided by 10 to keep the sum small.
        private const long CrystalHz = 20_017_820;
        private const long ProcessorHz = 4_000_000;
        private const int StepPerTick = (int)(CrystalHz / 10);
        private const int StepPerWord = (int)(ProcessorHz / 10) * DotsPerWord;

        // Mode register, port 0C (Manual page 1.30).
        private const byte PaletteWriteBit = 0x80;
        private const byte EntryMask = 0x0F;
        private const int ModeShift = 4;
        private const int ModeMask = 0x03;
        private const int Mode512 = 2;
        private const int Mode256 = 3;

        // First number of the 16 colours in the register view of the debugger.
        private const int FirstColourRegister = (int)TikiDisplayRegister.Color0;

        private const byte PowerOnColour = 0xFF;

        // The colour on the screen for each of the 256 colour bytes.
        private static readonly uint[] s_argbOfColour = BuildColours();

        private readonly byte[] _videoRam;
        private readonly byte[] _paletteBytes = new byte[PaletteSize];
        private readonly uint[] _paletteArgb = new uint[PaletteSize];
        private readonly uint[] _picture = new uint[DotsPerLine * PictureLines];

        private byte _modeRegister;
        private byte _colourRegister;
        private byte _scrollRegister;

        // Where the beam is: the word time in the line, the line, and how far it is into the word time.
        private int _word;
        private int _line;
        private int _steps;

        /// <summary>
        /// Makes the screen with empty memory and a black palette, the beam at the top left.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the video memory as the processor sees it.
        /// </param>
        /// <param name="length">
        /// Size of the video memory in bytes: 32 KB.
        /// </param>
        /// <param name="name">
        /// Name for logs and for the debugger.
        /// </param>
        public TikiDisplay(uint startAddress, uint length, string name) : base(startAddress, length, name)
        {
            _videoRam = new byte[PictureLines * BytesPerLine];
            for (int entry = 0; entry < PaletteSize; entry++) SetPaletteEntry(entry, PowerOnColour);
            _picture.AsSpan().Fill(s_argbOfColour[PowerOnColour]);
            _displayBuffer = _picture;

            _capabilities.Width = DotsPerLine;
            _capabilities.Height = PictureLines;
            _capabilities.XFactor = 1;
            _capabilities.YFactor = 2;
            _capabilities.ScaleFactor = 1;
            _capabilities.RefreshRate = (double)CrystalHz / (WordsPerLine * DotsPerWord * LinesPerPicture);
            _capabilities.CrystalHz = CrystalHz;
            _capabilities.ColorDepth = PaletteSize;
            _capabilities.DisplayName = "TIKI-100 Video Logic";
            _capabilities.Type = DisplayType.Primary;
            _capabilities.IsActive = true;
            _capabilities.Priority = 100;
            _capabilities.RenderingMode = DisplayRenderingMode.Pixel;
            _capabilities.SupportedVideoModes = new string[]
            {
                "1024×256 HiRes (2 colour)",
                "512×256 MedRes (4 colour)",
                "256×256 LoRes (16 colour)",
            };
        }

        /// <summary>
        /// How many times the mode register was written.
        /// </summary>
        public long ModeRegisterWriteCount { get; private set; }

        /// <summary>
        /// How many times the colour register was written.
        /// </summary>
        public long PaletteWriteCount { get; private set; }

        /// <summary>
        /// How many bytes were written to the video memory.
        /// </summary>
        public long VramWriteCount { get; private set; }

        /// <summary>
        /// How many times a colour went into the palette. That is once a line while bit 7 of the mode register is 1.
        /// </summary>
        public long PaletteApplyCount { get; private set; }

        /// <summary>
        /// Takes a write to the mode register, ports 0C to 0F.
        /// </summary>
        /// <param name="mode">
        /// Bits 0 to 3 the palette entry, bits 4 and 5 the mode, bit 7 "write the palette" (Manual page 1.30).
        /// </param>
        public void SetVideoMode(byte mode)
        {
            _modeRegister = mode;
            ModeRegisterWriteCount++;
        }

        /// <summary>
        /// Takes a write to the colour register, ports 14 and 15. The colour waits there until the end of a line with bit 7 of the mode register set.
        /// </summary>
        /// <param name="colour">
        /// Bits 5 to 7 red, 2 to 4 green, 0 and 1 blue (Manual page 1.28); 0 is full light.
        /// </param>
        public void WritePaletteRegister(byte colour)
        {
            _colourRegister = colour;
            PaletteWriteCount++;
        }

        /// <summary>
        /// Takes the scroll value, which port A of the sound chip holds (Manual page 1.30).
        /// </summary>
        /// <param name="scrollValue">
        /// The number of lines added to the line address.
        /// </param>
        public void WriteScrollRegister(byte scrollValue) => _scrollRegister = scrollValue;

        /// <summary>
        /// Moves the beam on by one period of the 4 MHz processor clock, about five dots.
        /// </summary>
        public override void Tick()
        {
            _steps += StepPerTick;
            if (_steps < StepPerWord) return;
            _steps -= StepPerWord;
            EndWordTime();
        }

        /// <summary>
        /// The picture, 1024 places wide and 256 lines high in every mode. A dot of the 512 mode fills 2 places and one of the 256 mode 4.
        /// </summary>
        /// <returns>
        /// The dots from the top left, one number each: FF, red, green, blue.
        /// </returns>
        public override uint[] GetDisplayBuffer() => _picture;

        /// <summary>
        /// Sets the scroll value to 0. Memory, palette and the other two registers stay as they are.
        /// </summary>
        /// <remarks>
        /// On the drawings (pages 2.9 and 2.11) the reset line reaches none of those chips; it does reach
        /// the sound chip that holds the scroll value.
        /// </remarks>
        public override void Reset() => _scrollRegister = 0;

        /// <summary>
        /// Reads a byte of video memory for the processor.
        /// </summary>
        /// <param name="address">
        /// The address. The scroll value is added to its line part, as for the beam (Manual page 1.31, figure 4.2).
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte Read(uint address) => _videoRam[Scrolled(address)];

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <summary>
        /// Writes a byte of video memory for the processor.
        /// </summary>
        /// <param name="address">
        /// The address, scrolled as for a read.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public override void Write(uint address, byte value)
        {
            _videoRam[Scrolled(address)] = value;
            VramWriteCount++;
        }

        /// <summary>
        /// Shows a register to the debugger. A program cannot read any of them.
        /// </summary>
        /// <param name="channel">
        /// Always 0: there is one set of registers.
        /// </param>
        /// <param name="registerIndex">
        /// A number from <see cref="TikiDisplayRegister"/>.
        /// </param>
        /// <returns>
        /// The register as written, or 0 when there is none of that number.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            if (registerIndex >= FirstColourRegister && registerIndex < FirstColourRegister + PaletteSize)
            {
                return _paletteBytes[registerIndex - FirstColourRegister];
            }

            return (TikiDisplayRegister)registerIndex switch
            {
                TikiDisplayRegister.Mode => _modeRegister,
                TikiDisplayRegister.Palette => _colourRegister,
                TikiDisplayRegister.Scroll => _scrollRegister,
                _ => 0,
            };
        }

        // The word time is over: its dots are on the screen and the counters go on.
        private void EndWordTime()
        {
            if (_word < PictureWords && _line < PictureLines) DrawWord();
            _word++;
            switch (_word)
            {
                case PictureWords:
                    NextLine();
                    break;
                case LinePulseStart:
                    HSync(true);
                    break;
                case LinePulseEnd:
                    HSync(false);
                    break;
                case WordsPerLine:
                    // One pulse starts the horizontal counter again and writes the palette (Manual page 1.33).
                    _word = 0;
                    if ((_modeRegister & PaletteWriteBit) != 0)
                    {
                        SetPaletteEntry(_modeRegister & EntryMask, _colourRegister);
                        PaletteApplyCount++;
                    }

                    break;
            }
        }

        // The vertical counter steps when the horizontal one passes 64 (Manual page 1.32).
        private void NextLine()
        {
            _line++;
            switch (_line)
            {
                case PictureLines:
                    RecordFrameRendered();
                    HasFrame();
                    break;
                case PicturePulseStart:
                    VSync(true);
                    break;
                case PicturePulseEnd:
                    VSync(false);
                    break;
                case LinesPerPicture:
                    _line = 0;
                    break;
            }
        }

        // Puts the 16 dots of this word time in the picture.
        private void DrawWord()
        {
            int cell = (((_line + _scrollRegister) & LineMask) * BytesPerLine) + (_word * 2);

            // The bits that come into the shift register behind the word are bit 1 of the horizontal
            // address, which is one word ahead by now (Drawing page 2.11, serial input of U102).
            int behind = (((_word + 1) >> 1) & 1) * 0b111;
            int bits = _videoRam[cell] | (_videoRam[cell + 1] << 8) | (behind << DotsPerWord);

            int firstDot = (_line * DotsPerLine) + (_word * DotsPerWord);
            Span<uint> dots = _picture.AsSpan(firstDot, DotsPerWord);
            uint[] palette = _paletteArgb;
            switch ((_modeRegister >> ModeShift) & ModeMask)
            {
                case Mode256:
                    for (int dot = 0; dot < dots.Length; dot += 4)
                    {
                        dots.Slice(dot, 4).Fill(palette[bits & EntryMask]);
                        bits >>= 4;
                    }

                    break;
                case Mode512:
                    for (int dot = 0; dot < dots.Length; dot += 2)
                    {
                        dots.Slice(dot, 2).Fill(palette[bits & EntryMask]);
                        bits >>= 2;
                    }

                    break;
                default:
                    for (int dot = 0; dot < dots.Length; dot++)
                    {
                        dots[dot] = palette[bits & EntryMask];
                        bits >>= 1;
                    }

                    break;
            }
        }

        // The adders for the scroll value stand behind the switch between beam and processor, so they
        // move the processor's addresses as well (Manual page 1.31, figure 4.2).
        private uint Scrolled(uint address) => (address + ((uint)_scrollRegister * BytesPerLine)) & AddressMask;

        private void SetPaletteEntry(int entry, byte colour)
        {
            _paletteBytes[entry] = colour;
            _paletteArgb[entry] = s_argbOfColour[colour];
        }

        // The palette chips turn their outputs round and the register behind them does not (Drawing page
        // 2.11), so a 1 is dark. Resistors add the bits of a colour up by weight (Manual page 1.35).
        private static uint[] BuildColours()
        {
            uint[] colours = new uint[256];
            for (int colour = 0; colour < colours.Length; colour++)
            {
                int light = ~colour;
                uint red = Level((light >> 5) & 7, 7);
                uint green = Level((light >> 2) & 7, 7);
                uint blue = Level(light & 3, 3);
                colours[colour] = 0xFF000000u | (red << 16) | (green << 8) | blue;
            }

            return colours;
        }

        // A step of a colour as a number from 0 to 255, rounded to the nearest.
        private static uint Level(int step, int steps) => (uint)(((step * 255 * 2) + steps) / (steps * 2));
    }
}
