//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Says which free ROM files would let a machine with missing ROMs start.
    /// </summary>
    public static class FreeRoms
    {
        /// <summary>
        /// Gets the free files for everything a machine misses.
        /// </summary>
        /// <remarks>
        /// Empty when a required ROM is missing that no free file is known for: fetching the others
        /// would not start the machine. When all required ones can be had, the free files of missing
        /// ROMs that are not required come along (the 486 starts without a VGA BIOS, but shows no
        /// picture).
        /// </remarks>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="report">
        /// The machine's ROM report.
        /// </param>
        /// <returns>
        /// The files to fetch, in the order of the report; empty when there is nothing to offer.
        /// </returns>
        public static IReadOnlyList<MachineFreeRomAttribute> ForMissing(Type machineType, IReadOnlyList<RomSlotResult> report)
        {
            ArgumentNullException.ThrowIfNull(machineType);
            ArgumentNullException.ThrowIfNull(report);

            List<MachineFreeRomAttribute> found = new List<MachineFreeRomAttribute>();
            bool anyRequired = false;
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult slot = report[i];
                if (slot.IsSatisfied) continue;

                MachineFreeRomAttribute? free = MachineFreeRomAttribute.Find(machineType, slot.Slot);
                if (free != null)
                {
                    found.Add(free);
                }
                else if (slot.IsCritical)
                {
                    return Array.Empty<MachineFreeRomAttribute>();
                }
                anyRequired |= slot.IsCritical;
            }
            return anyRequired ? found : Array.Empty<MachineFreeRomAttribute>();
        }

        /// <summary>
        /// Gets the free file for one slot, with the files of the same name for the machine's other
        /// slots: those were made to work together, as the BASIC and the KERNAL of a C64 are.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="slot">
        /// The slot name; case does not matter.
        /// </param>
        /// <returns>
        /// The files; empty when no free file is known for the slot.
        /// </returns>
        public static IReadOnlyList<MachineFreeRomAttribute> ForSlot(Type machineType, string slot)
        {
            MachineFreeRomAttribute? wanted = MachineFreeRomAttribute.Find(machineType, slot);
            if (wanted == null) return Array.Empty<MachineFreeRomAttribute>();

            IReadOnlyList<MachineFreeRomAttribute> all = MachineFreeRomAttribute.ForMachine(machineType);
            List<MachineFreeRomAttribute> set = new List<MachineFreeRomAttribute>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Name, wanted.Name, StringComparison.Ordinal)) set.Add(all[i]);
            }
            return set;
        }

        /// <summary>
        /// Puts the names of free files into words, each name and licence once.
        /// </summary>
        /// <param name="files">
        /// The files.
        /// </param>
        /// <returns>
        /// For example <c>EmuTOS 1.4 (GNU GPL version 2)</c>.
        /// </returns>
        public static string Describe(IReadOnlyList<MachineFreeRomAttribute> files)
        {
            ArgumentNullException.ThrowIfNull(files);
            List<string> names = new List<string>(files.Count);
            for (int i = 0; i < files.Count; i++)
            {
                string name = files[i].Name + " (" + files[i].License + ")";
                if (!names.Contains(name)) names.Add(name);
            }
            return string.Join(", ", names);
        }
    }
}
