//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.ZXSpectrum
{
    // ─────────────────────────────────────────────────────────────────────────
    // Per-model catalogue entries (the CoCo / Apple II family pattern). Each is a
    // thin subclass that pins a config-id via its parameterless constructor — the
    // host attaches machines with Activator.CreateInstance, so every catalogue
    // card needs a distinct concrete type with a no-arg ctor.
    //
    // ZXSpectrumMachine itself is the 48K catalogue entry (Id "zxspectrum"). These
    // are the other two BOOTABLE variants; +2 / +2A / +3 are intentionally NOT
    // exposed (they throw NotImplementedException until their ROMs + paging land).
    //
    // All variants share FolderName "ZXSpectrum", so they resolve ROMs and media
    // from the same Machines\ZXSpectrum folder. [MachineRom] is Inherited=false,
    // so each model declares the slots it uses here; [MediaDirectory] is
    // Inherited=true, so the media folders are inherited (re-declaring would
    // duplicate them).
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Sinclair ZX Spectrum 128 "Toastrack" (1985 ES / 1986 UK).
    /// </summary>
    /// <remarks>
    /// 128 KB bank-switched RAM, the AY-3-8912 sound chip, and two paged ROMs.
    /// Boots the 128 editor menu when ROM 0 (<c>128-0.rom</c>) is present in the
    /// machine's <c>ROMs</c> folder; otherwise it boots the 48K image.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_546_900,
        Id = "zxspectrum128",
        DisplayName = "ZX Spectrum 128",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum 128 Emulator",
        Description = "Sinclair ZX Spectrum 128 \"Toastrack\" (1985/86) — 128 KB bank paging, AY-3-8912 sound, the 128 editor menu + BASIC. Needs ROM 0 (128-0.rom) in the ROMs folder to boot its menu.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "128k", "1985" })]
    // ROM slots (Inherited=false → re-declared so the host catalogue / ROM report
    // surface them for this entry), in the order of the 48K base type.
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB). Stands in for a missing 128 ROM; the 128 then starts in 48 BASIC.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineRom("editor128", Required = false,
        Description = "ZX Spectrum 128 ROM 0 — the 128K editor/menu ROM (16 KB). Boots the 128 menu, 128 BASIC editor, AY PLAY routines, and RAM disk.",
        Files = new[] { "128-0.rom", "128-english-0.rom", "zxs128_0.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "b4d2692115a9f2924df92a3cbfb358fb" })]
    [MachineRom("basic128", Required = false,
        Description = "ZX Spectrum 128 ROM 1 — the 48-BASIC ROM (16 KB). Without it the 48K image stands in and the menu does not come up.",
        Files = new[] { "128-1.rom", "128-english-1.rom", "zxs128_1.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "6e09e5d3c4aef166601669feaaadc01c" })]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrum128Machine : ZXSpectrumMachine
    {
        /// <summary>
        /// Construct a ZX Spectrum 128 ("Toastrack").
        /// </summary>
        public ZXSpectrum128Machine() : base("128k")
        {
        }
    }

    /// <summary>
    /// Sinclair ZX Spectrum+ (1984).
    /// </summary>
    /// <remarks>
    /// Electrically the 48K — the injection-moulded keyboard and a reset button
    /// are the only differences. It runs the 48K ROM.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_500_000,
        Id = "zxspectrumplus",
        DisplayName = "ZX Spectrum +",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum + Emulator",
        Description = "Sinclair ZX Spectrum+ (1984) — 48K hardware with the injection-moulded keyboard and a reset button.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "1984" })]
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB), the same as in the 48K.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrumPlusMachine : ZXSpectrumMachine
    {
        /// <summary>
        /// Construct a ZX Spectrum+ (48K-class — plastic keyboard + reset button).
        /// </summary>
        public ZXSpectrumPlusMachine() : base("+")
        {
        }
    }
}
