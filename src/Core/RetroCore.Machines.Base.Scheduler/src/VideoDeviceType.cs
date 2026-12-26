//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// Common video device types for automatic frequency selection
    /// </summary>
    public enum VideoDeviceType
    {
        /// <summary>Vertical blanking edge at the PAL refresh rate (50 Hz).</summary>
        VerticalSync,

        /// <summary>Horizontal line edge (PAL refresh × scan lines).</summary>
        HorizontalSync,

        /// <summary>Pixel clock edge at the PAL crystal frequency.</summary>
        PixelClock,

        /// <summary>Audio sample edge at <see cref="VideoTiming.AudioSampleRate"/>.</summary>
        AudioSample
    }
}
