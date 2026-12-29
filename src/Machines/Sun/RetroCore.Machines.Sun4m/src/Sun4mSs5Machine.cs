//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The SPARCstation 5 on its own Sun boot PROM (<c>ss5.bin</c>), with a TurboGX+ card for its screen.
    /// </summary>
    /// <remarks>
    /// <para><b>The card</b></para>
    /// The TurboGX+ (Sun 501-2253) is in the first of the three card slots, the one the PROM calls
    /// SBus slot 1. The PROM finds it by the card's own FCode PROM. Without that image the PROM
    /// prints "Nothing there" for the slot and "screen not found", and the console is ttya.
    /// <para><b>A choice, not a fact</b></para>
    /// The card is fitted because its FCode PROM is known and the SS5's boot PROM draws on it.
    /// </remarks>
    [MachineHelp("Sun", "Sparcstation")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 85_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 5 Emulator",
        Description = "Sun SPARCstation 5, Sun-4m: 85 MHz microSPARC-II, TurboGX+ colour card. The card needs its own ROM (sunw,501-2253.bin); without it the text is on Terminal 1 (ttya). SunOS 4.1.4 starts from its disk. No sound.",
        Id = "sun4m-ss5",
        DisplayName = "Sun SPARCstation 5",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "microsparc", "workstation", "sparcstation", "ss5" },
        // Mouse Systems 5-byte serial mouse on SCC0 channel B (Sun4mSlavio).
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 5 boot PROM.",
        Files = new[] { "ss5.bin" },
        TestedSize = 262_144,
        TestedMd5 = "6364e9a6f5368e2ecc4e9c1d915a93ae")]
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
    [MachineOption(Name = SunSbusScreenSlots.Slot1, Default = SunSbusScreenSlots.TurboGxPlusValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot2, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    [MachineOption(Name = SunSbusScreenSlots.Slot3, Default = SunSbusScreenSlots.EmptyValue, Values = SunSbusScreenSlots.Values,
        ValueLabels = SunSbusScreenSlots.ValueLabels, ValueDescriptions = SunSbusScreenSlots.ValueDescriptions,
        Description = SunSbusScreenSlots.Description)]
    public sealed class Sun4mSs5Machine : Sun4mMicroSparc2Machine, IGraphicsMachine, IMultiDisplayMachine
    {
        // Sun4mSbus slot 0 (0x30000000) is the PROM's sbus slot 1: its slot 0 is the local graphics
        // space at 0x20000000, and its slots 4 and 5 are the board's own at 0x60000000 and 0x70000000.
        private const int FirstSlotNumber = 1;
        // The PROM's slot 4: the board's own sound.
        private const int SoundSlot = 3;

        /// <summary>
        /// Builds an SS5 with an empty (all 0xFF) PROM, for a host that loads the PROMs afterwards.
        /// </summary>
        public Sun4mSs5Machine() : base(Sun4mMachineVariant.SS5, PlugCards)
        {
        }

        /// <summary>
        /// Builds an SS5 from a boot PROM image. The TurboGX+ card has no PROM then.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image (<c>ss5.bin</c>); it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mSs5Machine(byte[] promImage) : base(Sun4mMachineVariant.SS5, promImage, PlugCards)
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
            sbus.DeclareScreenSlots(FirstSlotNumber, new[] { SunSbusScreenCard.TurboGxPlus, SunSbusScreenCard.Empty, SunSbusScreenCard.Empty });
            sbus.Slot(SoundSlot).Plug(new Sun4mApcAudioCard(Sun4mSbus.SlotBase(SoundSlot), "Sound (on board)"));
        }
    }
}
