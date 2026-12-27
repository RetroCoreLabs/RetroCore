//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// The ND bus's interrupt request lines (levels 10 to 13) as the CPU sees them.
    /// </summary>
    public partial class CpuND100
    {
        // The lines as the ND bus last set them. Whoever owns the cards sets this; the CPU never
        // asks a card.
        private ushort externalInterruptLines;

        // False until something has connected the lines. A CPU that runs with no ND bus at all
        // (the instruction tests) then behaves as it did in the old code, where nothing called
        // ExternalInterruptUpdate.
        private bool externalInterruptLinesConnected;

        /// <summary>
        /// Sets the state of the ND bus's interrupt request lines. Called by the ND bus when a
        /// card raises or drops a line.
        /// </summary>
        /// <remarks>
        /// The CPU takes the lines into PID at the start of each instruction
        /// (<see cref="ExecuteOne"/>), not here: in the old code the cards' bits reached the CPU
        /// once per instruction, after the cards had been clocked, and a line set in the middle
        /// of an instruction was seen by the next one.
        /// </remarks>
        /// <param name="lines">The lines; bits 10 to 13 are used.</param>
        public void SetExternalInterruptLines(ushort lines)
        {
            externalInterruptLines = lines;
            externalInterruptLinesConnected = true;
        }

        // Takes the lines into PID and forces the level check, exactly what the old machine did
        // after every instruction by calling ExternalInterruptUpdate - also when no line is set.
        private void TakeExternalInterruptLines()
        {
            if (externalInterruptLinesConnected)
            {
                ExternalInterruptUpdate(externalInterruptLines);
            }
        }
    }
}
