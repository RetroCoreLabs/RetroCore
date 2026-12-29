//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base.Help;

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
    [MachineHelp("Sun", "Sparcstation")]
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
        Description = "SPARCstation 1 boot PROM.",
        Files = new[] { "ss1v29.rom" },
        TestedSize = 131_072,
        TestedMd5 = "00dde9f63983961025740d0e9ff990f7")]
    [MachineRom(Sun4cMachine.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4cMachine.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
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
    [MachineHelp("Sun", "Sparcstation")]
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
        Description = "SPARCstation 1+ boot PROM 525-1108-05, rev 1.3.",
        Files = new[] { "525-1108-05_1.3_ver_4.bin" },
        TestedSize = 131_072,
        TestedMd5 = "0f02374ccb2358216104c20dc669ec69")]
    [MachineRom(Sun4cMachine.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    // Boot PROM 1.3 stops at the FCode of the TurboGX+ ("Unimplemented FCode token"), so that card is no
    // choice here (docs/PROM-IMAGES.md).
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.CgThreeValue,
        Values = SunSbusScreenSlots.EmptyValue + "|" + SunSbusScreenSlots.CgThreeValue,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue,
        Values = SunSbusScreenSlots.EmptyValue + "|" + SunSbusScreenSlots.CgThreeValue,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, Default = SunSbusScreenSlots.EmptyValue,
        Values = SunSbusScreenSlots.EmptyValue + "|" + SunSbusScreenSlots.CgThreeValue,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    public sealed class Sun4cSS1PlusMachine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 1+.
        /// </summary>
        public Sun4cSS1PlusMachine() : base("ss1+") { }

        /// <inheritdoc/>
        private protected override string? RefusalOf(SunSbusScreenCard card)
        {
            return card == SunSbusScreenCard.TurboGxPlus ? "boot PROM 1.3 of the SPARCstation 1+ cannot start a TurboGX+ card." : null;
        }
    }

    /// <summary>
    /// Sun SPARCstation IPC (4/40): 25 MHz SPARC v7, Sun-4c MMU, CG3, ESP SCSI.
    /// </summary>
    [MachineHelp("Sun", "Sparcstation")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 25_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation IPC Emulator",
        Description = "Sun SPARCstation IPC (4/40), Sun-4c: 25 MHz SPARC v7, Sun-4c MMU, 16 MB RAM, the board's own black and white screen (bwtwo), ESP SCSI, LANCE Ethernet, Z8530 serial with Sun keyboard and mouse.",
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
        Files = new[] { "ipc.bin" },
        TestedSize = 131_072,
        TestedMd5 = "d73a2d2b27bc7254c4eb74794c8a8909")]
    [MachineRom(Sun4cMachine.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4cMachine.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, NotOnThisModel = true)]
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
    [MachineHelp("Sun", "Sparcstation")]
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
        Description = "SPARCstation IPX boot PROM.",
        Files = new[] { "ipx-29.rom" },
        TestedSize = 262_144,
        TestedMd5 = "4671385b96e3e9b4bc1bae7b6ac07939")]
    [MachineRom(Sun4cMachine.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4cMachine.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, NotOnThisModel = true)]
    public sealed class Sun4cIPXMachine : Sun4cMachine
    {
        /// <summary>
        /// Constructs a SPARCstation IPX.
        /// </summary>
        public Sun4cIPXMachine() : base("ipx") { }
    }
}
