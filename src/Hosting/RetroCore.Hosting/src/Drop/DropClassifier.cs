//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Drop
{
    /// <summary>
    /// Decides what a dropped file means for the current machine, using the machine's own metadata.
    /// </summary>
    /// <remarks>
    /// Pure and side-effect free so it is unit-testable without real image files: it only inspects
    /// the file extension, the machine's declared cartridge / program / storage-slot extensions, and
    /// the current mount state. Precedence: cartridge, then a loadable program image (a Commodore
    /// .prg, via <see cref="IProgramLoadable"/>), then storage slots (disk / tape / hard disk by the
    /// slot's media category), then a plain text file routed to the keyboard, otherwise unhandled.
    /// The snapshot kind is a later phase (it needs a new per-machine load capability).
    /// </remarks>
    public static class DropClassifier
    {
        /// <summary>Plain-text extension routed to the keyboard queue.</summary>
        private const string TextExtension = "txt";

        /// <summary>
        /// Largest Macintosh floppy image (1.44 MB HD floppy). When an extension
        /// matches BOTH a floppy (Disks) slot and a hard-disk (HardDisks) slot —
        /// e.g. <c>.img</c> on a Mac Plus / SE — an image at or below this size
        /// is treated as a floppy, a larger one as a hard disk.
        /// </summary>
        private const long FloppyMaxBytes = 1_474_560;

        /// <summary>
        /// Classifies a dropped file for the given machine. Reads the file size
        /// from disk (when the file exists) to disambiguate extensions that map
        /// to both a floppy and a hard-disk slot.
        /// </summary>
        /// <param name="machine">The running machine, or <c>null</c> when none is booted.</param>
        /// <param name="path">The absolute path of the dropped file.</param>
        /// <returns>The resolved <see cref="DropAction"/> (kind <see cref="DropActionKind.Unhandled"/> when nothing matches).</returns>
        public static DropAction Classify(MachineBase? machine, string path)
        {
            return Classify(machine, path, TryGetFileSize(path));
        }

        /// <summary>
        /// Classifies a dropped file using an explicitly supplied size (or
        /// <c>null</c> when unknown). Pure and side-effect free so it is
        /// unit-testable without real image files; the size disambiguates an
        /// extension that maps to both a floppy and a hard-disk slot.
        /// </summary>
        /// <param name="machine">The running machine, or <c>null</c> when none is booted.</param>
        /// <param name="path">The absolute path of the dropped file.</param>
        /// <param name="fileSizeBytes">The file size in bytes, or <c>null</c> when unknown.</param>
        /// <returns>The resolved <see cref="DropAction"/>.</returns>
        public static DropAction Classify(MachineBase? machine, string path, long? fileSizeBytes)
        {
            string ext = NormalizeExtension(path);
            string name = System.IO.Path.GetFileName(path);

            if (machine == null || string.IsNullOrEmpty(ext))
            {
                return new DropAction(DropActionKind.Unhandled, path, string.Empty, 0, "No machine is running.");
            }

            // 1) Cartridge — the machine declares its own cartridge extensions.
            if (machine is ICartridgeMachine cart && cart.CartridgeFileExtensions != null
                && ContainsExtension(cart.CartridgeFileExtensions, ext))
            {
                return new DropAction(DropActionKind.Cartridge, path, string.Empty, 0, "Insert cartridge " + name);
            }

            // 2) Program image — the machine loads it straight into memory and runs
            //    it (a Commodore .prg). Checked before storage slots because a
            //    program is not drive media; it bypasses any disk controller.
            if (machine is IProgramLoadable loadable && loadable.ProgramFileExtensions != null
                && ContainsExtension(loadable.ProgramFileExtensions, ext))
            {
                return new DropAction(DropActionKind.Program, path, string.Empty, 0, "Load program " + name);
            }

            // 3) Storage slots — match the extension against each slot's declared types; the slot's
            //    media category decides disk vs tape vs hard disk.
            if (machine is IStorageMountable mountable)
            {
                IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();

                // Resolve the target slot. When the extension matches both a
                // floppy and a hard-disk slot (e.g. .img on a Mac Plus/SE),
                // route by file size: small => floppy, large => hard disk.
                StorageSlotDescriptor? chosen = ChooseSlot(slots, ext, fileSizeBytes);
                if (chosen.HasValue)
                {
                    StorageSlotDescriptor slot = chosen.Value;
                    DropActionKind kind = KindForCategory(slot.MediaCategory);
                    if (kind != DropActionKind.Unhandled)
                    {
                        int unit = FirstFreeUnit(mountable, slot);
                        string verb = kind == DropActionKind.MountTape ? "Load tape" : "Mount";
                        return new DropAction(kind, path, slot.SlotId, unit,
                            verb + " " + name + " → " + slot.SlotId + " unit " + unit);
                    }
                }
            }

            // 4) Plain text → keyboard queue (machine-independent default).
            if (ext == TextExtension)
            {
                return new DropAction(DropActionKind.KeyboardText, path, string.Empty, 0, "Type " + name + " into the keyboard");
            }

            // 5) Nothing matched.
            return new DropAction(DropActionKind.Unhandled, path, string.Empty, 0,
                "This machine doesn't accept ." + ext + " files.");
        }

        /// <summary>
        /// Pick the storage slot for an extension. Normally the first slot whose
        /// declared extensions include <paramref name="ext"/> wins (registration
        /// order). The exception is an extension that matches both a floppy
        /// (Disks) slot and a hard-disk (HardDisks) slot: there the file size
        /// decides — at or below <see cref="FloppyMaxBytes"/> picks the floppy
        /// slot, above it picks the hard-disk slot. When the size is unknown the
        /// floppy slot wins (the common drag-drop-a-system-disk case).
        /// </summary>
        private static StorageSlotDescriptor? ChooseSlot(IReadOnlyList<StorageSlotDescriptor> slots, string ext, long? fileSizeBytes)
        {
            int firstMatch = -1;
            int floppyMatch = -1;
            int hardDiskMatch = -1;

            for (int i = 0; i < slots.Count; i++)
            {
                StorageSlotDescriptor slot = slots[i];
                if (slot.FileExtensions == null || !ContainsExtension(slot.FileExtensions, ext))
                {
                    continue;
                }
                if (KindForCategory(slot.MediaCategory) == DropActionKind.Unhandled)
                {
                    continue;
                }

                if (firstMatch < 0) firstMatch = i;
                if (floppyMatch < 0 && slot.MediaCategory == MachineMediaType.Disks) floppyMatch = i;
                if (hardDiskMatch < 0 && slot.MediaCategory == MachineMediaType.HardDisks) hardDiskMatch = i;
            }

            if (firstMatch < 0) return null;

            // Collision between a floppy and a hard-disk slot → size-based.
            if (floppyMatch >= 0 && hardDiskMatch >= 0)
            {
                if (fileSizeBytes.HasValue && fileSizeBytes.Value > FloppyMaxBytes)
                    return slots[hardDiskMatch];
                return slots[floppyMatch];
            }

            return slots[firstMatch];
        }

        private static long? TryGetFileSize(string path)
        {
            try
            {
                if (System.IO.File.Exists(path))
                    return new System.IO.FileInfo(path).Length;
            }
            catch
            {
                // Ignore — treat as unknown size.
            }
            return null;
        }

        /// <summary>
        /// Maps a media category to the matching mount action kind.
        /// </summary>
        /// <param name="category">The slot's media category.</param>
        /// <returns>The mount kind, or <see cref="DropActionKind.Unhandled"/> for non-mountable categories.</returns>
        private static DropActionKind KindForCategory(MachineMediaType category)
        {
            switch (category)
            {
                case MachineMediaType.Disks:
                case MachineMediaType.OpticalDisks:
                    return DropActionKind.MountDisk;
                case MachineMediaType.Tapes:
                    return DropActionKind.MountTape;
                case MachineMediaType.HardDisks:
                    return DropActionKind.MountHardDisk;
                default:
                    return DropActionKind.Unhandled;
            }
        }

        /// <summary>
        /// Finds the first unmounted unit in a slot, or unit 0 when all are full (replace).
        /// </summary>
        /// <param name="mountable">The mountable machine.</param>
        /// <param name="slot">The slot to scan.</param>
        /// <returns>The chosen unit index.</returns>
        private static int FirstFreeUnit(IStorageMountable mountable, StorageSlotDescriptor slot)
        {
            int max = slot.MaxUnits > 0 ? slot.MaxUnits : 1;
            for (int unit = 0; unit < max; unit++)
            {
                if (!mountable.IsMounted(slot.SlotId, unit))
                {
                    return unit;
                }
            }

            return 0;
        }

        /// <summary>
        /// Normalises a path's extension to lower-case with no leading dot.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <returns>The bare extension (e.g. <c>dsk</c>), or empty when the path has none.</returns>
        private static string NormalizeExtension(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
            {
                return string.Empty;
            }

            return ext.TrimStart('.').ToLowerInvariant();
        }

        /// <summary>
        /// Tests whether a declared extension list contains the given bare extension.
        /// </summary>
        /// <param name="declared">The machine-declared extensions (each may or may not carry a leading dot).</param>
        /// <param name="ext">The bare, lower-cased extension to find.</param>
        /// <returns><c>true</c> when a case-insensitive match exists.</returns>
        private static bool ContainsExtension(string[] declared, string ext)
        {
            for (int i = 0; i < declared.Length; i++)
            {
                string d = declared[i];
                if (string.IsNullOrEmpty(d))
                {
                    continue;
                }

                if (string.Equals(d.TrimStart('.'), ext, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
