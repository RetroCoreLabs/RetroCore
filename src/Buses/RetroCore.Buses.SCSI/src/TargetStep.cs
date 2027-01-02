//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// One of the small types a SCSI target is built from: a store of bytes, the stores a target can send
// from and take into, the line of steps that answer a command, and the working state of a target.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// One step in a target's line.
    /// </summary>
    internal sealed class TargetStep
    {
        // Fields and not properties from here on: they are read for every step of an answer.

        /// <summary>
        /// The kind of step.
        /// </summary>
        internal StepKind Kind;

        /// <summary>
        /// For a data step the store; for a status step the status byte; for a message step the
        /// message byte.
        /// </summary>
        internal int Value;

        /// <summary>
        /// For a data step the number of bytes.
        /// </summary>
        internal int Length;

        /// <summary>
        /// Empties the step.
        /// </summary>
        internal void Clear()
        {
            Kind = StepKind.None;
            Value = 0;
            Length = 0;
        }
    }
}
