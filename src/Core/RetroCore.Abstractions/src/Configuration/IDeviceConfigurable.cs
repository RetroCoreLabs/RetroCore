//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Configuration
{
    /// <summary>
    /// Implemented by a component (CPU, controller, device) that exposes named settings for
    /// runtime inspection and modification by console commands, .ini scripts and the Avalonia UI.
    /// </summary>
    /// <remarks>
    /// <para>
    /// THIS IS NOT A NEW PATTERN. These three methods are lifted verbatim out of
    /// <c>Emulated.HW/Common/SCSI/ISCSIConfigurable.cs</c>, which has been the project's
    /// component-configuration contract for SCSI devices and already has two consumers:
    /// <c>Emulated.Debugger/DebugCommands.Devices.cs</c> (the <c>scsi config</c> command - lists
    /// keys when given no arguments, accepts <c>key=value</c> pairs to set) and
    /// <c>Emulated.UI.Avalon/Views/DeviceManagerWindow.axaml.cs</c> (the device manager grid).
    /// Only the NAME of that interface was SCSI-specific; the contract was always general.
    /// Lifting it means there is ONE contract rather than two of the same shape, and it means a
    /// component that implements this is rendered by the existing device-manager UI for free.
    /// </para>
    /// <para>
    /// WHY STRINGS. The command line and the .ini file are both text. A typed layer on top of a
    /// text protocol moves the parsing, it does not remove it - so the parse lives here, next to
    /// the field it is parsing into, where it can report a bad value properly.
    /// </para>
    /// <para>
    /// WHY THIS EXISTS AT ALL. Measured 2026-08-26: 111 distinct environment variables across 157
    /// read sites, 19 of them inside the engine, while <c>Emulated.Debugger</c> (209 CLI commands)
    /// and <c>RetroCore</c> (the .ini script host) read exactly zero. The root cause is that
    /// <c>CpuBase</c> has no back-reference to its owning machine, so from inside a CPU or a MON
    /// handler the process environment was the only globally reachable namespace. This interface
    /// is the bottom half of the fix - the component states what it can be told, and the machine
    /// pushes values down into it. Full analysis, catalog and plan:
    /// <c>E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md</c>.
    /// </para>
    /// <para>
    /// PUSH-DOWN, NOT PULL. A component must never reach upwards for its configuration. The
    /// machine calls <see cref="SetConfigValue"/> when it is configured; the component just holds
    /// the value. This keeps the dependency pointing one way, keeps the component testable with no
    /// machine at all, and structurally prevents the <c>static readonly</c> defect catalogued in
    /// section 2.3 of that document - a field written by a setter cannot be frozen by a type
    /// initialiser the way <c>ETHII_RX_INJECT</c> and <c>RETROCORE_ND100_CLOCK_ISOLATION</c> are.
    /// </para>
    /// </remarks>
    public interface IDeviceConfigurable
    {
        /// <summary>
        /// Get all configurable property names. Console commands and the Avalonia UI use this for
        /// generic introspection, so the returned array is the component's public settings surface.
        /// Return a copy if the backing store is mutable - see <c>SCSIDeviceConfig.GetConfigKeys</c>.
        /// </summary>
        string[] GetConfigKeys();

        /// <summary>
        /// Get the current value of a config property by name.
        /// Returns an empty string if the key is unknown.
        /// </summary>
        string GetConfigValue(string key);

        /// <summary>
        /// Set a config property by name and string value.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the key was recognised AND the value parsed. <c>false</c> covers both an
        /// unknown key and an unparseable value, exactly as <c>SCSIDeviceConfig.SetValue</c> does -
        /// the caller reports the failure, so a typo and a bad value are both visible rather than
        /// silently ignored.
        /// </returns>
        bool SetConfigValue(string key, string value);
    }
}
