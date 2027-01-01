//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>A marker the user put in a recording (<c>bus.mark</c>).</summary>
    public readonly struct BusTraceMark
    {
        /// <summary>Builds a marker.</summary>
        /// <param name="number">Its record number.</param>
        /// <param name="time">Its time, in the trace's clock.</param>
        /// <param name="text">What it says.</param>
        public BusTraceMark(long number, ulong time, string text)
        {
            Number = number;
            Time = time;
            Text = text;
        }

        /// <summary>Gets its record number.</summary>
        public long Number { get; }

        /// <summary>Gets its time, in the trace's clock.</summary>
        public ulong Time { get; }

        /// <summary>Gets what it says.</summary>
        public string Text { get; }
    }
}
