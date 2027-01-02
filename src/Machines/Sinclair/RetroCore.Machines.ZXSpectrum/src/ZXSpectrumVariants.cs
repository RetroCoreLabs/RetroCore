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
    // are the other variants.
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

    /// <summary>
    /// Sinclair ZX Spectrum +2 (1986), made by Amstrad.
    /// </summary>
    /// <remarks>
    /// The memory, paging, sound chip and timing of the 128, with ROMs of its own, a cassette recorder in the case
    /// ("Integral Datacorder") and two joystick sockets ("Spectrum +2 Service Manual", Amstrad, page 2). It starts in
    /// its menu when both of its ROM files are in the machine's <c>ROMs</c> folder; otherwise the 48K ROM stands in
    /// and it starts in 48 BASIC.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_546_900,
        Id = "zxspectrumplus2",
        DisplayName = "ZX Spectrum +2",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum +2 Emulator",
        Description = "Sinclair ZX Spectrum +2 (1986), made by Amstrad: the 128 with its own ROMs, a built-in cassette recorder and two joystick sockets. Needs plus2-0.rom and plus2-1.rom in the ROMs folder to start in its menu.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "amstrad", "128k", "1986" })]
    // The MD5 sums are those of the two files of the English +2, read from the files themselves. Both hold Amstrad's
    // copyright line ("1986, 1982 Amstrad Consumer" in ROM 0, "1982 Amstrad" in ROM 1).
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB). Stands in for a missing +2 ROM; the +2 then starts in 48 BASIC.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineRom("editorplus2", Required = false,
        Description = "ZX Spectrum +2 ROM 0: the editor and menu ROM (16 KB), the first half of the +2's 32 KB ROM chip.",
        Files = new[] { "plus2-0.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4ed7af4636308b8a48d7a35e6c5b546b" })]
    [MachineRom("basicplus2", Required = false,
        Description = "ZX Spectrum +2 ROM 1: the 48 BASIC ROM (16 KB), the second half of the +2's 32 KB ROM chip. Without it the 48K ROM stands in and the menu does not come up.",
        Files = new[] { "plus2-1.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "b3db95931cc844efaeb82db9c171b9f3" })]
    // The +2 has its two joystick sockets in the case, so its setting starts with them ("ZX Spectrum +2" manual,
    // Amstrad 1986, page 197). Writing the option again changes the default of the one the 48K declares.
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "joystick", Default = "sinclair",
        Values = JoystickOptionValues, ValueLabels = Plus2JoystickOptionLabels, ValueDescriptions = Plus2JoystickOptionDescriptions,
        Description = "The joysticks of the computer: its own two sockets, or an interface plugged in instead. It can be changed while the computer runs.")]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrumPlus2Machine : ZXSpectrumMachine
    {
        /// <summary>
        /// The joystick setting's names on the +2, as shown in the settings.
        /// </summary>
        internal const string Plus2JoystickOptionLabels =
            "kempston=Kempston interface|sinclair=The two joystick sockets of the +2|cursor=Cursor joystick interface";

        /// <summary>
        /// What each joystick setting is on the +2.
        /// </summary>
        internal const string Plus2JoystickOptionDescriptions =
            "kempston=One joystick read on I/O port 31 (Kempston Micro Electronics); most games offer it." +
            "|sinclair=JOYSTICK 1 read as the keys 6 7 8 9 0 (left, right, down, up, fire) and JOYSTICK 2 as 1 2 3 4 5. In a game choose Sinclair or Interface 2." +
            "|cursor=One joystick read as the cursor keys 5 6 7 8 (left, down, up, right) and 0 for fire.";

        /// <summary>
        /// Makes a ZX Spectrum +2.
        /// </summary>
        public ZXSpectrumPlus2Machine() : base("+2")
        {
        }
    }

    /// <summary>
    /// Sinclair ZX Spectrum +2A, made by Amstrad.
    /// </summary>
    /// <remarks>
    /// The board of the +3 without the disk controller and the drive, with the cassette recorder of the +2: 128 KB of
    /// memory, four ROMs of 16 KB, the paging ports <c>$7FFD</c> and <c>$1FFD</c>, the sound chip, a printer port and
    /// two joystick sockets ("Spectrum +3 Service Manual", Amstrad, PDF page 2; "ZX Spectrum +3" manual, chapter 8,
    /// parts 23 and 24). It starts in its menu when its four ROM files are in the machine's <c>ROMs</c> folder;
    /// otherwise the 48K ROM stands in and it starts in 48 BASIC. The year it came out is in none of the documents
    /// read.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_546_900,
        Id = "zxspectrumplus2a",
        DisplayName = "ZX Spectrum +2A",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum +2A Emulator",
        Description = "Sinclair ZX Spectrum +2A, made by Amstrad: 128 KB, four ROMs, the memory maps of RAM only, a cassette recorder and two joystick sockets; the +3 without its disk drive. Needs the four ROM files plus3-41-0.rom to plus3-41-3.rom (or plus3-40-0.rom to plus3-40-3.rom) in the ROMs folder to start in its menu.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "amstrad", "128k" })]
    // The +2A and the +3 have the same ROMs. Two versions are known, 4.0 and 4.1 (the number is in the text of the
    // self-test program in ROM 0). Both machines take 4.1 when it is there and 4.0 only when 4.1 is missing. The MD5
    // sums are read from the files themselves.
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB). Stands in for a missing +2A ROM; the +2A then does not reach its menu.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineRom("editorplus2a", Required = false,
        Description = "ZX Spectrum +2A ROM 0: the editor, the menu and the self-test program (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-0.rom", "plus3-40-0.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "dae4f68d3c2000a6ad6b5c4199448015", "9833b8b73384dd5fa3678377ff00a2bb" })]
    [MachineRom("syntaxplus2a", Required = false,
        Description = "ZX Spectrum +2A ROM 1: the syntax checker of +3 BASIC (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-1.rom", "plus3-40-1.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "2869753363029625e9c3068f8451731c", "0f711ceb5ab801b4701989982e0f334c" })]
    [MachineRom("dosplus2a", Required = false,
        Description = "ZX Spectrum +2A ROM 2: +3DOS, the disk operating system (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-2.rom", "plus3-40-2.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "ba2c346195c3b337f4dec0f40d23b200", "3b6dd659d5e4ec97f0e2f7878152c987" })]
    [MachineRom("basicplus2a", Required = false,
        Description = "ZX Spectrum +2A ROM 3: 48 BASIC (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-3.rom", "plus3-40-3.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "ef7bf942a1c1f9ed5d583d0a49e26db7", "a148bcc575e51389e84fdf5d555c3196" })]
    // The two joystick sockets are in the case, as on the +2 ("ZX Spectrum +3" manual, chapter 10).
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "joystick", Default = "sinclair",
        Values = JoystickOptionValues, ValueLabels = OwnSocketsJoystickOptionLabels, ValueDescriptions = ZXSpectrumPlus2Machine.Plus2JoystickOptionDescriptions,
        Description = "The joysticks of the computer: its own two sockets, or an interface plugged in instead. It can be changed while the computer runs.")]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrumPlus2AMachine : ZXSpectrumMachine
    {
        /// <summary>
        /// Makes a ZX Spectrum +2A.
        /// </summary>
        public ZXSpectrumPlus2AMachine() : base("+2a")
        {
        }
    }

    /// <summary>
    /// Sinclair ZX Spectrum +3 (1987), made by Amstrad.
    /// </summary>
    /// <remarks>
    /// 128 KB of memory, four ROMs of 16 KB, the paging ports <c>$7FFD</c> and <c>$1FFD</c>, the sound chip, a printer
    /// port, two joystick sockets and an "integral 3 inch disk drive" ("Spectrum +3 Service Manual", Amstrad, PDF page
    /// 2; "ZX Spectrum +3" manual, chapter 8, parts 23 and 24). The year is the one of its manual ("First Published
    /// 1987") and of the text in its ROM 0. It starts in its menu when its four ROM files are in the machine's
    /// <c>ROMs</c> folder; otherwise the 48K ROM stands in and it starts in 48 BASIC.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_546_900,
        Id = "zxspectrumplus3",
        DisplayName = "ZX Spectrum +3",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum +3 Emulator",
        Description = "Sinclair ZX Spectrum +3 (1987), made by Amstrad: 128 KB, four ROMs with +3DOS, a 3 inch disk drive (.dsk files), the memory maps of RAM only and two joystick sockets. Needs the four ROM files plus3-41-0.rom to plus3-41-3.rom (or plus3-40-0.rom to plus3-40-3.rom) in the ROMs folder to start in its menu.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "amstrad", "128k", "1987" })]
    // See the +2A above for the two versions of the ROMs and where the MD5 sums come from.
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB). Stands in for a missing +3 ROM; the +3 then does not reach its menu.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineRom("editorplus3", Required = false,
        Description = "ZX Spectrum +3 ROM 0: the editor, the menu and the self-test program (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-0.rom", "plus3-40-0.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "dae4f68d3c2000a6ad6b5c4199448015", "9833b8b73384dd5fa3678377ff00a2bb" })]
    [MachineRom("syntaxplus3", Required = false,
        Description = "ZX Spectrum +3 ROM 1: the syntax checker of +3 BASIC (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-1.rom", "plus3-40-1.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "2869753363029625e9c3068f8451731c", "0f711ceb5ab801b4701989982e0f334c" })]
    [MachineRom("dosplus3", Required = false,
        Description = "ZX Spectrum +3 ROM 2: +3DOS, the disk operating system (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-2.rom", "plus3-40-2.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "ba2c346195c3b337f4dec0f40d23b200", "3b6dd659d5e4ec97f0e2f7878152c987" })]
    [MachineRom("basicplus3", Required = false,
        Description = "ZX Spectrum +3 ROM 3: 48 BASIC (16 KB). Version 4.1 or 4.0; all four files must be of one version.",
        Files = new[] { "plus3-41-3.rom", "plus3-40-3.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "ef7bf942a1c1f9ed5d583d0a49e26db7", "a148bcc575e51389e84fdf5d555c3196" })]
    // The two joystick sockets are in the case, as on the +2 ("ZX Spectrum +3" manual, chapter 10).
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "joystick", Default = "sinclair",
        Values = JoystickOptionValues, ValueLabels = OwnSocketsJoystickOptionLabels, ValueDescriptions = ZXSpectrumPlus2Machine.Plus2JoystickOptionDescriptions,
        Description = "The joysticks of the computer: its own two sockets, or an interface plugged in instead. It can be changed while the computer runs.")]
    // The second drive is the Amstrad FD-1 on the socket at the back ("ZX Spectrum +3" manual, chapter 10). A +3 out of
    // its box has none. +3DOS looks for it when the machine is switched on, so the setting asks for a new start.
    [MachineOption(Tab = MachineOptionTab.Media, Name = SecondDriveOption, Kind = MachineOptionKind.Bool, Default = "false", RequiresReset = true,
        Description = "The second disk drive, B:, plugged into the socket at the back. The computer looks for it when it is switched on.")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "3 inch disks as .dsk files")]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrumPlus3Machine : ZXSpectrumMachine
    {
        /// <summary>
        /// Makes a ZX Spectrum +3.
        /// </summary>
        public ZXSpectrumPlus3Machine() : base("+3")
        {
        }
    }

    /// <summary>
    /// Sinclair ZX Spectrum 16K (1982).
    /// </summary>
    /// <remarks>
    /// The 48K with memory at <c>$4000</c> to <c>$7FFF</c> only. It runs the 48K ROM, which finds the size of the
    /// memory by itself at the start.
    /// </remarks>
    [Machine(
        CpuClockHz = 3_500_000,
        Id = "zxspectrum16k",
        DisplayName = "ZX Spectrum 16K",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum 16K Emulator",
        Description = "Sinclair ZX Spectrum 16K (1982): the ZX Spectrum with 16 KB of memory.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,
        ScreenHeight = 232,
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "16k", "1982" })]
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB), the same as in the 48K.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineHelp("Spectrum")]
    public sealed class ZXSpectrum16KMachine : ZXSpectrumMachine
    {
        /// <summary>
        /// Makes a ZX Spectrum 16K.
        /// </summary>
        public ZXSpectrum16KMachine() : base("16k")
        {
        }
    }
}
