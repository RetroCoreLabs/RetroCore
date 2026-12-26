//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Desktop.Hosting.Config
{
    /// <summary>
    /// Persisted main-window geometry.
    /// </summary>
    /// <remarks>
    /// Every field is nullable so "not set" is distinct from a real value — a fresh install leaves
    /// the window at its design size rather than snapping to a stored zero.
    /// </remarks>
    public sealed class WindowConfig
    {
        /// <summary>
        /// Gets or sets the window width in DIPs, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The persisted width.
        /// </value>
        public double? Width { get; set; }

        /// <summary>
        /// Gets or sets the window height in DIPs, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The persisted height.
        /// </value>
        public double? Height { get; set; }

        /// <summary>
        /// Gets or sets the window left position in DIPs, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The persisted X.
        /// </value>
        public double? X { get; set; }

        /// <summary>
        /// Gets or sets the window top position in DIPs, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The persisted Y.
        /// </value>
        public double? Y { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the window was maximized, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// <c>true</c> when maximized.
        /// </value>
        public bool? Maximized { get; set; }

        /// <summary>
        /// Gets or sets the side panel's state, or <c>null</c> when unset (open).
        /// </summary>
        /// <value>
        /// "open", "narrow" or "hidden".
        /// </value>
        public string? SidePanel { get; set; }

        /// <summary>
        /// Gets or sets the open side panel's width in DIPs, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// The persisted side panel width.
        /// </value>
        public double? SidePanelWidth { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the machine list's description part is folded
        /// to one line, or <c>null</c> when unset (open). House UI guide section 3.
        /// </summary>
        /// <value>
        /// <c>true</c> when folded.
        /// </value>
        public bool? MachineDescriptionFolded { get; set; }

        /// <summary>
        /// Gets or sets the height in DIPs the user dragged the description part's details to, or
        /// <c>null</c> when unset (as high as its text).
        /// </summary>
        /// <value>
        /// The persisted height of the details under the machine's name.
        /// </value>
        public double? MachineDescriptionHeight { get; set; }
    }

    /// <summary>
    /// Persisted global display settings: how a machine's picture fills the window.
    /// </summary>
    /// <remarks>
    /// Nullable like the window section, so an older config.json without this section reads as
    /// "not set" and the program uses its defaults: keep aspect ratio, sharp pixels.
    /// </remarks>
    public sealed class DisplayConfig
    {
        /// <summary>
        /// Gets or sets the scaling mode name, or <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// <c>fit</c> (keep aspect ratio, letterboxed), <c>stretch</c> or <c>integer</c>; read
        /// through <c>Controls.DisplayScaling.ParseName</c>, which turns anything else into the
        /// default.
        /// </value>
        public string? Scaling { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the picture is smoothed when scaled, or
        /// <c>null</c> when unset.
        /// </summary>
        /// <value>
        /// <c>true</c> for smooth (bilinear) scaling; <c>false</c> or unset for nearest-neighbour,
        /// which keeps every guest pixel a sharp block.
        /// </value>
        public bool? Smooth { get; set; }
    }

    /// <summary>
    /// Persisted debugger settings (currently the DAP-over-TCP listener state).
    /// </summary>
    public sealed class DebugConfig
    {
        /// <summary>
        /// Gets or sets a value indicating whether the DAP TCP server should auto-start, or <c>null</c>.
        /// </summary>
        /// <value>
        /// <c>true</c> to expose DAP on TCP at launch.
        /// </value>
        public bool? DapTcpEnabled { get; set; }

        /// <summary>
        /// Gets or sets the DAP TCP port, or <c>null</c> to let the gate pick its default.
        /// </summary>
        /// <value>
        /// The persisted TCP port.
        /// </value>
        public int? DapTcpPort { get; set; }
    }
}
