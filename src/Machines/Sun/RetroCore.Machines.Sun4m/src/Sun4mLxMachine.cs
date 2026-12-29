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
    /// <summary>
    /// SPARCstation LX (Sun 4/30), run from the real Sun boot PROM: the microSPARC board with the GX and the DBRI on it.
    /// </summary>
    /// <remarks>
    /// Where the two cards answer is in the physical map of <see cref="Sun4mMicroSparcMachine"/>.
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation LX Emulator",
        Description = "Sun SPARCstation LX (4/30), Sun-4m: 50 MHz microSPARC, 32 MB RAM, colour screen on the board (GX). SunOS 4.1.4 installs from its CD and starts from its disk.",
        Id = "sun4m-lx",
        DisplayName = "Sun SPARCstation LX",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "microsparc", "workstation", "sparcstation" },
        // Mouse Systems 5-byte serial mouse on SCC0 channel B, the same keyboard/mouse SCC as the
        // other Sun machines (see Sun4mSlavio).
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation LX boot PROM.",
        Files = new[] { "lx.bin" },
        TestedSize = 262_144,
        TestedMd5 = "3e25c8dd05581324492e0b9c128435b6")]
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
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.DescriptionBesideTheBoardsScreen)]
    [MachineHelp("Sun", "Sparcstation")]
    public sealed class Sun4mLxMachine : Sun4mMicroSparcMachine, IGraphicsMachine, IMultiDisplayMachine, IAudioMachine, IAudioPortsMachine
    {
        // The SBus slots of the on-board devices: the GX in slot 3 (0x60000000), the DBRI in slot 2 (0x50000000).
        private const int GxSlot = 3;
        private const int DbriSlot = 2;

        // 2 MB: the LX GX has 1 MB on the board and 1 MB more with the optional VSIMM
        // (SPARCstation LX specification). The VSIMM is fitted, because lx.bin's driver probes
        // for it at slot 3 + 0x900000 and what an empty VSIMM slot answers is not documented.
        private const uint GxVramBytes = 0x0020_0000u;

        private readonly SunCgSix _gx;
        private readonly SunDbri _dbri;

        /// <summary>
        /// Builds an LX with an empty (all 0xFF) PROM, for a host that loads <c>lx.bin</c> afterwards.
        /// </summary>
        public Sun4mLxMachine() : base(Sun4mMachineVariant.LX, PlugCards)
        {
            _gx = ((Sun4mGxCard)Sbus.Slot(GxSlot).Card!).Gx;
            _dbri = ((Sun4mDbriCard)Sbus.Slot(DbriSlot).Card!).Dbri;
        }

        /// <summary>
        /// Builds an LX from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image; it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mLxMachine(byte[] promImage) : base(Sun4mMachineVariant.LX, promImage, PlugCards)
        {
            _gx = ((Sun4mGxCard)Sbus.Slot(GxSlot).Card!).Gx;
            _dbri = ((Sun4mDbriCard)Sbus.Slot(DbriSlot).Card!).Dbri;
        }

        /// <summary>
        /// The on-board GX framebuffer (a cgsix) in SBus slot 3 at <c>0x60000000</c>.
        /// </summary>
        public SunCgSix Gx => _gx;

        /// <summary>
        /// The screen with the boot PROM's text; null when there is none.
        /// </summary>
        public IDisplayChip Display => Sbus.Screens!.First!;

        /// <inheritdoc/>
        IReadOnlyList<IDisplayChip> IMultiDisplayMachine.Displays => Sbus.Screens!.Screens;

        /// <inheritdoc/>
        string? IMultiDisplayMachine.ScreenName(int index) => Sbus.Screens!.NameOfScreen(index);

        /// <summary>
        /// The on-board DBRI in SBus slot 2: registers at <c>0x50010000</c>, ID code at <c>0x50001000</c>.
        /// </summary>
        public SunDbri Dbri => _dbri;

        /// <inheritdoc/>
        public ISoundMixer Mixer => Sbus.Dbri!.Mixer;

        /// <inheritdoc/>
        IReadOnlyList<IMidiPort> IAudioPortsMachine.MidiPorts => System.Array.Empty<IMidiPort>();

        /// <inheritdoc/>
        IReadOnlyList<IAudioInputPort> IAudioPortsMachine.AudioInputPorts => Sbus.Dbri!.AudioInputs;

        private static void PlugCards(Sun4mSbus sbus)
        {
            Sun4mGxCard gx = new Sun4mGxCard(Sun4mSbus.SlotBase(GxSlot), GxVramBytes, "On-board GX");
            sbus.Slot(GxSlot).Plug(gx);
            // The LX has two free slots, 0 and 1.
            sbus.DeclareScreenSlots(0, new[] { SunSbusScreenCard.Empty, SunSbusScreenCard.Empty }, gx.Gx, "GX (on board)");
            sbus.Slot(DbriSlot).Plug(new Sun4mDbriCard(Sun4mSbus.SlotBase(DbriSlot), "On-board DBRI"));
        }
    }
}
