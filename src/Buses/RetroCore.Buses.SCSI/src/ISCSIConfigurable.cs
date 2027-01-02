//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Configuration;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Implemented by SCSI device classes that expose their configuration
    /// for runtime inspection and modification by console commands and Avalonia UI.
    /// </summary>
    /// <remarks>
    /// GetConfigKeys, GetConfigValue and SetConfigValue come from <see cref="IDeviceConfigurable"/>, which
    /// the ND-500 processor and the Octobus station also have. Whatever lists or sets the settings of one
    /// of them can do it for all.
    /// </remarks>
    public interface ISCSIConfigurable : IDeviceConfigurable
    {
        /// <summary>
        /// The device's current configuration.
        /// </summary>
        SCSIDeviceConfig Config { get; }
    }
}
