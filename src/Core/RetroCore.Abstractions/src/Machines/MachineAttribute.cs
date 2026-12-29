//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Static identity metadata for an emulated machine class — folder name,
    /// window title, native screen dimensions, suggested scaling factors, and a
    /// free-form description.  Applied to the machine class itself; read via
    /// reflection by host UIs / factories / launchers that want to discover
    /// machine properties without instantiating the machine.  Additive —
    /// properties default to sensible empty values so early machines can opt in
    /// incrementally.
    ///
    /// <para>Lives in <c>Abstractions</c> so host UIs and tools can read it via
    /// reflection without pulling a dependency on <c>Machines.Base</c>.</para>
    ///
    /// <para>Renamed from the earlier <c>MachineDescriptionAttribute</c> — see
    /// <c>DOCS/MetadataAttributeRename.md</c> for the full old→new mapping so
    /// in-flight ports can update their decorations.</para>
    ///
    /// Example:
    /// <code>
    /// [Machine(
    ///     FolderName = "Generic8080",
    ///     WindowTitle = "Generic Intel 8080",
    ///     ScreenWidth = 0,
    ///     ScreenHeight = 0)]
    /// public sealed class Generic8080Machine : MachineBase { ... }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class MachineAttribute : Attribute
    {
        /// <summary>Stable identifier used as the folder name for machine-specific ROMs, save states, and configuration files on disk.</summary>
        public string FolderName { get; set; } = string.Empty;

        /// <summary>Title shown in emulator host windows / task-bar entries.</summary>
        public string WindowTitle { get; set; } = string.Empty;

        /// <summary>Native display width in pixels. Zero when the machine has no display (e.g., pure CP/M).</summary>
        public int ScreenWidth { get; set; }

        /// <summary>Native display height in pixels. Zero when the machine has no display.</summary>
        public int ScreenHeight { get; set; }

        /// <summary>Horizontal integer scale factor suggested to the host window (1 = native).</summary>
        public int XFactor { get; set; } = 1;

        /// <summary>Vertical integer scale factor suggested to the host window (1 = native).</summary>
        public int YFactor { get; set; } = 1;

        // There is deliberately NO display-refresh field here. It existed as `Frequency` until
        // 2026-09-04 — a name that read as the CPU clock, which it was not — and was removed
        // rather than kept, because the refresh rate belongs to the DISPLAY CHIP:
        // IDisplayChip's DisplayCapabilities.RefreshRate, which 26 chips already set.
        //
        // It cannot live correctly on the machine attribute:
        //  - the attribute is per-TYPE and static, but the rate is per-instance (PAL vs NTSC
        //    comes from Vic2Base's timing table) and can change at runtime (the GIME switches
        //    rate with video mode).
        //  - one machine can drive two displays at different rates (the C128's VIC-IIe + VDC).
        //
        // No machine ever set it and nothing read it as a refresh rate. The one consumer that
        // did read it, the WASM machine card, was rendering it under the label "Clock MHz" —
        // i.e. mistaking display refresh for the CPU clock, and showing 0 for every machine.
        // That now reads CpuClockHz. If a catalogue ever needs a refresh rate before the
        // machine is constructed, follow the XFactor/YFactor precedent: chip value wins, this
        // attribute only as the fallback — and wire the fallback, which this field never had.

        /// <summary>
        /// Nominal CPU clock in Hz, so a host can show a machine's speed without constructing it.
        /// Zero means the machine does not advertise one.
        /// </summary>
        /// <remarks>
        /// This is the ADVERTISED default, not the live value. It is per-type, so it cannot
        /// describe a machine whose clock depends on the instance or changes while running:
        ///  - a PAL or NTSC variant selected at construction.
        ///  - a model config supplying the rate, as the CoCo and Sun-3 do.
        ///  - a clock the guest switches at runtime, as the C128 does between 1 and 2 MHz.
        ///
        /// The live truth is always the machine's own CpuClockHz property. Read this attribute
        /// for catalogues and launchers; read the property once you hold a machine.
        /// </remarks>
        public double CpuClockHz { get; set; }

        /// <summary>
        /// The machine starts at full speed (as fast as the PC can) instead of being held at its
        /// rated clock. For a machine whose clocks follow the PC's own time, so that its programs keep
        /// the right time at any speed.
        /// </summary>
        /// <remarks>
        /// Only where the machine starts: the user's own choice (the <c>--speed</c> start option, the
        /// <c>machine.speed</c> command, the speed window) comes before it.
        /// </remarks>
        public bool StartsAtFullSpeed { get; set; }

        /// <summary>
        /// Keep this machine OUT of the host machine catalogue. It stays fully constructible in
        /// code and in tests; it is simply not offered as something a user can pick and boot.
        /// </summary>
        /// <remarks>
        /// For CPU-validation harnesses. A machine like <c>Generic8080</c> has no display, no
        /// console and no output surface at ALL, so choosing it from a graphical catalogue can
        /// only ever produce a black window that reads as a crash — which is exactly how it was
        /// reported (2026-09-05).
        ///
        /// The attribute is kept rather than deleted so the type still carries its name, family
        /// and description for the CLI chip browser, tests and documentation.
        /// </remarks>
        public bool Hidden { get; set; }

        /// <summary>Mouse protocol the machine expects. Determines button count, serial encoding, and host capture behaviour. Default <see cref="MouseType.None"/> means the host should not capture the mouse.</summary>
        public MouseType Mouse { get; set; } = MouseType.None;

        /// <summary>Free-form human-readable description shown in machine pickers and documentation.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Stable, short identifier used by the Cli machine catalogue (e.g. "tiki100", "appleii", "cpm80"). When empty, the catalogue falls back to <see cref="FolderName"/>.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Human-readable name shown in selection UIs (e.g. "Tiki-100", "Apple II+"). When empty, the catalogue falls back to <see cref="WindowTitle"/>.</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>CPU family or grouping key used to cluster entries in menus (e.g. "Z80", "6502", "68k", "Nord").</summary>
        public string Family { get; set; } = string.Empty;

        /// <summary>Original hardware vendor (e.g. "Tiki Data", "Apple Computer", "Norsk Data").</summary>
        public string Vendor { get; set; } = string.Empty;

        /// <summary>Embedded-resource path of a small icon used by graphical machine pickers (e.g. an Avalonia ResourceDictionary key). Optional.</summary>
        public string? IconResource { get; set; }

        /// <summary>Path — relative to the machine DLL directory — of a Cli script executed automatically at attach time. Optional.</summary>
        public string? DefaultStartupScript { get; set; }

        /// <summary>Support files the machine needs in order to boot (ROMs, disk images). Paths are relative to the machine DLL directory. The catalogue reports an entry as "files present" only when all of these exist.</summary>
        public string[] RequiredFiles { get; set; } = Array.Empty<string>();

        /// <summary>Free-form tags for grouping and search (e.g. "micro", "16-bit", "cp/m"). Match is case-insensitive.</summary>
        public string[] Tags { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Keys on the PC keyboard that do something special on this machine, most important
        /// first, each as a short text a host can show (e.g. "F11+A = abort (Sun L1-A)").
        /// </summary>
        /// <remarks>
        /// A host shows the first one in its window title next to the machine's name and lists
        /// them all in its message area, so no host carries a text about one particular machine.
        /// This is the NORMAL list for the machine type. A machine built in a way where a hint is
        /// not true changes its own list in its set-up code (MachineBase.SetKeyHints), and a host
        /// reads the running machine's list through <see cref="IMachineKeyHints"/>.
        /// </remarks>
        public string[] KeyHints { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Keys this machine needs that a host window would otherwise keep for itself.
        /// </summary>
        /// <remarks>
        /// A host window uses a few keys for its own commands; the RetroCore window app uses F11
        /// for full screen. A machine that names such a key here gets it instead, and the host
        /// keeps its other way to the same command (Ctrl+Alt+Enter for full screen). The Sun
        /// machines name F11: it is their L1 (Stop) key, and F11+A is the abort to the PROM
        /// monitor. A machine that merely HAS an F11 key but can live without it (the Mac) does
        /// not name it, so F11 keeps switching full screen there.
        /// </remarks>
        public RetroCore.Abstractions.Input.HostKey[] ClaimedHostKeys { get; set; } = Array.Empty<RetroCore.Abstractions.Input.HostKey>();
    }
}
