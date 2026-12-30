//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.AppleII
{
    // ─────────────────────────────────────────────────────────────────────────
    // Per-model catalogue entries. Each is a thin subclass of AppleIIMachine that
    // pins an AppleIIModel via its parameterless constructor (the host attaches
    // machines with Activator.CreateInstance, so every catalogue entry needs a
    // distinct type with a no-arg ctor). They share the "AppleII" FolderName, so
    // every variant resolves ROMs from the same  Machines\AppleII\ROMs  folder;
    // the [MachineRom] slots below differ per model (filenames + accepted sizes).
    // The [MediaDirectory] folders are inherited from the AppleIIMachine base.
    //
    // The CPU, video model, soft-switch gating, keyboard capabilities, and memory
    // size all come from AppleIIModelConfigs.For(model) (see AppleIIModel.cs).
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Apple ][ (1977) — 6502, Integer BASIC + non-autostart Monitor, uppercase-only, no IIe memory management.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleii-original", DisplayName = "Apple ][ (Original)",
        WindowTitle = "Apple ][", Description = "Apple ][ (1977) — 6502, Integer BASIC + Monitor, 40x24 text, uppercase-only keyboard.",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Apple Computer", Tags = new[] { "micro", "6502", "1977" })]
    [MachineRom("system", Required = true, Description = "Integer BASIC + Monitor.",
        Files = new[] { "apple2o.rom", "apple2.rom", "appleII.rom", "intbasic.rom" },
        Sizes = new[] { 0x0800, 0x2800, 0x3000 },
        TestedMd5 = "2a68f049d44e326574b95c0ec638c1ca")]
    [MachineRom("video", Required = false, Description = "Uppercase character generator (341-0036 / a2.chr).",
        Files = new[] { "a2.chr", "341-0036.chr", "3410036.bin", "APPLE2E_VIDEO.ROM" },
        Sizes = new[] { 0x0800, 0x1000 },
        TestedMd5 = "9123fff3442c0e688cc6816be88dd4ab")]
    [MachineOption(Name = BoardOption, Kind = MachineOptionKind.Enum, Default = "1", RequiresReset = false,
        Values = "1|0", ValueLabels = "1=Revision 1|0=Revision 0",
        Description = "The revision of the board. Revision 0, the first one, has four colours in high resolution (black, white, violet and green) and violet and green edges on all text. In an .ini script: machine.start appleii-original --args \"--board=0\".")]
    [MachineOption(Name = AppleIICards.Option + AppleIICards.VideotermSlot, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Slot3Values, ValueLabels = AppleIICards.Slot3Labels, Description = AppleIICards.Description)]
    [MachineHelp("AppleII")]
    public sealed class AppleIIOriginalMachine : AppleIIMachine
    {
        /// <summary>Construct an original Apple ][.</summary>
        public AppleIIOriginalMachine() : base(AppleIIModel.AppleII) { }

        private const string BoardOption = "board";
        private const string BoardArg = "--" + BoardOption + "=";

        /// <summary>Takes <c>--board=0|1</c> and what every Apple II takes.</summary>
        /// <param name="args">The arguments.</param>
        /// <exception cref="ArgumentException">There is no such board.</exception>
        public override void ConfigureFromArgs(string[] args)
        {
            base.ConfigureFromArgs(args);
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(BoardArg, StringComparison.OrdinalIgnoreCase)) continue;
                Video.IsRevision0 = args[i].Substring(BoardArg.Length).Trim() switch
                {
                    "0" => true,
                    "1" => false,
                    _ => throw new ArgumentException(args[i] + ": the board is revision 0 or 1."),
                };
            }
        }
    }

    /// <summary>Apple ][+ (1979) — 6502, Applesoft + Autostart Monitor, uppercase-only.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleiiplus", DisplayName = "Apple ][+",
        WindowTitle = "Apple ][+", Description = "Apple ][+ (1979) — 6502, Applesoft BASIC + Autostart Monitor, 48K + Language Card.",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Apple Computer", Tags = new[] { "micro", "6502", "1979" })]
    [MachineRom("system", Required = true, Description = "Applesoft + Autostart Monitor.",
        Files = new[] { "apple.rom", "apple2plus.rom", "appleII+.rom", "appleii+.rom", "apple2p.rom" },
        Sizes = new[] { 0x2800, 0x3000 },
        TestedMd5 = "5be2fd85a99905d57785390b8b6c4ed6")]
    [MachineRom("video", Required = false, Description = "Uppercase character generator (341-0036 / a2.chr).",
        Files = new[] { "a2.chr", "341-0036.chr", "3410036.bin", "APPLE2E_VIDEO.ROM" },
        Sizes = new[] { 0x0800, 0x1000 },
        TestedMd5 = "9123fff3442c0e688cc6816be88dd4ab")]
    [MachineOption(Name = AppleIICards.Option + AppleIICards.VideotermSlot, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Slot3Values, ValueLabels = AppleIICards.Slot3Labels, Description = AppleIICards.Description)]
    [MachineHelp("AppleII")]
    public sealed class AppleIIPlusMachine : AppleIIMachine
    {
        /// <summary>Construct an Apple ][+.</summary>
        public AppleIIPlusMachine() : base(AppleIIModel.AppleIIPlus) { }
    }

    /// <summary>Apple ][ J-Plus — Japanese ][+ with katakana in its character ROM, shown with annunciator 2 off.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleii-jplus", DisplayName = "Apple ][ J-Plus",
        WindowTitle = "Apple ][ J-Plus", Description = "Apple ][ J-Plus — Japanese ][+ with katakana character set (AN2-selected).",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Apple Computer", Tags = new[] { "micro", "6502", "japan" })]
    [MachineRom("system", Required = true, Description = "J-Plus Applesoft + Monitor.",
        Files = new[] { "apple2jp.rom", "a2jp.rom", "apple.rom" },
        Sizes = new[] { 0x2800, 0x3000 },
        TestedMd5 = "5be2fd85a99905d57785390b8b6c4ed6")]
    [MachineRom("video", Required = false, Description = "Katakana character generator (a2jp.chr).",
        Files = new[] { "a2jp.chr", "apple2jp.chr", "3410070.bin" },
        Sizes = new[] { 0x0800, 0x1000 })]
    [MachineOption(Name = AppleIICards.Option + AppleIICards.VideotermSlot, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Slot3Values, ValueLabels = AppleIICards.Slot3Labels, Description = AppleIICards.Description)]
    [MachineHelp("AppleII")]
    public sealed class AppleIIJPlusMachine : AppleIIMachine
    {
        /// <summary>Construct an Apple ][ J-Plus.</summary>
        public AppleIIJPlusMachine() : base(AppleIIModel.AppleIIJPlus) { }
    }

    /// <summary>Apple //e (1983) — 6502, 16K ROM, 128K, lowercase + alt-charset (no MouseText), full keyboard.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleiie", DisplayName = "Apple //e",
        WindowTitle = "Apple //e", Description = "Apple //e (1983) — 6502, 128K, 80-column firmware, lowercase, full keyboard.",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Apple Computer", Tags = new[] { "micro", "6502", "1983", "diskii" })]
    // Its own ROM first; the ROM of the enhanced //e works too and is what most ROM folders hold.
    [MachineRom("system", Required = true, Description = "Apple //e ROM of 1983 (CD + EF); the enhanced one also works.",
        Files = new[] { "apple2eu.rom", "apple2e.rom", "APPLE2E.ROM", "appleIIe.rom" },
        Sizes = new[] { 0x4000, 0x8000 },
        TestedMd5 = "e14eae591b3569f54802f99c0355c817")]
    [MachineRom("video", Required = false, Description = "//e character generator with lowercase (342-0133).",
        Files = new[] { "342-0133.bin", "3420133.bin", "APPLE2E_VIDEO.ROM", "apple2e_video.rom", "342-0265-A.bin", "3420265A.bin" },
        Sizes = new[] { 0x0800, 0x1000 },
        TestedMd5 = "9123fff3442c0e688cc6816be88dd4ab")]
    [MachineHelp("AppleII")]
    public sealed class AppleIIeMachine : AppleIIMachine
    {
        /// <summary>Construct an Apple //e.</summary>
        public AppleIIeMachine() : base(AppleIIModel.AppleIIe) { }
    }

    /// <summary>Enhanced Apple //e (1985) — 65C02, enhanced 16K ROM, lowercase + MouseText, double-hi-res.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleiie-enhanced", DisplayName = "Enhanced Apple //e",
        WindowTitle = "Enhanced Apple //e", Description = "Enhanced Apple //e (1985) — 65C02, 128K, MouseText, double-hi-res, full keyboard.",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Apple Computer", Tags = new[] { "micro", "65c02", "1985", "diskii" })]
    [MachineRom("system", Required = true, Description = "Enhanced //e 16K ROM (65C02).",
        Files = new[] { "apple2e.rom", "APPLE2E.ROM", "apple2ee.rom", "appleIIe.rom" },
        Sizes = new[] { 0x4000, 0x8000 },
        TestedMd5 = "003a780b461c96ae3e72861ed0f4d3d9")]
    [MachineRom("video", Required = false, Description = "Enhanced //e character generator with MouseText (342-0265-A).",
        Files = new[] { "APPLE2E_VIDEO.ROM", "apple2e_video.rom", "342-0265-A.bin", "342-0265.bin", "3420265A.bin" },
        Sizes = new[] { 0x0800, 0x1000 },
        TestedMd5 = "9123fff3442c0e688cc6816be88dd4ab")]
    [MachineHelp("AppleII")]
    public sealed class AppleIIeEnhancedMachine : AppleIIMachine
    {
        /// <summary>Construct an Enhanced Apple //e.</summary>
        public AppleIIeEnhancedMachine() : base(AppleIIModel.AppleIIeEnhanced) { }
    }

    /// <summary>An Apple II clone (Pravetz, Unitron, …) — generic IIe-class base; supply system + character ROM via the ROMs folder or --rom overrides.</summary>
    [Machine(CpuClockHz = AppleIIClock.CpuHz, FolderName = "AppleII", Id = "appleii-clone", DisplayName = "Apple II Clone",
        WindowTitle = "Apple II Clone", Description = "Generic Apple II clone — IIe-class base; provide the system + character ROM yourself.",
        ScreenWidth = 560, ScreenHeight = 192, XFactor = 1, YFactor = 2,
        Family = "6502", Vendor = "Clone", Tags = new[] { "micro", "6502", "clone" })]
    [MachineRom("system", Required = true, Description = "Clone system ROM (any supported Apple II size).",
        Files = new[] { "apple2e.rom", "APPLE2E.ROM", "apple.rom", "clone.rom" },
        Sizes = new[] { 0x0800, 0x2800, 0x3000, 0x4000, 0x8000 },
        TestedMd5 = "003a780b461c96ae3e72861ed0f4d3d9")]
    [MachineRom("video", Required = false, Description = "Clone character generator ROM.",
        Files = new[] { "clone.chr", "APPLE2E_VIDEO.ROM", "a2.chr", "342-0265-A.bin", "3420265A.bin" },
        Sizes = new[] { 0x0800, 0x1000 },
        TestedMd5 = "9123fff3442c0e688cc6816be88dd4ab")]
    [MachineOption(Name = AppleIICards.Option + AppleIICards.VideotermSlot, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Slot3Values, ValueLabels = AppleIICards.Slot3Labels, Description = AppleIICards.Description)]
    [MachineHelp("AppleII")]
    public sealed class AppleIICloneMachine : AppleIIMachine
    {
        /// <summary>Construct a generic Apple II clone.</summary>
        public AppleIICloneMachine() : base(AppleIIModel.Clone) { }
    }
}
