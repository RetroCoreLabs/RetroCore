//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Finds the class of a machine in the catalogue without starting the machine.
    /// </summary>
    public static class MachineTypes
    {
        /// <summary>
        /// Finds a catalogue entry's machine class among the loaded assemblies.
        /// </summary>
        /// <param name="entry">The catalogue entry naming the class.</param>
        /// <returns>The class, or <see langword="null"/> when it cannot be found.</returns>
        /// <remarks>
        /// The catalogue scanner has already loaded the assembly, so this looks it up and loads nothing.
        /// </remarks>
        public static Type? Find(MachineCatalogueEntry entry)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                try
                {
                    Type? type = loaded[i].GetType(entry.MachineTypeFullName, throwOnError: false);
                    if (type != null) return type;
                }
                catch
                {
                    // Skip dynamic and reflection-only assemblies.
                }
            }

            return null;
        }
    }
}
