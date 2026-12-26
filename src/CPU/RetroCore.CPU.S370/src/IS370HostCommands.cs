//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Where DIAGNOSE code 8 sends a command line (the emulator-only extra
    /// <see cref="S370Facility.HostCommandDiagnose"/>). The machine connects it to RetroCore's
    /// shared command dispatcher; the CPU has no reference to that dispatcher.
    /// </summary>
    /// <remarks>
    /// Called on the machine thread, inside the instruction. The CPU has already checked the
    /// command against <see cref="S370Cpu.AllowedHostCommands"/>: a command that is not allowed
    /// never reaches this interface.
    /// </remarks>
    public interface IS370HostCommands
    {
        /// <summary>
        /// Run one command line and return what it printed.
        /// </summary>
        /// <param name="commandLine">The command line, converted from the program's EBCDIC.</param>
        /// <returns>The command's output (an error message when it failed); empty when none.</returns>
        string Run(string commandLine);
    }
}
