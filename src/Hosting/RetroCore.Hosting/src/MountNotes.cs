//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Storage;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Finds the warnings a machine has about the media in its drives
    /// (<see cref="IStorageMountable.MountNote(string, int)"/>), for a host to show on its status
    /// line after the machine's disks are put in.
    /// </summary>
    /// <remarks>
    /// Written 2026-11-18 for the PC/AT: when its saved BIOS settings name another hard disk
    /// type or floppy size than the disk in the drive, the status line says so and says how to
    /// fix it in the BIOS setup (decided by Ronny). The machine words the note; this only asks
    /// every drive that holds something, in slot order, unit order.
    /// </remarks>
    public static class MountNotes
    {
        /// <summary>
        /// The first warning about any mounted unit, or <c>null</c> when there is none.
        /// </summary>
        /// <param name="mountable">
        /// The machine's storage.
        /// </param>
        /// <returns>
        /// The note, with how many more there are when there are several, or <c>null</c>.
        /// </returns>
        public static string? First(IStorageMountable mountable)
        {
            IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
            string? first = null;
            int more = 0;
            for (int s = 0; s < slots.Count; s++)
            {
                StorageSlotDescriptor slot = slots[s];
                for (int unit = 0; unit < slot.MaxUnits; unit++)
                {
                    if (!mountable.IsMounted(slot.SlotId, unit))
                    {
                        continue;
                    }
                    string? note = mountable.MountNote(slot.SlotId, unit);
                    if (string.IsNullOrEmpty(note))
                    {
                        continue;
                    }
                    if (first == null)
                    {
                        first = note;
                    }
                    else
                    {
                        more++;
                    }
                }
            }
            if (first == null || more == 0)
            {
                return first;
            }
            return first + " (And " + more.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + (more == 1 ? " more warning about another drive.)" : " more warnings about other drives.)");
        }
    }
}
