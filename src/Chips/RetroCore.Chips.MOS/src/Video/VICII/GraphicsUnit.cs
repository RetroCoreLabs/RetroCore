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

        // Graphics and colour data on their way to the shifter, one cycle apart.
        private byte _g_next, _g_after;
        private ushort _c_next, _c_after;
        private byte _xscroll;
        private byte _column;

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
            _dot_pairs = false;
            _inkValid = false;
            _pair_start = false;
            _g_next = 0;
            _g_after = 0;
            _c_next = 0;
            _c_after = 0;
            _xscroll = 0;
            _column = 0;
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
            // Almost always the dots already are in the mode of the registers, and then no dot of the
            // cycle changes it (FollowMode).
            if (first == 0 && end == 8 && _dot_mode == mode && _modeBefore == mode)
            {
                _dot_pairs = (mode & (VicConstants.CTRL2_MCM >> 4)) != 0;
                if (_xscroll > 0)
                {
                    DrawRun(0, _xscroll, picture);
                }
                LoadShifter();
                DrawRun(_xscroll, 8, picture);
                return;
            }
            for (int dot = first; dot < end; dot++)
            {
                if (IsLaterChip)
                {
                    FollowModeLaterChip(dot);
                }
                else
                {
                    FollowMode(dot);
                }
                int value = NextDot(dot);
                if (!_inkValid)
                {
                    MixInk();
                }
                picture[dot] = _ink[value];
            }
            if (end == 8)
            {
                _modeBefore = mode;
            }
        }

        // Draws dots between which neither the mode nor the data change: what FollowMode and NextDot do
        // for each of them, with the questions that have one answer for all asked once.
        private void DrawRun(int first, int end, Span<uint> picture)
        {
            if (!_inkValid)
            {
                MixInk();
            }
            bool pairData = HasPairData;
            if (_dot_pairs && pairData)
            {
                for (int dot = first; dot < end; dot++)
                {
                    if (_pair_start)
                    {
                        outp2 = shift;
                    }
                    shift <<= 1;
                    _pair_start = !_pair_start;
                    picture[dot] = _ink[outp2 >> 6];
                }
            }
            else
            {
                byte set = SetDot(pairData);
                uint on = _ink[set >> 6];
                uint off = _ink[0];
                int bits = shift;
                for (int dot = first; dot < end; dot++)
                {
                    picture[dot] = (bits & 0x80) != 0 ? on : off;
                    bits <<= 1;
                }
                // The last dot drawn has just moved out of bit 7.
                outp2 = (bits & 0x100) != 0 ? set : (byte)0;
                shift = (byte)bits;
                _pair_start ^= ((end - first) & 1) != 0;
            }
            outp = (byte)(outp2 & 0x80);
        }

        /// <summary>Background colours changed: the colours of the dots must be worked out again.</summary>
        public void ColoursChanged()
        {
            _inkValid = false;
        }

        private void MixInk()
        {
            byte pair = outp2;
            for (int value = 0; value < 4; value++)
            {
                outp2 = (byte)(value << 6);
                outp = (byte)(outp2 & 0x80);
                _ink[value] = Decode();
            }
            outp2 = pair;
            outp = (byte)(pair & 0x80);
            _inkValid = true;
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
            const byte Extended = VicConstants.CTRL1_ECM >> 4;
            const byte Matrix = (VicConstants.CTRL1_ECM | VicConstants.CTRL1_BMM) >> 4;
            const byte Multicolour = VicConstants.CTRL2_MCM >> 4;

            byte before = _dot_mode;
            bool late = (_dot_mode & Extended) != 0;
            switch (dot)
            {
                case 0:
                    _dot_pairs = (_dot_mode & Multicolour) != 0;
                    break;
                case 4:
                    _dot_mode |= mode;
                    if (!late)
                    {
                        _dot_mode &= (byte)(mode | Matrix);
                    }
                    break;
                case 5:
                    _dot_mode &= (byte)(mode | Matrix);
                    if ((_dot_mode & (Extended | Multicolour)) != 0)   // BMM alone waits for dot 6
                    {
                        _dot_mode &= (byte)(mode | Multicolour | Extended);
                    }
                    break;
                case 6:
                    _dot_mode &= (byte)(mode | Multicolour);
                    break;
                case 7:
                    bool pairs = (_dot_mode & Multicolour) != 0;
                    if (pairs && !_dot_pairs)
                    {
                        _pair_start = false;
                    }
                    _dot_pairs = pairs || (_dot_pairs && late);
                    break;
            }
            if (_dot_mode != before)
            {
                _inkValid = false;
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

        private void LoadShifter()
        {
            shift = _g_next;
            if (c_data != _c_next)
            {
                c_data = _c_next;
                _inkValid = false;
            }
            _pair_start = true;
        }

        // Pairs are used in bitmap modes, and in text modes for characters with colour bit 3.
        private bool HasPairData => (_dot_mode & (VicConstants.CTRL1_BMM >> 4)) != 0 || (c_data & 0x0800) != 0;

        // What a set single dot reads as, in bits 7 and 6: "11", but "10" for pair data while the colours
        // are already multicolour and the dots are not yet paired.
        private byte SetDot(bool pairData) => (byte)(!_dot_pairs && pairData ? 0x80 : 0xC0);

        // The value of the next dot: 0-3 for a pair, 0 or 3 for a single dot.
        private int NextDot(int dot)
        {
            if (dot == _xscroll)
            {
                LoadShifter();
            }

            bool pairData = HasPairData;
            if (_dot_pairs && pairData)
            {
                if (_pair_start)
                {
                    outp2 = shift;
                }
            }
            else
            {
                outp2 = (shift & 0x80) != 0 ? SetDot(pairData) : (byte)0;
            }
            outp = (byte)(outp2 & 0x80);

            shift <<= 1;
            _pair_start = !_pair_start;
            return outp2 >> 6;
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
            _g_next = _g_after;
            _c_next = _c_after;
            if (!open)
            {
                _g_after = 0;
                _column = 0;
                return;
            }
            _g_after = g_data;
            _xscroll = xscroll;
            if (display)
            {
                _c_after = vm.line[_column];
                _column = (byte)((_column + 1) & 0x3F);
            }
            else
            {
                _c_after = 0;
            }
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
