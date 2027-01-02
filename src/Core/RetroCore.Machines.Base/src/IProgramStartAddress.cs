//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A machine that can say where the first instruction of a program file is, when its own system starts the program.
    /// </summary>
    /// <remarks>
    /// On such a machine a loaded program does not start by itself: on the C64 the BASIC reads RUN and then goes to the
    /// program. A debugger that is to stand at the first instruction lets the machine start the program, and stops it at
    /// this address.
    /// </remarks>
    public interface IProgramStartAddress
    {
        /// <summary>
        /// Finds the address of the first instruction of a program file.
        /// </summary>
        /// <param name="path">
        /// The program file.
        /// </param>
        /// <param name="address">
        /// The address; 0 when it is not known.
        /// </param>
        /// <returns>
        /// False when the machine would not start this file, when the file does not say where its first instruction is, or
        /// when it cannot be read.
        /// </returns>
        bool TryFindProgramStart(string path, out uint address);
    }
}
