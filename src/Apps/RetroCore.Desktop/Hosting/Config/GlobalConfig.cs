//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Desktop.Hosting.Config
{
    /// <summary>
    /// The global (app-wide) configuration, stored as <c>ROOT/config.json</c>.
    /// </summary>
    /// <remarks>
    /// Holds defaults that apply across machines. Per-machine files override individual sections.
    /// Adding a new setting is one new property here (a missing key in an older file simply reads as
    /// the property default). Unknown keys written by a newer build are preserved via
    /// <see cref="Extra"/> rather than being dropped on the next save.
    /// </remarks>
    public sealed class GlobalConfig
    {
        /// <summary>
        /// Gets or sets the id of the machine used last, or <c>null</c> when none has been used.
        /// </summary>
        /// <value>
        /// The last-booted machine's catalogue id.
        /// </value>
        /// <remarks>
        /// Kept as a record only: the program never starts it at launch (Ronny's decision,
        /// 2026-11-18). Only <c>--machine &lt;id&gt;</c> starts a machine at launch.
        /// </remarks>
        public string? LastMachineId { get; set; }

        /// <summary>
        /// Gets or sets the machine ids the user has starred, or <c>null</c> when none are.
        /// </summary>
        /// <value>
        /// Catalogue ids, in the order they were starred.
        /// </value>
        public string[]? FavouriteMachineIds { get; set; }

        /// <summary>
        /// Gets or sets the recently booted machine ids, most recent first, or <c>null</c> when none.
        /// </summary>
        /// <value>
        /// Catalogue ids, newest first.
        /// </value>
        /// <remarks>
        /// Distinct from <see cref="LastMachineId"/>, which is the single machine used last. This
        /// is the short history the gallery's Recent filter shows.
        /// </remarks>
        public string[]? RecentMachineIds { get; set; }

        /// <summary>
        /// Gets or sets the machines whose help has opened by itself, or <c>null</c> when none has.
        /// </summary>
        /// <value>
        /// Catalogue ids.
        /// </value>
        public string[]? HelpShownMachineIds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether "Do not show again" is ticked in the help window.
        /// </summary>
        /// <value>
        /// <c>true</c> when no machine's help opens by itself. retrocore-cli reads it too.
        /// </value>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool HelpAtStartOff { get; set; }

        /// <summary>
        /// Gets or sets how the side panel's machine list is grouped, or <c>null</c> when unset (by CPU).
        /// </summary>
        /// <value>
        /// "cpu", "brand" or "az".
        /// </value>
        public string? MachineGrouping { get; set; }

        // No theme here. This class had a Theme property that nothing read; the app theme is kept
        // by Themes.ThemeManager alone (preferences.txt), so a second copy could only disagree with
        // it. An older config.json that still has "Theme" keeps it in Extra, untouched and unused.

        /// <summary>
        /// Gets or sets the persisted window geometry, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The window section.
        /// </value>
        public WindowConfig? Window { get; set; }

        /// <summary>
        /// Gets or sets the display settings (scaling mode, smoothing), or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The display section. Set from Preferences, Display tab; applies to every machine.
        /// </value>
        public DisplayConfig? Display { get; set; }

        /// <summary>
        /// Gets or sets the global input defaults (gamepad bindings), or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The input section.
        /// </value>
        public InputConfig? Input { get; set; }

        /// <summary>
        /// Gets or sets the debugger defaults (DAP TCP), or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The debug section.
        /// </value>
        public DebugConfig? Debug { get; set; }

        /// <summary>
        /// Gets or sets the catch-all bag of keys written by a newer build, preserved across saves.
        /// </summary>
        /// <value>
        /// Unknown JSON members not mapped to a property.
        /// </value>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }
    }
}
