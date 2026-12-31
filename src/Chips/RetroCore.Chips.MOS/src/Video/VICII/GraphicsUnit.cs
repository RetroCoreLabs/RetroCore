//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.Intrinsics;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The graphics sequencer: an 8-bit pixel shifter plus the per-mode decode
    /// functions that turn shifter output + colour data into a packed pixel.
    /// </summary>
    /// <remarks>
    /// The decode functions communicate foreground/background membership through
    /// the returned pixel's alpha channel — alpha 0xFF means a foreground pixel,
    /// alpha 0 a background pixel. The colour multiplexer downstream relies on
    /// this to resolve sprite-versus-graphics priority and collisions.
    /// </remarks>
    public sealed class GraphicsUnit
    {
        /// <summary>Display mode 0-7, from the ECM/BMM/MCM bits as they are in the registers.</summary>
        public byte mode;

        // The parts of the mode as the dots see them. A register write reaches ECM and BMM in the
        // middle of a cycle (a bit that goes on two dots before one that goes off), and MCM first
        // the colours and three dots later the pairing of the dots.
        private byte _dot_mode;
        private bool _dot_pairs;

        // The mode of the registers in the cycle before, which the later chip still shows in the first dot.
        private byte _modeBefore;

        // The colours of the four dot values "00"-"11" in the current mode and colour data. Working
        // them out once per character cell instead of once per dot is what keeps the chip fast.
        private readonly uint[] _ink = new uint[4];
        private bool _inkValid;

        // True for the first dot of a pair in the multicolour modes.
        private bool _pair_start;

        private byte _xscroll;

        // Graphics byte and colour data on their way: what Next was last given, and what the shifter
        // takes at the dot XSCROLL gives in the cycle that is drawn now.
        private byte _givenByte, _comingByte;
        private ushort _givenColours, _comingColours;
        private bool _given, _coming;   // it is a cell of the 40 columns

        /// <summary>Whether the chip is of the later kind, see <see cref="Vic2Base.IsLaterChip"/>.</summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>Current pixel shifter.</summary>
        public byte shift;

        /// <summary>Current output byte (tested at bit 7).</summary>
        public byte outp;

        /// <summary>Current dot or pair of dots (bits 7 and 6), as the multicolour modes read it.</summary>
        public byte outp2;

        /// <summary>Colour data loaded from the video-matrix line buffer.</summary>
        public ushort c_data;

        /// <summary>Background colours as palette indices (for inspection).</summary>
        public byte[] bg_index = new byte[4];

        /// <summary>Background colours as packed RGBA8.</summary>
        public uint[] bg_rgba8 = new uint[4];

        /// <summary>Reset all sequencer state.</summary>
        public void Reset()
        {
            mode = 0;
            _dot_mode = 0;
            _modeBefore = 0;
            _inkValid = false;
            _xscroll = 0;
            _givenByte = 0;
            _comingByte = 0;
            _givenColours = 0;
            _comingColours = 0;
            _given = false;
            _coming = false;
            _dot_pairs = false;
            _pair_start = true;
            shift = 0;
            outp = 0;
            outp2 = 0;
            c_data = 0;
            for (int i = 0; i < 4; i++)
            {
                bg_index[i] = 0;
                bg_rgba8[i] = 0;
            }
        }

        /// <summary>
        /// Moves the sequencer on over some dots of a cycle and draws them. The shifter is loaded
        /// at the dot XSCROLL gives.
        /// </summary>
        /// <param name="first">First dot, 0-7.</param>
        /// <param name="end">The dot after the last one, 1-8.</param>
        /// <param name="picture">Receives the dots at their own index (alpha = foreground membership).</param>
        public void Draw(int first, int end, Span<uint> picture)
        {
            // A mode bit still on its way to the dots: go dot by dot. Otherwise all dots up to the load of
            // the shifter, and all from there on, are of one kind.
            bool settled = _dot_mode == mode
                && _dot_pairs == ((mode & (VicConstants.CTRL2_MCM >> 4)) != 0)
                && (!IsLaterChip || _modeBefore == mode);
            int load = _xscroll;
            if (settled && first == 0 && end == 8 && DrawCell(load, picture))
            {
                return;
            }
            while (first < end)
            {
                int stop = settled ? end : first + 1;
                if (!settled)
                {
                    if (IsLaterChip)
                    {
                        FollowModeLaterChip(first);
                    }
                    else
                    {
                        FollowMode(first);
                    }
                }
                if (first == load)
                {
                    LoadShifter();
                }
                else if (first < load && load < stop)
                {
                    stop = load;
                }
                ShiftOut(picture[first..stop]);
                first = stop;
            }
        }

        // The shifter and the colours take over the next cell; a pair of dots begins here.
        private void LoadShifter()
        {
            shift = _comingByte;
            _pair_start = true;
            // Text modes take only some bits of the colour data: the colour, and with ECM the two bits of the
            // screen code that choose the background.
            int used = (_dot_mode & BitmapMode) != 0 ? 0xFFF
                : (_dot_mode & (VicConstants.CTRL1_ECM >> 4)) != 0 ? 0xFC0
                : 0xF00;
            if (((c_data ^ _comingColours) & used) != 0)
            {
                _inkValid = false;
            }
            c_data = _comingColours;
        }

        // The dots of a whole cycle at once: those before the load in the old colours, the others in the new
        // ones. Only for dots that do not go in pairs; false when there are any.
        private bool DrawCell(int load, Span<uint> picture)
        {
            if (_dot_pairs && (ShowsPairs() || ((_dot_mode & BitmapMode) == 0 && (_comingColours & MulticolourCharacter) != 0)))
            {
                return false;
            }
            Vector256<uint> dots = default;
            int bits = shift;
            if (load != 0)
            {
                if (!_inkValid)
                {
                    MixInk();
                }
                dots = Colour(bits);
            }
            LoadShifter();
            if (!_inkValid)
            {
                MixInk();
            }
            if (load == 0)
            {
                dots = Colour(shift);
            }
            else
            {
                dots = Vector256.ConditionalSelect(Vector256.LessThan(s_places, Vector256.Create(load)).AsUInt32(),
                    dots, Colour(shift >> load));
            }
            dots.CopyTo(picture);
            _pair_start = (load & 1) == 0;
            outp = (byte)(shift << (7 - load));
            outp2 = (byte)(outp & 0x80);
            shift = (byte)(outp << 1);
            return true;
        }

        // Eight dots, the first from bit 7: a one in the colour of "10", a zero in that of "00".
        private Vector256<uint> Colour(int bits)
        {
            Vector256<uint> set = Vector256.Equals(Vector256.Create((uint)bits) & s_bits, s_bits);
            return Vector256.ConditionalSelect(set, Vector256.Create(_ink[2]), Vector256.Create(_ink[0]));
        }

        private static readonly Vector256<uint> s_bits = Vector256.Create(0x80u, 0x40u, 0x20u, 0x10u, 8u, 4u, 2u, 1u);
        private static readonly Vector256<int> s_places = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);

        private const int BitmapMode = VicConstants.CTRL1_BMM >> 4;
        private const int MulticolourCharacter = 0x800;

        // Shifts one dot out of the shifter for each place in the run. Zeros follow behind the last one.
        private void ShiftOut(Span<uint> run)
        {
            if (!_inkValid)
            {
                MixInk();
            }
            uint[] ink = _ink;
            int bits = shift;
            if (_dot_pairs && ShowsPairs())
            {
                int pair = outp2 >> 6;
                bool begins = _pair_start;
                for (int i = 0; i < run.Length; i++)
                {
                    if (begins)
                    {
                        pair = (bits >> 6) & 3;
                    }
                    begins = !begins;
                    run[i] = ink[pair];
                    outp = (byte)bits;
                    bits <<= 1;
                }
                _pair_start = begins;
                outp2 = (byte)(pair << 6);
            }
            else
            {
                for (int i = 0; i < run.Length; i++)
                {
                    run[i] = ink[(bits >> 6) & 2];
                    outp = (byte)bits;
                    bits <<= 1;
                }
                _pair_start ^= (run.Length & 1) != 0;
                outp2 = (byte)(outp & 0x80);
            }
            shift = (byte)bits;
        }

        // In a multicolour bitmap all dots go in pairs, in multicolour text only those of a character whose
        // colour has its bit 3 set ("vic-ii.txt" 3.7.3.2 and 3.7.3.4).
        private bool ShowsPairs()
        {
            return (_dot_mode & BitmapMode) != 0 || (c_data & MulticolourCharacter) != 0;
        }

        // Works out the colour of each pair of bits at the top of the shifter. Where the mode looks at one bit
        // only, the two pairs with the same first bit get the same colour.
        private void MixInk()
        {
            byte dot = outp;
            byte pair = outp2;
            for (int bits = 0; bits < 4; bits++)
            {
                outp = (byte)(bits << 6);
                outp2 = outp;
                _ink[bits] = Decode();
            }
            outp = dot;
            outp2 = pair;
            _inkValid = true;
        }

        /// <summary>Background colours changed: the colours of the dots must be worked out again.</summary>
        public void ColoursChanged()
        {
            _inkValid = false;
        }

        // Brings the mode bits of the registers to the dots, each at its own dot of the cycle: any
        // bit that goes on at dot 4, MCM going off at dot 4 too, ECM going off at dot 6. BMM goes
        // off at dot 5 when ECM or MCM is on, and at dot 6 when both are off. The pairing of dots
        // follows MCM at dot 7. While ECM is on, MCM goes off one dot later in both places.
        //
        // "vic-ii.txt" does not give these dots. They are read off the reference pictures of the
        // videomode, modesplit and vicii_timing programs in the C64 test collection, which were
        // matched against a real 6569. The pictures of videomode-v and -w show BMM going off one
        // dot later than videomode-y and modesplit do for the very same change of mode; photos of
        // a 6569R1 and a 6569R5 have it at dot 5 in all four.
        private void FollowMode(int dot)
        {
            const int Multicolour = VicConstants.CTRL2_MCM >> 4;
            const int Bitmap = VicConstants.CTRL1_BMM >> 4;
            const int ExtendedColour = VicConstants.CTRL1_ECM >> 4;

            int before = _dot_mode;
            int now = before;
            int ending = before & ~mode;
            switch (dot)
            {
                case 0:
                    // The pairs that ECM kept one dot longer.
                    _dot_pairs &= (_modeBefore & Multicolour) != 0;
                    break;
                case 4:
                    now |= mode;
                    if ((now & ExtendedColour) == 0)
                    {
                        now &= ~(ending & Multicolour);
                    }
                    break;
                case 5:
                    if ((before & (ExtendedColour | Multicolour)) != 0)
                    {
                        now &= ~(ending & Bitmap);
                    }
                    now &= ~(ending & Multicolour);
                    break;
                case 6:
                    now = mode;
                    break;
                case 7:
                    FollowPairs((mode & Multicolour) != 0, (before & ExtendedColour) != 0);
                    break;
            }
            if (now != before)
            {
                _dot_mode = (byte)now;
                _inkValid = false;
            }
        }

        // When the pairing goes on, the next dot counts as the second one of a pair.
        private void FollowPairs(bool pairs, bool keepOneDot)
        {
            if (pairs && !_dot_pairs)
            {
                _dot_pairs = true;
                _pair_start = false;
            }
            else if (!pairs && !keepOneDot)
            {
                _dot_pairs = false;
            }
        }

        // The same for the 8565. MCM reaches the colours at dot 4 and the pairing at dot 7, as in the 6569. ECM
        // and BMM come at the next cycle: at its dot 0 when they go on, at its dot 1 when they go off.
        //
        // Measured on captures of a real 8565R2 (videomode and modesplit programs of the C64 test
        // collection): eight changes to "on" at dot 0.0, give or take 0.1, and thirty to "off" at dot 1.2 on
        // average. The reference pictures of the collection have about half of the latter at dot 0.
        private void FollowModeLaterChip(int dot)
        {
            const byte Matrix = (VicConstants.CTRL1_ECM | VicConstants.CTRL1_BMM) >> 4;
            const byte Multicolour = VicConstants.CTRL2_MCM >> 4;

            byte before = _dot_mode;
            switch (dot)
            {
                case 0:
                    _dot_mode |= (byte)(_modeBefore & Matrix);
                    break;
                case 1:
                    _dot_mode &= (byte)(_modeBefore | Multicolour);
                    break;
                case 4:
                    _dot_mode = (byte)((_dot_mode & Matrix) | (mode & Multicolour));
                    break;
                case 7:
                    bool pairs = (mode & Multicolour) != 0;
                    if (pairs && !_dot_pairs)
                    {
                        _pair_start = false;
                    }
                    _dot_pairs = pairs;
                    break;
            }
            if (_dot_mode != before)
            {
                _inkValid = false;
            }
        }

        /// <summary>
        /// Takes in the data for the cycle after the next one. Outside the 40 columns, and while
        /// the vertical border is closed, the sequencer is fed zeros.
        /// </summary>
        /// <param name="open">True inside the 40 columns with the vertical border open.</param>
        /// <param name="display">True in display state, false in idle state.</param>
        /// <param name="g_data">Byte read by the latest g-access.</param>
        /// <param name="xscroll">Horizontal scroll value (0-7).</param>
        /// <param name="vm">Video matrix line with the colour data.</param>
        public void Next(bool open, bool display, byte g_data, byte xscroll, VideoMatrix vm)
        {
            _comingByte = _givenByte;
            _comingColours = _givenColours;
            _coming = _given;
            _given = open;
            _givenByte = open ? g_data : (byte)0;
            // Behind the 40 columns only the zeros go on coming, at the dot of the last cell. The colours of that
            // cell stay, and a new XSCROLL waits for the next line: the border-bm and vicii_reg_timing programs
            // open the border there and show it.
            if (open)
            {
                // The g-access has moved VMLI on to the next cell already. In idle state there is no colour
                // data: all of its bits count as 0 ("vic-ii.txt" 3.7.3.9).
                _givenColours = display ? vm.line[(vm.vmli - 1) & 0x3F] : (ushort)0;
            }
            if (_coming)
            {
                _xscroll = xscroll;
            }
            _modeBefore = mode;
        }

        /// <summary>Decodes the current dot in the mode it is drawn in.</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        private uint Decode()
        {
            switch (_dot_mode)
            {
                case 0: return DecodeMode0();
                case 1: return DecodeMode1();
                case 2: return DecodeMode2();
                case 3: return DecodeMode3();
                case 4: return DecodeMode4();
                // The three invalid modes show black, but their dots still count as foreground or
                // background for the sprites ("vic-ii.txt" 3.7.3.6-3.7.3.8).
                case 5: return DecodeMode1() & 0xFF000000;
                case 6: return DecodeMode2() & 0xFF000000;
                default: return DecodeMode3() & 0xFF000000;
            }
        }

        /// <summary>Decode one pixel in mode 0 (standard text).</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        public uint DecodeMode0()
        {
            if ((outp & 0x80) != 0)
            {
                return VicPalette.Colors[(c_data >> 8) & 0xF]; // foreground (alpha set)
            }
            return bg_rgba8[0]; // background (alpha clear)
        }

        /// <summary>Decode one pixel in mode 1 (multicolour text).</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        public uint DecodeMode1()
        {
            // Only seven colours in multicolour mode.
            uint fg = VicPalette.Colors[(c_data >> 8) & 0x7];

            if ((c_data & (1 << 11)) != 0)
            {
                byte bits = (byte)((outp2 >> 6) & 3);  // outp2 updates every 2 ticks

                // Half-resolution multicolour char:
                //   "00": Background colour 0 ($d021) (alpha clear)
                //   "01": Background colour 1 ($d022) (alpha clear)
                //   "10": Background colour 2 ($d023) (alpha set)
                //   "11": Colour from bits 8-10 of c-data (alpha set)
                if (bits == 3)
                {
                    return fg;
                }
                return bg_rgba8[bits];
            }

            if ((outp & 0x80) != 0) // standard text char, but only 7 foreground colours
            {
                return fg;
            }
            return bg_rgba8[0];
        }

        /// <summary>Decode one pixel in mode 2 (standard bitmap).</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        public uint DecodeMode2()
        {
            if ((outp & 0x80) != 0)
            {
                return VicPalette.Colors[(c_data >> 4) & 0xF]; // foreground pixel
            }
            // background pixel (alpha must be clear for the multiplexer)
            return VicPalette.Colors[c_data & 0xF] & 0x00FFFFFF;
        }

        /// <summary>Decode one pixel in mode 3 (multicolour bitmap).</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        public uint DecodeMode3()
        {
            byte bits = outp2; // outp2 updates every 2 ticks

            // Half-resolution multicolour bitmap:
            //   "00": Background colour 0 ($d021) (alpha clear)
            //   "01": Colour from bits 4-7 of c-data (alpha clear)
            //   "10": Colour from bits 0-3 of c-data (alpha set)
            //   "11": Colour from bits 8-11 of c-data (alpha set)
            switch ((bits >> 6) & 3)
            {
                case 0: return bg_rgba8[0];
                case 1: return VicPalette.Colors[(c_data >> 4) & 0xF] & 0x00FFFFFF;
                case 2: return VicPalette.Colors[c_data & 0xF];
                default: return VicPalette.Colors[(c_data >> 8) & 0xF];
            }
        }

        /// <summary>Decode one pixel in mode 4 (extended colour text).</summary>
        /// <returns>Packed pixel (alpha = foreground membership).</returns>
        public uint DecodeMode4()
        {
            if ((outp & 0x80) != 0)
            {
                return VicPalette.Colors[(c_data >> 8) & 0xF]; // foreground (bits 8-11 of c_data)
            }
            // background colour selected by bits 6 and 7 of c_data; always background, also for
            // $D023 and $D024, which count as foreground in the multicolour modes
            return bg_rgba8[(c_data >> 6) & 3] & 0x00FFFFFF;
        }

        /// <summary>
        /// Recompute the display mode (0-7) from the ECM/BMM (ctrl_1) and MCM
        /// (ctrl_2) bits.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        /// <param name="ctrl_2">Control register 2 ($D016).</param>
        public void UpdateMode(byte ctrl_1, byte ctrl_2)
        {
            mode = (byte)(((ctrl_1 & (VicConstants.CTRL1_ECM | VicConstants.CTRL1_BMM)) | (ctrl_2 & VicConstants.CTRL2_MCM)) >> 4);
        }
    }
}
