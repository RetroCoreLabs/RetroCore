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
    /// Says why a file on this computer cannot go into the picker's target; <c>null</c> when it can.
    /// </summary>
    /// <param name="path">
    /// The file's path.
    /// </param>
    /// <returns>
    /// Plain sentences for the user, or <c>null</c>.
    /// </returns>
    public delegate string? MediaFitCheck(string path);

    /// <summary>
    /// Says which kind of media a file on this computer is for a target that takes several kinds.
    /// </summary>
    /// <param name="path">
    /// The file's path.
    /// </param>
    /// <returns>
    /// The kind the target would take the file as.
    /// </returns>
    public delegate MachineMediaType MediaFileKind(string path);

    /// <summary>
    /// What a file picker is choosing for: one storage slot or the cartridge port, with the media
    /// category and the file extensions that target takes.
    /// </summary>
    /// <remarks>
    /// The Storage window builds one from the row the user clicked Mount or Change on, the
    /// Cartridge window from its Insert button. The picker then lists only local files and online
    /// files this target can take, so "which slot does it go in" never has to be asked.
    /// </remarks>
    public sealed class MediaPickRequest
    {
        private readonly MediaFileKind? _kindOfFile;

        /// <summary>
        /// Creates a request.
        /// </summary>
        /// <param name="category">
        /// The media category, which picks the machine's media folder to list.
        /// </param>
        /// <param name="extensions">
        /// The extensions the target takes, with or without the dot, any case.
        /// </param>
        /// <param name="description">
        /// What the picker is for, shown in its title, for example <c>"tape unit 0"</c>.
        /// </param>
        public MediaPickRequest(MachineMediaType category, string[] extensions, string description)
            : this(category, extensions, description, null)
        {
        }

        /// <summary>
        /// Creates a request that also knows what every extension means for the machine, so a
        /// host can put a type badge on each online release and grey out the ones for another kind.
        /// </summary>
        /// <param name="category">The media category, which picks the machine's media folder to list.</param>
        /// <param name="extensions">The extensions the target takes, with or without the dot, any case.</param>
        /// <param name="description">What the picker is for, shown in its title, for example <c>"tape unit 0"</c>.</param>
        /// <param name="typeMap">The machine's extension-to-kind map, or null when the host has no machine instance.</param>
        public MediaPickRequest(MachineMediaType category, string[] extensions, string description, MediaTypeMap? typeMap)
            : this(category, extensions, description, typeMap, null)
        {
        }

        /// <summary>
        /// Creates a request that also carries the target's own check of each file, so the picker
        /// can mark a file the drive cannot read before the user chooses it.
        /// </summary>
        /// <param name="category">
        /// The media category, which picks the machine's media folder to list.
        /// </param>
        /// <param name="extensions">
        /// The extensions the target takes, with or without the dot, any case.
        /// </param>
        /// <param name="description">
        /// What the picker is for, shown in its title, for example <c>"tape unit 0"</c>.
        /// </param>
        /// <param name="typeMap">
        /// The machine's extension-to-kind map, or null when the host has no machine instance.
        /// </param>
        /// <param name="fitCheck">
        /// The target's check of one file, or null when every file with a right extension fits.
        /// </param>
        public MediaPickRequest(MachineMediaType category, string[] extensions, string description, MediaTypeMap? typeMap, MediaFitCheck? fitCheck)
            : this(new[] { category }, extensions, description, typeMap, fitCheck, null)
        {
        }

        // The request for a target that may take several kinds of media (a SCSI target set to "Auto").
        private MediaPickRequest(MachineMediaType[] categories, string[] extensions, string description, MediaTypeMap? typeMap, MediaFitCheck? fitCheck, MediaFileKind? kindOfFile)
        {
            Categories = categories;
            _kindOfFile = kindOfFile;
            Description = description ?? string.Empty;
            Extensions = Normalize(extensions ?? throw new ArgumentNullException(nameof(extensions)));
            TypeMap = typeMap;
            FitCheck = fitCheck;
        }

        /// <summary>
        /// The media category of the target; the first of <see cref="Categories"/> when it takes several.
        /// </summary>
        public MachineMediaType Category => Categories[0];

        /// <summary>
        /// Every media category the target takes, each once. One, except for a SCSI target whose kind of
        /// device is not chosen: that one takes a hard disk, a tape or a CD-ROM, each with its own media folder.
        /// </summary>
        public MachineMediaType[] Categories { get; }

        /// <summary>
        /// The extensions the target takes: lowercase, no dot, no duplicates.
        /// </summary>
        public string[] Extensions { get; }

        /// <summary>
        /// What the picker is for, as shown to the user.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// What every extension means for the machine (disk, tape, cartridge, hard disk, program),
        /// or null when the picker was opened without a machine instance.
        /// </summary>
        public MediaTypeMap? TypeMap { get; }

        /// <summary>
        /// The target's own check of a file, or null when every file with a right extension fits.
        /// </summary>
        public MediaFitCheck? FitCheck { get; }

        /// <summary>
        /// Says why a file cannot go into the target; <c>null</c> when it can or no check was given.
        /// </summary>
        /// <param name="path">
        /// The file's path.
        /// </param>
        /// <returns>
        /// The target's plain-words reason, or <c>null</c>.
        /// </returns>
        public string? ProblemWith(string path)
        {
            return FitCheck == null ? null : FitCheck(path);
        }

        /// <summary>
        /// The request for one unit of a storage slot.
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <returns>
        /// The request.
        /// </returns>
        public static MediaPickRequest ForSlot(StorageSlotDescriptor slot, int unit)
        {
            // The descriptor is a struct, so there is no null to refuse; a default one has no
            // extensions and so takes nothing.
            return new MediaPickRequest(slot.MediaCategoriesFor(null), slot.FileExtensions ?? Array.Empty<string>(),
                slot.Description + ", " + slot.LabelForUnit(unit), null, null, null);
        }

        /// <summary>
        /// The request for one unit of a storage slot, with the machine's type map so online
        /// releases get a type badge, and the machine's own check of each file so one its drive
        /// cannot read is marked before it is chosen.
        /// </summary>
        /// <param name="machine">The machine the slot belongs to.</param>
        /// <param name="slot">The slot.</param>
        /// <param name="unit">The unit.</param>
        /// <returns>The request.</returns>
        public static MediaPickRequest ForSlot(IStorageMountable machine, StorageSlotDescriptor slot, int unit)
        {
            return ForSlot(machine, slot, unit, null);
        }

        /// <summary>
        /// The request for one unit of a storage slot whose units hold a device of a chosen kind (a SCSI
        /// target that is a hard disk, a tape or a CD-ROM).
        /// </summary>
        /// <remarks>
        /// With a chosen kind the request has that kind's media folder and extensions only. Without one it
        /// has those of every kind the slot offers, and the machine says per file which kind it is.
        /// </remarks>
        /// <param name="machine">
        /// The machine the slot belongs to.
        /// </param>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <param name="deviceType">
        /// Id of the chosen <see cref="StorageDeviceType"/>, or <c>null</c> for "the machine picks it from the
        /// file" and for a slot without device types.
        /// </param>
        /// <returns>
        /// The request.
        /// </returns>
        public static MediaPickRequest ForSlot(IStorageMountable machine, StorageSlotDescriptor slot, int unit, string? deviceType)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }
            string slotId = slot.SlotId;
            string description = slot.Description + ", " + slot.LabelForUnit(unit);
            MediaTypeMap map = MediaTypeMap.FromMachine(machine);
            if (deviceType != null && slot.TryGetDeviceType(deviceType, out StorageDeviceType chosen))
            {
                return new MediaPickRequest(slot.MediaCategoriesFor(deviceType), chosen.FileExtensions, description + ", " + chosen.DisplayName, map,
                    path => machine.MediaProblem(slotId, unit, path, chosen.Id), null);
            }
            return new MediaPickRequest(slot.MediaCategoriesFor(null), slot.FileExtensions ?? Array.Empty<string>(), description, map,
                path => machine.MediaProblem(slotId, unit, path),
                path => slot.TryGetDeviceType(machine.SuggestDeviceType(slotId, path) ?? string.Empty, out StorageDeviceType type) ? type.MediaCategory : slot.MediaCategory);
        }

        /// <summary>
        /// The request for the cartridge port.
        /// </summary>
        /// <param name="cartridge">
        /// The machine's cartridge port.
        /// </param>
        /// <returns>
        /// The request.
        /// </returns>
        public static MediaPickRequest ForCartridge(ICartridgeMachine cartridge)
        {
            if (cartridge == null)
            {
                throw new ArgumentNullException(nameof(cartridge));
            }
            return new MediaPickRequest(MachineMediaType.Cartridges, cartridge.CartridgeFileExtensions ?? Array.Empty<string>(), "cartridge", MediaTypeMap.FromMachine(cartridge));
        }

        /// <summary>
        /// True when the target takes this kind of media.
        /// </summary>
        /// <param name="category">
        /// The kind.
        /// </param>
        /// <returns>
        /// True when it is one of <see cref="Categories"/>.
        /// </returns>
        public bool Takes(MachineMediaType category)
        {
            return Array.IndexOf(Categories, category) >= 0;
        }

        /// <summary>
        /// The kind of media a file is for this target, which picks the media folder it is kept in.
        /// </summary>
        /// <param name="path">
        /// The file on this computer.
        /// </param>
        /// <returns>
        /// The target's one kind, or for a target that takes several the one the machine would mount the file as.
        /// </returns>
        public MachineMediaType CategoryOf(string path)
        {
            return Categories.Length == 1 || _kindOfFile == null ? Category : _kindOfFile(path);
        }

        /// <summary>
        /// The kinds of media the target takes, for a sentence: "hard disk, tape or CD-ROM".
        /// </summary>
        /// <returns>
        /// The words.
        /// </returns>
        public string DescribeKinds()
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < Categories.Length; i++)
            {
                if (i > 0)
                {
                    text.Append(i == Categories.Length - 1 ? " or " : ", ");
                }
                string label = MediaTypeMap.Label(Categories[i]);
                text.Append(Categories[i] == MachineMediaType.OpticalDisks ? label : label.ToLowerInvariant());
            }
            return text.ToString();
        }

        /// <summary>
        /// True when the target takes files with this extension.
        /// </summary>
        /// <param name="extension">
        /// The extension, with or without the dot, any case.
        /// </param>
        /// <returns>
        /// True when it is one of <see cref="Extensions"/>.
        /// </returns>
        public bool Accepts(string extension)
        {
            string e = NormalizeOne(extension);
            for (int i = 0; i < Extensions.Length; i++)
            {
                if (Extensions[i] == e)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when the target takes this file by its name.
        /// </summary>
        /// <param name="path">
        /// A file name or path.
        /// </param>
        /// <returns>
        /// True when its extension is accepted.
        /// </returns>
        public bool AcceptsFile(string path)
        {
            return Accepts(Abstractions.Media.MediaCatalogueFile.ExtensionOf(path));
        }

        /// <summary>
        /// True when downloading this file can give the target something to take.
        /// </summary>
        /// <remarks>
        /// Three cases:
        ///  - a file the target takes by its name.
        ///  - a zip, whose members are known only once it is downloaded and opened.
        ///  - a gzip holding a file the target takes: <c>Game.d64.gz</c> is a d64, unpacked after
        ///    the download (<see cref="MediaArchiveExtractor"/>).
        /// </remarks>
        /// <param name="file">
        /// The file on the site.
        /// </param>
        /// <returns>
        /// True when it is worth offering for this target.
        /// </returns>
        public bool AcceptsDownload(Abstractions.Media.MediaCatalogueFile file)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }
            return file.IsZip || Accepts(MediaArchiveExtractor.MediaExtensionOf(file.FileName));
        }

        private static string[] Normalize(string[] extensions)
        {
            List<string> list = new List<string>(extensions.Length);
            for (int i = 0; i < extensions.Length; i++)
            {
                string e = NormalizeOne(extensions[i]);
                if (e.Length > 0 && !list.Contains(e))
                {
                    list.Add(e);
                }
            }
            return list.ToArray();
        }

        private static string NormalizeOne(string extension)
        {
            if (string.IsNullOrEmpty(extension))
            {
                return string.Empty;
            }
            // Machines write their extension lists by hand; a stray space must not make a type unmatchable.
            string e = extension.Trim();
            e = e.StartsWith(".", StringComparison.Ordinal) ? e.Substring(1) : e;
            return e.ToLowerInvariant();
        }
    }
}
