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
    /// What kind of media a file extension is for one machine: a disk, a tape, a cartridge, a hard
    /// disk or a program. Built from what the machine itself declares, so it is right for every
    /// machine without a table of its own.
    /// </summary>
    /// <remarks>
    /// The machine's storage slots say which extensions each slot takes and what media category
    /// the slot is; the cartridge port and the program loader say theirs. An extension two slots
    /// share keeps the category of the first that declared it, cartridge first, then program,
    /// then the slots in their declared order, the same order <see cref="MediaSlotMatcher"/> uses
    /// to pick a mount target. A host uses this to put a type badge on every online release and to
    /// grey out the ones that do not fit the row the user clicked.
    /// </remarks>
    public sealed class MediaTypeMap
    {
        private const string ZipExtension = "zip";

        private readonly Dictionary<string, MachineMediaType> _byExtension;

        /// <summary>
        /// Creates a map from an explicit extension table.
        /// </summary>
        /// <param name="byExtension">Lowercase extensions without the dot, each with its media category.</param>
        public MediaTypeMap(Dictionary<string, MachineMediaType> byExtension)
        {
            _byExtension = byExtension ?? throw new ArgumentNullException(nameof(byExtension));
        }

        /// <summary>
        /// How many extensions the map knows.
        /// </summary>
        public int Count => _byExtension.Count;

        /// <summary>
        /// Builds the map from a running machine's declared slots, cartridge port and program loader.
        /// </summary>
        /// <param name="machine">The machine; it may implement any of the three capabilities.</param>
        /// <returns>The map, empty when the machine declares no media at all.</returns>
        public static MediaTypeMap FromMachine(object machine)
        {
            Dictionary<string, MachineMediaType> map = new Dictionary<string, MachineMediaType>(StringComparer.Ordinal);
            if (machine is ICartridgeMachine cart)
            {
                Add(map, cart.CartridgeFileExtensions, MachineMediaType.Cartridges);
            }
            if (machine is IProgramLoadable loadable)
            {
                Add(map, loadable.ProgramFileExtensions, MachineMediaType.Programs);
            }
            if (machine is IStorageMountable mountable)
            {
                IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
                for (int i = 0; i < slots.Count; i++)
                {
                    // A SCSI slot takes disks, tapes and CD-ROMs: each device type says which extensions
                    // are its own. The slot's list is all of them together under the slot's one category.
                    StorageDeviceType[]? types = slots[i].DeviceTypes;
                    for (int t = 0; types != null && t < types.Length; t++)
                    {
                        Add(map, types[t].FileExtensions, types[t].MediaCategory);
                    }
                    Add(map, slots[i].FileExtensions, slots[i].MediaCategory);
                }
            }
            return new MediaTypeMap(map);
        }

        /// <summary>
        /// The short word a host shows for a media category: "Disk", "Tape", "Cartridge", "Hard disk", "CD-ROM", "Program".
        /// </summary>
        /// <param name="category">The category.</param>
        /// <returns>The word; the enum name for a category without a short word.</returns>
        public static string Label(MachineMediaType category)
        {
            switch (category)
            {
                case MachineMediaType.Disks:
                    return "Disk";
                case MachineMediaType.Tapes:
                    return "Tape";
                case MachineMediaType.Cartridges:
                    return "Cartridge";
                case MachineMediaType.HardDisks:
                    return "Hard disk";
                case MachineMediaType.OpticalDisks:
                    return "CD-ROM";
                case MachineMediaType.Programs:
                    return "Program";
                default:
                    return category.ToString();
            }
        }

        /// <summary>
        /// Finds the media category of a release from its known file extensions.
        /// </summary>
        /// <param name="extensions">
        /// The release's extensions, lowercase without the dot, or null when they are not known yet.
        /// </param>
        /// <param name="category">The category of the first extension this machine takes.</param>
        /// <returns>
        /// True when one of the extensions is something this machine mounts; false when none is,
        /// or when <paramref name="extensions"/> is null.
        /// </returns>
        public bool TryClassify(string[]? extensions, out MachineMediaType category)
        {
            category = default;
            if (extensions == null)
            {
                return false;
            }
            for (int i = 0; i < extensions.Length; i++)
            {
                if (_byExtension.TryGetValue(Normalize(extensions[i]), out category))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when the release is a zip and nothing else is known about it, so its type is
        /// decided only once it is downloaded and unpacked.
        /// </summary>
        /// <param name="extensions">The release's known extensions, or null.</param>
        /// <returns>True for a zip of unknown content.</returns>
        public static bool IsArchiveOnly(string[]? extensions)
        {
            if (extensions == null || extensions.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < extensions.Length; i++)
            {
                if (Normalize(extensions[i]) != ZipExtension)
                {
                    return false;
                }
            }
            return true;
        }

        private static void Add(Dictionary<string, MachineMediaType> map, string[]? extensions, MachineMediaType category)
        {
            if (extensions == null)
            {
                return;
            }
            for (int i = 0; i < extensions.Length; i++)
            {
                string e = Normalize(extensions[i]);
                if (e.Length > 0 && !map.ContainsKey(e))
                {
                    map.Add(e, category);
                }
            }
        }

        private static string Normalize(string extension)
        {
            if (string.IsNullOrEmpty(extension))
            {
                return string.Empty;
            }
            string e = extension.Trim();
            e = e.StartsWith(".", StringComparison.Ordinal) ? e.Substring(1) : e;
            return e.ToLowerInvariant();
        }
    }
}
