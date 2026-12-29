//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The rule for showing a machine's help by itself at its first start, for both programs.
    /// </summary>
    public static class MachineHelpAtStart
    {
        /// <summary>
        /// The line retrocore-cli prints at the first start of a machine.
        /// </summary>
        public const string Line = "New to this machine? Type machine.help";

        /// <summary>
        /// Says whether this run may show help nobody asked for.
        /// </summary>
        /// <param name="options">The start options of the run.</param>
        /// <returns>
        /// <see langword="false"/> with --script, --mcp, --dap or --console: something else than a person at the
        /// window drives the program then.
        /// </returns>
        public static bool IsAllowed(StartOptions options)
        {
            return options.Script == null && !options.Mcp && !options.Dap && !options.NoWindow;
        }

        /// <summary>
        /// Adds a machine to the ones whose help has been shown.
        /// </summary>
        /// <param name="shown">The catalogue ids so far, or <see langword="null"/>.</param>
        /// <param name="machineId">The machine.</param>
        /// <param name="isFirst"><see langword="true"/> when it was not among them.</param>
        /// <returns>The ids with the machine among them.</returns>
        public static string[] Add(string[]? shown, string machineId, out bool isFirst)
        {
            string[] before = shown ?? Array.Empty<string>();
            for (int i = 0; i < before.Length; i++)
            {
                if (string.Equals(before[i], machineId, StringComparison.OrdinalIgnoreCase))
                {
                    isFirst = false;
                    return before;
                }
            }

            isFirst = true;
            string[] after = new string[before.Length + 1];
            Array.Copy(before, after, before.Length);
            after[before.Length] = machineId;
            return after;
        }
    }
}
