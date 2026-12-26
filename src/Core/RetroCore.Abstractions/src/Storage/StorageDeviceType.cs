//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One kind of device a unit of a storage slot can hold, for slots whose units are bus addresses
    /// rather than fixed drives: a SCSI target can be a hard disk, a tape drive or a CD-ROM.
    /// </summary>
    /// <remarks>
    /// A device type may list the drive models a unit of that type can be (see
    /// <see cref="StorageDriveModel"/>), with one of them as the default a mount gets when the caller
    /// names none. A type without models is one fixed drive.
    /// </remarks>
    public readonly struct StorageDeviceType
    {
        /// <summary>
        /// Creates a device type with no drive models.
        /// </summary>
        /// <param name="id">
        /// The stable id a mount names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="mediaCategory">
        /// The media folder this type's images come from.
        /// </param>
        /// <param name="fileExtensions">
        /// The image file extensions this type accepts, each with its leading dot.
        /// </param>
        public StorageDeviceType(string id, string displayName, MachineMediaType mediaCategory, string[] fileExtensions)
            : this(id, displayName, mediaCategory, fileExtensions, null, null)
        {
        }

        /// <summary>
        /// Creates a device type whose units can be one of several drive models.
        /// </summary>
        /// <param name="id">
        /// The stable id a mount names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="mediaCategory">
        /// The media folder this type's images come from.
        /// </param>
        /// <param name="fileExtensions">
        /// The image file extensions this type accepts, each with its leading dot.
        /// </param>
        /// <param name="models">
        /// The drive models a unit of this type can be, or <c>null</c> for one fixed drive.
        /// </param>
        /// <param name="defaultModelId">
        /// The id in <paramref name="models"/> a mount gets when the caller names no model.
        /// </param>
        public StorageDeviceType(string id, string displayName, MachineMediaType mediaCategory, string[] fileExtensions, StorageDriveModel[]? models, string? defaultModelId)
        {
            Id = id;
            DisplayName = displayName;
            MediaCategory = mediaCategory;
            FileExtensions = fileExtensions;
            Models = models;
            DefaultModelId = defaultModelId;
        }

        /// <summary>
        /// Gets the stable id a mount names.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets what a picker shows.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// Gets the media folder this type's images come from.
        /// </summary>
        public MachineMediaType MediaCategory { get; }

        /// <summary>
        /// Gets the image file extensions this type accepts, each with its leading dot.
        /// </summary>
        public string[] FileExtensions { get; }

        /// <summary>
        /// Gets the drive models a unit of this type can be, or <c>null</c> for one fixed drive.
        /// </summary>
        public StorageDriveModel[]? Models { get; }

        /// <summary>
        /// Gets the id of the model a mount gets when the caller names none, or <c>null</c> when
        /// the type has no models.
        /// </summary>
        public string? DefaultModelId { get; }

        /// <summary>
        /// Gets whether a unit of this type can be one of several drive models.
        /// </summary>
        public bool HasModels => Models != null && Models.Length > 0;

        /// <summary>
        /// Finds a drive model by id, ignoring case.
        /// </summary>
        /// <param name="id">
        /// The model id to look for.
        /// </param>
        /// <param name="model">
        /// The model found, or the default value when none matches.
        /// </param>
        /// <returns>
        /// <c>true</c> when the type lists a model with that id.
        /// </returns>
        public bool TryGetModel(string id, out StorageDriveModel model)
        {
            if (Models != null)
            {
                for (int i = 0; i < Models.Length; i++)
                {
                    if (string.Equals(Models[i].Id, id, System.StringComparison.OrdinalIgnoreCase))
                    {
                        model = Models[i];
                        return true;
                    }
                }
            }

            model = default;
            return false;
        }
    }
}
