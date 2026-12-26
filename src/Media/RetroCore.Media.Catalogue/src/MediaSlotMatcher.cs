//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Works out where a file with a given extension can go on a machine, from the machine's own
    /// declarations: its storage slots' extension lists, its cartridge extensions and its program
    /// extensions. No table of formats lives here.
    /// </summary>
    public static class MediaSlotMatcher
    {
        /// <summary>
        /// Lists every target that accepts the extension, cartridge first, then program, then each
        /// matching storage slot at its first free unit.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <param name="extension">Lowercase extension without the dot.</param>
        /// <returns>The targets, possibly empty.</returns>
        public static MediaMountTarget[] FindTargets(object machine, string extension)
        {
            List<MediaMountTarget> targets = new List<MediaMountTarget>();
            if (machine == null || string.IsNullOrEmpty(extension))
            {
                return targets.ToArray();
            }

            if (machine is ICartridgeMachine cart && ContainsExtension(cart.CartridgeFileExtensions, extension))
            {
                targets.Add(new MediaMountTarget(MediaMountKind.Cartridge, string.Empty, 0, MachineMediaType.Cartridges, "Cartridge port"));
            }

            if (machine is IProgramLoadable loadable && ContainsExtension(loadable.ProgramFileExtensions, extension))
            {
                targets.Add(new MediaMountTarget(MediaMountKind.Program, string.Empty, 0, MachineMediaType.Programs, "Program loader"));
            }

            if (machine is IStorageMountable mountable)
            {
                IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
                for (int i = 0; i < slots.Count; i++)
                {
                    StorageSlotDescriptor slot = slots[i];
                    if (!ContainsExtension(slot.FileExtensions, extension))
                    {
                        continue;
                    }
                    targets.Add(new MediaMountTarget(MediaMountKind.StorageSlot, slot.SlotId, FirstFreeUnit(mountable, slot), slot.MediaCategory, slot.Description));
                }
            }

            return targets.ToArray();
        }

        /// <summary>
        /// Every extension the machine accepts anywhere, lowercase without dots, for filtering a
        /// zip's members or a release's files.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <returns>The distinct extensions.</returns>
        public static string[] AcceptedExtensions(object machine)
        {
            List<string> all = new List<string>();
            if (machine is ICartridgeMachine cart)
            {
                AddAll(all, cart.CartridgeFileExtensions);
            }
            if (machine is IProgramLoadable loadable)
            {
                AddAll(all, loadable.ProgramFileExtensions);
            }
            if (machine is IStorageMountable mountable)
            {
                IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
                for (int i = 0; i < slots.Count; i++)
                {
                    AddAll(all, slots[i].FileExtensions);
                }
            }
            return all.ToArray();
        }

        /// <summary>
        /// True when the machine accepts the extension anywhere.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <param name="extension">Lowercase extension without the dot.</param>
        /// <returns>True when some target takes it.</returns>
        public static bool Accepts(object machine, string extension)
        {
            return FindTargets(machine, extension).Length > 0;
        }

        private static int FirstFreeUnit(IStorageMountable mountable, StorageSlotDescriptor slot)
        {
            for (int unit = 0; unit < slot.MaxUnits; unit++)
            {
                if (!mountable.IsMounted(slot.SlotId, unit))
                {
                    return unit;
                }
            }
            return 0;
        }

        private static void AddAll(List<string> into, string[]? extensions)
        {
            if (extensions == null)
            {
                return;
            }
            for (int i = 0; i < extensions.Length; i++)
            {
                string e = Normalize(extensions[i]);
                if (e.Length == 0)
                {
                    continue;
                }
                bool seen = false;
                for (int j = 0; j < into.Count; j++)
                {
                    if (into[j] == e)
                    {
                        seen = true;
                        break;
                    }
                }
                if (!seen)
                {
                    into.Add(e);
                }
            }
        }

        /// <summary>
        /// Slots declare extensions as <c>".cas"</c>; files carry <c>"cas"</c>. Compare without the dot, ignoring case.
        /// </summary>
        private static bool ContainsExtension(string[]? declared, string extension)
        {
            if (declared == null)
            {
                return false;
            }
            for (int i = 0; i < declared.Length; i++)
            {
                if (string.Equals(Normalize(declared[i]), extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string Normalize(string declared)
        {
            if (string.IsNullOrEmpty(declared))
            {
                return string.Empty;
            }
            string e = declared.StartsWith(".", StringComparison.Ordinal) ? declared.Substring(1) : declared;
            return e.ToLowerInvariant();
        }
    }
}
