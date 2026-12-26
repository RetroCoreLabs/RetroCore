//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// Atari Mega ST emulation (Mega ST 1 / 2 / 4) — an Atari ST with the BLiTTER
    /// block-transfer coprocessor fitted.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The Mega ST is, electrically, a 520/1040 ST in a detached-keyboard desktop
    /// case with three additions: the <b>BLiTTER</b> (the C025914 block-transfer
    /// coprocessor at <c>$FF8A00-$FF8A3D</c>), a battery-backed real-time clock,
    /// and an internal expansion connector. Everything else — the MC68000 @ 8 MHz,
    /// the Shifter video, the YM2149 PSG, the MC68901 MFP, the two MC6850 ACIAs,
    /// the WD1772 floppy + DMA, and the IKBD — is identical to the ST.
    /// </para>
    /// <para>
    /// This class therefore extends <see cref="AtariSTMachine"/> and changes only
    /// what the Mega ST adds: it overrides <see cref="HasBlitter"/> to
    /// <see langword="true"/>, which makes the base constructor construct, install,
    /// decode, and interrupt-wire the BLiTTER (the address decoder acknowledges the
    /// <c>$FF8A00</c> window, so TOS detects the blitter and GEM routes blits
    /// through it). The RTC and expansion connector are not modelled yet (the RTC
    /// is the next Phase-1 sub-task; see
    /// <c>src\docs\architecture\atari-successor-machines-plan.md</c>).
    /// </para>
    /// <para>
    /// The Mega ST shipped with TOS 1.02/1.04, but EmuTOS (the bundled default ROM)
    /// runs on every ST-family model, so the Mega ST boots out of the box from the
    /// shared <c>AtariST</c> media folder. The default RAM configuration is the
    /// Mega ST 2 (2 MB).
    /// </para>
    /// </remarks>
    [Machine(
        CpuClockHz = 8_000_000,
        FolderName = "AtariST",
        WindowTitle = "Atari Mega ST Emulator",
        Description = "Atari Mega ST — MC68000 @ 8 MHz with the BLiTTER block-transfer coprocessor, Shifter video, YM2149 PSG, MFP, IKBD, WD1772 floppy.",
        ScreenWidth = 320,
        ScreenHeight = 200,
        XFactor = 2,
        YFactor = 2,
        Mouse = MouseType.AtariIKBD,
        Id = "megast",
        DisplayName = "Atari Mega ST",
        Family = "MC68K",
        Vendor = "Atari",
        Tags = new[] { "atari", "atari-st", "mega-st", "mc68000", "blitter", "tos", "home-computer" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "OS ROM images: emutos.img (free GPL EmuTOS, the default) or tos.img (original Atari TOS — Mega ST shipped TOS 1.02/1.04, 192 KB).")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.st, .msa, .img)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "ACSI hard-disk images (.img)")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Atari ST cartridge ROM images ($FA0000-$FBFFFF, up to 128 KB)")]
    [MachineRom("os", Required = true,
        Description = "Operating-system ROM — EmuTOS (emutos.img, the bundled GPL default) or original Atari TOS (tos.img: 192 KB TOS 1.x).",
        Files = new[] { "emutos.img", "etos256us.img", "etos256uk.img", "etos256.img", "tos.img", "tos206.img", "tos.rom", "tos206.rom" },
        Sizes = new[] { 196608, 262144 })]
    [MachineOption(Name = "rom", Default = "emutos", Values = "emutos|tos",
        Description = "OS ROM family: emutos (free GPL EmuTOS, bundled, the default) or tos (original Atari TOS from the ROMs folder).")]
    [MachineOption(Name = "monitor", Default = "monochrome", Values = "color|monochrome",
        Description = "Connected monitor (sensed on MFP GPIP7): monochrome boots 640x400 High; color boots 320x200x16 Low.")]
    public sealed class AtariMegaSTMachine : AtariSTMachine
    {
        /// <summary>
        /// Default constructor — Mega ST 2 configuration (2 MB RAM) with the OS ROM
        /// auto-resolved from the shared <c>AtariST</c> ROMs folder. This is the
        /// constructor the machine catalogue instantiates, so
        /// <c>machine.start megast</c> boots a ready-to-run image with the BLiTTER
        /// fitted.
        /// </summary>
        public AtariMegaSTMachine() : base("MEGA2", ResolveDefaultOsRom())
        {
            // The base two-argument constructor path does not infer the ROM family
            // the way the parameterless ST constructor does; record it here so
            // RomFamily and a later --rom= switch see the real installed family.
            RecordInstalledRomFamily();

            // Host-facing ctor only: auto-mount the default ACSI hard disk (shared
            // AtariST HardDisks folder) so drive C: is present out of the box, exactly
            // as the plain ST's parameterless constructor does.
            AutoMountDefaultHardDisk();
        }

        /// <summary>
        /// Construct a Mega ST with an explicit RAM configuration (MEGA1 = 1 MB,
        /// MEGA2 = 2 MB, MEGA4 = 4 MB) and an optional pre-resolved OS ROM image.
        /// </summary>
        /// <param name="configId">"MEGA1", "MEGA2", or "MEGA4" (falls back to 1 MB on unknown values, like the base).</param>
        /// <param name="tosRom">OS ROM bytes (192 KB or 256 KB), or <see langword="null"/> for a ROM-less machine.</param>
        public AtariMegaSTMachine(string configId, byte[]? tosRom) : base(configId, tosRom)
        {
        }

        /// <summary>
        /// The Mega ST is fitted with a BLiTTER — overriding this to
        /// <see langword="true"/> makes the base constructor construct, install,
        /// address-decode, and interrupt-wire it. Returns a constant (no instance
        /// state) because the base constructor reads it before this subclass's body
        /// runs.
        /// </summary>
        protected override bool HasBlitter => true;

        /// <summary>
        /// The Mega ST is fitted with an RP5C15 real-time clock — overriding this to
        /// <see langword="true"/> makes the base constructor construct and install
        /// it at <c>$FFFC21-$FFFC3F</c>, so TOS/EmuTOS reads the date and time from
        /// it at boot. Returns a constant, like <see cref="HasBlitter"/>.
        /// </summary>
        protected override bool HasRtc => true;
    }
}
