//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using RetroCore.Abstractions.Configuration; using RetroCore.Buses.NDBus.Configuration;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// The SINTRAN-emulation layer's configurable settings, exposed through the project's standard
    /// component-configuration contract so they can be set from an .ini script or the command line
    /// (the <c>Config</c> command, taking a key and a value) instead of from the process
    /// environment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHICH LANE THIS APPLIES TO - read before using either setting. These are settings of the C#
    /// SINTRAN EMULATION, which answers MON calls in the standalone DOM-runner lane
    /// (<c>Nd500MachineShell</c>). On the real-SINTRAN lane - ND-100 + octobus or the 3022 bus
    /// interface - a MON call is FORWARDED to the real SINTRAN III on the emulated ND-100 and this
    /// layer never answers it, so neither setting has any effect there.
    /// </para>
    /// <para>
    /// That is not a limitation to work around; it is the project goal. A run our C# emulation
    /// answered does not count as running a program under SINTRAN. It also explains a real
    /// measurement from 2026-08-26: LED's terminal type could only be fixed with
    /// <c>SET-T-T,,93</c> at the SINTRAN level, and answering LED's own prompt never could - LED
    /// asks SINTRAN via MON 16B MGTTY, and on that lane SINTRAN is the one that answers.
    /// </para>
    /// <para>
    /// Setting <c>terminal_type</c> and expecting it to change LED's behaviour on the octobus lane
    /// is therefore a mistake the key name cannot prevent, which is why it is written down here.
    /// </para>
    /// </remarks>
    public partial class SintranEmulation : IDeviceConfigurable
    {
        /// <summary>
        /// The settings surface. Explicit array rather than reflection, matching
        /// <c>SCSIDeviceConfig._configKeys</c> - this is introspected by console commands and the
        /// Avalonia device manager, so it is a deliberate public contract, not an accident of
        /// which fields happen to be public.
        /// </summary>
        private static readonly string[] s_configKeys = new string[]
        {
            "ndix_disk_image",
            "terminal_type"
        };

        /// <summary>
        /// Root-disk image backing MON 600B NDIX, or null for none.
        /// Replaces the NDIX_DISK_IMAGE environment variable.
        /// </summary>
        private string? _ndixDiskImagePath;

        /// <summary>
        /// Terminal type a device adopts on its first MON 16B MGTTY, or null to use the built-in
        /// default. Replaces the ND500X_TERMINAL_TYPE environment variable.
        /// </summary>
        private int? _terminalTypeDefault;

        /// <inheritdoc/>
        public string[] GetConfigKeys()
        {
            // Copy so a caller cannot mutate our key list - same reason as SCSIDeviceConfig.
            string[] copy = new string[s_configKeys.Length];
            Array.Copy(s_configKeys, copy, s_configKeys.Length);
            return copy;
        }

        /// <inheritdoc/>
        public string GetConfigValue(string key)
        {
            switch (key.ToLowerInvariant())
            {
                case "ndix_disk_image":
                    return ResolveNdixDiskImagePath() ?? string.Empty;

                case "terminal_type":
                    return ResolveTerminalTypeDefault().ToString();

                default:
                    return string.Empty;
            }
        }

        /// <inheritdoc/>
        public bool SetConfigValue(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "ndix_disk_image":
                    // Empty clears it back to "no image", which is a legitimate setting and not the
                    // same as never having configured one.
                    _ndixDiskImagePath = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                    // Drop any already-opened stream so the next MON 600B picks the new path up.
                    // Without this a mid-run change would be accepted and then silently ignored,
                    // which is the failure mode this whole migration exists to remove.
                    CloseNdixDiskImage();
                    return true;

                case "terminal_type":
                    if (int.TryParse(value, out int parsed))
                    {
                        _terminalTypeDefault = parsed;
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }

        /// <summary>
        /// The NDIX root-disk image path: the configured value if there is one, otherwise the
        /// deprecated environment variable.
        /// </summary>
        private string? ResolveNdixDiskImagePath()
        {
            if (_ndixDiskImagePath != null)
            {
                return _ndixDiskImagePath;
            }
            return LegacyEnvFallback.Get("NDIX_DISK_IMAGE", "ndix_disk_image");
        }

        /// <summary>
        /// The startup terminal type: the configured value if there is one, otherwise the
        /// deprecated environment variable, otherwise the built-in default.
        /// </summary>
        private int ResolveTerminalTypeDefault()
        {
            if (_terminalTypeDefault.HasValue)
            {
                return _terminalTypeDefault.Value;
            }

            string? e = LegacyEnvFallback.Get("ND500X_TERMINAL_TYPE", "terminal_type");
            if (e != null && int.TryParse(e, out int parsed))
            {
                return parsed;
            }

            return MonTerminalTypeDefault;
        }
    }
}

#endif
