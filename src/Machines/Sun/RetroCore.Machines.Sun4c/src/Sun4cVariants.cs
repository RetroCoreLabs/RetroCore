//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Sun4c
{
    // ── Sun-4c family members as their own catalogue machines ─────────────────
    //
    // Same unsealed-base plus thin-sealed-subclass pattern BBC Micro and Mac Classic use.
    // Sun4cMachine itself is the SPARCstation 2 entry (id "sun4c", configId "ss2"). Each
    // subclass below pins one more model and passes its configId to the base constructor,
    // which does all the per-model wiring from Sun4cMachineConfig.
    //
    //   sun4c       SPARCstation 2    (the base class)  ss2-29.rom
    //   sun4c-ss1   SPARCstation 1                      ss1v29.rom
    //   sun4c-ss1p  SPARCstation 1+                     525-1108-05_1.3_ver_4.bin
    //   sun4c-ipc   SPARCstation IPC                    ipc.bin
    //   sun4c-ipx   SPARCstation IPX                    ipx-29.rom
    //
    // [Machine] and [MachineRom] are not inherited, so each subclass declares both. The
    // [MediaDirectory] folders are inherited, and every model shares the "Sun4c" folder, so
    // all the PROMs sit together in its ROMs folder and each model picks its own by name.
    //
    // The ELC and the SLC have configs but no catalogue entry: no PROM image for either is
    // known, so they could never start (TODO.md).

    /// <summary>
    /// Sun SPARCstation 1 (4/60): 20 MHz SPARC v7, Sun-4c MMU, CG3, ESP SCSI, LANCE Ethernet.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 20_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation 1 Emulator",
        Description = "Sun SPARCstation 1 (4/60), Sun-4c: 20 MHz SPARC v7, Sun-4c MMU, 16 MB RAM, CG3 colour frame buffer, ESP SCSI, LANCE Ethernet, Z8530 serial with Sun keyboard and mouse.",
        Id = "sun4c-ss1",
        DisplayName = "Sun SPARCstation 1",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4c", "sparc", "v7", "workstation", "sparcstation", "ss1" },
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 1 boot PROM (128 KB).",
        Files = new[] { "ss1v29.rom" })]
    public sealed class Sun4cSS1Machine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 1.
        /// </summary>
        public Sun4cSS1Machine() : base("ss1") { }
    }

    /// <summary>
    /// Sun SPARCstation 1+ (4/65): 25 MHz SPARC v7, Sun-4c MMU, CG3, ESP SCSI, LANCE Ethernet.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 25_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation 1+ Emulator",
        Description = "Sun SPARCstation 1+ (4/65), Sun-4c: 25 MHz SPARC v7, Sun-4c MMU, 16 MB RAM, CG3 colour frame buffer, ESP SCSI, LANCE Ethernet, Z8530 serial with Sun keyboard and mouse.",
        Id = "sun4c-ss1p",
        DisplayName = "Sun SPARCstation 1+",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4c", "sparc", "v7", "workstation", "sparcstation", "ss1+" },
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 1+ boot PROM 525-1108-05, rev 1.3 (128 KB).",
        Files = new[] { "525-1108-05_1.3_ver_4.bin" })]
    public sealed class Sun4cSS1PlusMachine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 1+.
        /// </summary>
        public Sun4cSS1PlusMachine() : base("ss1+") { }
    }

    /// <summary>
    /// Sun SPARCstation IPC (4/40): 25 MHz SPARC v7, Sun-4c MMU, CG3, ESP SCSI.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 25_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation IPC Emulator",
        Description = "Sun SPARCstation IPC (4/40), Sun-4c: 25 MHz SPARC v7, Sun-4c MMU, 16 MB RAM, CG3 colour frame buffer, ESP SCSI, Z8530 serial with Sun keyboard and mouse.",
        Id = "sun4c-ipc",
        DisplayName = "Sun SPARCstation IPC",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4c", "sparc", "v7", "workstation", "sparcstation", "ipc" },
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation IPC boot PROM.",
        Files = new[] { "ipc.bin" })]
    public sealed class Sun4cIPCMachine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation IPC.
        /// </summary>
        public Sun4cIPCMachine() : base("ipc") { }
    }

    /// <summary>
    /// Sun SPARCstation IPX (4/50): 40 MHz SPARC, Sun-4c MMU, CG6, ESP SCSI.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 40_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation IPX Emulator",
        Description = "Sun SPARCstation IPX (4/50), Sun-4c: 40 MHz SPARC, Sun-4c MMU, 32 MB RAM, CG6 frame buffer, ESP SCSI, Z8530 serial with Sun keyboard and mouse.",
        Id = "sun4c-ipx",
        DisplayName = "Sun SPARCstation IPX",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4c", "sparc", "workstation", "sparcstation", "ipx" },
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation IPX boot PROM (256 KB).",
        Files = new[] { "ipx-29.rom" })]
    public sealed class Sun4cIPXMachine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation IPX.
        /// </summary>
        public Sun4cIPXMachine() : base("ipx") { }
    }
}
