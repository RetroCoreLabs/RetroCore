//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Writes the line of an <c>.ini</c> startup script that starts a machine with a set of
    /// arguments: <c>machine.start ID --args "..."</c>.
    /// </summary>
    /// <remarks>
    /// The one place this line is written, so the card list's line
    /// (<c>IsaCardSetup.ToIniLine</c>) and the settings window's <c>.ini</c> page cannot write it
    /// two different ways.
    /// </remarks>
    public static class MachineStartLine
    {
        /// <summary>
        /// The command that starts a machine.
        /// </summary>
        public const string CommandName = "machine.start";

        /// <summary>
        /// Writes the line.
        /// </summary>
        /// <param name="machineId">
        /// The machine's catalogue id (for example <c>pcat486</c>).
        /// </param>
        /// <param name="args">
        /// The arguments, each one token such as <c>--ram=4</c>; empty entries are left out.
        /// </param>
        /// <returns>
        /// <c>machine.start ID</c> when there are no arguments, otherwise
        /// <c>machine.start ID --args "A B C"</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="machineId"/> or <paramref name="args"/> is null.
        /// </exception>
        public static string Build(string machineId, IReadOnlyList<string> args)
        {
            if (machineId == null) throw new ArgumentNullException(nameof(machineId));
            if (args == null) throw new ArgumentNullException(nameof(args));

            StringBuilder sb = new StringBuilder(CommandName);
            sb.Append(' ').Append(machineId);
            bool first = true;
            for (int i = 0; i < args.Count; i++)
            {
                string arg = args[i];
                if (string.IsNullOrEmpty(arg))
                {
                    continue;
                }
                sb.Append(first ? " --args \"" : " ");
                sb.Append(arg);
                first = false;
            }
            if (!first)
            {
                sb.Append('"');
            }
            return sb.ToString();
        }
    }
}
