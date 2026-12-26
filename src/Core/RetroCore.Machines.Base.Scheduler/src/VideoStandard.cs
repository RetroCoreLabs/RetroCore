//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// PAL video timing constants
    /// Simplified to use PAL standard only (50Hz refresh, 625 lines)
    /// </summary>
    public static class VideoTiming
    {
        /// <summary>
        /// PAL refresh rate in Hz
        /// </summary>
        public const double RefreshRate = 50.0;

        /// <summary>
        /// PAL total scan lines per frame
        /// </summary>
        public const int ScanLines = 625;

        /// <summary>
        /// PAL pixel clock frequency (common crystal frequency)
        /// </summary>
        public const double PixelClockFrequency = 17734475.0;

        /// <summary>
        /// Standard audio sampling rate
        /// </summary>
        public const double AudioSampleRate = 44100.0;
    }
}
