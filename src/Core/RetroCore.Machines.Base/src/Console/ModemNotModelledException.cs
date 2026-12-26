//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// The guest asked the modem for something the real modem does but this model does not: a
    /// test loop, a synchronous mode, an error-control protocol.
    /// </summary>
    /// <remarks>
    /// Thrown instead of answering OK, so a command that would have had a real effect never looks
    /// as if it worked. Each case is listed in Nuget/BUGS.md (row "PC/AT modem").
    /// </remarks>
    public sealed class ModemNotModelledException : NotSupportedException
    {
        /// <summary>
        /// Creates the error for one command or case.
        /// </summary>
        /// <param name="what">
        /// The command or case, in plain words.
        /// </param>
        public ModemNotModelledException(string what)
            : base("Hayes modem: " + what + " is not modelled yet.")
        {
        }
    }
}
