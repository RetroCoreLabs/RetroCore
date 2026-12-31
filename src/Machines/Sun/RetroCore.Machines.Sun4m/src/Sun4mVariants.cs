//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.Sun4m
{
    // ── Sun-4m family members as their own catalogue machines ─────────────────
    //
    // Sun4mMachine itself is the OpenBIOS entry (id "sun4m"). The models here pass themselves to
    // their base class, which builds the board from Sun4mMachineConfig:
    //
    //   sun4m-ss4      SPARCstation 4     ss4.bin, on Sun4mMicroSparc2Machine
    //   sun4m-ss10     SPARCstation 10    ss10_v2.25_rom, ss10.bin, ss10-rom.bin (no OpenBIOS)
    //   sun4m-ss20     SPARCstation 20    ss20_v2.25_rom, ss20.bin, ss20-rom.bin (no OpenBIOS)
    //
    // The SS10 and SS20 need the real Sun PROM: their slot is Required and lists no OpenBIOS, so
    // without it the host shows the missing-ROM notice (Ronny's decision of 2026-11-17,
    // Sun4mMachine.PromSlotReport).
    //
    // [Machine] and [MachineRom] are not inherited, so each subclass declares both. The
    // [MediaDirectory] folders are inherited, so every model shares the "Sun4m" folder.

    /// <summary>
    /// Sun SPARCstation 4: microSPARC II at 110 MHz, one SBus slot, TCX frame buffer.
    /// </summary>
    /// <remarks>
    /// Built on <see cref="Sun4mMicroSparc2Machine"/>: the SS4 has the SS5's microSPARC-II, and runs its own
    /// Sun PROM (<c>ss4.bin</c>, 512 KB, "SPARCstation 4" in its banner text), with the board's own
    /// screen, the TCX. The PROM numbers the SBus slots from 0 at 0x30000000, one lower than the
    /// SS5's; the device tree of a real SS4 has the TCX in slot 2, at 0x50000000.
    /// </remarks>
    [MachineHelp("Sun", "Sparcstation")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 110_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 4 Emulator",
        Description = "Sun SPARCstation 4, Sun-4m: 110 MHz microSPARC-II, the board's own TCX colour screen. SunOS 4.1.4 starts from its disk.",
        Id = "sun4m-ss4",
        DisplayName = "Sun SPARCstation 4",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss4" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 4 boot PROM.",
        Files = new[] { "ss4.bin" },
        TestedSize = 524_288,
        TestedMd5 = "1e21573908f36f2318a0bc658bd920ca")]
    [MachineRom(Sun4mSbus.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4mSbus.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
    [MachineOption(Name = SunSbusScreenSlots.Slot0, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    public sealed class Sun4mSS4Machine : Sun4mMicroSparc2Machine, IGraphicsMachine, IMultiDisplayMachine
    {
        private const int TcxSlot = 2;

        /// <summary>
        /// Constructs a SPARCstation 4 with an empty PROM, for a host that loads <c>ss4.bin</c> afterwards.
        /// </summary>
        public Sun4mSS4Machine() : base(Sun4mMachineVariant.SS4, PlugCards)
        {
        }

        /// <summary>
        /// Constructs a SPARCstation 4 from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image (<c>ss4.bin</c>); it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mSS4Machine(byte[] promImage) : base(Sun4mMachineVariant.SS4, promImage, PlugCards)
        {
        }

        /// <summary>
        /// The screen with the boot PROM's text; null when there is none.
        /// </summary>
        public IDisplayChip Display => Sbus.Screens!.First!;

        /// <inheritdoc/>
        IReadOnlyList<IDisplayChip> IMultiDisplayMachine.Displays => Sbus.Screens!.Screens;

        /// <inheritdoc/>
        string? IMultiDisplayMachine.ScreenName(int index) => Sbus.Screens!.NameOfScreen(index);

        private static void PlugCards(Sun4mSbus sbus)
        {
            Sun4mTcxCard tcx = new Sun4mTcxCard(Sun4mSbus.SlotBase(TcxSlot), "TCX");
            sbus.Slot(TcxSlot).Plug(tcx);
            sbus.DeclareScreenSlots(0, new[] { SunSbusScreenCard.Empty }, tcx.Tcx, "TCX (on board)");
        }
    }

    /// <summary>
    /// Sun SPARCstation 10: SuperSPARC, up to four CPUs on the MBus, with a TurboGX+ card in place of its cgfourteen frame buffer (not built).
    /// </summary>
    [MachineHelp("Sun", "Sparcstation")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 40_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 10 Emulator",
        Description = "Sun SPARCstation 10, Sun-4m: 40 MHz SuperSPARC, 64 MB RAM. The board's own screen (cgfourteen) is not built; a TurboGX+ card, which needs its own ROM (sunw,501-2253.bin), stands in. Without the ROM or the card the text is on Terminal 1 (ttya) and the keys are typed in the Display tab. SunOS 4.1.4 starts from its disk.",
        Id = "sun4m-ss10",
        DisplayName = "Sun SPARCstation 10",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        // Mouse Systems 5-byte serial mouse on SCC0 channel B (Sun4mSlavio).
        Mouse = RetroCore.Abstractions.Machines.MouseType.SunMouseSystems,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss10" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 10 PROM (Sun OBP 2.25, ss10_v2.25_rom or ss10.bin).",
        Files = new[] { "ss10_v2.25_rom", "ss10.bin", "ss10-rom.bin" },
        TestedSize = 524_288,
        TestedMd5 = "6ff6507deb8badc25d54d76615e0b167")]
    [MachineRom(Sun4mSbus.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4mSbus.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
    [MachineOption(Name = SunSbusScreenSlots.Slot0, Default = SunSbusScreenSlots.TurboGxPlusValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = JitOption, Default = "auto", Values = JitValues, ValueLabels = JitLabels, ValueDescriptions = JitValueDescriptions,
        Description = JitDescription)]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-4m SCSI CD-ROM images (.iso)")]
    public sealed class Sun4mSS10Machine : Sun4mMachine, IPointerInputMachine, IMultiDisplayMachine, IAudioMachine, IAudioPortsMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 10.
        /// </summary>
        public Sun4mSS10Machine() : base(Sun4mMachineVariant.SS10) { }

        /// <summary>
        /// Constructs a SPARCstation 10 with the ROMs of another media folder.
        /// </summary>
        /// <param name="mediaFolder">
        /// The media folder, which holds the ROMs folder.
        /// </param>
        public Sun4mSS10Machine(string mediaFolder) : base(Sun4mMachineVariant.SS10, mediaFolder) { }

        /// <inheritdoc/>
        IReadOnlyList<IDisplayChip> IMultiDisplayMachine.Displays => Screens.Screens;

        /// <inheritdoc/>
        string? IMultiDisplayMachine.ScreenName(int index) => Screens.NameOfScreen(index);

        /// <inheritdoc/>
        public ISoundMixer Mixer => Sound.Mixer;

        /// <inheritdoc/>
        IReadOnlyList<IMidiPort> IAudioPortsMachine.MidiPorts => System.Array.Empty<IMidiPort>();

        /// <inheritdoc/>
        IReadOnlyList<IAudioInputPort> IAudioPortsMachine.AudioInputPorts => Sound.AudioInputs;
    }

    /// <summary>
    /// Sun SPARCstation 20: SuperSPARC II, up to four CPUs on the MBus, with a TurboGX+ card in place of its cgfourteen frame buffer (not built).
    /// </summary>
    /// <remarks>
    /// About the real machine:
    /// https://oldcomputer.info/pc/sun20/index.htm
    /// </remarks>
    [MachineHelp("Sun", "Sparcstation")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 20 Emulator",
        Description = "Sun SPARCstation 20, Sun-4m: 50 MHz SuperSPARC II, 64 MB RAM. The board's own screen (cgfourteen) is not built; a TurboGX+ card, which needs its own ROM (sunw,501-2253.bin), stands in. Without the ROM or the card the text is on Terminal 1 (ttya) and the keys are typed in the Display tab. SunOS 4.1.4 starts from its disk. Pictures of the real machine: https://oldcomputer.info/pc/sun20/index.htm",
        Id = "sun4m-ss20",
        DisplayName = "Sun SPARCstation 20",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        // Mouse Systems 5-byte serial mouse on SCC0 channel B (Sun4mSlavio).
        Mouse = RetroCore.Abstractions.Machines.MouseType.SunMouseSystems,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss20" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 20 PROM (Sun OBP 2.25, ss20_v2.25_rom or ss20.bin).",
        Files = new[] { "ss20_v2.25_rom", "ss20.bin", "ss20-rom.bin" },
        TestedSize = 524_288,
        TestedMd5 = "910bd7306fcec38361fc4c3a2be50fa0")]
    [MachineRom(Sun4mSbus.CgThreePromSlot, Required = false,
        Description = "cgthree card FCode PROM, Sun 501-1415 (2 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.CgThreePromFile },
        TestedSize = 2_048,
        TestedMd5 = "40ed1f26309a4584a19903f2120cdc44")]
    [MachineRom(Sun4mSbus.TurboGxPlusPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the boot PROM does not find the card.",
        Files = new[] { SunSbusScreenSlots.TurboGxPlusPromFile },
        TestedSize = 32_768,
        TestedMd5 = "6b43b40d94ea67ef39c2ef5b6ce6e5a7")]
    [MachineOption(Name = SunSbusScreenSlots.Slot0, Default = SunSbusScreenSlots.TurboGxPlusValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = JitOption, Default = "auto", Values = JitValues, ValueLabels = JitLabels, ValueDescriptions = JitValueDescriptions,
        Description = JitDescription)]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-4m SCSI CD-ROM images (.iso)")]
    public sealed class Sun4mSS20Machine : Sun4mMachine, IPointerInputMachine, IMultiDisplayMachine, IAudioMachine, IAudioPortsMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 20.
        /// </summary>
        public Sun4mSS20Machine() : base(Sun4mMachineVariant.SS20) { }

        /// <summary>
        /// Constructs a SPARCstation 20 with the ROMs of another media folder.
        /// </summary>
        /// <param name="mediaFolder">
        /// The media folder, which holds the ROMs folder.
        /// </param>
        public Sun4mSS20Machine(string mediaFolder) : base(Sun4mMachineVariant.SS20, mediaFolder) { }

        /// <inheritdoc/>
        IReadOnlyList<IDisplayChip> IMultiDisplayMachine.Displays => Screens.Screens;

        /// <inheritdoc/>
        string? IMultiDisplayMachine.ScreenName(int index) => Screens.NameOfScreen(index);

        /// <inheritdoc/>
        public ISoundMixer Mixer => Sound.Mixer;

        /// <inheritdoc/>
        IReadOnlyList<IMidiPort> IAudioPortsMachine.MidiPorts => System.Array.Empty<IMidiPort>();

        /// <inheritdoc/>
        IReadOnlyList<IAudioInputPort> IAudioPortsMachine.AudioInputPorts => Sound.AudioInputs;
    }
}
