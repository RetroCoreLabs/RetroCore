//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// A single discoverable machine as seen by <see cref="IMachineCatalogue"/>.
    /// Assembled at rescan time by reading <c>[Machine]</c> attribute metadata
    /// off every <c>MachineBase</c>-derived type in every scanned DLL. The
    /// catalogue hands these entries to menu builders, tab-completion
    /// providers, and the <c>machine.*</c> command family.
    ///
    /// <para>Immutable value object. Construct once per rescan; never mutate.</para>
    /// </summary>
    public sealed class MachineCatalogueEntry
    {
        /// <summary>Stable short identifier used in scripts and CLI commands (e.g. "tiki100", "appleiiplus", "cpm80").</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Human-readable name shown in selection UIs (e.g. "Tiki-100", "Apple II+").</summary>
        public string DisplayName { get; init; } = string.Empty;

        /// <summary>CPU family or grouping key used to cluster menu entries (e.g. "Z80", "6502", "68k", "Nord").</summary>
        public string Family { get; init; } = string.Empty;

        /// <summary>Original hardware vendor (e.g. "Tiki Data", "Apple Computer", "Norsk Data"). May be empty.</summary>
        public string Vendor { get; init; } = string.Empty;

        /// <summary>Free-form description shown in pickers and the <c>machine.info</c> command. May be empty.</summary>
        public string ShortDescription { get; init; } = string.Empty;

        /// <summary>Embedded-resource path of an icon used by graphical pickers. May be <see langword="null"/>.</summary>
        public string? IconResource { get; init; }

        /// <summary>Path — relative to the machine DLL directory — of a Cli script executed automatically at attach time. May be <see langword="null"/>.</summary>
        public string? DefaultStartupScript { get; init; }

        /// <summary>Free-form tags (e.g. "micro", "16-bit", "cp/m"). Case-insensitive match.</summary>
        public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Folder this machine keeps its ROMs and media in, under the Machines root.
        /// </summary>
        /// <value>
        /// The <c>[Machine] FolderName</c>. NOT unique: machines that share ROMs and disk images
        /// share a folder, and every Macintosh model shares "Macintosh".
        /// </value>
        /// <remarks>
        /// Carried on the entry so a host can tell a folder used by ONE model from a folder shared
        /// by several without loading any assembly to read the attribute again. That distinction
        /// decides whether settings left over from before configuration was split per model can
        /// safely be adopted, or whether adopting them would hand one model another model's setup.
        /// </remarks>
        public string FolderName { get; init; } = string.Empty;

        /// <summary>Absolute path of the DLL that contains the machine. Safe to pass to <c>Assembly.LoadFrom</c>.</summary>
        public string AssemblyPath { get; init; } = string.Empty;

        /// <summary>Full name of the <c>MachineBase</c>-derived type inside the DLL.</summary>
        public string MachineTypeFullName { get; init; } = string.Empty;

        /// <summary>
        /// <see langword="true"/> when every file the <c>[Machine]</c>
        /// attribute listed in <c>RequiredFiles</c> resolves to an existing
        /// file relative to <see cref="AssemblyPath"/>. Pickers gray out
        /// entries where this is <see langword="false"/>.
        /// </summary>
        public bool FilesPresent { get; init; }

        /// <summary>Native display width in pixels, or zero when the machine has no display.</summary>
        public int ScreenWidth { get; init; }

        /// <summary>Native display height in pixels, or zero when the machine has no display.</summary>
        public int ScreenHeight { get; init; }

        /// <summary>Horizontal pixel-aspect factor — how many window pixels wide each native pixel should render at base scale. Tiki-100 uses 1 (square pixels horizontally); some machines use 2 for double-wide pixels. Default 1 when unspecified.</summary>
        public int XFactor { get; init; } = 1;

        /// <summary>Vertical pixel-aspect factor — how many window pixels tall each native pixel should render at base scale. Tiki-100 uses 2 to double-scale its 256-line output to a 512-line display; Apple II uses 2 to unsqueeze its 192-line hires mode; Dragon uses 1. Default 1 when unspecified.</summary>
        public int YFactor { get; init; } = 1;
    }
}
