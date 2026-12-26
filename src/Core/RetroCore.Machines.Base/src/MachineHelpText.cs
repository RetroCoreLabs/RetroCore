//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Reads a machine's own "About this machine" page out of its assembly.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the text lives, and why there</b></para>
    /// Each machine may ship one markdown document as an EMBEDDED RESOURCE in its own package,
    /// named after the machine type — <c>CommodoreLcdMachine.About.md</c> for
    /// <c>CommodoreLcdMachine</c>. An embedded resource is compiled into the assembly rather than
    /// copied beside it, so it travels inside a single-file executable with no loose file that can
    /// go missing. The same mechanism already carries the Mac IIci's symbol map and the Sun-3's
    /// symbol table.
    ///
    /// <para>Naming the resource after the TYPE and not the assembly matters: several packages hold
    /// more than one machine — Dragon 32 and Dragon 64, or the PC/AT's 286 and 386 — and each
    /// deserves its own page.</para>
    ///
    /// <para><b>What belongs in it</b></para>
    /// Only what cannot be derived from what the machine already declares. The key map, the
    /// options, the media folders and the ROM slots are all readable from attributes and from the
    /// keyboard layout, so writing them here as well would only let the two drift apart. This file
    /// is for the things no attribute knows: the machine's history, its keyboard quirks, and the
    /// gotchas a person hits in the first five minutes.
    /// </remarks>
    public static class MachineHelpText
    {
        /// <summary>
        /// Suffix of the embedded resource holding a machine's About page.
        /// </summary>
        public const string ResourceSuffix = ".About.md";

        /// <summary>
        /// Reads the About page for a machine type, if its package ships one.
        /// </summary>
        /// <param name="machineType">
        /// The machine's concrete type.
        /// </param>
        /// <returns>
        /// The markdown text, or <see langword="null"/> when the package ships no page.
        /// </returns>
        /// <remarks>
        /// Never throws. A machine with no page is the ordinary case while pages are still being
        /// written, and a help screen is not worth failing a machine over.
        /// </remarks>
        public static string? TryRead(Type machineType)
        {
            if (machineType == null)
            {
                return null;
            }

            try
            {
                Assembly assembly = machineType.Assembly;
                string wanted = machineType.Name + ResourceSuffix;

                string[] names = assembly.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    // EndsWith, not equality: the compiler prefixes the resource with the project's
                    // default namespace and folder, which is not worth hard-coding per package.
                    if (!names[i].EndsWith(wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    using System.IO.Stream? stream = assembly.GetManifestResourceStream(names[i]);
                    if (stream == null)
                    {
                        return null;
                    }

                    using System.IO.StreamReader reader = new System.IO.StreamReader(stream);
                    return reader.ReadToEnd();
                }
            }
            catch
            {
                // A help page is a nicety; failing to read one must never take a machine down.
            }

            return null;
        }

        /// <summary>
        /// Whether a machine type ships an About page.
        /// </summary>
        /// <param name="machineType">
        /// The machine's concrete type.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a page is embedded in the machine's assembly.
        /// </returns>
        public static bool Has(Type machineType)
        {
            return TryRead(machineType) != null;
        }
    }
}
