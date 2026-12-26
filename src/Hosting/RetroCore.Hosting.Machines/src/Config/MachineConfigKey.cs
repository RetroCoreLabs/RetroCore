//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Identifies whose configuration a request is about: the folder the machine keeps its files
    /// in, and the specific model within that folder.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the folder alone is not enough</b></para>
    /// Several machines can share one folder, because they share ROMs and disk images. Every
    /// Macintosh does: the 128K, 512K, Plus, SE and IIci all declare
    /// <c>FolderName = "Macintosh"</c>. Keying configuration on the folder alone therefore gave
    /// all of them ONE settings file, so whatever one model was configured with, the others
    /// silently inherited.
    ///
    /// <para>That is not a tidiness problem. Measured 2026-09-08: the Mac IIci inherited the
    /// compact Macintosh's 800K System floppy on its floppy drive, and with that image mounted it
    /// never finished booting — at 375 million instructions it was still in ROM on a grey screen,
    /// where the same machine with only its own hard disk reached the System. One machine's disk
    /// stopped another machine booting, through a settings file neither of them was told they
    /// were sharing.</para>
    ///
    /// <para>So configuration is keyed on the pair. The folder still says WHERE the file lives,
    /// next to the media it belongs with; the model id says WHICH file.</para>
    /// </remarks>
    public readonly struct MachineConfigKey : IEquatable<MachineConfigKey>
    {
        /// <summary>
        /// The folder the machine keeps its ROMs and media in, possibly shared with other models.
        /// </summary>
        public readonly string FolderName;

        /// <summary>
        /// The catalogue id of the specific model, unique across the whole catalogue.
        /// </summary>
        public readonly string MachineId;

        /// <summary>
        /// Create a key for one model inside one folder.
        /// </summary>
        /// <param name="folderName">
        /// Folder name as declared by the machine's <c>[Machine] FolderName</c>.
        /// </param>
        /// <param name="machineId">
        /// Catalogue id as declared by the machine's <c>[Machine] Id</c>.
        /// </param>
        public MachineConfigKey(string folderName, string machineId)
        {
            FolderName = folderName ?? string.Empty;
            MachineId = machineId ?? string.Empty;
        }

        /// <summary>
        /// Whether this key names a real machine.
        /// </summary>
        /// <value>
        /// <see langword="false"/> when either half is missing, which is how "no machine attached"
        /// travels through the configuration calls.
        /// </value>
        public bool IsValid
        {
            get
            {
                return !string.IsNullOrWhiteSpace(FolderName) && !string.IsNullOrWhiteSpace(MachineId);
            }
        }

        /// <summary>
        /// Stable key for the in-memory configuration cache.
        /// </summary>
        /// <value>
        /// Folder and model joined, so two models in one folder never share a cache entry.
        /// </value>
        public string CacheKey
        {
            get { return FolderName + "/" + MachineId; }
        }

        /// <summary>
        /// The configuration file name for this model.
        /// </summary>
        /// <value>
        /// <c>config-{id}.json</c>, sitting beside the shared media in the machine's folder.
        /// </value>
        public string FileName
        {
            get { return "config-" + MachineId + ".json"; }
        }

        /// <summary>
        /// Compares two keys by folder and model, ignoring case.
        /// </summary>
        /// <param name="other">
        /// The key to compare with.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when both halves match.
        /// </returns>
        public bool Equals(MachineConfigKey other)
        {
            return string.Equals(FolderName, other.FolderName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(MachineId, other.MachineId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Compares this key with any object.
        /// </summary>
        /// <param name="obj">
        /// The object to compare with.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when it is an equal key.
        /// </returns>
        public override bool Equals(object? obj)
        {
            return obj is MachineConfigKey other && Equals(other);
        }

        /// <summary>
        /// Hash code consistent with <see cref="Equals(MachineConfigKey)"/>.
        /// </summary>
        /// <returns>
        /// A case-insensitive hash of both halves.
        /// </returns>
        public override int GetHashCode()
        {
            return StringComparer.OrdinalIgnoreCase.GetHashCode(CacheKey);
        }

        /// <summary>
        /// Renders the key for logs and diagnostics.
        /// </summary>
        /// <returns>
        /// The cache key form, folder then model.
        /// </returns>
        public override string ToString()
        {
            return CacheKey;
        }
    }
}
