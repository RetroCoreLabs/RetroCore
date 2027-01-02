//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// When things happen in a line and in a frame of one ULA.
    /// </summary>
    /// <remarks>
    /// <para><b>A line</b></para>
    /// A line is counted here from the start of its left border: 24 T-states of left border, 128 of picture, 24 of right
    /// border, and the rest without picture, while the beam goes back (48 on the 48K). One T-state is two pixels.
    /// Source: comp.sys.sinclair FAQ, "48K Spectrum", https://worldofspectrum.org/faq/reference/48kreference.htm. For
    /// the 128K no source gives the parts of a line, only its length; the extra 4 T-states are put in the part without
    /// picture, where they cannot be seen.
    /// <para><b>A frame</b></para>
    /// T-state 0 of a frame is the first one with the INT line low. 64 lines pass before the picture on the 48K and 63 on
    /// the 128K. Source: the same FAQ, and its page "128K Spectrum",
    /// https://worldofspectrum.org/faq/reference/128kreference.htm.
    /// The first byte of the picture is fetched at 14338 on the 48K and at 14364 on the 128K. Source: Sinclair Wiki,
    /// "Floating bus", https://sinclair.wiki.zxnet.co.uk/wiki/Floating_bus. That is the "early timing" of that page; some
    /// machines do everything one T-state later, and those are not modelled.
    /// <para><b>The gate array of the +2A and the +3</b></para>
    /// It has the times of the ULA of the 128K: "The +2A/+3 share the same timing information, sound chip, etc as the
    /// 128K/+2 machines" (the FAQ page of the 128K, section "ZX Spectrum +2A / +3"). The same section says the top-left
    /// pixel is shown 14364 T-states after the interrupt; how that number stands to the 14364 of the first fetch of the
    /// 128K is not said there, so the picture is put where the 128K has it.
    /// </remarks>
    public sealed class UlaTiming
    {
        /// <summary>
        /// T-states of left border at the start of a line.
        /// </summary>
        public const int LeftBorderTStates = 24;

        /// <summary>
        /// T-states in which the 256 pixels of a picture line are shown.
        /// </summary>
        public const int PictureTStates = UlaConstants.ScreenWidth / PixelsPerTState;

        /// <summary>
        /// T-states of right border after the picture.
        /// </summary>
        public const int RightBorderTStates = 24;

        /// <summary>
        /// Pixels shown in one T-state.
        /// </summary>
        public const int PixelsPerTState = 2;

        /// <summary>
        /// Where in a line its first byte is fetched: 2 T-states before the first cell of the picture is shown.
        /// </summary>
        /// <remarks>
        /// C. Smith, "Video Fetch Redesign" (zxdesign.info, videoFetchRedesign.shtml, read in the Internet Archive):
        /// bitmap byte, attribute byte, then both go to the output together, all in 2 T-states.
        /// </remarks>
        public const int FirstFetchInLine = LeftBorderTStates - 2;

        private static readonly UlaTiming s_ula48K = new UlaTiming(
            UlaConstants.TStatesPerLine48K, UlaConstants.LinesPerFrame48K, firstPictureLine: 64, firstFetch: 14338);

        private static readonly UlaTiming s_ula128K = new UlaTiming(
            UlaConstants.TStatesPerLine128K, UlaConstants.LinesPerFrame128K, firstPictureLine: 63, firstFetch: 14364);

        private UlaTiming(int tStatesPerLine, int linesPerFrame, int firstPictureLine, int firstFetch)
        {
            TStatesPerLine = tStatesPerLine;
            LinesPerFrame = linesPerFrame;
            FirstPictureLine = firstPictureLine;
            FirstFetch = firstFetch;
            InterruptInLine = (firstPictureLine * tStatesPerLine) + FirstFetchInLine - firstFetch;
        }

        /// <summary>
        /// T-states in a line.
        /// </summary>
        public int TStatesPerLine { get; }

        /// <summary>
        /// Lines in a frame.
        /// </summary>
        public int LinesPerFrame { get; }

        /// <summary>
        /// T-states in a frame.
        /// </summary>
        public int TStatesPerFrame => TStatesPerLine * LinesPerFrame;

        /// <summary>
        /// The first line with picture; line 0 is the one in which the interrupt comes.
        /// </summary>
        public int FirstPictureLine { get; }

        /// <summary>
        /// T-state of the frame in which the first byte of the picture is fetched.
        /// </summary>
        public int FirstFetch { get; }

        /// <summary>
        /// Where in line 0 the interrupt comes, counted from the start of the left border.
        /// </summary>
        /// <remarks>
        /// Worked out from the other values: no source says it in this form.
        /// </remarks>
        public int InterruptInLine { get; }

        /// <summary>
        /// Gives the times of one ULA.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <returns>
        /// The times; the same object for every call with the same variant. The gate array of the +2A and the +3 gets
        /// the times of the ULA of the 128K.
        /// </returns>
        public static UlaTiming For(UlaVariant variant)
        {
            return variant == UlaVariant.Ula48K ? s_ula48K : s_ula128K;
        }
    }
}
