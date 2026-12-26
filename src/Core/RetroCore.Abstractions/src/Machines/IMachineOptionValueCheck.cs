//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Checks one value of a machine option, named by <see cref="MachineOptionAttribute.ValueCheck"/>.
    /// <see cref="MachineOptionParser.BuildArgs"/> calls it, so the settings window refuses a value
    /// it fails before the machine sees it.
    /// </summary>
    public interface IMachineOptionValueCheck
    {
        /// <summary>
        /// Checks a value.
        /// </summary>
        /// <param name="value">One value, as the command line takes it (one line of a repeatable option).</param>
        /// <param name="error">What is wrong, in plain words, when it is not valid; otherwise empty.</param>
        /// <returns><c>true</c> when the value is valid.</returns>
        bool Check(string value, out string error);
    }
}
