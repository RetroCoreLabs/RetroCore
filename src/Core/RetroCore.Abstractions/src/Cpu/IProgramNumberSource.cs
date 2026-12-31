//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Cpu
{
    /// <summary>
    /// Implemented by an address translator that keeps the translations of several programs apart by a number:
    /// the context register of the Sun MMUs. The debugger binds a break point to one program with it.
    /// </summary>
    public interface IProgramNumberSource
    {
        /// <summary>
        /// Gets the highest number a program can have.
        /// </summary>
        uint HighestProgramNumber { get; }

        /// <summary>
        /// Gets the number of the program that runs now.
        /// </summary>
        /// <param name="number">
        /// Receives the number.
        /// </param>
        /// <returns>
        /// False while addresses are not translated, so that no program has a number.
        /// </returns>
        bool TryGetProgramNumber(out uint number);
    }
}
