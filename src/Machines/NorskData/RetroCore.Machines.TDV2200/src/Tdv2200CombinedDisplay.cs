//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The one picture of the TDV 2200/9 S: the main board's text screen with the TD720 graphics
    /// board's dots overlaid (a dot is lit when either picture lights it).
    /// </summary>
    /// <remarks>
    /// <para><b>What is decided and what is assumed</b></para>
    /// Facts and assumptions:
    ///  - Overlaid: Ronny's choice, 2026-12-05. The firmware itself erases the text screen on ESC
    ///    FF in graphics mode (board code 84h, main board U32 9754), so a chart is not drawn over a
    ///    form.
    ///  - Graphics dot X is picture-memory column X + offset, the offset the firmware keeps in
    ///    F2BB (plot routine 09DC, 09EE). Its start-up picks one of three timing sets (table 0E4C)
    ///    and each set pairs an offset with the display chip's horizontal sync position (R2):
    ///    R2 19h with 33, 17h with 11, 18h with 19. The sync position is where the hardware puts the
    ///    picture sideways, so the offset is taken from R2 here, as the screen would show it. Dot
    ///    lines 0-335 from the top. Before the firmware has set R2 to one of the three (start-up,
    ///    when it also blanks the picture), no dots are drawn; frames like that are counted in
    ///    UnknownSyncFrames.
    ///  - ASSUMED, not known (BUGS.md): the two pictures share their top-left corner, one graphics
    ///    dot per text dot, and the graphics dots use the text's foreground colour. No schematic
    ///    or photo of the mixing is available.
    ///  - Graphics latch bit 5 and port 60 bit 3 are not acted on here: what they do to the video
    ///    is a guess (facts file).
    /// </remarks>
    // The picture of two boards as one, not a chip: no maker, part number or year is stated.
    // No document tells how the terminal mixes the two pictures: the text rests on the code and the remarks.
    [Chip(0,
        Name = "Screen (text and graphics)",
        Description = "The one picture of the TDV 2200/9 S: the text of the main board with the dots of the TD720 graphics board over it.")]
    public sealed class Tdv2200CombinedDisplay : IDisplayChip
    {
        private readonly TdvDisplay _text;
        private readonly Td720Memory _picture;
        private readonly MC6845CRTC? _crtc;
        private long _unknownSyncFrames;
        private readonly uint[] _pixels = new uint[PixelWidth * PixelHeight];
        private DisplayCapabilities _capabilities;

        /// <summary>
        /// Width of the combined frame: the 720 graphics dots.
        /// </summary>
        public const int PixelWidth = 720;

        /// <summary>
        /// Height of the combined frame: the text screen's 350 lines.
        /// </summary>
        public const int PixelHeight = TdvDisplay.PixelHeight;

        /// <summary>
        /// Graphics dots across.
        /// </summary>
        public const int GraphicsWidth = 720;

        /// <summary>
        /// Graphics dot lines.
        /// </summary>
        public const int GraphicsHeight = 336;

        /// <summary>
        /// Creates the combined picture.
        /// </summary>
        /// <param name="text">
        /// The main board's text display.
        /// </param>
        /// <param name="picture">
        /// The graphics board's memory, or null when the board is not fitted.
        /// </param>
        /// <param name="crtc">
        /// The graphics board's display chip, or null when the board is not fitted.
        /// </param>
        public Tdv2200CombinedDisplay(TdvDisplay text, Td720Memory? picture, MC6845CRTC? crtc)
        {
            _text = text ?? throw new ArgumentNullException(nameof(text));
            _picture = picture!;
            _crtc = crtc;
            _capabilities = text.Capabilities;
            _capabilities.Width = PixelWidth;
            _capabilities.Height = PixelHeight;
            _capabilities.DisplayName = "TDV 2200/9 S display";
            _capabilities.VideoMode = "80 x 25 text with 720 x 336 graphics";
        }

        /// <summary>
        /// Chip name.
        /// </summary>
        public string Name => "TDV 2200/9 S display";

        /// <summary>
        /// Chip type.
        /// </summary>
        public string ChipType => "Display";

        /// <summary>
        /// Follows the text display.
        /// </summary>
        public bool IsEnabled
        {
            get => _text.IsEnabled;
            set => _text.IsEnabled = value;
        }

        /// <summary>
        /// The frame's size and rate.
        /// </summary>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// True when the text display has a new frame (it is ticked on the main board's frame).
        /// </summary>
        public bool HasNewFrame => _text.HasNewFrame;

        /// <summary>
        /// Frames drawn while the display chip's sync position was none of the firmware's three.
        /// </summary>
        public long UnknownSyncFrames => _unknownSyncFrames;

        /// <summary>
        /// Picture-memory column of graphics dot 0 for the display chip's current sync position, or
        /// -1 when it is none of the three the firmware sets (table 0E4C).
        /// </summary>
        public int GraphicsColumnOffset
        {
            get
            {
                if (_crtc == null)
                {
                    return -1;
                }
                switch (_crtc.HorizontalSyncPosition)
                {
                    case 0x19:
                        return 0x21;
                    case 0x17:
                        return 0x0B;
                    case 0x18:
                        return 0x13;
                    default:
                        return -1;
                }
            }
        }

        /// <summary>
        /// The text display's frame statistics.
        /// </summary>
        /// <returns>
        /// The statistics.
        /// </returns>
        public DisplayStatistics GetDisplayStatistics() => _text.GetDisplayStatistics();

        /// <summary>
        /// Passes the active flag to the text display.
        /// </summary>
        /// <param name="active">
        /// True when shown.
        /// </param>
        public void SetActive(bool active)
        {
            _text.SetActive(active);
            _capabilities.IsActive = active;
        }

        /// <summary>
        /// Nothing of its own; the parts are reset by their owners.
        /// </summary>
        public void Reset()
        {
        }

        /// <summary>
        /// Renders the text frame, then lights every set graphics dot over it.
        /// </summary>
        /// <returns>
        /// The 720 x 350 ARGB pixels.
        /// </returns>
        public uint[]? GetDisplayBuffer()
        {
            uint[]? text = _text.GetDisplayBuffer();
            Array.Fill(_pixels, TdvDisplay.BackgroundColour);
            if (text != null)
            {
                for (int y = 0; y < PixelHeight; y++)
                {
                    Array.Copy(text, y * TdvDisplay.PixelWidth, _pixels, y * PixelWidth, TdvDisplay.PixelWidth);
                }
            }
            int offset = GraphicsColumnOffset;
            if (_picture == null || offset < 0)
            {
                if (_picture != null)
                {
                    _unknownSyncFrames++;
                }
                return _pixels;
            }
            ReadOnlySpan<byte> picture = _picture.Picture;
            for (int line = 0; line < GraphicsHeight; line++)
            {
                int rowBase = ((line & 3) * Td720Memory.BankSize) + ((line >> 2) * 96);
                int outBase = line * PixelWidth;
                for (int x = 0; x < GraphicsWidth; x++)
                {
                    int column = x + offset;
                    if ((picture[rowBase + (column >> 3)] & (0x80 >> (column & 7))) != 0)
                    {
                        _pixels[outBase + x] = TdvDisplay.ForegroundColour;
                    }
                }
            }
            return _pixels;
        }
    }
}
