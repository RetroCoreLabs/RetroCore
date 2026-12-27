//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>The form a bus trace is written in, see <see cref="BusTraceWriter"/>.</summary>
    public enum BusTraceFormat
    {
        /// <summary>One line of words for each record.</summary>
        Text,

        /// <summary>One line for each record with commas between the columns, for a spreadsheet.</summary>
        Csv,

        /// <summary>One JSON object, for a program.</summary>
        Json,
    }
}
