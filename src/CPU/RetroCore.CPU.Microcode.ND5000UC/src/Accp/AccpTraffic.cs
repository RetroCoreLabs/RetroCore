//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC.Accp
{
    /// <summary>
    /// Direction of one observed Access Module transfer.
    /// </summary>
    public enum AccpDirection
    {
        /// <summary>
        /// The microprogram wrote AIB (CPU to ACCP).
        /// </summary>
        ToAccp,

        /// <summary>
        /// The controller delivered a word into AOB (ACCP to CPU).
        /// </summary>
        ToCpu,
    }

    /// <summary>
    /// One logged Access Module transfer.
    /// </summary>
    public readonly struct AccpTrafficEntry
    {
        /// <summary>
        /// The transfer direction.
        /// </summary>
        public readonly AccpDirection Direction;

        /// <summary>
        /// The transferred word.
        /// </summary>
        public readonly uint Value;

        /// <summary>
        /// Creates a log entry.
        /// </summary>
        /// <param name="direction">
        /// The transfer direction.
        /// </param>
        /// <param name="value">
        /// The transferred word.
        /// </param>
        public AccpTrafficEntry(AccpDirection direction, uint value)
        {
            Direction = direction;
            Value = value;
        }
    }
}
