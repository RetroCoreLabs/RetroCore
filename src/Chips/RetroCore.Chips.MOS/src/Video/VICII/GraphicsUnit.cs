//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
        /// <summary>True while g-accesses are happening (display state).</summary>
        public bool enabled;

        /// <summary>Display mode 0-7, precomputed from the ECM/BMM/MCM bits.</summary>
        public byte mode;

        /// <summary>Pixel counter (0..8) gating shifter reloads.</summary>
        public byte count;

        /// <summary>Current pixel shifter.</summary>
        public byte shift;

        /// <summary>Current output byte (tested at bit 7).</summary>
        public byte outp;

        /// <summary>Current output byte at half frequency (bits 7 and 6).</summary>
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
            enabled = false;
            mode = 0;
            count = 0;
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
        /// Tick the sequencer one pixel: decrement the counter, reload the shifter
        /// from the latest g-access byte when it hits 0, and shift left.
        /// </summary>
        /// <param name="vm">Video-matrix buffer (for the next colour data).</param>
        /// <param name="g_data">The latest g-access data byte.</param>
        public void Tick(VideoMatrix vm, byte g_data)
        {
            if (count == 0)
            {
                count = 7;
                shift |= g_data;
                c_data = (ushort)(enabled ? vm.line[vm.vmli] : 0);
            }
            else
            {
                count--;
            }
            outp = shift;
            if (0 != (count & 1))
            {
                outp2 = shift;
            }
            shift <<= 1;
        }

        /// <summary>
        /// Start (rewind) the sequencer at the first g-access, delaying it by the
        /// XSCROLL value.
        /// </summary>
        /// <param name="xscroll">Horizontal scroll value (0-7).</param>
        public void Rewind(byte xscroll)
        {
            count = xscroll;
            shift = 0;
            outp = 0;
            outp2 = 0;
            c_data = 0;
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
            // background colour selected by bits 6 and 7 of c_data
            return bg_rgba8[(c_data >> 6) & 3];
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
