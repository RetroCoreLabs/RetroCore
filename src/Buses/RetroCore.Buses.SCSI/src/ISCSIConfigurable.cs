//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs â€” https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Implemented by SCSI device classes that expose their configuration
    /// for runtime inspection and modification by console commands and Avalonia UI.
    /// </summary>
    public interface ISCSIConfigurable
    {
        /// <summary>
        /// The device's current configuration.
        /// </summary>
        SCSIDeviceConfig Config { get; }

        /// <summary>
        /// Get all configurable property names.
        /// </summary>
        string[] GetConfigKeys();

        /// <summary>
        /// Get the current value of a config property by name.
        /// </summary>
        string GetConfigValue(string key);

        /// <summary>
        /// Set a config property by name and string value.
        /// Returns true if the key was recognized and value parsed successfully.
        /// </summary>
        bool SetConfigValue(string key, string value);
    }

    /// <summary>
    /// Implemented by SCSI host adapter controllers to expose their device slots
    /// for inspection and configuration by console commands and Avalonia UI.
    /// </summary>
    public interface ISCSIHostAdapter
    {
        /// <summary>
        /// Maximum number of SCSI device slots (typically 7).
        /// </summary>
        int MaxSCSIDevices { get; }

        /// <summary>
        /// Get the SCSI device at the given ID, or null if slot is empty.
        /// </summary>
        SCSIFullDevice? GetSCSIDevice(int scsiId);

        /// <summary>
        /// Create a SCSI device from config at the given ID.
        /// </summary>
        void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config);

        /// <summary>
        /// Remove the SCSI device at the given ID (unmounts first if needed).
        /// </summary>
        void RemoveSCSIDevice(int scsiId);
    }
}

