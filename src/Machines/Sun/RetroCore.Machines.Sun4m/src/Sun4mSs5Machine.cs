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
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 85_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 5 Emulator",
        Description = "Sun SPARCstation 5, Sun-4m: 85 MHz microSPARC-II with its own MMU and IOMMU, run from the real Sun boot PROM (ss5.bin). SunOS 4.1.4 starts from its disk to a login. The first start with empty settings tries the network: press Stop-A and type setenv diag-switch? false once. No sound yet. The screen is a TurboGX+ card, which needs its own ROM (sunw,501-2253.bin); without it the console is ttya. See TODO.md.",
        Id = "sun4m-ss5",
        DisplayName = "Sun SPARCstation 5",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "microsparc", "workstation", "sparcstation", "ss5" },
        // Mouse Systems 5-byte serial mouse on SCC0 channel B (Sun4mSlavio).
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 5 boot PROM (256 KB).",
        Files = new[] { "ss5.bin" })]
    [MachineRom(CardPromSlot, Required = false,
        Description = "TurboGX+ card FCode PROM, Sun 501-2253 (32 KB). Without it the SPARCstation 5 has no screen and uses ttya.",
        Files = new[] { "sunw,501-2253.bin" })]
    public sealed class Sun4mSs5Machine : Sun4mMicroSparc2Machine, IGraphicsMachine
    {
        // Sun4mSbus slot 0 (0x30000000) is the PROM's sbus slot 1: its slot 0 is the local graphics
        // space at 0x20000000, and its slots 4 and 5 are the board's own at 0x60000000 and 0x70000000.
        private const int CardSlot = 0;
        // The PROM's slot 4: the board's own sound.
        private const int SoundSlot = 3;

        // 1 MB, enough for one 1152x900 picture of 8 bits. Sun's manual of the GX cards (800-5114-10,
        // section 6.1) lists cards with 1, 2 and 4 MB. ASSUMPTION: which of them the 501-2253 is, was
        // not found. The FCode's 1280x1024 and 1600x1280 modes need more than 1 MB and are not tried.
        private const uint CardVramBytes = 0x0010_0000u;

        private const string CardPromSlot = "turbogx-prom";
        private const string NoCardProm = "The TurboGX+ card has no ROM: sunw,501-2253.bin is not in the ROMs folder.";

        private readonly Sun4mGxCard _card;

        /// <summary>
        /// Builds an SS5 with an empty (all 0xFF) PROM, for a host that loads the PROMs afterwards.
        /// </summary>
        public Sun4mSs5Machine() : base(Sun4mMachineVariant.SS5, PlugCards)
        {
            _card = (Sun4mGxCard)Sbus.Slot(CardSlot).Card!;
        }

        /// <summary>
        /// Builds an SS5 from a boot PROM image. The TurboGX+ card has no PROM then.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image (<c>ss5.bin</c>); it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mSs5Machine(byte[] promImage) : base(Sun4mMachineVariant.SS5, promImage, PlugCards)
        {
            _card = (Sun4mGxCard)Sbus.Slot(CardSlot).Card!;
        }

        /// <summary>
        /// The screen: the TurboGX+ card.
        /// </summary>
        public IDisplayChip Display => _card.Gx;

        /// <summary>
        /// The missing FCode PROM of the TurboGX+ card, without which the boot PROM uses ttya.
        /// </summary>
        public override string? MissingScreenRom => _card.NeedsProm ? NoCardProm : null;

        /// <inheritdoc/>
        private protected override void LoadCardProms(IReadOnlyList<RomSlotResult> report)
        {
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult slot = report[i];
                if (string.Equals(slot.Slot, CardPromSlot, StringComparison.OrdinalIgnoreCase) && slot.Data.Length != 0 && _card.NeedsProm)
                {
                    FitCardProm(_card, slot.Data, slot.ResolvedPath);
                }
            }
        }

        private static void PlugCards(Sun4mSbus sbus)
        {
            sbus.Slot(CardSlot).Plug(new Sun4mGxCard(Sun4mSbus.SlotBase(CardSlot), CardVramBytes, "TurboGX+ card", SunSbusFramebuffer.TurboGxPlusPromSize));
            sbus.Slot(SoundSlot).Plug(new Sun4mApcAudioCard(Sun4mSbus.SlotBase(SoundSlot), "Sound (on board)"));
        }
    }
}
