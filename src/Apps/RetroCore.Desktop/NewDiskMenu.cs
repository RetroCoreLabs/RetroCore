//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Platform.Storage;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.Desktop.Controls;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Desktop
{
    /// <summary>
    /// What a user does to make a new, empty disk for a drive, the same in every window: choose one of the
    /// kinds of disk the drive offers, say where the file goes, and get the file or the reason why not.
    /// </summary>
    /// <remarks>
    /// A kind is a size of hard disk, an unformatted floppy, or a formatted disk. The list is the
    /// machine's own (<see cref="IStorageMountable.GetImageSizes"/>), formatted kinds first; the
    /// command <c>machine.newdisk</c> shows the same list.
    /// </remarks>
    internal static class NewDiskMenu
    {
        /// <summary>
        /// Called when the user picks a kind of disk.
        /// </summary>
        /// <param name="size">
        /// The kind.
        /// </param>
        public delegate void SizeChosen(StorageImageSize size);

        /// <summary>
        /// Builds the list of kinds that a "New disk" button opens, in the order given: one row a kind,
        /// with its name and its size.
        /// </summary>
        /// <param name="sizes">
        /// The kinds the drive offers.
        /// </param>
        /// <param name="chosen">
        /// Called with the kind the user picks.
        /// </param>
        /// <returns>
        /// The menu.
        /// </returns>
        public static MenuFlyout Build(IReadOnlyList<StorageImageSize> sizes, SizeChosen chosen)
        {
            MenuFlyout menu = new MenuFlyout();
            for (int i = 0; i < sizes.Count; i++)
            {
                StorageImageSize size = sizes[i];
                MenuItem item = new MenuItem
                {
                    Header = size.DisplayName + "  (" + (size.HasGeometry
                        ? size.Cylinders + " cylinders, " + size.Heads + " heads, " + size.SectorsPerTrack + " sectors, "
                        : string.Empty) + FormatSize(size.Bytes) + ")",
                };
                item.Click += (_, _) => chosen(size);
                menu.Items.Add(item);
            }
            return menu;
        }

        /// <summary>
        /// Asks where to save a new disk. The save dialog starts in the machine's own folder for this kind of drive.
        /// </summary>
        /// <param name="files">
        /// The file dialogs of the window that asks.
        /// </param>
        /// <param name="mountable">
        /// The machine.
        /// </param>
        /// <param name="slotId">
        /// The drive's storage slot.
        /// </param>
        /// <param name="title">
        /// The title of the dialog.
        /// </param>
        /// <param name="size">
        /// The size the user picked; it also gives the name ending.
        /// </param>
        /// <returns>
        /// The path, or null when the user cancelled.
        /// </returns>
        public static async Task<string?> AskPathAsync(IStorageProvider files, IStorageMountable mountable, string slotId, string title, StorageImageSize size)
        {
            string? ending = size.FileExtension;
            FilePickerSaveOptions options = new FilePickerSaveOptions
            {
                Title = title,
                DefaultExtension = ending != null ? ending.TrimStart('.') : "img",
                FileTypeChoices = FilePickerFilters.Build("Disk images", ending != null ? new[] { ending } : new[] { ".img", ".vhd" }),
                ShowOverwritePrompt = false,
            };
            try
            {
                string folder = RetroCorePaths.GetDeclaredMediaPath(mountable.GetType(), CategoryOf(mountable, slotId));
                Directory.CreateDirectory(folder);
                options.SuggestedStartLocation = await files.TryGetFolderFromPathAsync(folder);
            }
            catch (IOException ex)
            {
                // The dialog still opens, just somewhere else; say why the folder was not offered.
                Logger.Log("[Storage] The machine's disk folder could not be opened for the save dialog: " + ex.Message, Logger.LogLevel.Warning);
            }
            catch (System.UnauthorizedAccessException ex)
            {
                Logger.Log("[Storage] The machine's disk folder could not be opened for the save dialog: " + ex.Message, Logger.LogLevel.Warning);
            }

            IStorageFile? file = await files.SaveFilePickerAsync(options);
            string? path = file?.TryGetLocalPath();
            return string.IsNullOrEmpty(path) ? null : path;
        }

        /// <summary>
        /// Makes the file as exactly the chosen kind; a name ending in .vhd makes a fixed VHD file. An
        /// existing file is never overwritten.
        /// </summary>
        /// <remarks>
        /// The maker of the formatted kinds is handed to the machine here: the machine packages do not
        /// know the disk formats (<see cref="BlankDiskImageMaker"/>).
        /// </remarks>
        /// <param name="mountable">
        /// The machine.
        /// </param>
        /// <param name="slotId">
        /// The drive's storage slot.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <param name="size">
        /// The size.
        /// </param>
        /// <param name="path">
        /// The file to make.
        /// </param>
        /// <returns>
        /// Null when the file is there, else why not, for the user.
        /// </returns>
        public static string? Create(IStorageMountable mountable, string slotId, int unit, StorageImageSize size, string path)
        {
            bool vhd = path.EndsWith(".vhd", System.StringComparison.OrdinalIgnoreCase);
            return mountable.CreateImage(slotId, unit, size.Id, path, vhd, BlankDiskImageMaker.Instance, out string? problem)
                ? null
                : "No new disk was created: " + problem + ".";
        }

        // A floppy is smaller than one megabyte, where "0.2 MB" says too little: those are shown in KB,
        // by the formatter every window uses. A megabyte and more keeps the one decimal the hard disk
        // sizes have always been shown with.
        private static string FormatSize(long bytes)
        {
            if (bytes < 1048576)
            {
                return RetroCore.Abstractions.Text.ByteSizeFormatter.Format(bytes);
            }
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        private static MachineMediaType CategoryOf(IStorageMountable mountable, string slotId)
        {
            IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == slotId) return slots[i].MediaCategory;
            }
            return MachineMediaType.Disks;
        }
    }
}
