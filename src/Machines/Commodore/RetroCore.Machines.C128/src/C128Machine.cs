//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.Base;
using RetroCore.Common;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.MMU.MOS8722;
using RetroCore.Chips.MOS.PLA.C64;
using RetroCore.Chips.MOS.Sound.SID;
using RetroCore.Chips.MOS.Video.VDC;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.CPU.Z80;
using RetroCore.Devices.CommodoreExpansion;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.C128.Keyboard;
using RetroCore.SystemBus;
using RetroCore.SystemBus.Paging;

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// Emulates the Commodore 128 (Commodore, 1985) in its native 128 mode.
    /// </summary>
    /// <remarks>
    /// The C128 is the C64's bigger sibling. Native mode runs the MOS 8502
    /// (a 6502 variant, emulated by <see cref="CpuMOS6502"/>) at ~1 MHz with 128 KB
    /// of RAM (two 64 KB banks). Its defining feature is the MOS 8722 MMU rather than
    /// the C64's PLA + 6510-port pair:
    ///
    /// - <c>$0000-$0001</c> — 8502 on-chip I/O port (datasette / unused on the C128
    ///   for banking — the MMU does the banking instead).
    /// - <c>$0002-$3FFF</c> — RAM.
    /// - <c>$4000-$7FFF</c> — BASIC-LO ROM or RAM.
    /// - <c>$8000-$BFFF</c> — BASIC-HI ROM or RAM.
    /// - <c>$C000-$CFFF</c> — KERNAL/editor ROM or RAM.
    /// - <c>$D000-$DFFF</c> — I/O (VIC-IIe / SID / MMU / VDC / colour RAM / CIA1 /
    ///   CIA2) or character ROM or RAM, resolved by <see cref="C128IoBlock"/>.
    /// - <c>$E000-$FFFF</c> — KERNAL ROM or RAM.
    /// - <c>$FF00-$FF04</c> — the MMU "load configuration" registers, which are
    ///   <b>always</b> visible regardless of the current ROM/RAM banking.
    ///
    /// <para>
    /// <b>All banking is declared fluently through <see cref="MachineBuilder"/>.</b>
    /// The MOS 8722 itself implements <see cref="IBankController"/> (ROM-or-RAM
    /// decode for BASIC-LO / BASIC-HI / KERNAL), <see cref="IIoVisibilityController"/>
    /// (the $D000-$DFFF I/O gate) and <see cref="IPageTranslator"/> (zero-page /
    /// stack relocation). Its register writes therefore drive the paged memory
    /// model directly — there is no post-Build overlay-toggling glue, no KERNAL
    /// overlay split and no RAM hole-carving. The always-visible $FF00-$FF04
    /// load-config window is declared as a windowed I/O device, so it wins over the
    /// KERNAL ROM body at those five addresses through the paging priority system.
    /// </para>
    ///
    /// <para>
    /// <b>Dual-CPU (Z80 / CP/M groundwork).</b> The C128 carries BOTH an 8502 and a
    /// <see cref="CpuZ80"/> on one shared bus; exactly one runs at a time, selected by
    /// the MMU mode-configuration register ($D505) bit 0 (the /Z80EN line — SET = 8502,
    /// CLEAR = Z80). The Run loop ticks only the active CPU; the other is frozen. Native
    /// mode pins the 8502 (modelling the state after the real Z80→8502 power-on
    /// hand-off); the Z80, once selected, sees its own low-memory view (the 4 KB Z80
    /// BIOS at $0000-$0FFF). This is FRAMEWORK groundwork only — a full CP/M boot still
    /// needs a CP/M Plus system disk, a 1571 burst drive, the Z80 I/O-port map and the
    /// KERNAL↔Z80 hand-off, none of which exist yet. The C128 dual-display surface is
    /// fully wired: the VIC-IIe is the primary 40-column display and the VDC is the
    /// secondary 80-column display.
    /// </para>
    ///
    /// The BASIC / KERNAL / CHARGEN ROMs are Commodore copyright and are not
    /// embedded; inert placeholder ROMs are used unless real images are supplied.
    /// </remarks>
    [MachineHelp("C128", "Commodore")]
    [Machine(
        CpuClockHz = 985_248,
        FolderName = "C128",
        WindowTitle = "Commodore 128",
        Id = "c128",
        DisplayName = "Commodore 128",
        Description = "Commodore 128 (native mode) — MOS 8502 @ 0.985 MHz (PAL), MOS 8722 MMU banking, VIC-IIe 40-column + VDC 80-column dual displays, SID audio, dual CIA (Commodore, 1985). Needs genuine C128 BASIC/KERNAL/CHARGEN ROMs in the machine ROMs folder to boot.",
        Family = "6502",
        Vendor = "Commodore",
        Tags = new[] { "micro", "6502", "8502", "z80", "c128", "commodore", "home-computer", "1985" },
        ScreenWidth = 392, ScreenHeight = 272,
        XFactor = 2, YFactor = 2,
        // Commodore 1351 mouse in a control port (see the mouse option and _mouse).
        Mouse = MouseType.Commodore1351)]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "C128 BASIC / KERNAL / CHARGEN ROM images")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk images (.d64, .d71, .d81, .g64) and CMD HD hard disk files (.dhd)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs (.prg)")]
    // Declarative ROM slots so the host ROM Manager lists + can override the (Commodore-copyright,
    // not-shipped) ROM images. The parameterless ctor resolves these via RomManager
    // (override-aware), falling back to the legacy filename auto-load.
    [MachineRom("basic-lo", Required = true,
        Description = "C128 BASIC LOW ROM (16 KB, mapped at $4000).",
        Files = new[] { "basic-4000-lo-part.bin" }, Sizes = new[] { 0x4000 }, TestedMd5 = "b86ce827c9108fbc7b9e02c690e81a23")]
    [MachineRom("basic-hi", Required = true,
        Description = "C128 BASIC HIGH ROM (16 KB, mapped at $8000).",
        Files = new[] { "basic-8000-hi-part.bin" }, Sizes = new[] { 0x4000 }, TestedMd5 = "87bb251707d0a2c915d6e0c69fdb0fed")]
    [MachineRom("kernal", Required = true,
        Description = "C128 KERNAL/editor ROM (16 KB, mapped at $C000-$FFFF).",
        Files = new[] { "kernal.bin" }, Sizes = new[] { 0x4000 }, TestedMd5 = "01f6903033b90cd506cde7802ec743c3")]
    [MachineRom("chargen", Required = true,
        Description = "C128 character generator ROM (8 KB).",
        Files = new[] { "characters.bin" }, Sizes = new[] { 0x2000 }, TestedMd5 = "46b3cb2140f244c0ed1150c819e7bdc4")]
    // The character ROM versions the machine knows, recognised by SHA-1 in any 8 KB file of the ROM
    // folder. Each is listed on the zimmers.net C128 firmware page under the file name given; the
    // checksums were measured on those files 2026-11-17. A version not listed here can still be
    // used: name it characters.NAME.bin and it is offered as NAME. See README.md, ROMs.
    [MachineRomVariant("chargen", "standard", Label = "Standard (390059-01)",
        Sha1 = "29ed066d513f2d5c09ff26d9166ba23c2afb2b3f",
        Description = "The US/UK character ROM (zimmers.net characters.390059-01.bin).")]
    [MachineRomVariant("chargen", "norwegian", Label = "Norwegian (325078-02)",
        Sha1 = "8875db19c12da68cfb14709bd9ab524e140b3197",
        Description = "Norwegian ASCII/DIN character set (zimmers.net characters.norwegian.325078-02.bin).")]
    [MachineRomVariant("chargen", "swedish", Label = "Swedish (325181-01)",
        Sha1 = "aca3f7321ee7e6152f1f0afad646ae41964de4fb",
        Description = "Swedish ASCII/DIN character set (zimmers.net characters.swedish.325181-01.bin).")]
    [MachineRomVariant("chargen", "danish", Label = "Danish (325175-01)",
        Sha1 = "4ccd4e16bf3c48a0716df6fc690e6ab531a257a5",
        Description = "Danish ASCII/DIN character set (zimmers.net characters.danish.325175-01.bin).")]
    [MachineRomVariant("chargen", "danish-d", Label = "Danish, C128D (325175-02)",
        Sha1 = "6aa4d21fa8a31731f22de736790dd7be57c617bf",
        Description = "Danish C128D ASCII/DIN character set (zimmers.net characters.danish-d.325175-02.bin).")]
    [MachineRomVariant("chargen", "german", Label = "German (315079-01)",
        Sha1 = "638f8aff51c2ac4f99a55b12c4f8c985ef4bebd3",
        Description = "German ASCII/DIN character set (zimmers.net characters.german.315079-01.bin).")]
    [MachineRomVariant("chargen", "french", Label = "French (325167-01)",
        Sha1 = "9119b27a1bf885fa4c76fff5d858c74c194dd2b8",
        Description = "French ASCII/DIN character set, also used in Belgium and Italy (zimmers.net characters.french.325167-01.bin).")]
    [MachineRomVariant("chargen", "ifb", Label = "I/F/B (325167-02)",
        Sha1 = "eb50b78b0faa7f4c8ab8a285700cbdf8667d8f40",
        Description = "A character set the archive marks I/F/B and calls unknown (zimmers.net characters.ifb.325167-02.bin).")]
    [MachineRomVariant("chargen", "spanish", Label = "Spanish (325171-01)",
        Sha1 = "528a1bb86bc162e4d2e0cc90e50fecea793f9d0f",
        Description = "Spanish ASCII/DIN character set (zimmers.net characters.spanish.325171-01.bin).")]
    [MachineRomVariant("chargen", "swiss", Label = "Swiss, C128D (325173-01D)",
        Sha1 = "c995aeb892becc312389f745d030397e1c26c532",
        Description = "Swiss C128D ASCII/DIN character set (zimmers.net characters.swiss.325173-01D.bin).")]
    [MachineOption(Name = "character-rom", RomVariants = "chargen", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which character ROM the machine uses: the usual characters.bin, or another version found in the ROMs folder (recognised by its checksum, or named characters.NAME.bin). Applied at start; the machine restarts when the ROM changes. In an .ini script: machine.start c128 --args \"--character-rom=norwegian\".")]
    // The 40/80 DISPLAY key. It is read when the machine starts, so a change restarts it.
    [MachineOption(Name = "column", Kind = MachineOptionKind.Enum, Default = "40", Values = "40|80",
        ValueLabels = "40=40 columns (key up)|80=80 columns (key down)",
        Description = "The 40/80 DISPLAY key when the machine starts: which screen BASIC, CP/M and GEOS come on.")]
    // The 80-column chip. The plain C128 has an 8563 with 16 KB of video RAM; the C128DCR, and
    // a C128 with the RAM upgrade, has 64 KB. GEOS 128 reads both: it uses its colour modes 2-4
    // only with 64 KB, and writes another value to register 25 when the version is not 0 (GEOS
    // source kernal/c128/vdc.s, _SetColorMode). Which version number goes with which chip is
    // not agreed between the sources read (GEOS128-VDC-NOTES.md in the Chips.MOS package), so
    // the option only names the number.
    [MachineOption(Name = VdcRamOption, Kind = MachineOptionKind.Enum, Default = "16", Values = "16|64",
        ValueLabels = "16=16 KB (C128)|64=64 KB (C128DCR, or a C128 with the RAM upgrade)",
        Description = "Video RAM of the 80-column chip: 16 KB or 64 KB. GEOS 128 colour modes 2-4 need 64. The machine restarts when the size changes, because the new RAM is empty.")]
    [MachineOption(Name = VdcVersionOption, Kind = MachineOptionKind.Enum, Default = "1", Values = "0|1|2", RequiresReset = false,
        ValueLabels = "0=First version (8563-R7A)|1=Later version (8563-R8)|2=Version 2",
        Description = "The version of the 80-column chip. Programs read it in the status port. Some set the screen for the later version only; on the first version the picture is then moved to the right, as with GEOS 128 in black and white.")]
    // The C128's built-in C64-mode ROM: a single 16 KB image holding the C64 BASIC V2
    // (first 8 KB, mapped at $A000-$BFFF) and the C64 KERNAL (second 8 KB, mapped at
    // $E000-$FFFF). GO64 banks these in place of the C128 ROMs. Required only to boot
    // C64 mode — native mode does not use it — so it is not marked Required.
    [MachineRom("c64rom", Required = false,
        Description = "C128 built-in C64-mode ROM (16 KB = C64 BASIC at $A000 + C64 KERNAL at $E000).",
        Files = new[] { "c128_c64part.kernal.bin" }, Sizes = new[] { 0x4000 }, TestedMd5 = "37868cedfa759f586cc22edf31f2e121")]
    [MachineRom("z80bios", Required = false,
        Description = "C128 Z80 BIOS ROM (4 KB), for CP/M.",
        Files = new[] { "z80bios.bin" }, Sizes = new[] { 0x1000 }, TestedMd5 = "894dad6f8fc898dd4c1174163ed1838a")]
    // What is in the expansion port (CommodoreExpansionDevices has the names and makes the device).
    [MachineOption(Name = CommodoreExpansionDevices.OptionName, Kind = MachineOptionKind.Enum,
        Tab = MachineOptionTab.Cards, Default = CommodoreExpansionDevices.None,
        Values = CommodoreExpansionDevices.OptionValues,
        ValueLabels = CommodoreExpansionDevices.OptionValueLabels,
        Description = "What is plugged into the expansion port: nothing, a Commodore RAM Expansion Unit (1700, 1764, 1750) or a geoRAM. In an .ini script: machine.start c128 --args \"--expansion=reu1750\".")]
    // The file that keeps the memory of the REU or geoRAM between runs (CommodoreExpansionMemoryFile
    // has the name, the help text and the rule).
    [MachineOption(Name = CommodoreExpansionMemoryFile.OptionName, Kind = MachineOptionKind.File,
        Tab = MachineOptionTab.Cards, Default = "", RequiresReset = false,
        Description = CommodoreExpansionMemoryFile.Help)]
    // The Commodore 1351 mouse and the control port it is in (Commodore1351MouseOption has the texts).
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = Commodore1351MouseOption.Name, Default = MouseDefault, RequiresReset = false,
        Values = Commodore1351MouseOption.Values, ValueLabels = Commodore1351MouseOption.Labels, ValueDescriptions = Commodore1351MouseOption.Descriptions,
        Description = Commodore1351MouseOption.Help)]
    public sealed class C128Machine : MachineBase, IGraphicsMachine, IMultiDisplayMachine,
        IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine,
        IProgramLoadable, IIecBusMachine, IIecTransportMachine, IPrinterMachine, IPrinterPortMachine,
        IConfigurableMachine, IMultiCpuDebugMachine, IScreenTextMachine, ICommodoreExpansionPort, IDisposable,
        IPluggablePointerMachine
    {
        // PAL 8502 clock — identical to the PAL C64 VIC-II dot clock.
        private const float PalClock = 985_248.0f;

        // Pulses a second on the TOD pins of the two CIAs: the mains frequency, 50 Hz, as this
        // is the PAL machine. The time-of-day clocks count these pulses (MOS 6526 data sheet).
        private const uint MainsHz = 50;

        // FAST (2 MHz) clock — the C128's VIC-IIe $D030 bit 0 doubles the 8502.
        // It is exactly 2× the φ2 rate (the divide-by-two that derives φ2 from the
        // 2 MHz dot-related clock is simply bypassed for the CPU), so the host paces
        // twice as many instructions per wall-second while the I/O chips keep the
        // 1 MHz φ2 rate. ≈ 1.97 MHz on PAL.
        private const float FastClock = PalClock * 2.0f;

        private const int AudioSampleRate = 44_100;

        private readonly SystemBus.SystemBus _bus;
        private readonly PagedMemoryMapper _pagedMemory;   // for VIC video / DMA reads that bypass banking
        private readonly CpuMOS6502 _cpu;   // the 8502 (active in native mode)
        private readonly CpuZ80 _z80;       // CP/M processor — constructed; selected via MMU $D505 bit 0

        // ── Dual-CPU framework (Phase D5 groundwork for CP/M) ──
        // The C128 carries BOTH an 8502 and a Z80 on ONE bus; exactly one runs at a
        // time, chosen by the MMU mode-configuration register ($D505) bit 0 (the
        // /Z80EN line). _activeCpu points at whichever core the Run loop currently
        // ticks — the OTHER core is completely frozen (its PC / cycle counters never
        // advance). On a real C128 the Z80 is the RESET cpu and immediately hands off
        // to the 8502, which is what our native D1 boot already emulates by starting
        // the 8502 directly; so the framework defaults _activeCpu = the 8502 and the
        // Z80 stays idle unless $D505 bit 0 selects it.
        //
        // POLARITY: $D505 bit 0 SET = 8502 active, bit 0 CLEAR = Z80 active. Not measured on a real C128.
        // The CP/M tests of this project (C128CpmHandbackTests) hand over between the two
        // processors with this polarity.
        private CpuBase _activeCpu;

        // True while the Z80 is the active CPU (mirrors _activeCpu == _z80 for a cheap
        // hot-path test in Run() without a reference comparison every instruction).
        private bool _z80Active;

        // Tracks whether the $D000-$DFFF character-ROM overlay is currently enabled, so
        // UpdateCharRomOverlay only touches the bus + invalidates the paged dispatch cache
        // on an actual state flip (CP/M rewrites the configuration register on every bank switch).
        private bool _charRomOverlayEnabled;
        // True while a banked DMA write of the expansion device is on its way through the bus, so
        // the listener for processor writes to $FF00 does not take it for one (OnFF00Written).
        private bool _dmaBusWrite;
        // Tracks the Z80 $1000-$13FF colour-RAM alias state so UpdateZ80ColorRamOverlay only touches
        // the bus + invalidates the paged dispatch cache when it actually flips (CP/M toggles I/O
        // in/out constantly, so an unconditional invalidate here would be a hot-path cost).
        private bool _z80ColorRamOverlayEnabled;

        // Guard: suppress the MMU $D505 CPU-select callback while Reset() is clearing
        // the MMU. The MMU resets its mode-config register to 0, which (bit 0 = 0) would
        // otherwise select the Z80 — but our native D1 boot deliberately forces the 8502
        // active at reset (modelling the END of the real Z80→8502 hand-off). Reset()
        // sets the active CPU itself once all chips are reset.
        private bool _suppressCpuSelect;

        // Last-seen MMU $D505 bit-0 (CPU-select) value, for EDGE detection. CPU-select is
        // edge-triggered on this bit, NOT level-triggered on every config-changed event.
        //
        // WHY EDGE, NOT LEVEL: OnConfigurationChanged fires on EVERY map-affecting MMU
        // write — including the $FF00/CR banking writes the 8502 KERNAL performs
        // constantly during a NATIVE boot — and the MCR resets to 0 (bit 0 = 0). On real
        // hardware bit 0 = 0 means "Z80 active", but our native boot models the state
        // AFTER the Z80→8502 hand-off, so the 8502 must stay active even though bit 0 is
        // 0 and the KERNAL never re-writes $D505. A level test (bit 0 == 0 → Z80) would
        // therefore wrongly freeze the 8502 on the KERNAL's first banking write and break
        // the boot. Seeding this with the reset MCR and only switching on an ACTUAL bit-0
        // change means the persistent bit-0 = 0 of native boot is a no-op, while a
        // deliberate $D505 write that TOGGLES bit 0 (the real CP/M hand-off) still flips
        // the active CPU.
        private byte _lastCpuSelectBit;

        private byte _keyboardColumns;              // what CIA1 port A drives onto the key columns (0 = selected)
        private readonly Mos6510CpuPort _cpuPort;   // the 8502 $00/$01 on-chip port
        private readonly C128ProcessorPortWindow _cpuPortWindow;   // that port for the 8502, RAM for the Z80
        private bool _capsLockKeyDown;              // the CAPS LOCK key (8502 port bit 6 reads 0 while down)
        private bool _capsLockHeld;
        private readonly MOS8722 _mmu;
        private readonly MOS6569 _vic;      // 40-column primary display
        private readonly MOS8563 _vdc;      // 80-column secondary display
        private readonly MOS6581 _sid;
        // The paddle lines of the two control ports, switched onto the SID by CIA1 port A bits 6-7.
        private readonly CommodorePaddleSwitch _paddles;
        // The 1351 mouse; its Port says which control port it is in (0 = not plugged in).
        private readonly Commodore1351Mouse _mouse;

        // The mouse setting's default: control port 1, where the GEOS 128 mouse driver reads it
        // (GEOS source input/mse1351.s: button at $DC01, $DC00 = $40 for the paddle lines).
        internal const string MouseDefault = Commodore1351MouseOption.Port1;
        private readonly MOS6526 _cia1;
        private readonly MOS6526 _cia2;

        // The two joystick control ports (CommodoreControlPorts).
        private readonly ControllerPort _controlPort1;
        private readonly ControllerPort _controlPort2;
        private readonly C128IoBlock _ioBlock;
        private readonly C128KeyboardMatrix _keyboard;
        private readonly SoundMixer _mixer;

        private readonly byte[] _charGen;      // 8 KB character ROM

        // The low 4 KB of the character ROM as the CPU sees it in the $D000-$DFFF char-ROM window
        // (the bytes the KERNAL copies into the VDC to build its 80-column font). A separate buffer
        // from _charGen, so a character-ROM swap (SelectCharacterRom) writes both.
        private readonly byte[] _charRomWindow;

        // The character ROM the machine was built with, kept so --character-rom=default can put it
        // back after another version was chosen.
        private readonly byte[] _charGenAsBuilt;

        // 4 KB Z80 BIOS ROM (visible to the Z80 at $0000-$0FFF). Always 4 KB — an inert
        // all-zero placeholder when the (Commodore-copyright) image is not supplied.
        private readonly byte[] _z80Bios;

        // True when a genuine (non-placeholder) Z80 BIOS image was supplied.
        private readonly bool _z80BiosAvailable;

        // VIC video bank base (set by CIA2 port A bits 0-1, inverted) — mirrors the C64.
        private int _vicBankBase;

        // FAST (2 MHz) state, driven by the VIC-IIe $D030 bit 0 (captured in the
        // C128IoBlock so the shared MOS6569 / the C64 are untouched). While set, the
        // 8502 runs at ~2 MHz but the φ2-clocked chips (VIC / VDC / SID / CIA1 / CIA2)
        // stay at 1 MHz - see ClockChips().
        private bool _fast;

        // The Z80's odd T-state: the scheduler gets one tick for two of them (Run), and this one
        // is kept for the next instruction, so no half tick is lost.
        private int _fastTickCarry;

        // Whether the 8502 has two bus accesses in the current clock of the chips. Follows _fast one clock later.
        private bool _twoAccesses;

        // With two: whether the next one is the second.
        private bool _secondHalf;

        private readonly CommodoreRestoreKey _restoreKey = new CommodoreRestoreKey();

        // The clock of the chips up to which the speed limiter has counted.
        private long _pacedUntil;

        // The two displays, in stable order with the primary (VIC) first.
        private readonly IReadOnlyList<IDisplayChip> _displays;

        // ── C64 (GO64) personality ──
        // The C128's built-in C64-mode ROM, split into the C64 BASIC half ($A000-$BFFF)
        // and the C64 KERNAL half ($E000-$FFFF). Both are installed as DISABLED bus
        // overlays in BuildComponents and toggled by the C64 PLA while in C64 mode.
        private readonly C64Pla _c64Pla = new C64Pla();
        private readonly bool _c64ModeAvailable;

        // The current machine personality. Native = the C128's own 128 mode (the
        // 8722 MMU drives banking); C64 = the GO64 C64 personality (the C64 PLA + the
        // 8502 $00/$01 port drive banking, exactly like a real Commodore 64).
        private C128Mode _mode = C128Mode.Native;

        // The MMU mode-configuration register's C64-mode select bit ($D505 bit 6).
        // When the C128 KERNAL writes $D505 with this bit SET it is requesting GO64 —
        // the machine resets the 8502 into the C64 personality. Bit 6 SET = C64 mode,
        // clear = C128 mode. Not measured on a real C128.
        private const byte McrC64ModeBit = 0x40;

        // The switch that picks the character ROM (the character-rom option).
        private const string CharacterRomArg = "--character-rom=";

        // The names of the two options of the 80-column chip, and their switches.
        internal const string VdcRamOption = "vdc-ram";
        internal const string VdcVersionOption = "vdc-version";

        // The 8563-R8. Programs made for it look wrong on the 8563-R7A (version 0): Commodore 128 Programmer's
        // Reference Guide, pages 330 and 331. GEOS 128 writes the later chip's value to register 25 on every
        // version when its screen is black and white.
        private const byte DefaultVdcVersion = 1;
        private const string VdcRamArg = "--" + VdcRamOption + "=";
        private const string VdcVersionArg = "--" + VdcVersionOption + "=";

        // The switch of the expansion option (what is plugged into the expansion port).
        private const string ExpansionArg = "--" + CommodoreExpansionDevices.OptionName + "=";

        // The switch that names the file the expansion device's memory is kept in.
        private const string ExpansionFileArg = "--" + CommodoreExpansionMemoryFile.OptionName + "=";

        // The file the memory of the REU or geoRAM is kept in between runs, when one is named
        // (option expansion-file). Read when a device goes into the port, written when it is
        // taken out and when the machine closes (Dispose).
        private readonly CommodoreExpansionMemoryFile _expansionFile = new CommodoreExpansionMemoryFile();

        // The 8722 configuration-register value that, in native mode, makes EVERY
        // ROM-or-RAM region transparent RAM while keeping the $D000-$DFFF I/O window
        // banked in (bit 0 = 0). In C64 mode the 8722 banking is bypassed and the C64
        // PLA decides via overlays on top of this all-RAM base — so the native paged
        // regions must all yield RAM. Value $3E = 0011_1110:
        //   bit0=0  I/O visible at $D000-$DFFF (the C64 I/O block lives here),
        //   bit1=1  $4000-$7FFF = RAM,
        //   bits2-3=11  $8000-$BFFF = RAM,
        //   bits4-5=11  $C000-$FFFF = RAM.
        // Whether a real 8722 holds this value in C64 mode is not measured; here it is
        // only the value that gives the all-RAM base the C64 overlays sit on.
        private const byte C64ModeConfigRegister = 0x3E;

        // Overlay names for the C64-mode ROM halves (installed disabled in the ctor,
        // toggled by ApplyC64Banking). These are TIER-0 overlays, so they win over the
        // native paged RAM AND over the always-visible $FF00-$FF04 MMU window — exactly
        // what C64 mode needs (the C64 KERNAL ROM covers $FF00-$FF04, there is no MMU
        // window in C64 mode).
        private const string C64BasicOverlay = "C64_BASIC";
        private const string C64KernalOverlay = "C64_KERNAL";

        // ── Z80 BIOS overlay (dual-CPU framework) ──
        // The Z80 sees a DIFFERENT low-memory map than the 8502: its 4 KB BIOS ROM is
        // visible at $0000-$0FFF in the configuration the reset selects. The 8502, by
        // contrast, sees normal zero-page RAM there. We model this with a TIER-0
        // read-only overlay over $0000-$0FFF that is ENABLED ONLY while the Z80 is the
        // active CPU and DISABLED while the 8502 runs. Read-only means Z80 WRITES to
        // $0000-$0FFF fall through to the RAM underneath, not to the ROM. Not measured on a real C128.
        private const string Z80BiosOverlay = "Z80_BIOS";

        // Overlay name for the character ROM in the $D000-$DFFF hole. On the C128 the
        // $D000-$DFFF window shows the CHARACTER ROM (not the KERNAL ROM body, and not
        // I/O) whenever I/O is banked out (CR bit 0 = 1) AND the high ROM region is the
        // system ROM (CR bits 4-5 = 00). This is exactly the config the KERNAL selects to
        // copy the 8563 (VDC) 80-column font out of the character ROM into VDC VRAM. Our
        // native map otherwise let the KERNAL ROM body show through that hole, so the font
        // copy read garbage and the VDC rendered a repeated-glyph mess. A TIER-0 read-only
        // overlay (wins over the paged KERNAL ROM) toggled by UpdateCharRomOverlay fixes it.
        // (MMU.cs IsIoVisible says the same: the window "is the character ROM (if the high
        // ROM is banked in)". Seen in this project: with the overlay the 80-column font is
        // right, without it the screen showed one repeated wrong glyph.)
        private const string CharRomOverlay = "C128_CHARROM";

        // Overlay name for the VIC COLOUR RAM aliased into the Z80's $1000-$13FF window. On the
        // C128 the Z80 (CP/M) memory map — which is SEPARATE from the 8502's — shows the 1 KB VIC
        // colour RAM (normally at $D800-$DBFF) at $1000-$13FF whenever I/O is banked IN (CR bit 0 =
        // 0); with I/O banked out that range is ordinary main RAM. This is a Z80-ONLY aliasing —
        // the 8502 always sees main RAM there (its BASIC programs live at $1000+). Not measured on a real C128.
        // WHY IT MATTERS: C128 CP/M's console horizontal-scroll de-interleave (Z80 BIOS
        // $0C0C→$0C2D LDIR, buffer-B dst=$1000) runs with I/O IN, so its scratch writes land in
        // colour RAM — harmless. Without this alias those writes hit main-RAM $1000-$13FF and stomp
        // the keyboard decode table at $1290 (CONIN reads $FD09=$1290 with I/O OUT = main RAM), so
        // every key decoded as ^D ($04, the screen-attribute fill). Toggled by
        // UpdateZ80ColorRamOverlay; the overlay window points at the SAME byte[] as the I/O block's
        // $D800 colour RAM, so the two addresses alias one another exactly as on hardware.
        private const string Z80ColorRamOverlay = "C128_Z80_COLORRAM";

        // MMU mode-configuration register ($D505) bit 0 — the CPU-select / /Z80EN line.
        // SET (1) = 8502 active, CLEAR (0) = Z80 active (see the _activeCpu remarks). On a power-on/reset the MMU clears the MCR to 0, which on real
        // hardware means the Z80 is the reset CPU; our native boot overrides that by
        // forcing the 8502 active at reset (see Reset()).
        private const byte McrCpuSelectBit = 0x01;

        // ── KERNAL LOAD / SAVE trap (HLE disk fast-path) — identical ABI to the C64 ──
        // The C128 native KERNAL keeps the C64-compatible jump table: LOAD is JSR $FFD5,
        // SAVE is JSR $FFD8, and the same zero-page locations ($90/$B7/$B9/$BA/$BB/$AE)
        // hold STATUS / FNLEN / SA / FA / FNADR / end-of-load. Trapping the $FFD5 entry
        // (rather than the $0330 vector it dispatches through) is robust to the vector
        // contents and works identically in native mode and C64 (GO64) mode.
        private const int KernalLoadEntry = 0xFFD5;
        private const int KernalSaveEntry = 0xFFD8;

        // KERNAL zero-page the LOAD / SAVE trap reads (C64-compatible).
        private const int ZpStatus = 0x90;        // ST   — KERNAL I/O status
        private const int ZpFileNameLen = 0xB7;   // FNLEN
        private const int ZpSecondaryAddr = 0xB9; // SA   — secondary address
        private const int ZpDeviceNumber = 0xBA;  // FA   — current device
        private const int ZpFileNamePtr = 0xBB;   // FNADR (lo/hi) — filename pointer
        private const int ZpLoadEnd = 0xAE;       // end-of-load pointer (lo/hi)
        private const int ZpLoadStart = 0xAC;     // where the load started (lo/hi)
        private const int ZpLastSerialByte = 0xA4; // the byte the serial bus gave last
        private const int ZpLogicalFile = 0xB8;   // LA   — logical file number
        private const byte KernalStatusEndOfFile = 0x40; // ST after a LOAD that reached the end of the file
        private const byte KernalLoadChannel = 0x60;     // SA after a LOAD: channel 0 with the "talk" bits

        // The C128 KERNAL keeps a memory bank number for the data of a LOAD or SAVE and one
        // for the file name; a program sets both with SETBNK ($FF68). Read from the KERNAL
        // ROM (US 318020-05 and Norwegian 325177-02, same bytes in both): the name is fetched
        // at $F7AE with "LDX $C7", the loaded bytes are stored at $F7BC with "LDX $C6" and
        // the bytes to save are fetched at $F7C9 with "LDX $C6".
        private const int ZpDataBank = 0xC6;      // BA
        private const int ZpFileNameBank = 0xC7;  // FNBANK

        // The MMU configuration register address that is there in every configuration.
        private const uint MmuConfigurationAddress = 0xFF00;

        // KERNAL bank number 0-15 -> the MMU configuration the KERNAL uses for it. The 16
        // bytes at $F7F0 of the KERNAL ROM, the table GETCFG ($FF6B -> "LDA $F7F0,X") reads;
        // the same in the US 318020-05 and the Norwegian 325177-02 ROM (read 2026-12-26).
        private static readonly byte[] s_kernalBankConfigurations =
        {
            0x3F, 0x7F, 0xBF, 0xFF, 0x16, 0x56, 0x96, 0xD6,
            0x2A, 0x6A, 0xAA, 0xEA, 0x06, 0x0A, 0x01, 0x00,
        };

        // Error codes the KERNAL returns in A (carry set).
        private const byte KernalFileNotFound = 4;   // "FILE NOT FOUND"
        private const byte KernalWriteError = 5;     // "WRITE ERROR" (read-only / disk full)

        // IEC disk drives the machine exposes: device numbers 8..11, unit 0 = device 8,
        // unit 1 = device 9, etc.
        private const int FirstDriveDevice = 8;
        private const int DriveCount = 4;

        // A new machine has one drive, on device 8; 9 to 11 are empty until the user attaches
        // a device there (Ronny's decision of 2026-12-26). A drive on every number made GEOS
        // with a RAM expansion wait for ever: its deskTop opens device 10, and the plain drive
        // that answered there cannot run the drive code GEOS sends (src/BUGS.md).
        private const int DrivesAtStart = 1;

        // IStorageMountable slot id for the disk drives.
        private const string DriveSlotId = "drive";

        // The PRG load address a BASIC program is stored at on the C128. Unlike the C64
        // ($0801), the C128's BASIC text area starts at $1C01 in native mode (the first
        // 7 KB is reserved for the editor / sprites / etc.). A loaded image starting here
        // is a BASIC program; the BASIC end-of-program pointers are then fixed up.
        private const int BasicProgramStart = 0x1C01;

        // C128 BASIC text/variable pointers (little-endian word pairs in zero page).
        // After loading a BASIC program these must point one past the last byte so
        // RUN / LIST / variable allocation see the correct end of program. The C128
        // BASIC 7.0 zero page differs from the C64: VARTAB = $1210, ARYTAB = $1212,
        // STREND = $1214 (Commodore 128 Programmer's Reference Guide, zero-page map).
        private const int ZpVarTab = 0x1210;   // start of variables   (end of program)
        private const int ZpAryTab = 0x1212;   // start of arrays
        private const int ZpStrEnd = 0x1214;   // end of arrays

        // KERNAL keyboard buffer (KEYD) + its fill count (NDX). On the C128 KEYD lives
        // at $034A (10 bytes) and the count at $00D0 — stuffing PETSCII here and setting
        // the count makes the running BASIC idle loop "type" for us (the deterministic
        // auto-RUN path, no matrix-scan timing dependency).
        private const int KernalKeyboardBuffer = 0x034A;   // KEYD, 10 bytes
        private const int KernalKeyboardCount = 0x00D0;    // NDX
        private const int KernalKeyboardBufferSize = 10;

        // ── Disk drives + IEC device slots ──
        // The shared IEC drive bay owns the four HLE drive "brains" (LOAD"$"/LOAD"name",
        // devices 8..11), the printers (4..7), the kind-per-address device-slot map and the
        // mounted-image metadata — the same component the C64 / Commodore LCD use, so this
        // glue is not duplicated. The real-ROM drives (lle1571, CP/M over burst; lle1541) are
        // wired through the bay's SpecialHooks (see InitIecBay): _realRomDrives holds the real-ROM
        // drive at a unit when one is attached (mount/query routes to it), and _burstLle
        // guards the CIA cross-wiring so a detached drive stops being fed. Both null in the
        // default four-1541 config, so the whole HLE path is untouched unless an lle1571 is
        // attached.
        private IecDriveBay _bay = null!;
        private bool _kernalTrapEnabled = true;
        // A real-ROM drive can sit on any device number from 8 to the highest a drive kind
        // allows (the CMD HD: 30). Its place is the number counted from 8; places 0 to 3 are
        // the bay's drive units, the ones above hold no floppy drive.
        private const int RealRomPlaceCount = IecDeviceFactory.HighestDriveAddress - FirstDriveDevice + 1;
        // The real-ROM drives by place, and the putting in and taking out of their disks:
        // the part that has nothing to do with the C128, shared with other machines
        // (IecRealRomDrives). Made in InitIecBay.
        private IecRealRomDrives _realRomDrives = null!;
        // A drive the burst lines are wired to: a 1571 or a 1581 (the 1541 has no such lines).
        // With more than one wired it is the one wired last that is still attached; every
        // wired drive takes part in the fast serial traffic (_lleBurstLink), this field only
        // answers "is a fast drive wired, and which" (BurstLleDrive).
        private ILleFastSerialDrive? _burstLle;
        // What the attach of the real-ROM drive at a unit changed on the machine, so the detach
        // of that unit puts back exactly that (see C128RealRomDriveSettings).
        private readonly bool[] _lleSetZ80First = new bool[RealRomPlaceCount];
        private readonly bool[] _lleTurnedTrapOff = new bool[RealRomPlaceCount];
        // The burst hand-over from a wired drive's CIA to CIA1, one per unit; null = not wired.
        private readonly BurstLink?[] _lleBurstLink = new BurstLink?[RealRomPlaceCount];
        // True once the machine's own CIA #1 handler for burst bytes is subscribed (once, ever).
        private bool _hostBurstHandlerAdded;

        // The authentic IEC serial bus: CIA2 port A drives the controller side
        // (ATN/CLK/DATA out + CLK/DATA in), the drives sit on the bus as serial
        // peripherals, and the real KERNAL bit-bangs the byte-level handshake. This
        // path is exercised when the KERNAL LOAD trap is disabled.
        private readonly IECBus _iecBus;
        private readonly IecController _iecController;

        // The C128 fast-serial (burst) path: CIA1's serial port pins drive a SECOND wired-OR
        // contribution on the bus — SP pin → DATA line (the burst data bit), CNT pin → SRQ line
        // (the burst fast clock). It is a separate device so the bus naturally ORs the fast DATA
        // contribution with the slow CIA2 DATA, exactly as the open-collector lines do on hardware.
        private readonly IecController _iecFast;

        // Host fast-serial direction (FSDIR) is MMU MCR bit 3 (clean-room reference: the MMU
        // configuration register's FSDIR bit): 1 = the C128 TALKS burst (CIA1 SP/CNT pins DRIVE the bus DATA/SRQ,
        // and the CIA1 input pins are forced high), 0 = LISTEN (inputs follow the bus, outputs idle).
        // Last CIA1 CNT/SP output pin levels (idle high), used to re-derive the fast contribution.
        private bool _hostCnt = true;
        private bool _hostSp = true;
        private const byte McrFsDirBit = 0x08;   // MMU Mode Configuration Register bit 3 = FSDIR

        /// <summary>
        /// Construct a PAL Commodore 128 (native mode), auto-resolving the
        /// BASIC-LO / BASIC-HI / KERNAL / CHARGEN ROMs from the machine home folder.
        /// </summary>
        /// <remarks>
        /// This is the parameterless constructor the host's machine catalogue uses
        /// (<c>Activator.CreateInstance</c>). It probes
        /// <c>&lt;MyDocuments&gt;\RetroCore\Machines\C128\ROMs</c> for the four ROM
        /// images; any image that is missing falls back to an inert placeholder, so
        /// the machine still constructs (and wiring tests pass) without ROMs present.
        /// </remarks>
        public C128Machine()
            : this(ResolveRom("basic-lo", "basic-4000-lo-part.bin"),
                   ResolveRom("basic-hi", "basic-8000-hi-part.bin"),
                   ResolveRom("kernal", "kernal.bin"),
                   ResolveRom("chargen", "characters.bin"),
                   ResolveRom("c64rom", "c128_c64part.kernal.bin"),
                   ResolveRom("z80bios", "z80bios.bin"))
        {
        }

        /// <summary>Construct a PAL Commodore 128 with the supplied ROM images (or placeholders).</summary>
        /// <param name="basicLoRom">16 KB BASIC-LO ROM, or null for an inert placeholder.</param>
        /// <param name="basicHiRom">16 KB BASIC-HI ROM, or null for an inert placeholder.</param>
        /// <param name="kernalRom">16 KB KERNAL/editor ROM, or null for an inert placeholder.</param>
        /// <param name="charGenRom">8 KB character ROM, or null for an inert placeholder.</param>
        /// <param name="c64Rom">
        /// 16 KB C64-mode ROM (C64 BASIC in the first 8 KB, C64 KERNAL in the second
        /// 8 KB), or null when C64 (GO64) mode is not available.
        /// </param>
        /// <param name="z80BiosRom">
        /// 4 KB Z80 BIOS ROM (visible at $0000-$0FFF in the Z80's memory view), or null
        /// when the (Commodore-copyright) Z80 BIOS is not available. Used only by the
        /// deferred CP/M path — native mode never selects the Z80.
        /// </param>
        public C128Machine(byte[]? basicLoRom = null, byte[]? basicHiRom = null,
            byte[]? kernalRom = null, byte[]? charGenRom = null, byte[]? c64Rom = null,
            byte[]? z80BiosRom = null)
            : this(BuildComponents(basicLoRom, basicHiRom, kernalRom, charGenRom, c64Rom, z80BiosRom),
                   basicLoRom, basicHiRom, kernalRom, charGenRom)
        {
        }

        private C128Machine(C128Components components,
            byte[]? basicLoRom, byte[]? basicHiRom, byte[]? kernalRom, byte[]? charGenRom)
            : base(components.Bus, components.Cpu)
        {
            _bus = components.Bus;
            _pagedMemory = components.PagedMemory;
            _cpu = components.Cpu;
            _cpu.ClockSpeed = PalClock;
            _speedLimiter = new SpeedLimiter(_cpu);

            _cpuPort = components.CpuPort;
            _cpuPortWindow = components.CpuPortWindow;
            _mmu = components.Mmu;
            _vic = components.Vic;
            _vdc = components.Vdc;
            _sid = components.Sid;
            _paddles = new CommodorePaddleSwitch(_sid);
            _mouse = new Commodore1351Mouse(_paddles);
            _cia1 = components.Cia1;
            _cia2 = components.Cia2;
            _ioBlock = components.IoBlock;
            _charGen = components.CharGen;
            _charRomWindow = components.CharRomWindow;
            _charGenAsBuilt = (byte[])components.CharGen.Clone();
            _z80Bios = components.Z80Bios;
            _z80BiosAvailable = components.Z80BiosAvailable;
            _c64ModeAvailable = components.C64ModeAvailable;

            // ── Dual-CPU framework ──
            // The Z80 is constructed against the SAME bus as the 8502 — both cores see
            // the one shared SystemBus, exactly as on real hardware where they share the
            // address/data bus and only one is enabled at a time. Native mode starts the
            // 8502 (the default _activeCpu); the Z80 is selected only when the MMU
            // mode-config register ($D505) bit 0 is cleared (see CheckCpuSelect).
            _z80 = new CpuZ80(_bus);
            _z80.ClockSpeed = FastClock;  // the C128 Z80 runs at the 2 MHz system clock (CIAs stay ~1 MHz)
            _z80SpeedLimiter = new SpeedLimiter(_z80);
            _activeCpu = _cpu;            // native boot: the 8502 is the active CPU
            _z80Active = false;

            // C128 Z80 PORT I/O == memory-mapped I/O. The C128 Z80 reaches the VIC/CIA/SID/MMU via its
            // 16-bit IN/OUT (C) instructions, where BC is the FULL memory address of the chip (e.g. the
            // Z80 BIOS scans CIA1 with BC=$DC00/$DC01). So the Z80 port space must route straight to the
            // same memory the 8502 sees. The MachineBuilder defaults the bus to an 8-bit port mask
            // (which would truncate BC=$DC00 → $00); widen it to 16 bits and install a catch-all I/O
            // handler that forwards every port access to memory. The 8502 never issues port I/O, so this
            // is Z80-only in effect.
            _bus.SetIOPortMask(16);
            _bus.AttachIODevice(new RetroCore.SystemBus.LambdaIOHandler(
                0x0000, 0xFFFF,
                // A Z80 I/O cycle to $D000-$DFFF decodes the I/O chips DIRECTLY, regardless of the
                // memory banking — the Z80 BIOS polls the VDC ($D600 bit 7 ready) and the CIA ($DC00)
                // via IN/OUT (C) while its MEMORY map banks RAM at $Dxxx. Routing those ports through
                // ReadMemory (banking-aware) returned RAM ($00) → the VDC ready-poll spun forever. So
                // dispatch $D000-$DFFF straight to the I/O block; everything else mirrors memory.
                port => (port >= 0xD000 && port <= 0xDFFF) ? _ioBlock.ReadIoDirect(port) : _bus.ReadMemory(port),
                (port, value) => { if (port >= 0xD000 && port <= 0xDFFF) { _ioBlock.WriteIoDirect(port, value); } else { _bus.WriteMemory(port, value); } },
                "C128-Z80-IO->MEM"));

            // Report ROM status so the host can warn when we are running on inert
            // placeholders (the C128 ROMs are Commodore copyright and not shipped).
            SetRomReport(new[]
            {
                RomStatus("basic-lo", "BASIC-LO ROM — basic-4000-lo-part.bin", basicLoRom),
                RomStatus("basic-hi", "BASIC-HI ROM — basic-8000-hi-part.bin", basicHiRom),
                RomStatus("kernal", "KERNAL ROM — kernal.bin", kernalRom),
                RomStatus("chargen", "Character ROM — characters.bin", charGenRom),
            });

            // The two display heads, primary (VIC, 40-col) first. The chips themselves
            // set DisplayCapabilities.Type (VIC = Primary, VDC = Secondary) in their
            // constructors, so the host can label / place the windows correctly.
            _displays = new IDisplayChip[] { _vic, _vdc };

            // ── Paged-memory dispatch-table invalidation ──
            // The paged mapper caches a per-page direct-dispatch table that must be
            // rebuilt whenever banking / page-relocation changes. The MMU fires
            // OnConfigurationChanged on EVERY map-affecting register write (the
            // $D500-$D50B I/O-block registers — including the P0L/P1L page-relocation
            // pointers — and the $FF00-$FF04 load-config window). Wire it straight to
            // the mapper so a mid-execution bank switch is reflected on the next access.
            // (The mapper also self-invalidates on any I/O-routed write as a backstop.)
            _mmu.OnConfigurationChanged += _pagedMemory.Invalidate;

            // ── GO64 detection ──
            // The C128 KERNAL triggers C64 mode by writing the MMU mode-configuration
            // register ($D505) with its C64-mode bit (bit 6) SET. Every $D500-$D50B
            // write raises OnConfigurationChanged, so check the MCR here: a 0→1 on bit 6
            // requests GO64, which switches banking and cold-resets the 8502 into the
            // C64 personality. Subscribed AFTER the invalidate so the paged
            // table is rebuilt first; harmless because EnterC64Mode re-does the map.
            _mmu.OnConfigurationChanged += CheckForGo64;

            // Fast-serial direction (FSDIR = MCR bit 3) lives in the same MCR, so re-apply the
            // burst input/output gating whenever the MMU config changes (the MCR write is how the
            // C128 KERNAL flips between talking and listening fast serial around a burst).
            _mmu.OnConfigurationChanged += () => { UpdateFastSerialOut(); UpdateIecInputMask(); };

            // ── CPU-select ($D505 bit 0 = /Z80EN) ──
            // The MMU mode-configuration register selects which processor runs. Every
            // $D500-$D50B write raises OnConfigurationChanged, so re-evaluate bit 0 here
            // and flip _activeCpu (Z80 ↔ 8502) on a change. The Run loop reads _activeCpu
            // on its NEXT step, so a mid-run write to $D505 swaps the executing CPU
            // cleanly at the following instruction boundary.
            _mmu.OnConfigurationChanged += CheckCpuSelect;

            // ── Z80 BIOS overlay ($0000-$0FFF) follows the config-register bank bits ──
            // After CheckCpuSelect (which may swap CPUs), re-evaluate the Z80 BIOS overlay: it must be OFF
            // (so $0000-$0FFF is RAM) whenever a RAM block is banked into low memory (config-register bit 6/
            // bit 7), even while the Z80 stays active — that is exactly what CP/M does to reach its base-page
            // vectors + CCP. Ordered AFTER CheckCpuSelect so it sees the final active CPU for this change.
            _mmu.OnConfigurationChanged += UpdateZ80BiosOverlay;
            _mmu.OnConfigurationChanged += UpdateZ80ColorRamOverlay;

            // ── Character-ROM window ($D000-$DFFF) follows the config-register I/O + high-ROM bits ──
            // When the KERNAL banks I/O out with the system ROM in, $D000-$DFFF becomes the character ROM
            // (the source it copies into the VDC 80-column font). Re-evaluate on every config change.
            _mmu.OnConfigurationChanged += UpdateCharRomOverlay;

            // ── 8502 $00/$01 port → C64-mode banking ──
            // In C64 mode the banking authority is the C64 PLA driven by the 8502's
            // on-chip port (LORAM/HIRAM/CHAREN), exactly like a real C64 — NOT the 8722
            // MMU. Re-evaluate the C64 overlays + I/O-block mode on every port change;
            // a no-op while in native mode (the MMU owns banking there).
            _cpuPort.OnPortOutputChanged += _ =>
            {
                if (_mode == C128Mode.C64)
                {
                    ApplyC64Banking();
                }
            };

            // ── 2 MHz (FAST) mode ──
            // The VIC-IIe $D030 bit 0 doubles the 8502 clock in native mode. The I/O
            // block captures that write (so the shared MOS6569 / the C64 stay
            // untouched) and raises OnFastModeChanged; we re-pace the CPU throttle
            // here and let Run() halve the device-scheduler tick rate so every other
            // chip keeps its 1 MHz φ2 wall-rate. Only the CPU speeds up; the VIC cannot
            // fetch at 2 MHz, which is why the 40-column display degrades in fast mode.
            _ioBlock.OnFastModeChanged += SetFastMode;

            // The standard-key matrix shares the C64's electrical layout on CIA1; it
            // takes the character ROM so the on-screen keyboard can draw the PETSCII
            // front graphics.
            _keyboard = new C128KeyboardMatrix(_charGen);

            // ── Extended keyboard K-lines (K0/K1/K2 via VIC-IIe $D02F) ──
            // The C128-only extended keys (numeric keypad, ESC/TAB/ALT, HELP, LINE FEED,
            // NO SCROLL and the dedicated four-way cursor cluster) are scanned by writing
            // $D02F to strobe one of three extra columns; the I/O block captures that
            // write (keeping the shared MOS6569 / the C64 untouched) and forwards it here
            // so the keyboard matrix's extended-column model selects the right K-line.
            // Subscribed AFTER the matrix exists so the closure target is non-null.
            _ioBlock.OnExtendedKeyboardRowSelect += d02f => _keyboard.SetExtendedColumnSelect(d02f);

            // Register the chips for lifecycle / tooling discovery.
            _bus.RegisterDevice(_mmu);
            _bus.RegisterDevice(_vic);
            _bus.RegisterDevice(_vdc);
            _bus.RegisterDevice(_sid);
            _bus.RegisterDevice(_cia1);
            _bus.RegisterDevice(_cia2);
            _bus.RegisterDevice(_keyboard);

            // ── Keyboard matrix ──
            // The native-mode editor drives a column-select byte onto CIA1 Port A
            // ($DC00) and reads the row byte back from CIA1 Port B ($DC01). A pressed
            // key pulls its row bit to 0. The standard keys are electrically identical
            // to the C64, so the same matrix decodes them. (Extended C128 keys — keypad
            // / ESC / TAB / cursor cluster — are scanned via the VIC-IIe $D02F extra
            // lines and are a follow-up; see C128KeyboardMatrix remarks.)
            _cia1.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    _keyboard.SetKeyboardColumn(value);
                    _keyboardColumns = value;
                    // The same port A pins 6 and 7 choose which control port's paddle lines
                    // reach the SID (CommodorePaddleSwitch has the schematic reference).
                    _paddles.SetSelectLines(value);
                }
            };
            _cia1.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_B && _cia1.IsPeeking)
                {
                    // A read counts as a scan and moves the queue of typed keys on; a look must not.
                    value &= _keyboard.PeekRows(_keyboardColumns);
                }
                else if (pt == PortType.PORT_B)
                {
                    // AND the matrix row sense in so a held key pulls its row bit low,
                    // while any line the editor is not strobing (and any joystick mask
                    // the CIA already applied) stays as the port would otherwise read.
                    value &= _keyboard.ReadKeyboardRow();
                    // The KERNAL scans the keys with its own ROM switched in: bits 4 and 5 of the MMU's
                    // configuration register are 0. In C64 mode the HIRAM line of the 8502's port says it.
                    _keyboard.ReadByKernalRom = _mode == C128Mode.C64
                        ? _cpuPort.Hiram
                        : (!_z80Active && (_mmu.ConfigurationRegister() & 0x30) == 0);
                }
            };

            // ── CAPS LOCK key ──
            // Not in the key matrix: the key has a line of its own into bit 6 of the 8502's
            // on-chip port ($01), 1 = key up (see CapsLockKeyDown for the source). Wire the line
            // and start with the key up; without this the bit read 0 = key held down.
            _cpuPort.SetBit6Input(!_capsLockKeyDown);

            // ── Joysticks ──
            // The two control ports on CIA1, wired as on the C64 (port 1 on Port B, port 2 on
            // Port A; see CommodoreControlPorts for the manual pages and the conflict in the C128
            // guide). CIA1 is on the bus whichever CPU runs, so the 8502 and the Z80 read the
            // same lines. A change pushes both ports' lines into the CIA.
            _controlPort1 = AddControllerPort(CommodoreControlPorts.Port1, OnControlPortChanged);
            _controlPort2 = AddControllerPort(CommodoreControlPorts.Port2, OnControlPortChanged);

            // The 1351 mouse shares the joystick lines of its port: left button = FIRE, right = UP.
            // Setting the port raises LinesChanged, which drives both ports into CIA1.
            _mouse.LinesChanged += OnMouseLinesChanged;
            _mouse.Port = Commodore1351MouseOption.PortOf(MouseDefault);

            // ── VIC video memory fetch ──
            // The VIC reads its own 16 KB bank (selected by CIA2 port A, inverted).
            // The character ROM is mirrored into the VIC's view at $1000-$1FFF and
            // $9000-$9FFF; everything else is the DRAM underneath. The colour nibble
            // (bits 8-11) comes from the colour RAM, indexed by the low 10 bits.
            _vic.SetMemoryFetcher(VicFetchInFirstHalf, VicFetch);

            // The chip is also told WHERE it sees the character ROM: a few of its accesses go
            // to another address when the character comes from the ROM (a mode bit that changes
            // in the middle of a line; MemoryAddresses has the rules). The answer is the
            // same rule VicFetch reads by (IsCharGenWindow: the mode, and in native mode the
            // CHAREN line of the processor port), so the two cannot disagree.
            // The second answer is the byte the processor has on the data bus, which the chip
            // sees on its colour lines when it reads the screen before the processor has let
            // go of the bus, and at 2 MHz always. The Z80's byte is not known: $FF is given.
            _vic.SetBusCallbacks(IsCharacterRomForVic, () => _z80Active ? (byte)0xFF : _cpu.PeekDataBus());
            _cpu.AttachBusClock(new ProcessorClock(this));

            // ── IEC serial bus (controller side) ──
            // Created here so the CIA2 port-A handler below can capture the controller.
            // The drives are attached further down once they exist. Mirrors the C64.
            _iecBus = new IECBus();
            DebugBuses.Register("IEC", BusKind.Iec, _iecBus);   // discoverable by the bus-debug UI / tests
            _iecController = new IecController();
            _iecBus.AddDevice(_iecController);
            // The fast-serial (burst) contribution from CIA1's SP/CNT pins (Phase 4).
            _iecFast = new IecController();
            _iecBus.AddDevice(_iecFast);

            _cia2.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    // Bits 0-1: VIC 16 KB bank select (inverted), exactly as on the C64.
                    _vicBankBase = ((~value) & 0x03) << 14;

                    // Bits 3/4/5: IEC ATN / CLK / DATA out. The C128's 7406 inverters
                    // (same as the C64) make a written 1 pull the bus line low (asserted),
                    // so the bit value maps straight to "asserted". All three are driven in
                    // one bus update — a single $DD00 write changes the lines together, so
                    // the drives must not see fake intermediate states (ATN before CLK).
                    _iecController.SetLines(
                        atn: (value & 0x08) != 0,
                        clk: (value & 0x10) != 0,
                        data: (value & 0x20) != 0);
                }
            };

            // ── Fast-serial (burst) pins on CIA1: SP → DATA, CNT → SRQ (Phase 4) ──
            // The C128 puts the burst data bit on CIA1's SP pin (the IEC DATA line) and the burst
            // fast clock on CIA1's CNT pin (the IEC SRQ line). These fast-serial pins are
            // open-collector direct (NO inverter, unlike the slow CIA2 lines): a LOW on the chip pin
            // pulls the bus line low (asserted); the idle HIGH releases it. The inputs are presented
            // in UpdateIecInputMask.
            _cia1.OnSpOutput += level => { _hostSp = level; UpdateFastSerialOut(); };
            _cia1.OnCntOutput += level => { _hostCnt = level; UpdateFastSerialOut(); };

            // ── Interrupt wiring ──
            // VIC + CIA1 → IRQ; CIA2 → NMI (RESTORE / IEC), exactly as on the C64.
            //
            // Each source drives its own bit and the CPU line is the OR of them — a WIRED-OR,
            // which is what the hardware is. Calling SetCpuIrq directly from both sources was
            // wrong: whichever chip reported "not asserted" last cleared the CPU's IRQ even
            // while the other was still asserting it. See SetIrqSource.
            _cia1.OnInterruptChanged += asserted => SetIrqSource(IrqSources.Cia1, asserted);
            _vic.OnInterruptChanged += asserted => SetIrqSource(IrqSources.Vic, asserted);
            SharedInterruptLine nmi = new SharedInterruptLine(_cpu, IrqType.NMI);
            nmi.Connect(_cia2);
            nmi.Connect(_restoreKey);
            _cia2.OnInterruptChanged += SetZ80Nmi;

            // ── Device scheduler ──
            // Every I/O chip is φ2-clocked at the 8502 rate; register them at interval
            // 1 and pump the scheduler from Run(). BOTH displays (VIC + VDC) are
            // registered so each renders its own frames.
            EnableDeviceScheduler(PalClock);
            _keyboard.MachineTicks = () => DeviceScheduler!.CurrentTick;
            RegisterDeviceByFrequency(_vic, CpuClockHz, "VIC-IIe");
            // NOT the CPU clock. The VDC renders a whole frame every MOS8563.TicksPerFrame ticks,
            // so ticking it at ~985 kHz made it render 985 frames a second against the 60 it
            // advertises — roughly 16 times the work, all of it thrown away. Measured 2026-09-06:
            // the C128 was achieving 15 percent of its rated clock while the C64, which is the
            // same machine minus the VDC, managed 84.
            RegisterDeviceByFrequency(
                _vdc,
                MOS8563.TicksPerFrame * _vdc.Capabilities.RefreshRate,
                "VDC");
            RegisterDeviceByFrequency(_sid, CpuClockHz, "SID");
            RegisterDeviceByFrequency(_cia1, CpuClockHz, "CIA1");
            RegisterDeviceByFrequency(_cia2, CpuClockHz, "CIA2");
            RegisterDeviceByFrequency(_cpuPort, CpuClockHz, "CPU port");    // for the charge its open bits lose
            // The 1351 sends its position every 512 microseconds, in step with the SID's
            // 512-cycle paddle conversion (1351 manual 2.3; 6581 specification).
            RegisterDeviceByFrequency(_mouse, CpuClockHz / Commodore1351Mouse.CyclesPerSample, "1351 mouse");
            // LAST on purpose: the scheduler fires due devices in registration order, and the
            // run loop used to clock the IEC bus immediately after ProcessTick. Registering it
            // here preserves that order for the drive handshake timing.
            RegisterDeviceByFrequency(_iecBus, CpuClockHz, "IEC bus");

            // ── Sound mixer ──
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _sid.SetSampleRate(AudioSampleRate);
            _mixer.AddChip(_sid);

            // ── Disk drives + KERNAL LOAD / SAVE trap ──
            // The HLE drives are constructed empty; mount a .d64/.d71/.d81 or a host folder
            // via IStorageMountable. The LOAD trap intercepts JSR $FFD5 and serves the
            // request straight from the addressed drive (skipping the slow serial loop);
            // the SAVE trap intercepts JSR $FFD8. Both are exactly the C64 fast-path — the
            // C128 native KERNAL keeps the C64-compatible $FFD5/$FFD8 ABI. The drives are
            // also added to the IEC bus so the authentic bit-level serial path can serve
            // them when the trap is disabled (KernalTrapEnabled = false).
            // The shared bay creates the four HLE drives on the bus + seeds the default map
            // (four 1541s). A later machine.iec attach can swap any address to another kind,
            // including the genuine-ROM lle1571 (CP/M over burst), which the bay routes to the
            // C128's LLE hooks (see InitIecBay).
            InitIecBay();
            // Feed the wired-OR CLK/DATA back into CIA2 port A (bits 6/7) on every edge.
            // Also re-evaluate the fast-serial bus-out gate: in whole-byte mode it releases the fast
            // DATA/SRQ while ATN is asserted, so an ATN edge must re-drive (or re-release) it.
            _iecBus.OnBusChanged += _ => { UpdateIecInputMask(); UpdateFastSerialOut(); };
            UpdateIecInputMask();
            _cpu.RegisterPcTrap((ushort)KernalLoadEntry, KernalLoadTrap);
            _cpu.RegisterPcTrap((ushort)KernalSaveEntry, KernalSaveTrap);

            Reset();
        }

        /// <summary>Read a byte from the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to read.</param>
        /// <returns>The byte the CPU would see.</returns>
        public byte Peek(uint address) => _bus.ReadMemory(address);

        /// <summary>
        /// Reads the 40-column text screen the VIC-II shows now (its video matrix, see
        /// <c>Vic2Base.ReadTextScreen</c>); the 80-column VDC screen is not read. Used by
        /// <c>machine.screen.text</c>.
        /// </summary>
        /// <returns>25 rows of 40 characters, or none while the VIC is in bitmap mode.</returns>
        public string[] ReadScreenText() => _vic.ReadTextScreen();

        /// <summary>Write a byte to the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to write.</param>
        /// <param name="value">Value to write.</param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address, value);

        /// <summary>The current I/O-window mode (diagnostic).</summary>
        public C128IoMode IoMode => _ioBlock.Mode;

        /// <summary>
        /// The current machine personality: <see cref="C128Mode.Native"/> (the C128's
        /// own 128 mode, banked by the 8722 MMU) or <see cref="C128Mode.C64"/> (the GO64
        /// C64 personality, banked by the C64 PLA + the 8502 $00/$01 port).
        /// </summary>
        public C128Mode Mode => _mode;

        /// <summary>
        /// <see langword="true"/> when a genuine 16 KB C64-mode ROM was supplied, so
        /// GO64 / <see cref="EnterC64Mode"/> can actually boot the C64 personality.
        /// </summary>
        public bool C64ModeAvailable => _c64ModeAvailable;

        /// <summary>
        /// <see langword="true"/> when the C128 is in 2 MHz FAST mode (VIC-IIe
        /// <c>$D030</c> bit 0 set). Diagnostic / test surface. In this mode the 8502
        /// runs at ~2 MHz while every φ2-clocked chip stays at 1 MHz.
        /// </summary>
        public bool Fast => _fast;

        /// <summary>The CPU program counter (diagnostic).</summary>
        public ushort ProgramCounter => (ushort)_cpu.Registers.State.PC;

        /// <summary>The 8502 CPU core, strongly typed (hides the base <see cref="MachineBase.Cpu"/> for diagnostic / debugger / test access).</summary>
        public new CpuMOS6502 Cpu => _cpu;

        /// <summary>The Z80 CP/M processor — ticked only while selected by the MMU $D505 bit 0 (otherwise frozen).</summary>
        public CpuZ80 Z80 => _z80;

        /// <summary>
        /// The CPU the Run loop is currently ticking — the 8502
        /// (<see cref="Cpu"/>) in native mode, or the <see cref="Z80"/> while the MMU
        /// mode-configuration register ($D505) bit 0 selects the Z80. The other core is
        /// frozen. Diagnostic / test surface for the dual-CPU framework.
        /// </summary>
        public CpuBase ActiveCpu => _activeCpu;

        /// <summary>
        /// <see langword="true"/> when the Z80 is the active CPU (MMU $D505 bit 0
        /// cleared). Diagnostic / test surface.
        /// </summary>
        public bool IsZ80Active => _z80Active;

        /// <inheritdoc/>
        bool IMultiCpuDebugMachine.HasBus(CpuBase processor)
            => !ReferenceEquals(processor, _z80Active ? _cpu : _z80);

        /// <summary>
        /// <see langword="true"/> when a genuine 4 KB Z80 BIOS image was supplied, so
        /// the Z80, once selected, fetches real BIOS code from $0000. When false the Z80
        /// still runs, but $0000-$0FFF is the inert all-zero placeholder (NOP stream).
        /// </summary>
        public bool Z80BiosAvailable => _z80BiosAvailable;

        /// <summary>
        /// Enumerate the C128's debuggable CPUs for per-CPU DAP debugging and
        /// the CLI <c>cpu.*</c> target selection. Always lists the primary 8502
        /// and the Z80; additionally lists the 6502 of every attached LLE-1571
        /// drive (named <c>drive8</c>..<c>drive11</c> by IEC device number).
        /// </summary>
        /// <returns>The named CPUs, primary (8502) first.</returns>
        public IReadOnlyList<DebuggableCpu> GetDebuggableCpus()
        {
            // Small list — allocate up-front with capacity for the two fixed
            // CPUs plus one per drive bay. No LINQ / foreach per project rules.
            List<DebuggableCpu> list = new List<DebuggableCpu>(2 + DriveCount);

            // Primary 8502 — the same instance MachineBase.Cpu returns.
            list.Add(new DebuggableCpu("8502", _cpu, true, _cpu.ClockSpeed));
            // Z80 CP/M processor — secondary, off by default for DAP.
            list.Add(new DebuggableCpu("z80", _z80, false, _z80.ClockSpeed));

            // Any attached real-ROM drive contributes its own 6502. The place counted
            // from 8 is the device number the drive was attached at, so the name is
            // drive8, drive9 and so on.
            for (int unit = 0; unit < RealRomPlaceCount; unit++)
            {
                LleDriveBoard? drive = _realRomDrives.At(unit);
                if (drive == null) continue;
                int deviceNumber = FirstDriveDevice + unit;
                CpuBase driveCpu = drive.Cpu;
                list.Add(new DebuggableCpu("drive" + deviceNumber, driveCpu, false, driveCpu.ClockSpeed));
            }

            return list;
        }

        /// <summary>The MOS 8722 MMU (diagnostic / test access).</summary>
        public MOS8722 Mmu => _mmu;

        /// <summary>The VIC-IIe framebuffer (ARGB), or null before the first frame.</summary>
        public uint[]? Framebuffer => _vic.GetDisplayBuffer();

        /// <summary>The primary display chip (the VIC-IIe, 40-column) the host UI renders.</summary>
        IDisplayChip IGraphicsMachine.Display => _vic;

        /// <summary>Both display heads, primary (VIC-IIe) first, then the secondary VDC.</summary>
        IReadOnlyList<IDisplayChip> IMultiDisplayMachine.Displays => _displays;

        /// <summary>The screens are called what the 40/80 DISPLAY key calls them, not by their chips.</summary>
        string? IMultiDisplayMachine.ScreenName(int index) => ReferenceEquals(_displays[index], _vic) ? "40 columns" : "80 columns";

        /// <summary>
        /// The C128 standard keyboard matrix — call <see cref="IInputMachine.KeyDown"/> /
        /// <see cref="IInputMachine.KeyUp"/> on the machine, or drive it directly.
        /// </summary>
        public C128KeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// The CAPS LOCK key, a latching key with a line of its own into bit 6 of the 8502 port
        /// at <c>$01</c>: <see langword="true"/> = key down (the bit reads 0),
        /// <see langword="false"/> = key up (the bit reads 1). Starts up; a reset does not move
        /// the key.
        /// </summary>
        /// <remarks>
        /// Source: "Mapping the Commodore 128" (Cowper, 1986), location $01: "Bit 6: The line for
        /// this bit is connected to the CAPS LOCK key on the keyboard ... The bit will return a %1
        /// while the key is in the up position (CAPS LOCK off), and a %0 when the key is down".
        ///
        /// On a machine with a national KERNAL the same key is the ASCII/DIN key: the key scan
        /// (KERNAL $C55D: <c>LDA $01 / AND #$40 / EOR #$40 / LSR / LSR / STA $D3</c>) turns the bit
        /// into bit 4 of $D3, and with that bit set the national KERNAL decodes the keys through
        /// its second, national set of key tables (read in the national KERNAL image used for the
        /// tests: code at $FC66, table list at $FE34). Key down on such a machine therefore gives
        /// the national layout, where the ';' key types '[' and the ':' key the pound sign.
        /// </remarks>
        public bool CapsLockKeyDown
        {
            get => _capsLockKeyDown;
            set
            {
                _capsLockKeyDown = value;
                _cpuPort.SetBit6Input(!value);
            }
        }

        /// <summary>The first HLE disk drive (device 8) serving <c>LOAD</c> requests (diagnostic / test access).</summary>
        public IECDiskDrive Drive => _bay.Drives[0];

        /// <summary>The IEC serial bus the CIA2 controller drives (diagnostic / test access).</summary>
        public IECBus IecBus => _iecBus;

        /// <summary>The real-ROM drive (1571 or 1581) wired for burst fast-serial, or <c>null</c> when none is attached (diagnostic / test access — e.g. sampling the drive 6502 PC during CP/M boot).</summary>
        public ILleFastSerialDrive? BurstLleDrive => _burstLle;

        /// <summary>
        /// Gives the real-ROM drive (kind <c>lle1571</c>, <c>lle1541</c> or <c>lle1581</c>)
        /// attached at a drive unit, whether or not it is wired for burst. For tests and debug
        /// views that look at the drive's processor, chips and head; the caller asks for the
        /// drive model it expects (<see cref="LleGcrDriveBoard"/>, <see cref="Lle1581Drive"/>).
        /// </summary>
        /// <param name="unit">
        /// The device number the drive was attached at, counted from 8: 0 to 3 for the floppy
        /// drives (device 8 to 11), up to 22 for a CMD HD (device 30).
        /// </param>
        /// <returns>The drive, or <see langword="null"/> when the unit holds no real-ROM drive or is out of range.</returns>
        public LleDriveBoard? RealRomDrive(int unit)
        {
            return _realRomDrives.At(unit);
        }

        /// <summary>
        /// Gives the attached CMD HD hard drive (kind <c>cmdhd</c>), for its front panel: the
        /// buttons (<see cref="CmdHdDrive.PressReset"/>, <see cref="CmdHdDrive.PressSwap8"/>,
        /// <see cref="CmdHdDrive.PressSwap9"/>, <see cref="CmdHdDrive.PressWriteProtect"/>),
        /// the two power-on modes (<see cref="CmdHdDrive.ResetIntoInstallMode"/>,
        /// <see cref="CmdHdDrive.ResetIntoConfigurationMode"/>) and the lamps. With more than
        /// one attached it is the one at the lowest device number.
        /// </summary>
        public CmdHdDrive? CmdHardDrive
        {
            get
            {
                for (int place = 0; place < RealRomPlaceCount; place++)
                {
                    if (_realRomDrives.At(place) is CmdHdDrive hardDrive)
                    {
                        return hardDrive;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// What an attach of a real-ROM drive (kind <c>lle1571</c>) changes on the machine: Z80
        /// first at reset, KERNAL trap off, burst wiring, a reset. All on from the start (the
        /// CP/M-over-burst set-up); change the switches before the attach for another set-up.
        /// </summary>
        public C128RealRomDriveSettings RealRomDriveAttach { get; } = new C128RealRomDriveSettings();

        /// <summary>The 80-column VDC (MOS8563) — diagnostic / test access (e.g. dumping the CP/M screen).</summary>
        public MOS8563 Vdc => _vdc;

        /// <summary>CIA1 ($DC00) — keyboard/joystick + the fast-serial (burst) SP/CNT pins (diagnostic / test access).</summary>
        public MOS6526 Cia1 => _cia1;

        /// <summary>
        /// The paddle (POT) lines of the two control ports and the switch that connects one port
        /// at a time to the SID's POTX / POTY registers (<c>$D419</c> / <c>$D41A</c>), steered by
        /// CIA #1 port A bit 6 (port 1) and bit 7 (port 2). Set a port's two values with
        /// <see cref="CommodorePaddleSwitch.SetPort"/>; with nothing set every line reads
        /// <c>$FF</c>. This is where a paddle or a 1351 mouse will put its values.
        /// </summary>
        public CommodorePaddleSwitch Paddles => _paddles;

        /// <summary>The Commodore 1351 mouse; <see cref="Commodore1351Mouse.Port"/> is 0 when the mouse setting is none.</summary>
        public Commodore1351Mouse Mouse => _mouse;

        /// <summary>
        /// The host's current fast-serial (burst) contribution to the wired-OR IEC bus — the lines
        /// CIA1's SP/CNT pins are pulling low through the FSDIR gate (DATA from SP, SRQ from CNT).
        /// Diagnostic only: lets a burst trace see whether the fast path is pulling DATA/SRQ at a
        /// given moment (e.g. corrupting a concurrently bit-banged slow ATN command). <see cref="IECLine.None"/>
        /// when the burst wiring is off or FSDIR is releasing the lines.
        /// </summary>
        public IECLine FastSerialContribution => _iecFast.OutputLines;

        /// <summary>
        /// Opt-in for the Phase-4 fast-serial (burst) wiring on CIA1: when true, CIA1's SP/CNT pins
        /// drive the bus DATA/SRQ (via the fast-serial contribution) and the bus levels are presented
        /// onto CIA1's SP/CNT/FLAG inputs each bus edge. Default OFF — burst is still being brought up
        /// and (found empirically) the seated-LLE-drive burst path perturbs the C128 boot, so it must
        /// not affect normal operation until burst is complete. The burst harness sets this true.
        /// </summary>
        public bool BurstFastSerialInputsEnabled { get; set; }

        /// <summary>
        /// Opt-in: when true the burst RECEIVE side is whole-byte (CIA-to-CIA) — CIA1's SP/CNT input
        /// pins are NOT clocked from the wired-OR bus; the received byte arrives via
        /// <see cref="MOS6526.DeliverFastSerialByte"/> on the peer (drive) CIA's SDR write. The bit-level
        /// SEND (CIA1 SP/CNT → bus DATA/SRQ) stays on so the KERNAL's slow-DATA fast-serial capability
        /// detection still works. Requires <see cref="BurstFastSerialInputsEnabled"/>. Default OFF.
        /// </summary>
        public bool BurstReceiveWholeByte { get; set; }

        /// <summary>
        /// Opt-in: boot with the Z80 as the RESET CPU (the authentic C128 power-on sequence), instead
        /// of the default which pins the 8502 active and models the state AFTER the Z80→8502 hand-off.
        /// On real hardware the Z80 runs its BIOS first (BIOS at $0000), stages the shared top-of-RAM
        /// CPU-switch stub, then writes $D505 to hand control to the 8502 (which boots BASIC). That
        /// staging is what the CP/M boot's <c>JMP $FFD0</c> relies on. Default OFF — the native boot
        /// path is the verified one; this is being brought up for CP/M. When true, <see cref="Reset"/>
        /// leaves MMU $D505 bit 0 = 0 (Z80 selected) and makes the Z80 the active core.
        /// </summary>
        public bool Z80FirstBoot { get; set; }

        /// <summary>The number of IEC disk drives the machine exposes (devices 8..11).</summary>
        public int DriveUnitCount => DriveCount;

        /// <summary>The IEC device number for a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <returns>The device number, or -1 when the unit is out of range.</returns>
        public int DeviceNumberForUnit(int unit) => _bay.DeviceNumberForUnit(unit);

        /// <summary>Get a drive by unit index (unit 0 → device 8), or <c>null</c> when out of range.</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <returns>The drive, or <c>null</c>.</returns>
        public IECDiskDrive? GetDrive(int unit) => _bay.GetDrive(unit);

        /// <summary>
        /// Whether the KERNAL <c>LOAD</c> / <c>SAVE</c> trap (the HLE disk fast-path) is
        /// active. When off, disk access falls through to the real KERNAL serial routines
        /// (the bit-level IEC bus path).
        /// </summary>
        public bool KernalTrapEnabled
        {
            get => _kernalTrapEnabled;
            set => _kernalTrapEnabled = value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Backed by <see cref="KernalTrapEnabled"/>: the fast trap is the trap-enabled state,
        /// the authentic bit-level bus is the trap-disabled state. The C128 supports both.
        /// </remarks>
        public IecTransportMode IecTransportMode
        {
            get => _kernalTrapEnabled ? IecTransportMode.FastKernalTrap : IecTransportMode.BitLevel;
            set
            {
                bool trap = value == IecTransportMode.FastKernalTrap;
                if (trap == _kernalTrapEnabled)
                {
                    return;
                }
                _kernalTrapEnabled = trap;
                MarkPersistentStateDirty();   // the choice is persisted (iec.transport), so save it
            }
        }

        /// <inheritdoc/>
        public bool SupportsFastKernalTrap => true;

        // ── IInputMachine / IMatrixKeyboardMachine / IVirtualKeyboardMachine ──

        /// <summary>Press a host key into the keyboard matrix.</summary>
        /// <param name="key">UI-neutral host key.</param>
        /// <remarks>
        /// The dedicated four-way cursor cluster, the numeric keypad and the other
        /// C128-only extended keys (ESC/TAB/ALT, HELP, LINE FEED, NO SCROLL) sit on the
        /// VIC-IIe K0/K1/K2 scan columns, NOT the C64-compatible standard matrix. Such
        /// keys are routed to the keyboard's extended-column model; everything else goes
        /// to the standard matrix. The host arrow keys therefore drive the C128's REAL
        /// four-way cursor keys (the C128, unlike the C64, has them), rather than the
        /// SHIFT + cursor synthesis the C64-compatible block would need.
        /// </remarks>
        void IInputMachine.KeyDown(HostKey key)
        {
            // Extended keys (keypad / cursor cluster / ESC / TAB / ALT / HELP / LF /
            // NO SCROLL) — route to the K-line model, not the standard matrix.
            if (_keyboard.IsExtendedKey(key))
            {
                _keyboard.ExtendedKeyDown(key);
                return;
            }

            HostKey? under = FunctionKeyUnderShift(key);
            if (under != null)
            {
                _keyboard.KeyDown(HostKey.LeftShift);
                _keyboard.KeyDown(under.Value);
                return;
            }

            switch (key)
            {
                case HostKey.PageUp:
                    // RESTORE - not a matrix key; it is wired straight to the CPU NMI
                    // line (RUN/STOP + RESTORE warm-starts BASIC), exactly as on the C64.
                    _restoreKey.Press();
                    break;
                case HostKey.RightAlt:
                    // Right Alt is AltGr. On Windows AltGr also injects a LeftCtrl,
                    // which would make Ctrl+key (a colour change) instead of the AltGr
                    // character — drop that spurious Ctrl from the matrix immediately.
                    _keyboard.ForceKeyUp(HostKey.LeftCtrl);
                    break;
                case HostKey.CapsLock:
                    // The key stays down until it is pressed again. A PC repeats a key that is held;
                    // only the first of these is a press.
                    if (!_capsLockHeld) CapsLockKeyDown = !CapsLockKeyDown;
                    _capsLockHeld = true;
                    break;
                default:
                    _keyboard.KeyDown(key);
                    break;
            }
        }

        /// <summary>Release a host key from the keyboard matrix.</summary>
        /// <param name="key">UI-neutral host key.</param>
        void IInputMachine.KeyUp(HostKey key)
        {
            if (_keyboard.IsExtendedKey(key))
            {
                _keyboard.ExtendedKeyUp(key);
                return;
            }
            HostKey? under = FunctionKeyUnderShift(key);
            if (under != null)
            {
                _keyboard.KeyUp(under.Value);
                _keyboard.KeyUp(HostKey.LeftShift);
                return;
            }
            if (key == HostKey.PageUp)
            {
                _restoreKey.Release();
                return;
            }
            if (key == HostKey.CapsLock)
            {
                _capsLockHeld = false;
                return;
            }

            _keyboard.KeyUp(key);
        }

        // The C128 key that gives this PC key together with SHIFT, or null. A C128 has four function keys, and
        // SHIFT gives the other four, as on the C64 (its keys are marked F1/F2, F3/F4, F5/F6 and F7/F8). The
        // cursor keys need no such help: the C128 has four of its own.
        private static HostKey? FunctionKeyUnderShift(HostKey key) => key switch
        {
            HostKey.F2 => HostKey.F1,
            HostKey.F4 => HostKey.F3,
            HostKey.F6 => HostKey.F5,
            HostKey.F8 => HostKey.F7,
            _ => null
        };

        /// <summary>Queue one layout-correct character into the matrix (paste / live text-input path).</summary>
        /// <param name="c">Character as typed on the host.</param>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <summary>The C128 standard keyboard projected as a virtual on-screen layout.</summary>
        /// <returns>A layout reproducing the C128 standard matrix.</returns>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => _keyboard.BuildKeyboardLayout("Commodore 128");

        /// <summary>Map a host key to its on-screen matrix cell (for press highlighting).</summary>
        /// <param name="key">Host key to resolve.</param>
        /// <param name="matrixColumn">On success, the matrix column.</param>
        /// <param name="matrixRow">On success, the matrix row.</param>
        /// <returns><see langword="true"/> when the key has a matrix cell.</returns>
        bool IVirtualKeyboardMachine.TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            MatrixKey? cell = _keyboard.GetKey(key);
            if (cell != null)
            {
                matrixColumn = cell.Column;
                matrixRow = cell.Row;
                return true;
            }
            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        /// <summary>The SID sound mixer the host pulls audio samples from.</summary>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        // ── MachineBase overrides ──

        /// <summary>
        /// Sets how fast the throttles of both CPUs let the machine run.
        /// </summary>
        /// <param name="factor">
        /// Multiple of the rated clock: 1.0 for 100 %.
        /// </param>
        /// <param name="fullSpeed">
        /// <see langword="true"/> to switch both throttles off.
        /// </param>
        /// <remarks>
        /// The Z80 has its own throttle, used while CP/M runs, so the setting must reach it as
        /// well as the 8502.
        /// </remarks>
        public override void ApplyRunSpeed(double factor, bool fullSpeed)
        {
            base.ApplyRunSpeed(factor, fullSpeed);
            ApplyRunSpeedTo(_z80);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // A hard reset returns to the native C128 personality: drop any GO64 state
            // and switch the C64-mode ROM overlays back off so the 8722 MMU once again
            // owns the banking. (A real C128 powers on / hard-resets into 128 mode; GO64
            // is reached afterwards by the KERNAL writing $D505.)
            _mode = C128Mode.Native;
            _ioBlock.MmuPresent = true;
            _bus.SetOverlayEnabled(C64BasicOverlay, false);
            _bus.SetOverlayEnabled(C64KernalOverlay, false);

            // ── Dual-CPU framework: native boot forces the 8502 active ──
            // A real C128 resets with the Z80 as the reset CPU, which immediately writes
            // $D505 to hand control to the 8502. Our native D1 boot models the END of
            // that hand-off directly: the 8502 is the active CPU and the Z80 BIOS overlay
            // is OFF (so the 8502 sees normal zero-page RAM at $0000-$0FFF). CP/M reaches
            // the Z80 later by the KERNAL clearing $D505 bit 0 (CheckCpuSelect).
            //
            // Suppress CheckCpuSelect while the MMU resets: the MMU clears its mode-config
            // register to 0, which (bit 0 = 0) would otherwise select the Z80. We pin the
            // 8502 active ourselves below, after every chip is reset.
            _suppressCpuSelect = true;

            // Z80-first boot (opt-in, authentic): the Z80 is the reset CPU. It runs its BIOS (visible at
            // $0000 via the overlay), stages the top-RAM CPU-switch stub, then writes $D505 bit 0 = 1 to
            // hand off to the 8502. Default (8502-first): pin the 8502 and model the post-hand-off state.
            bool z80First = Z80FirstBoot;
            _z80Active = z80First;
            _activeCpu = z80First ? (CpuBase)_z80 : _cpu;
            // The BIOS overlay is evaluated AFTER the MMU reset below (UpdateZ80BiosOverlay), once the
            // configuration register is back at config 0, so it reflects the active CPU + the bank bits.

            _cpuPort.Reset();
            _mmu.Reset();   // clears the configuration register → banking re-evaluates live via IBankController

            // Model the END of the real Z80→8502 power-on hand-off: set MMU $D505 bit 0
            // (CPU-select / /Z80EN) to 1 = 8502. On real hardware the Z80 is the reset CPU
            // and writes $D505 to set this bit before the 8502 KERNAL runs; our native boot
            // jumps straight to the 8502, so we apply that post-hand-off MCR state here.
            // (The MMU reset cleared MCR to 0; only bit 0 is forced — the other MCR bits,
            // GAME/EXROM/40-80, were already cleared by the reset.) This keeps the live
            // MCR consistent with "8502 active" so the edge detector and any $D505 read-back
            // agree, and so the real CP/M hand-off (a deliberate 1→0 write of bit 0) is a
            // genuine edge. Still suppressed, so this does not fire a phantom CPU switch.
            // Z80-first boot leaves MCR bit 0 = 0 (Z80 selected) — the Z80 BIOS writes it to 1.
            if (!z80First)
            {
                _mmu.Write(0xD505, McrCpuSelectBit);
            }
            // Evaluate the $0000-$0FFF Z80 BIOS overlay from the active CPU + the (now-reset) MMU bank
            // config, and invalidate the dispatch cache so the new low-memory view takes effect.
            UpdateZ80BiosOverlay();
            // Evaluate the $1000-$13FF Z80 colour-RAM alias from the reset state too (disabled while
            // the 8502 is active), so its state starts consistent.
            UpdateZ80ColorRamOverlay();
            // Evaluate the $D000-$DFFF character-ROM window from the reset MMU config too, so the KERNAL's
            // VDC font copy sees the char ROM (not the KERNAL ROM body) in that hole from the first cycle.
            UpdateCharRomOverlay();

            _vic.Reset();
            _vdc.Reset();
            _sid.Reset();
            _cia1.Reset();
            _cia2.Reset();
            _keyboard.Reset();
            // The CIA reset cleared the external masks; a held stick is still held.
            ApplyJoystickMasks();

            // Release all IEC bus lines + reset the drive FSMs, then re-seed CIA2 PA6/7
            // from the (now idle) bus — the CIA2 reset cleared the external input mask
            // back to $FF, so the bus-input reflection must be re-applied.
            _iecBus.Reset();
            UpdateIecInputMask();

            // The expansion port carries the RESET line: the device on it resets too.
            _ioBlock.Expansion.ResetDevice();

            // Power-on / reset drops back to 1 MHz. SetFastMode is a no-op when already
            // slow; force the flag + carry + clock back to the 1 MHz baseline so a warm
            // reset out of fast mode never strands the CPU at 2 MHz. (The I/O block's
            // own Reset also clears its latched $D030 and would raise the event, but the
            // machine may reset without re-resetting the block, so do it here too.)
            _fast = false;
            _secondHalf = false;
            UseTwoAccesses(false);
            _fastTickCarry = 0;
            _cpu.ClockSpeed = PalClock;

            // Reset the CPU first (clears latches), THEN raise RESET so it survives to
            // the first ExecuteOne, which services it and fetches the reset vector.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);

            // Also reset the (currently inactive) Z80 to a clean power-on state so that,
            // when CP/M later selects it, it starts from a known PC = $0000 even before
            // SwitchActiveCpu re-resets it. Re-allow CPU-select now that the MMU is reset
            // and the 8502 is pinned active for the native boot.
            _z80.Reset();

            // Seed the CPU-select edge baseline from the now-pinned MCR (bit 0 = 1 = 8502)
            // so the persistent banking writes of native boot are no-ops and only a real
            // bit-0 TOGGLE switches the CPU. Then re-allow CPU-select.
            _lastCpuSelectBit = (byte)(_mmu.ModeConfigurationRegister() & McrCpuSelectBit);
            _suppressCpuSelect = false;

            RunState = MachineRunState.Stopped;
        }

        // ── IPointerInputMachine / IPluggablePointerMachine ──

        /// <summary>
        /// Gets a value indicating whether the 1351 mouse is in a control port (the mouse setting
        /// is not none). A host does not take the user's pointer for a machine with no mouse.
        /// </summary>
        public bool PointerPluggedIn => _mouse.Port != 0;

        /// <summary>
        /// Host mouse movement and buttons into the 1351 mouse. One host pixel is one mouse count;
        /// the mouse turns the Y sign round itself. With the mouse setting at none the mouse is
        /// in no port and the machine sees nothing.
        /// </summary>
        /// <param name="deltaX">Host pixels to the right.</param>
        /// <param name="deltaY">Host pixels down.</param>
        /// <param name="button1">The left button (the FIRE line of the port).</param>
        /// <param name="button2">The right button (the UP line of the port).</param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            _mouse.Move(deltaX, deltaY, button1, button2);
        }

        // ── IConfigurableMachine ──

        /// <summary>
        /// Apply command-line switches. Supports <c>--column=40|80</c> to set the C128's 40/80 DISPLAY
        /// key at boot: <c>80</c> selects the VDC 80-column console (so e.g. CP/M drives the VDC 80-col
        /// screen), <c>40</c> (the power-on default) selects the VIC-IIe 40-column console. The key is a
        /// physical toggle read via MMU <c>$D505</c> bit 7 and persists across a reset, so set it before
        /// the machine runs (the CP/M / KERNAL boot reads it once to choose the console).
        /// </summary>
        /// <param name="args">
        /// The switches the runner forwarded (e.g. <c>machine.create c128 --args "--column=80"</c>).
        /// </param>
        /// <remarks>
        /// <para><c>--character-rom=NAME</c> picks the character ROM: <c>default</c> for the one the
        /// machine was built with, or a version found in the ROMs folder (see
        /// <see cref="RomVariantCatalogue"/> and the <c>character-rom</c> option). When the bytes
        /// change the machine restarts, because the KERNAL copies the font into the VDC at start.
        /// A version whose file is not there is refused with a message that names the file; the
        /// other switches are still applied first.</para>
        /// <para><c>--vdc-ram=16|64</c> fits that many KB of video RAM to the 80-column chip. When
        /// the size changes the machine restarts: it stands for changing the RAM chips with the
        /// power off, the new RAM is empty, and the KERNAL writes its 80-column font into that RAM
        /// at start. <c>--vdc-version=0|1|2</c> chooses the version of the chip, which it
        /// shows in status bits 0-2 (1 when not given); it takes effect at once.</para>
        /// <para><c>--mouse=none|port1|port2</c> plugs the 1351 mouse into that control port, or
        /// pulls it out; it takes effect at once.</para>
        /// <para><c>--expansion=NAME</c> plugs a device into the expansion port: <c>none</c>, a RAM
        /// Expansion Unit (<c>reu1700</c>, <c>reu1764</c>, <c>reu1750</c>) or a geoRAM
        /// (<c>georam512</c>, <c>georam1024</c>, <c>georam2048</c>). The device is new each time,
        /// so its memory is empty unless a file keeps it.</para>
        /// <para><c>--expansion-file=PATH</c> names the file that keeps the memory of the REU or
        /// geoRAM (<see cref="CommodoreExpansionMemoryFile"/> has the rule); an empty value stops
        /// the keeping. The two switches may come in either order: the device that leaves is
        /// written to the file named before, and the device that is in the port after the call
        /// is read from the file named after it. A relative path is taken from the program's
        /// current folder.</para>
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <c>--column</c>, <c>--vdc-ram</c>, <c>--vdc-version</c> or <c>--expansion</c> is given an unknown value, when the file of <c>--expansion-file</c> is not as long as the device's memory, when <c>--mouse</c> is not none, port1 or port2, or when the character ROM chosen with <c>--character-rom</c> is not in the ROMs folder.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null)
            {
                return;
            }
            string? characterRom = null;
            string? expansionChoice = null;
            string? expansionFile = null;
            bool restart = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (Commodore1351MouseOption.TryReadArg(a, out int mousePort))
                {
                    _mouse.Port = mousePort;      // raises LinesChanged, which drives the ports again
                    continue;
                }
                if (a.StartsWith(ExpansionArg, StringComparison.OrdinalIgnoreCase))
                {
                    // Applied after the loop together with the file switch, so the two may
                    // come in either order.
                    expansionChoice = a.Substring(ExpansionArg.Length).Trim();
                    continue;
                }
                if (a.StartsWith(ExpansionFileArg, StringComparison.OrdinalIgnoreCase))
                {
                    expansionFile = a.Substring(ExpansionFileArg.Length).Trim();
                    continue;
                }
                if (a.StartsWith(VdcRamArg, StringComparison.OrdinalIgnoreCase))
                {
                    string kilobytes = a.Substring(VdcRamArg.Length).Trim();
                    int bytes;
                    if (string.Equals(kilobytes, "16", StringComparison.Ordinal))
                    {
                        bytes = 16384;
                    }
                    else if (string.Equals(kilobytes, "64", StringComparison.Ordinal))
                    {
                        bytes = 65536;
                    }
                    else
                    {
                        throw new ArgumentException("Unknown --" + VdcRamOption + " value '" + kilobytes + "' - use 16 or 64.");
                    }
                    if (bytes != _vdc.VideoRamSize)
                    {
                        // New RAM chips are empty; the restart after the loop lets the KERNAL
                        // write its font into them.
                        _vdc.SetVideoRamSize(bytes);
                        restart = true;
                    }
                    continue;
                }
                if (a.StartsWith(VdcVersionArg, StringComparison.OrdinalIgnoreCase))
                {
                    string version = a.Substring(VdcVersionArg.Length).Trim();
                    if (version.Length != 1 || version[0] < '0' || version[0] > '2')
                    {
                        throw new ArgumentException("Unknown --" + VdcVersionOption + " value '" + version + "' - use 0, 1 or 2.");
                    }
                    _vdc.Version = (byte)(version[0] - '0');
                    continue;
                }
                if (a.StartsWith(CharacterRomArg, StringComparison.OrdinalIgnoreCase))
                {
                    // Applied after the loop, so a missing file never stops the other switches.
                    characterRom = a.Substring(CharacterRomArg.Length).Trim();
                    continue;
                }
                if (a.StartsWith("--column=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = a.Substring("--column=".Length).Trim();
                    // released == true → 40-column (MCR bit 7 set); released == false → 80-column (bit 7 clear).
                    if (string.Equals(value, "80", StringComparison.Ordinal))
                    {
                        _mmu.SetColumn4080Key(released: false);
                    }
                    else if (string.Equals(value, "40", StringComparison.Ordinal))
                    {
                        _mmu.SetColumn4080Key(released: true);
                    }
                    else
                    {
                        throw new ArgumentException("Unknown --column value '" + value + "' — use 40 or 80.");
                    }
                }
            }
            if (expansionChoice != null || expansionFile != null)
            {
                ICommodoreExpansionDevice? present = ExpansionDevice;
                ICommodoreExpansionDevice? next = present;
                if (expansionChoice != null)
                {
                    // Create throws ArgumentException for a name it does not know, before
                    // anything is changed; "none" gives null, which empties the port.
                    next = CommodoreExpansionDevices.Create(expansionChoice);
                }

                // The device that leaves is written to the file named before; the device that
                // follows is read from the file named now. A file of the wrong length throws
                // here, before the port is touched.
                _expansionFile.Change(expansionFile ?? _expansionFile.Path, present, next);
                if (expansionChoice != null)
                {
                    PlugExpansionDevice(next);
                }
            }
            if (restart)
            {
                Reset();
            }
            if (characterRom != null)
            {
                SelectCharacterRom(characterRom);
            }
        }

        /// <summary>
        /// Puts a version of the character ROM into the machine: the one it was built with
        /// (<c>default</c>), or a version found in the ROMs folder.
        /// </summary>
        /// <remarks>
        /// Writes the 8 KB the VIC and the I/O block read and the 4 KB the CPU sees in the
        /// $D000-$DFFF character-ROM window, then restarts the machine when the bytes changed:
        /// the KERNAL builds the VDC's 80-column font from that window at start, so a ROM swapped
        /// under a running machine would leave the old font in the VDC. Nothing is changed when
        /// the version cannot be found.
        /// </remarks>
        /// <param name="id">
        /// The version's short name, as listed by <see cref="RomVariantCatalogue.FindPresent"/>.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when no file in the ROMs folder holds the version <paramref name="id"/>; the
        /// message names the file and the folders.
        /// </exception>
        public void SelectCharacterRom(string id)
        {
            byte[] chosen;
            string what;
            if (string.Equals(id, RomVariantCatalogue.DefaultChoice, StringComparison.OrdinalIgnoreCase))
            {
                chosen = _charGenAsBuilt;
                what = "the one the machine was built with";
            }
            else
            {
                RomVariantChoice found = RomVariantCatalogue.Find(typeof(C128Machine), "chargen", id);
                chosen = found.Data;
                what = found.Label + " from " + found.Path;
            }
            if (chosen.Length != _charGen.Length)
            {
                throw new ArgumentException("The character ROM '" + id + "' is " + chosen.Length
                    + " bytes; the C128 character ROM is " + _charGen.Length + " bytes.");
            }
            if (chosen.AsSpan().SequenceEqual(_charGen))
            {
                return;
            }

            Array.Copy(chosen, _charGen, _charGen.Length);
            Array.Copy(chosen, 0, _charRomWindow, 0, _charRomWindow.Length);
            Logger.Log("[C128] character ROM: " + what, Logger.LogLevel.Machine);
            Reset();
        }

        // ── Expansion port ──

        /// <summary>The device on the expansion port, or <see langword="null"/>.</summary>
        public ICommodoreExpansionDevice? ExpansionDevice => _ioBlock.Expansion.Device;

        /// <summary>
        /// Plugs a device into the expansion port, or pulls the present one out
        /// (<see langword="null"/>). The device answers the I/O area <c>$DE00-$DFFF</c>, can read
        /// and write the machine's RAM, can pull IRQ and is told of every write to <c>$FF00</c>
        /// (see <see cref="ICommodoreExpansionDevice"/> and <see cref="ICommodoreExpansionPort"/>).
        /// </summary>
        /// <remarks>
        /// <para>While a device is in the port the bus carries a listener for writes to <c>$FF00</c>
        /// (<see cref="MemoryWriteWatch"/>), which costs one extra call per memory access; with
        /// the port empty it is not there. The write to <c>$FF00</c> still reaches the MMU.</para>
        /// <para>With a memory file named (<see cref="ExpansionFile"/>) the device that leaves
        /// is written to the file first, and the new device's memory is read from it before it
        /// goes in. A file that is not as long as the new device's memory throws, and the port
        /// is left as it was.</para>
        /// </remarks>
        /// <param name="device">The device, or <see langword="null"/> for an empty port.</param>
        /// <exception cref="ArgumentException">Thrown when the memory file is not as long as the new device's memory.</exception>
        public void AttachExpansionDevice(ICommodoreExpansionDevice? device)
        {
            _expansionFile.Save(ExpansionDevice);
            _expansionFile.Load(device);
            PlugExpansionDevice(device);
        }

        /// <summary>
        /// The file that keeps the memory of the REU or geoRAM between runs (option
        /// <c>expansion-file</c>), or an empty string when the memory is not kept.
        /// </summary>
        public string ExpansionFile => _expansionFile.Path;

        // Puts the device in the port (or empties it) and sets the $FF00 listener; the memory
        // file is the caller's business.
        private void PlugExpansionDevice(ICommodoreExpansionDevice? device)
        {
            _ioBlock.Expansion.Attach(device, this);
            _bus.SetMemoryIntercept(device != null
                ? new MemoryWriteWatch(CommodoreExpansionIo.FF00Address, OnFF00Written)
                : null);
        }

        // The processor wrote $FF00 (heard by the bus listener BEFORE the write reaches the MMU).
        // In native mode $FF00 is the MMU's configuration register, and a device that starts work
        // on this write must find the NEW configuration in force: the option exists "to bank out
        // the computer I/O space, replacing it with the RAM underneath, before the DMA takes
        // place" (1750 clone user's guide, programmer's reference). So the value goes into the
        // MMU first; the bus then writes the same value again, which changes nothing. In C64 mode
        // $FF00 is not the MMU, so nothing is done ahead of the device there.
        private void OnFF00Written(byte value)
        {
            if (_dmaBusWrite)
            {
                // The device's own DMA write passing through the bus, not a processor write.
                return;
            }
            if (_mode != C128Mode.C64)
            {
                _mmu.Write(CommodoreExpansionIo.FF00Address, value);
            }
            _ioBlock.Expansion.NotifyFF00Written(value);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// RAM of the 64 KB block MMU register <c>$D506</c> bits 6-7 select
        /// (<see cref="MOS8722.MapVideoRamAddress"/>), the block the VIC uses too; never a ROM or
        /// an I/O chip, and without the page 0 / page 1 relocation and the common RAM areas.
        /// </remarks>
        byte ICommodoreExpansionPort.ReadDmaRam(ushort address)
        {
            return _pagedMemory.ReadVideoByte(_mmu.MapVideoRamAddress(address));
        }

        /// <inheritdoc/>
        void ICommodoreExpansionPort.WriteDmaRam(ushort address, byte value)
        {
            _pagedMemory.WriteDmaByte(_mmu.MapVideoRamAddress(address), value);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Where the processor has an I/O chip, a ROM or the MMU's <c>$FF00-$FF04</c> registers
        /// banked in, the read goes the processor's way; everywhere else it is the RAM of
        /// <see cref="ICommodoreExpansionPort.ReadDmaRam"/> (the block of <c>$D506</c> bits 6-7,
        /// which need not be the block the processor is in). See <see cref="BankedInAt"/> for
        /// what is and is not modelled.
        /// </remarks>
        byte ICommodoreExpansionPort.ReadDmaBanked(ushort address)
        {
            if (BankedInAt(address, write: false))
            {
                return _bus.ReadMemory(address);
            }
            return _pagedMemory.ReadVideoByte(_mmu.MapVideoRamAddress(address));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Where the processor has an I/O chip or the MMU's <c>$FF00-$FF04</c> registers banked
        /// in, the write reaches that register; everywhere else, also where a ROM is banked in,
        /// it goes to the RAM of <see cref="ICommodoreExpansionPort.WriteDmaRam"/>.
        /// </remarks>
        void ICommodoreExpansionPort.WriteDmaBanked(ushort address, byte value)
        {
            if (BankedInAt(address, write: true))
            {
                _dmaBusWrite = true;
                try
                {
                    _bus.WriteMemory(address, value);
                }
                finally
                {
                    _dmaBusWrite = false;
                }
                return;
            }
            _pagedMemory.WriteDmaByte(_mmu.MapVideoRamAddress(address), value);
        }

        // Tells whether something other than RAM answers the processor at an address right now:
        // an I/O chip, the MMU's $FF00-$FF04 registers, or (for a read) a ROM. A write where a
        // ROM is banked in is not "banked in": it lands in the RAM under the ROM.
        //
        // Native mode: the MMU configuration register decides (bit 0 = 0: I/O chips at
        // $D000-$DFFF; bit 1, bits 2-3, bits 4-5 = 0: system ROM at $4000, $8000, $C000; the
        // character ROM shows at $D000 with I/O out and the system ROM in). C64 mode: the C64
        // PLA result that ApplyC64Banking put into the I/O block and the two C64 ROM overlays.
        // NOT modelled: the Z80's BIOS ROM at $0000-$0FFF while the Z80 runs (a transfer there
        // reaches RAM), and function ROMs (the machine has none).
        private bool BankedInAt(ushort address, bool write)
        {
            if (address >= 0xD000 && address <= 0xDFFF)
            {
                if (_mode == C128Mode.C64)
                {
                    return _ioBlock.Mode == C128IoMode.Io || (!write && _ioBlock.Mode == C128IoMode.CharGen);
                }
                if (_mmu.IsIoVisible(MOS8722.RegionIo))
                {
                    return true;
                }
                return !write && _charRomOverlayEnabled;
            }
            if (_mode == C128Mode.C64)
            {
                if (write)
                {
                    return false;
                }
                if (address >= 0xE000)
                {
                    return _bus.IsOverlayEnabled(C64KernalOverlay);
                }
                return address >= 0xA000 && address <= 0xBFFF && _bus.IsOverlayEnabled(C64BasicOverlay);
            }
            if (address >= CommodoreExpansionIo.FF00Address && address <= 0xFF04)
            {
                return true;
            }
            if (write)
            {
                return false;
            }
            if (address >= 0xC000)
            {
                return _mmu.GetActiveBankForRegion(MOS8722.RegionKernal) == 0;
            }
            if (address >= 0x8000)
            {
                return _mmu.GetActiveBankForRegion(MOS8722.RegionBasicHi) == 0;
            }
            return address >= 0x4000 && _mmu.GetActiveBankForRegion(MOS8722.RegionBasicLo) == 0;
        }

        /// <inheritdoc/>
        void ICommodoreExpansionPort.SetIrq(bool asserted) => SetIrqSource(IrqSources.Expansion, asserted);

        // One limiter for each CPU: only the active one runs, and each has its own clock. The Z80's counts
        // its T-states, the 8502's the clock of the chips (PaceCpu).
        private readonly SpeedLimiter _speedLimiter;
        private readonly SpeedLimiter _z80SpeedLimiter;

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (IsHeldByDebugger(_cpu) || IsHeldByDebugger(_z80)) return 0;   // also when the held one waits for the bus
            EnterRunning();
            long executed = 0;
            while (executed < maxInstructions && !StopRequested)
            {
                // ── Dual-CPU dispatch ──
                // Tick ONLY the active CPU; the inactive one is frozen (its PC / cycle
                // counters never advance). _z80Active is set by CheckCpuSelect from the
                // MMU $D505 bit-0 line, so a mid-run write to $D505 swaps the executing
                // CPU on this very next step.
                if (_z80Active)
                {
                    _secondHalf = false;
                    UseTwoAccesses(false);   // those of the 8502
                    int z80Cycles = _z80.ExecuteOne();
                    if (DeviceScheduler != null)
                    {
                        // The Z80's rate relative to the φ2 chips (CIA1 / CIA2 / SID / VIC / VDC) depends on
                        // the system clock, like the 8502's — it is NOT always 2:1:
                        //  - FAST (2 MHz, the CP/M default with the VDC 80-col console): the Z80 runs at
                        //    twice the φ2 rate, so advance ONE scheduler tick per TWO Z80 T-states, carrying
                        //    the odd T-state in _fastTickCarry. WITHOUT this the CIA timers ran 2x too fast
                        //    in CP/M: CIA1 Timer B underflowed twice as often, flooding the Z80 with a
                        //    perpetual Timer-B interrupt (ICR stuck at $82) and skewing all CP/M timing.
                        //  - SLOW (1 MHz): the VIC-IIe cannot fetch a 40-column image at 2 MHz, so enabling
                        //    the 40-col display (e.g. SCREEN40 ON clears VIC $D030 bit 0 = CLKRATE) drops the
                        //    WHOLE machine — Z80 included — to 1 MHz. Now the Z80 and the φ2 chips run at the
                        //    SAME rate, so advance ONE tick per T-state. Keeping the ÷2 here halved the
                        //    CIA/SID/VDC + IEC/1571-burst cadence relative to the Z80 burst loop, desyncing
                        //    the timing-critical fast-serial disk transfer → garbage sector → BDOS reported
                        //    the drive bad ("Invalid Drive", BDOS fn 17) on every access after SCREEN40 ON.
                        // NOTE: the C128 Z80 runs at 2 MHz whenever CP/M uses the VDC 80-col console
                        // (independent of the 8502 fast bit _fast, which is FALSE here because the 8502 is
                        // idle), so the ÷2 is UNCONDITIONAL — do NOT key it off _fast (that broke the
                        // keyboard, proving the Z80 is 2 MHz even with _fast=false). The 40-col slowdown is
                        // a separate signal (VIC display-enable / $D030) handled elsewhere.
                        int total = _fastTickCarry + z80Cycles;
                        int ticks = total >> 1;          // 2 MHz Z80 : 1 MHz φ2 → floor(total / 2)
                        _fastTickCarry = total & 1;      // remember the odd half-cycle
                        for (int c = 0; c < ticks; c++)
                        {
                            DeviceScheduler.ProcessTick();   // clocks the IEC bus too — it is a registered device
                        }
                    }

                    _z80SpeedLimiter.Add(z80Cycles);
                    _pacedUntil = DeviceScheduler?.CurrentTick ?? 0;   // or the 8502 would wait for this time once more
                    if (_z80.StopMode != StopMode.NONE) return StoppedBy(_z80, executed);
                    executed++;
                    continue;
                }

                // Every bus access of the 8502 clocks the chips itself (ClockChips).
                _cpu.ExecuteOne();
                PaceCpu();
                if (_cpu.StopMode != StopMode.NONE) return StoppedBy(_cpu, executed);
                executed++;
            }
            EnterStopped();
            return executed;
        }

        // The debugger has stopped the CPU that runs: nothing runs after the instruction that did it.
        private long StoppedBy(CpuBase cpu, long executed)
        {
            EnterStoppedByCpu(cpu.StopMode, cpu.LastStopReason);
            return executed;
        }

        /// <summary>
        /// The clock before each bus access of the 8502. At 1 MHz the chips get one clock and the VIC
        /// can hold the processor. At 2 MHz there are two accesses in one clock of the chips, and nothing
        /// holds the processor but the two waits of <see cref="WaitsForSecondHalf"/>.
        /// </summary>
        /// <remarks>Sets the RDY pin of the 8502, wired to the VIC's BA output; low holds a read.</remarks>
        private void ClockChips()
        {
            _cpu.SetReady(ClockChipsForOneAccess());
        }

        // The clock the 8502 reports its bus accesses to. The 8502 can have two accesses in one clock of the
        // chips, so the scheduler does not get a clock for each: ClockChips has the rule.
        // ASSUMPTION kept from before: the rule stays in this class; only the way in is the shared one.
        private sealed class ProcessorClock : ICpuAccessClock
        {
            private readonly C128Machine _machine;

            public ProcessorClock(C128Machine machine) => _machine = machine;

            public int BeforeAccess(int clocks, uint address, bool isWrite)
            {
                _machine.ClockChips();
                return 0;
            }

            public void AfterInstruction(int clocks)
            {
            }
        }

        private bool ClockChipsForOneAccess()
        {
            if (_twoAccesses)
            {
                if (!_secondHalf && !WaitsForSecondHalf())
                {
                    _secondHalf = true;
                    return true;
                }

                // The chips see both halves here, before the access of the second one: the byte of the first
                // half is Cpu.LastBusByte, that of the second Cpu.PeekDataBus().
                _secondHalf = false;
                DeviceScheduler!.ProcessTick();
                UseTwoAccesses(_fast);
                return true;
            }

            DeviceScheduler!.ProcessTick();
            UseTwoAccesses(_fast);
            return !_vic.BaActive;
        }

        // The number of bus accesses of the 8502 in the next clock of the chips. A store in $D030 comes after
        // the chips had their clock, so the one after the store still has the old speed. Read off the photos of
        // a real C128D that come with the 2mhztest program of the public C128 test collection: they show
        // which bytes of the instructions around both stores were on the bus in which half of a cycle.
        private void UseTwoAccesses(bool two)
        {
            _twoAccesses = two;
            _vic.CpuHasWholeBus = two;
        }

        // Whether an access that could be done in the first half of the cycle is done in the second.
        // - The chips in $D000-$DFFF are clocked at 1 MHz and are reached in the second half only.
        // - The VIC needs the first half to refresh the memory, five times in each raster line.
        // Both are read off the timing-change0 program of the public C128 test collection, written on a
        // real one: it stays level with the beam with 121 clocks a line (2 x 63 less 5), and counts 8
        // clocks for an INC of $D020 against 6 for one of RAM.
        private bool WaitsForSecondHalf()
        {
            uint address = _cpu.BusAddress;
            return (address >= 0xD000 && address <= 0xDFFF && BankedInAt((ushort)address, write: true)) || _vic.RefreshIsNext;
        }

        // Counts the time since the last call for the speed limiter: by the clock of the chips, because the
        // time a chip holds the 8502 is not in the processor's own cycles.
        private void PaceCpu()
        {
            long clock = DeviceScheduler!.CurrentTick;
            long run = clock - _pacedUntil;
            _pacedUntil = clock;
            if (run > 0)
            {
                _speedLimiter.Add((int)(_fast ? run * 2 : run));   // in cycles of Cpu.ClockSpeed
            }
        }

        /// <summary>
        /// Switch the machine into the C64 (GO64) personality and cold-reset the 8502
        /// so it runs the C64-mode KERNAL from its reset vector — booting to the
        /// "COMMODORE 64 BASIC V2" banner exactly like a real Commodore 64.
        /// </summary>
        /// <remarks>
        /// This is the explicit entry the host (or a test) calls to force GO64; the
        /// same transition is reached automatically when the C128 KERNAL writes the MMU
        /// mode-configuration register ($D505) with its C64-mode bit set (see
        /// <see cref="CheckForGo64"/>). In C64 mode the 8722 MMU is bypassed: the C64
        /// PLA + the 8502 $00/$01 port drive the banking over the C64-mode BASIC /
        /// KERNAL ROM overlays, the VIC-IIe is in its C64 configuration, and the
        /// $D000-$DFFF I/O block decodes exactly as on a C64.
        /// </remarks>
        /// <returns>
        /// <see langword="true"/> when C64 mode was entered; <see langword="false"/>
        /// when no genuine C64-mode ROM is available (the machine stays in native mode).
        /// </returns>
        public bool EnterC64Mode()
        {
            if (!_c64ModeAvailable)
            {
                return false;
            }

            SwitchToC64Mode();
            ResetInC64Mode();
            return true;
        }

        // ── Internal helpers ──

        /// <summary>
        /// Apply (or clear) 2 MHz FAST mode in response to a VIC-IIe <c>$D030</c> bit-0
        /// change. Sets the CPU throttle clock to ~2× (so the host paces twice as many
        /// instructions per wall-second); <see cref="ClockChips"/> gives the 8502 its second
        /// access from the next clock on, and the chips keep their 1 MHz φ2 cadence.
        /// </summary>
        /// <param name="fast"><see langword="true"/> for ~2 MHz, <see langword="false"/> for ~1 MHz.</param>
        private void SetFastMode(bool fast)
        {
            if (fast == _fast)
            {
                return;
            }

            // Reset the half-cycle carry on any transition so a stale odd cycle from a
            // previous fast burst cannot leak across the mode change.
            _fastTickCarry = 0;
            PaceCpu();   // what ran at the old speed
            // Re-pace the throttle: 2 MHz target while fast, 1 MHz (PAL φ2) otherwise.
            _fast = fast;
            _cpu.ClockSpeed = fast ? FastClock : PalClock;
        }

        /// <summary>
        /// The chips that can pull the shared IRQ line down.
        /// </summary>
        [System.Flags]
        private enum IrqSources
        {
            /// <summary>Nothing asserting.</summary>
            None = 0,

            /// <summary>CIA 1 — the 60 Hz timer that drives the cursor blink and keyboard scan.</summary>
            Cia1 = 1 << 0,

            /// <summary>VIC-IIe — raster and sprite collision interrupts.</summary>
            Vic = 1 << 1,

            /// <summary>The device on the expansion port (the port's IRQ pin).</summary>
            Expansion = 1 << 2,
        }

        /// <summary>Which sources are currently asserting IRQ.</summary>
        private IrqSources _irqSources;

        /// <summary>
        /// Assert or release ONE source's IRQ line, and drive the CPU from the OR of them all.
        /// </summary>
        /// <param name="source">
        /// The chip whose line changed.
        /// </param>
        /// <param name="asserted">
        /// <see langword="true"/> while that chip is pulling IRQ down.
        /// </param>
        /// <remarks>
        /// IRQ is a WIRED-OR: several chips pull the same line down, and it is released only
        /// when the LAST of them lets go. Both CIA 1 and the VIC used to call
        /// <see cref="SetCpuIrq"/> straight, which cleared the CPU's IRQ unconditionally — so a
        /// VIC "not asserted" wiped a CIA 1 interrupt that was still pending, and the 8502 never
        /// took it.
        ///
        /// That is the "GO64 gives a dead C64" fault (2026-09-04): the machine was not hung at
        /// all. It sat in the KERNAL's wait-for-a-key loop at $E5CD/$E5D1 — exactly where a
        /// healthy C64 waits — with CIA 1's interrupt-enable reading $83, because the 60 Hz
        /// interrupt never arrived. Both symptoms come from that one line: the cursor blink and
        /// the keyboard scan BOTH live in the 60 Hz handler.
        ///
        /// A mask with one bit per source is the wired-OR written for the handful of fixed
        /// sources this machine has: the line is released only when no source holds it.
        /// </remarks>
        private void SetIrqSource(IrqSources source, bool asserted)
        {
            IrqSources updated = asserted ? (_irqSources | source) : (_irqSources & ~source);
            if (updated == _irqSources)
            {
                return;
            }

            bool wasAsserted = _irqSources != IrqSources.None;
            _irqSources = updated;
            bool nowAsserted = _irqSources != IrqSources.None;

            // Only touch the CPU when the MERGED line actually changes state.
            if (nowAsserted != wasAsserted)
            {
                SetCpuIrq(nowAsserted);
            }
        }

        private void SetCpuIrq(bool asserted)
        {
            // The C128 IRQ line is SHARED by both CPUs: whichever processor runs services the
            // request. Only the ACTIVE CPU is ticked in our Run
            // loop, so raise/clear the interrupt on BOTH cores: the 8502 takes it in native mode, and the
            // Z80 takes it in CP/M mode. This is REQUIRED for the CP/M keyboard: at the A> prompt the Z80
            // is active with interrupts enabled in IM 2, and its CP/M BIOS scans the keyboard from the
            // periodic IRQ handler — routing the CIA1 IRQ only to the idle 8502 (the old behaviour) meant
            // the scan never ran and no key ever registered. Native operation is unaffected: the un-ticked
            // Z80 only sees the level of the line, and looks at it when it runs and has interrupts on. The
            // level stays while a chip holds it (SetIrqSource), so a handler that answers one of two chips
            // is called again for the other.
            if (asserted)
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
                // In IM 2 the vector's low byte is taken as 0 here (the vector is then I * 256),
                // NOT the open-bus 0xFF default. What a real C128 puts on the data bus in the
                // Z80's interrupt-acknowledge cycle is not measured; CP/M's keyboard interrupt
                // works with 0.
                _z80.SetIntLine(true, 0x00);
            }
            else
            {
                _cpu.ClearInterrupt(IrqType.IRQ);
                _z80.SetIntLine(false);
            }
        }

        // The Z80 is on the NMI line of CIA 2 as well, and remembers the edge.
        private void SetZ80Nmi(bool asserted)
        {
            if (asserted)
            {
                _z80.SetNMI();
            }
        }

        /// <summary>
        /// GO64 detection — invoked on every MMU register write. When the machine is
        /// still in native mode and the MMU mode-configuration register ($D505) has its
        /// C64-mode bit (bit 6) set, the program has asked for C64 mode; switch the memory
        /// map. The 8502 is not reset: it goes on with its next instruction. The KERNAL's GO64
        /// code jumps through the C64 reset vector itself (318020-05, <c>$E263</c>:
        /// <c>LDA #$F7, STA $D505, JMP ($FFFC)</c>), and a program of its own may run on.
        /// </summary>
        /// <remarks>
        /// We only act on the native→C64
        /// edge (and only when a real C64-mode ROM is present); once in C64 mode the MMU
        /// is bypassed, so further $D505 activity is irrelevant to banking.
        /// </remarks>
        private void CheckForGo64()
        {
            if (_mode != C128Mode.Native || !_c64ModeAvailable)
            {
                return;
            }

            if ((_mmu.ModeConfigurationRegister() & McrC64ModeBit) != 0)
            {
                SwitchToC64Mode();
            }
        }

        /// <summary>
        /// CPU-select evaluation — invoked on every MMU register write. The MMU
        /// mode-configuration register ($D505) bit 0 is the /Z80EN line: SET selects the
        /// 8502, CLEAR selects the Z80. Switch <see cref="_activeCpu"/> to match.
        /// </summary>
        /// <remarks>
        /// The polarity is not measured on a real C128 (see the remarks at
        /// <see cref="_activeCpu"/>). While in C64 (GO64) mode the
        /// machine is a plain 8502 Commodore 64 — there is no Z80 hand-off — so the
        /// select is ignored there and the 8502 always stays active.
        /// </remarks>
        private void CheckCpuSelect()
        {
            // Suppressed while Reset() clears the MMU (the MCR=0 reset value would
            // spuriously select the Z80 — native boot pins the 8502 instead).
            if (_suppressCpuSelect)
            {
                return;
            }

            // In C64 mode the personality is a pure 8502 C64; the Z80 never runs. Keep the
            // edge baseline in sync with the current bit so leaving C64 mode doesn't fire a
            // phantom edge.
            if (_mode == C128Mode.C64)
            {
                _lastCpuSelectBit = (byte)(_mmu.ModeConfigurationRegister() & McrCpuSelectBit);
                SwitchActiveCpu(toZ80: false);
                return;
            }

            // EDGE-TRIGGERED on $D505 bit 0. Only act when the bit actually CHANGES from
            // the last-seen value — see _lastCpuSelectBit remarks for why a level test
            // would break the native boot. $D505 bit 0 SET = 8502, CLEAR = Z80.
            byte bit = (byte)(_mmu.ModeConfigurationRegister() & McrCpuSelectBit);
            if (bit == _lastCpuSelectBit)
            {
                return;   // no change → no CPU switch (native-boot banking writes land here)
            }
            _lastCpuSelectBit = bit;

            bool selectZ80 = bit == 0;
            SwitchActiveCpu(selectZ80);
        }

        /// <summary>
        /// Switch the active CPU between the 8502 and the Z80, driving the Z80-visible
        /// low-memory view (the BIOS overlay at $0000-$0FFF) on/off to match. A no-op
        /// when already on the requested core. The other core is left frozen — neither
        /// its PC nor its cycle counters advance while it is inactive.
        /// </summary>
        /// <param name="toZ80"><see langword="true"/> to make the Z80 active, <see langword="false"/> for the 8502.</param>
        private void SwitchActiveCpu(bool toZ80)
        {
            if (toZ80 == _z80Active)
            {
                return;   // already on the requested core
            }

            _z80Active = toZ80;
            _activeCpu = toZ80 ? (CpuBase)_z80 : _cpu;

            // The Z80 sees its 4 KB BIOS at $0000-$0FFF; the 8502 sees normal zero-page
            // RAM there. Re-evaluate the read-only BIOS overlay for the new active CPU (and the
            // current MMU bank config — see UpdateZ80BiosOverlay). (Read-only → Z80 writes to
            // $0000-$0FFF still reach the RAM underneath, matching the reference z80 memory map.)
            UpdateZ80BiosOverlay();
            // The Z80 also aliases the VIC colour RAM into $1000-$13FF (I/O-in), whereas the 8502
            // sees main RAM there — re-evaluate that view for the new active CPU too.
            UpdateZ80ColorRamOverlay();

            // The Z80<->8502 hand-off is COOPERATIVE, not a reset. Each core RESUMES from
            // exactly where it yielded: the CPU that writes $D505 bit 0 to pass control
            // continues at the instruction AFTER that write the next time it is selected.
            // The Z80 is reset to PC = $0000 ONCE, at machine power-on/Reset (see Reset()),
            // and must NOT be re-reset here — otherwise every hand-back restarts its BIOS
            // cold, so it re-runs its power-on sequence and re-issues the FIRST disk read
            // (the boot sector, track 1 / sector 0) forever instead of advancing into the
            // CP/M cold-start that loads CPM+.SYS. The 8502 likewise keeps running from
            // wherever it was. Only the low-memory view (BIOS overlay) is swapped, above.
            if (toZ80)
            {
                _z80.ClockSpeed = FastClock;   // the C128 Z80 always runs at the 2 MHz system clock
            }
        }

        /// <summary>
        /// Re-evaluate the Z80 BIOS overlay at <c>$0000-$0FFF</c>. The 4 KB Z80 BIOS ROM is visible there
        /// ONLY when the Z80 is the active CPU AND the MMU configuration register's RAM-bank bits (bit 6 /
        /// bit 7) are clear — i.e. no RAM block is banked into low memory. The instant CP/M banks a RAM
        /// block in (config-register bit 6 set), <c>$0000-$0FFF</c> must become RAM, because CP/M's
        /// base-page restart vectors (<c>$0000</c> = JP WBOOT, <c>$0005</c> = JP BDOS) and the CCP it jumps
        /// into live in that RAM. Keeping the BIOS ROM mapped there made the Z80 re-read its boot BIOS
        /// instead of the CCP, so it handed control back to the 8502 and the machine cold-rebooted forever.
        /// </summary>
        /// <remarks>
        /// Mirrors the reference Z80 memory map: the BIOS read handler sits at <c>$0000-$0FFF</c> only in
        /// the two Z80 configs where the configuration register's bank bits are clear. Re-evaluated on every
        /// CPU switch, on reset, and on every MMU configuration change (it is subscribed to
        /// <see cref="MOS8722.OnConfigurationChanged"/>).
        /// </remarks>
        private void UpdateZ80BiosOverlay()
        {
            // Here because this runs at every reset and every change of processor.
            _cpuPortWindow.Z80Runs = _z80Active;
            bool biosVisible = _z80Active && (_mmu.ConfigurationRegister() & 0xC0) == 0;
            _bus.SetOverlayEnabled(Z80BiosOverlay, biosVisible);
            _pagedMemory.Invalidate();   // the dispatch cache must reflect the changed $0000-$0FFF view
        }

        /// <summary>
        /// Re-evaluate the Z80 colour-RAM alias at <c>$1000-$13FF</c>. On the C128 the Z80 (CP/M)
        /// memory map — separate from the 8502's — shows the 1 KB VIC colour RAM at
        /// <c>$1000-$13FF</c> exactly when the Z80 is the active CPU AND I/O is banked in
        /// (configuration register bit 0 = 0). With I/O banked out that range is ordinary main RAM,
        /// and the 8502 always sees main RAM there.
        /// </summary>
        /// <remarks>
        /// With configuration-register bit 0 = 0 the Z80 sees the colour RAM at $1000-$13FF; with
        /// bit 0 = 1 it sees main RAM there (not measured on a real C128). Re-evaluated on every CPU switch, on reset,
        /// and on every MMU configuration change (subscribed to
        /// <see cref="MOS8722.OnConfigurationChanged"/>). Gated on an actual state flip because CP/M
        /// toggles I/O in/out constantly — see <see cref="_z80ColorRamOverlayEnabled"/>.
        /// </remarks>
        private void UpdateZ80ColorRamOverlay()
        {
            bool colorRamVisible = _z80Active && (_mmu.ConfigurationRegister() & 0x01) == 0;
            if (colorRamVisible == _z80ColorRamOverlayEnabled)
            {
                return;
            }
            _z80ColorRamOverlayEnabled = colorRamVisible;
            _bus.SetOverlayEnabled(Z80ColorRamOverlay, colorRamVisible);
            _pagedMemory.Invalidate();   // the dispatch cache must reflect the changed $1000-$13FF view
        }

        /// <summary>
        /// Re-evaluate the character-ROM window at <c>$D000-$DFFF</c> from the MMU configuration register.
        /// </summary>
        /// <remarks>
        /// On the C128 the <c>$D000-$DFFF</c> window shows the CHARACTER ROM (not the KERNAL ROM body and
        /// not I/O) exactly when I/O is banked out and the high ROM region is the system ROM:
        ///  - configuration-register bit 0 = 1 (I/O off), AND
        ///  - configuration-register bits 4-5 = 00 (<see cref="MOS8722.RegionKernal"/> = system ROM).
        /// That is the state the KERNAL selects to copy the 80-column font out of the character ROM into
        /// VDC VRAM. Only relevant in native mode — C64 mode drives the char ROM through the I/O block's
        /// own <c>CharGen</c> mode (see <see cref="ApplyC64Banking"/>). Re-evaluated on every MMU
        /// configuration change (subscribed to <see cref="MOS8722.OnConfigurationChanged"/>), on reset,
        /// and after a CPU switch.
        /// </remarks>
        private void UpdateCharRomOverlay()
        {
            byte cr = _mmu.ConfigurationRegister();
            // Native mode only: in C64 mode the C64 PLA + I/O-block CharGen mode own $D000-$DFFF.
            bool charRomVisible = _mode != C128Mode.C64
                                  && (cr & 0x01) != 0      // bit 0 = 1 → I/O banked OUT
                                  && (cr & 0x30) == 0;     // bits 4-5 = 00 → system ROM at $C000-$FFFF
            // Only touch the bus + invalidate the dispatch cache when the state actually flips — CP/M
            // rewrites the configuration register constantly, so an unconditional invalidate here would
            // add a paged-cache rebuild to every bank switch.
            if (charRomVisible == _charRomOverlayEnabled)
            {
                return;
            }
            _charRomOverlayEnabled = charRomVisible;
            _bus.SetOverlayEnabled(CharRomOverlay, charRomVisible);
            _pagedMemory.Invalidate();   // the dispatch cache must reflect the changed $D000-$DFFF view
        }

        /// <summary>
        /// Perform the native→C64 transition: pin the 8722 to its all-RAM/I/O-on
        /// configuration (so the native paged banking yields and the C64 PLA owns the
        /// map) and enable the C64-mode ROM overlays through the PLA. The 8502 itself is left
        /// alone (<see cref="ResetInC64Mode"/> is for the host).
        /// </summary>
        private void SwitchToC64Mode()
        {
            _mode = C128Mode.C64;

            // Pin the MMU configuration to the C64-mode value ($3E): all ROM-or-RAM
            // regions become transparent RAM while the $D000-$DFFF I/O window stays
            // banked in. The native paged regions therefore pass straight through to
            // the flat 64 KB RAM, and the C64 ROMs are layered on as tier-0 overlays.
            // (Writing $FF00 stores the configuration register directly — see MOS8722.)
            _mmu.Write(0xFF00, C64ModeConfigRegister);

            // From here on the processor cannot reach the MMU, so that value stays.
            _ioBlock.MmuPresent = false;

            // Evaluate the C64 banking for the current 8502 port lines + enable the
            // overlays / set the I/O-block mode.
            ApplyC64Banking();

            // Native-mode char-ROM window must yield in C64 mode — the C64 PLA + the I/O block's
            // own CharGen mode own $D000-$DFFF there. UpdateCharRomOverlay disables it (mode is now C64).
            UpdateCharRomOverlay();
        }

        /// <summary>
        /// Resets the 8502 when the host, not a program, chose C64 mode, so that it starts the
        /// C64 KERNAL from its reset vector.
        /// </summary>
        private void ResetInC64Mode()
        {
            // Cold-reset the 8502 into the C64 personality: reset the CPU (clears
            // latches) then raise RESET so the first ExecuteOne services it and fetches
            // the C64 KERNAL reset vector at $FFFC. The C64 power-on (RAMTAS / IOINIT /
            // CINT / BASIC cold start) then prints the banner — exactly as on a C64.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);

            // A real GO64 reset clears the on-chip port to its power-on direction/value;
            // re-apply C64 banking so the overlays reflect the reset port state.
            ApplyC64Banking();
        }

        /// <summary>
        /// Re-evaluate the C64-mode memory map from the 8502 $00/$01 port (LORAM /
        /// HIRAM / CHAREN) via the <see cref="C64Pla"/> and toggle the C64 BASIC /
        /// KERNAL ROM overlays + the $D000-$DFFF I/O-block mode accordingly.
        /// </summary>
        /// <remarks>
        /// This mirrors the Commodore 64 machine's own banking step: the PLA resolves
        /// each region for the current control lines and the (no-cartridge) GAME/EXROM
        /// = high lines. Only the no-cartridge personality is modelled here (GO64 with a
        /// C64 cartridge fitted is future work), so GAME = EXROM = true. The C64 BASIC
        /// overlay maps at $A000, the C64 KERNAL overlay at $E000, and the I/O block
        /// switches between I/O / character ROM / RAM exactly as the PLA selects.
        /// </remarks>
        private void ApplyC64Banking()
        {
            bool loram = _cpuPort.Loram;
            bool hiram = _cpuPort.Hiram;
            bool charen = _cpuPort.Charen;

            // No cartridge fitted in this GO64 model → both expansion lines high.
            const bool game = true;
            const bool exrom = true;

            C64BankSource basic = _c64Pla.Resolve(0xA000, loram, hiram, charen, game, exrom);
            C64BankSource io = _c64Pla.Resolve(0xD000, loram, hiram, charen, game, exrom);
            C64BankSource kernal = _c64Pla.Resolve(0xE000, loram, hiram, charen, game, exrom);

            _bus.SetOverlayEnabled(C64BasicOverlay, basic == C64BankSource.BasicRom);
            _bus.SetOverlayEnabled(C64KernalOverlay, kernal == C64BankSource.KernalRom);

            // The C128 I/O block has the same three-way $D000-$DFFF decode as the C64's
            // (I/O chips / character ROM / RAM). Drive it from the PLA result.
            _ioBlock.Mode = io switch
            {
                C64BankSource.Io => C128IoMode.Io,
                C64BankSource.CharRom => C128IoMode.CharGen,
                _ => C128IoMode.Ram
            };

            // The paged dispatch cache must be rebuilt — the overlays changed what the
            // CPU sees at $A000 / $E000 / $D000.
            _pagedMemory.Invalidate();
        }

        // VIC memory-fetch callback: char ROM mirror, then DRAM, plus the colour
        // nibble for c-accesses. Mirrors the C64 fetcher. The DRAM read uses the
        // paged mapper's video path so it BYPASSES the CPU's ROM banking (the VIC
        // fetches DRAM, never the BASIC/KERNAL ROM the CPU may have mapped over it).
        /// <summary>
        /// Does this VIC address fall in the window where the character ROM shadows DRAM?
        /// </summary>
        /// <param name="full">
        /// The full 16-bit VIC address (bank base already applied).
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the fetch should come from the character generator ROM.
        /// </returns>
        /// <remarks>
        /// THE WINDOW IS NOT THE SAME IN BOTH MODES, and treating it as the C64's is what made
        /// <c>SPRDEF</c> draw a garbled screen (reported 2026-09-04).
        ///
        /// SPRDEF puts its editor screen at $1C00 with a redefined character set. With the C64's
        /// unconditional $1000-$1FFF shadow applied in NATIVE mode, every screen-matrix fetch
        /// from $1C00 returned FONT BYTES instead of screen codes, so the VIC rendered the
        /// character generator as if it were text. Measured: after SPRDEF the VIC sits at
        /// $D018 = $79 — screen base $1C00, char base $2000 — squarely inside the bad window.
        ///
        /// The rule used here, per mode (the address is compared after the mask):
        ///  - C64 mode: mask $7000, value $1000 — the familiar C64 shadow.
        ///  - native mode, CHAREN set: NO character-ROM shadow at all; the VIC sees plain DRAM.
        ///    This is the case measured above with SPRDEF.
        ///  - native mode, CHAREN clear: the narrower mask $3000, value $1000 (not measured).
        /// </remarks>
        private bool IsCharGenWindow(int full)
        {
            if (_mode == C128Mode.C64)
            {
                return (full & 0x7000) == 0x1000;
            }

            // Native mode. CHAREN set means the CPU has banked the I/O block in and the VIC gets
            // no character-ROM shadow whatsoever — the case SPRDEF relies on.
            if (_cpuPort.Charen)
            {
                return false;
            }

            return (full & 0x3000) == 0x1000;
        }

        // Whether the VIC sees the character ROM at one of its own 14-bit addresses right
        // now: the address in the VIC's 16 KB bank, judged by IsCharGenWindow as VicFetch does.
        private bool IsCharacterRomForVic(ushort vicAddress)
        {
            return IsCharGenWindow((_vicBankBase | (vicAddress & 0x3FFF)) & 0xFFFF);
        }

        /// <summary>
        /// The byte the VIC chip fetches for one of its own 14-bit addresses right now: the
        /// character ROM where it shadows RAM, otherwise the RAM of the VIC's 16 KB video bank
        /// (CIA2 port A bits 0-1) inside the VIC's 64 KB RAM block (MMU <c>$D506</c> bits 6-7).
        /// Nothing is changed by the call. For tests and the debugger.
        /// </summary>
        /// <param name="vicAddress">The VIC address, <c>$0000-$3FFF</c>; higher bits are ignored.</param>
        /// <returns>The data byte (without the colour RAM nibble).</returns>
        public byte ReadVideoMemory(ushort vicAddress) => (byte)VicFetch(vicAddress);

        // The VIC's own half of the cycle. At 2 MHz the 8502 has that half too, and the chip reads what the
        // processor had on the bus (Vic2Base.CpuHasWholeBus).
        private ushort VicFetchInFirstHalf(ushort vicAddress)
        {
            return _twoAccesses ? _cpu.LastBusByte : VicFetch(vicAddress);
        }

        private ushort VicFetch(ushort vicAddress)
        {
            int full = (_vicBankBase | (vicAddress & 0x3FFF)) & 0xFFFF;

            byte data;
            if (IsCharGenWindow(full))
            {
                data = _charGen[full & 0x0FFF];
            }
            else
            {
                // RAM, in the 64 KB block the MMU gives the VIC: $D506 bits 6-7, NOT the
                // processor's block and without the common RAM areas ("Mapping the Commodore
                // 128" p.415 and p.418; GEOS 128 puts its 40-column screen in block 1 this way,
                // start128.s "LoadB mmu+6, %01000000"). $D000-$DFFF is the same RAM as everywhere
                // else: the VIC never sees the I/O chips. The same rule is used in C64 mode,
                // where the MMU register keeps its last value (INFERRED: no source was read
                // for what the VIC's block is in C64 mode).
                data = _pagedMemory.ReadVideoByte(_mmu.MapVideoRamAddress((uint)full));
            }

            byte color = _ioBlock.ColorRam[full & 0x03FF];
            return (ushort)(data | (color << 8));
        }

        // ── IProgramLoadable ──

        // .prg plus the PC64 PRG containers .p00..p99 (a single dropped C128 program).
        private static readonly string[] _programExtensions = BuildProgramExtensions();

        private static string[] BuildProgramExtensions()
        {
            string[] exts = new string[1 + 100];
            exts[0] = ".prg";
            for (int i = 0; i < 100; i++)
            {
                exts[1 + i] = ".p" + i.ToString("D2");
            }
            return exts;
        }

        /// <summary>Program images this machine loads directly into memory (<c>.prg</c> and PC64 <c>.p00</c>-<c>.p99</c>).</summary>
        public string[] ProgramFileExtensions => _programExtensions;

        /// <summary>
        /// Loads a Commodore PRG image into RAM and optionally auto-RUNs it.
        /// </summary>
        /// <remarks>
        /// A PRG is a 2-byte little-endian load address followed by the program bytes.
        /// The bytes are DMA'd into RAM at that address. When the load address is the
        /// C128 BASIC start (<c>$1C01</c>) the BASIC end-of-program pointers
        /// (VARTAB / ARYTAB / STREND) are fixed up so RUN / LIST work, and — when
        /// <paramref name="autoRun"/> is set — "RUN" + RETURN is stuffed into the
        /// KERNAL keyboard buffer so the running BASIC idle loop starts it.
        ///
        /// Auto-RUN only applies to native-mode C128 BASIC programs loaded at $1C01; an
        /// image loaded to any other address is placed in RAM but not started (there is
        /// no portable entry point to call). A C64-mode (<c>$0801</c>) program dropped
        /// while in native mode therefore loads but is not auto-RUN — GO64 first, then
        /// load, is the supported path for C64 programs.
        /// </remarks>
        /// <param name="data">The PRG image (header + data); at least 3 bytes.</param>
        /// <param name="autoRun">Start the program after loading (native BASIC only).</param>
        /// <returns><c>true</c> when the image was loaded; <c>false</c> when it was too short.</returns>
        public bool LoadProgram(byte[] data, bool autoRun)
        {
            if (data == null)
            {
                return false;
            }

            // A PC64 container (.p00 …) wraps the PRG behind a 26-byte header — strip
            // it so what remains is the usual 2-byte load address + program bytes.
            if (Pc64Container.IsContainer(data))
            {
                data = Pc64Container.StripHeader(data);
            }

            // Need the 2-byte load address plus at least one data byte.
            if (data.Length < 3)
            {
                return false;
            }

            int loadAddr = data[0] | (data[1] << 8);
            int length = data.Length - 2;

            // DMA the body into RAM. Poke goes through the bus; in native mode every
            // region the loader targets is RAM-backed (the MMU shows RAM under the ROMs),
            // so the bytes land in DRAM exactly as a real LOAD does.
            int endAddr = loadAddr;
            for (int i = 0; i < length; i++)
            {
                int addr = (loadAddr + i) & 0xFFFF;
                Poke((uint)addr, data[2 + i]);
                endAddr = addr + 1;
            }

            // Native C128 BASIC program → fix the end-of-program pointers and optionally RUN.
            if (loadAddr == BasicProgramStart)
            {
                byte lo = (byte)(endAddr & 0xFF);
                byte hi = (byte)((endAddr >> 8) & 0xFF);
                Poke(ZpVarTab, lo); Poke(ZpVarTab + 1, hi);
                Poke(ZpAryTab, lo); Poke(ZpAryTab + 1, hi);
                Poke(ZpStrEnd, lo); Poke(ZpStrEnd + 1, hi);

                if (autoRun)
                {
                    StuffRunIntoKeyboardBuffer();
                }
            }

            return true;
        }

        // Push "RUN" + RETURN into the KERNAL keyboard buffer (KEYD) and set the fill
        // count (NDX). The BASIC READY idle loop drains KEYD, so this starts the freshly
        // loaded program with no dependency on host-key matrix timing.
        private void StuffRunIntoKeyboardBuffer()
        {
            // PETSCII: R=$52, U=$55, N=$4E, RETURN=$0D.
            byte[] run = { 0x52, 0x55, 0x4E, 0x0D };
            int count = run.Length < KernalKeyboardBufferSize ? run.Length : KernalKeyboardBufferSize;
            for (int i = 0; i < count; i++)
            {
                Poke((uint)(KernalKeyboardBuffer + i), run[i]);
            }
            Poke(KernalKeyboardCount, (byte)count);
        }

        // ── Disk mounting + IStorageMountable (forwarded to the shared IecDriveBay) ──
        // The bay owns the HLE drives + printers + device-slot map + mount metadata; the C128's
        // genuine-ROM LLE 1571 (CP/M over burst) is layered on through the bay's SpecialHooks
        // (see InitIecBay + the LLE hook methods below), so this glue is not duplicated per machine.

        /// <summary>
        /// Create the shared bay + register the C128's LLE (genuine-ROM 1571) special hooks, so an
        /// <c>lle1571</c> attach routes its burst wiring / GCR mount through the machine while every
        /// plain HLE drive + printer stays generic.
        /// </summary>
        private void InitIecBay()
        {
            // The CMD HD makes its SCSI disk through the SCSI bus factory, which must know the
            // disk model before the first such drive is made (the device factory makes the
            // drive before the attach hook below runs). Registering twice changes nothing.
            RetroCore.Devices.SCSI.SCSIConfigurableHDDRegistration.Register();

            _realRomDrives = new IecRealRomDrives(RealRomPlaceCount, RaiseStorageChanged,
                () => ((_cpu.StopMode | _z80.StopMode) & StopMode.PAUSED) != 0);
            IecDriveBay.SpecialHooks hooks = new IecDriveBay.SpecialHooks
            {
                OnAttachSpecial = AttachLleSpecial,
                OnDetachUnit = DetachLleUnit,
                IsSpecialUnit = _realRomDrives.Holds,
                MountSpecialUnit = _realRomDrives.Mount,
                MountSpecialStream = _realRomDrives.MountBytes,
                UnmountSpecialUnit = _realRomDrives.Unmount,
            };
            // The C128 supports the full catalogue: HLE 1541/1571/1581, the genuine 1571 (lle1571 for
            // CP/M over burst), the directory floppy and MPS printers.
            _bay = new IecDriveBay(
                _iecBus, FirstDriveDevice, DriveCount, DriveSlotId,
                "Commodore disk drives (devices 8-11)", new[] { ".d64", ".d71", ".d81", ".g64", ".dhd" },
                () => IecDeviceFactory.Catalogue, OnIecChanged, () => PrintersChanged?.Invoke(), hooks, DrivesAtStart);
            _realRomDrives.UseBay(_bay);
            // The drives answer storage through MachineBase like every other machine's slots: one
            // registration of the bay into the shared registry, no private IStorageMountable copy.
            Storage.RegisterSlots(_bay);
        }

        /// <summary>Mounts a disk image or a host folder into the first drive (unit 0, device 8).</summary>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the path could not be read.</returns>
        public bool MountDrive(string path) => _bay.MountDrive(0, path);

        /// <summary>Mounts a disk image or a host folder into a drive unit (unit 0 → device 8).</summary>
        /// <remarks>
        /// A folder is served live as a <c>FolderDiskImage</c> (its <c>.prg</c> files appear in the
        /// <c>LOAD"$"</c> directory); a file is parsed as a CBM image (<c>.d64</c> / <c>.d71</c>) or a
        /// 1581 image (<c>.d81</c>). When a genuine-ROM LLE 1571 occupies the unit the disk is routed
        /// into that drive (as a GCR image) instead.
        /// </remarks>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the unit is invalid or the path could not be read.</returns>
        public bool MountDrive(int unit, string path) => _bay.MountDrive(unit, path);

        /// <summary>Mounts a pre-built disk image into a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="image">The image to serve, or <c>null</c> to unmount.</param>
        /// <param name="name">Display name for the mounted image.</param>
        public void MountDrive(int unit, IDiskImage? image, string name = "image") => _bay.MountDrive(unit, image, name);

        // The drive slot itself (list, mount, eject, mount info) is the bay's, registered into
        // MachineBase.Storage where the bay is built, so every caller sees it whatever type it
        // holds this machine as.

        // ── Real-ROM drives: what the C128 itself does at an attach and a detach ──
        // (The putting in and taking out of their disks is in IecRealRomDrives.)

        /// <summary>Notify hosts and mark the persisted IEC map dirty after an attach/detach.</summary>
        private void OnIecChanged()
        {
            RaiseStorageChanged();
            MarkPersistentStateDirty();
        }

        /// <summary>
        /// Bay <see cref="IecDriveBay.SpecialHooks.OnAttachSpecial"/>: set the machine up for a
        /// genuine-ROM 1571 when one is attached, as <see cref="RealRomDriveAttach"/> says (by
        /// default: Z80 first, KERNAL trap off, burst wired, reset — CP/M over burst). The bay has
        /// already swapped the device onto the bus for <paramref name="unit"/> and reset that
        /// unit's metadata; a plain HLE drive is left to the bay (returns <c>false</c>).
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number (8..11).</param>
        /// <param name="device">The freshly constructed device now on the bus.</param>
        /// <param name="info">The kind descriptor.</param>
        /// <param name="unit">The drive-bay unit index.</param>
        /// <returns><c>true</c> when an LLE drive was wired; <c>false</c> for a plain HLE drive.</returns>
        private bool AttachLleSpecial(int deviceNumber, IECDevice device, IecDeviceKindInfo info, int unit)
        {
            if (device is LleDriveBoard lle)
            {
                C128RealRomDriveSettings settings = RealRomDriveAttach;
                _realRomDrives.Add(unit, lle);

                // The 1571 and the 1581 have the fast serial (burst) lines; a real-ROM 1541 is
                // slow serial only, whatever the switch says.
                if (settings.WireBurst && lle is ILleFastSerialDrive burstDrive)
                {
                    _lleBurstLink[unit] = WireLleBurst(burstDrive);
                }

                // "Z80 first" is for starting CP/M from a GCR boot disk (1541, 1571); a 1581
                // and a CMD HD are not such boot drives, so attaching one never changes which
                // processor starts.
                bool z80First = settings.StartWithZ80 && lle is LleGcrDriveBoard;
                _lleSetZ80First[unit] = z80First;
                if (z80First)
                {
                    Z80FirstBoot = true;
                }
                _lleTurnedTrapOff[unit] = settings.TurnKernalTrapOff;
                if (settings.TurnKernalTrapOff)
                {
                    KernalTrapEnabled = false;
                }
                if (settings.ResetMachine)
                {
                    // The start-up state changed (by default Z80 first, trap off) — start the
                    // machine again so machine.run begins from it.
                    Reset();
                }
                return true;
            }

            // A plain HLE drive replacing a previously-LLE unit: clear the LLE marker and let the
            // bay track the HLE drive.
            _realRomDrives.Forget(unit);
            return false;
        }

        /// <summary>
        /// Bay <see cref="IecDriveBay.SpecialHooks.OnDetachUnit"/>: undo what the attach of the
        /// real-ROM drive at this unit changed (the bay has already taken the drive off the
        /// bus). With the default settings that restores burst off, 8502 first and the KERNAL trap
        /// on, and resets the machine.
        /// </summary>
        /// <param name="deviceNumber">The device number detached (8..11).</param>
        /// <param name="unit">The drive-bay unit index.</param>
        private void DetachLleUnit(int deviceNumber, int unit)
        {
            // The drive finishes its writes and leaves the table (IecRealRomDrives.Remove).
            if (_realRomDrives.Remove(unit) == null)
            {
                return;
            }

            BurstLink? link = _lleBurstLink[unit];
            if (link != null)
            {
                _lleBurstLink[unit] = null;
                UnwireLleBurst(link);
            }
            // The trap comes back on, and the 8502 starts first again, only when no other
            // attached real-ROM drive asked for the same: with a 1571 on 8 and on 9, taking 9
            // away must leave the machine set up for the one on 8.
            if (_lleTurnedTrapOff[unit])
            {
                _lleTurnedTrapOff[unit] = false;
                if (!AnySet(_lleTurnedTrapOff))
                {
                    KernalTrapEnabled = true;
                }
            }
            if (_lleSetZ80First[unit])
            {
                _lleSetZ80First[unit] = false;
                if (!AnySet(_lleSetZ80First))
                {
                    Z80FirstBoot = false;
                }
            }
            if (RealRomDriveAttach.ResetMachine)
            {
                Reset();
            }
        }

        /// <summary>
        /// Lets every attached real-ROM 1581 write what its ROM still holds in RAM and closes
        /// the disk file of an attached CMD HD. A host
        /// calls this when it throws the machine away (MachineSession disposes a machine that
        /// is <see cref="IDisposable"/>). The memory of a REU or geoRAM is written to its file
        /// when one is named (option <c>expansion-file</c>).
        /// </summary>
        public void Dispose()
        {
            try
            {
                _realRomDrives.SettleAll();
            }
            finally
            {
                // After the drives, and even when one of them failed: a RAM disk is only in
                // this memory, so it is not lost to a fault somewhere else.
                _expansionFile.Save(ExpansionDevice);
            }
        }

        /// <summary>
        /// The burst wiring for an attached genuine-ROM 1571: the burst flags on the machine and
        /// on the drive, and the whole-byte hand-over between CIA #1 and the drive's CIA. This is
        /// the wiring the C128 CP/M boot was proven with.
        /// </summary>
        /// <param name="lle">The genuine-ROM 1571 drive to wire.</param>
        /// <returns>The drive-to-host hand-over, to give to <see cref="UnwireLleBurst"/> at the detach.</returns>
        private BurstLink WireLleBurst(ILleFastSerialDrive lle)
        {
            BurstFastSerialInputsEnabled = true;
            BurstReceiveWholeByte = true;
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            _burstLle = lle;

            // Host CIA1 SDR write → drive CIA. The machine's handler is added ONCE and looks up
            // the wired drive each time (it used to be added again at every attach and never
            // removed, so every drive ever attached stayed referenced by CIA1).
            if (!_hostBurstHandlerAdded)
            {
                _cia1.OnSdrWrite += OnHostBurstByteSent;
                _hostBurstHandlerAdded = true;
            }
            // Drive CIA SDR write → host CIA1 (the burst bytes the drive streams back). Removed
            // again in UnwireLleBurst.
            BurstLink link = new BurstLink(this, lle);
            lle.Cia.OnSdrWrite += link.OnDriveByteSent;
            return link;
        }

        /// <summary>
        /// Takes the burst wiring of <see cref="WireLleBurst"/> away again, for this one
        /// drive. The machine's own two fast serial switches go off only when no wired drive
        /// is left. The caller has already cleared the drive's entry in the table of links.
        /// </summary>
        /// <param name="link">What <see cref="WireLleBurst"/> returned for the drive.</param>
        private void UnwireLleBurst(BurstLink link)
        {
            link.Drive.Cia.OnSdrWrite -= link.OnDriveByteSent;

            // Another drive that is still wired, the one at the highest place, or none.
            ILleFastSerialDrive? stillWired = null;
            for (int place = 0; place < _lleBurstLink.Length; place++)
            {
                BurstLink? other = _lleBurstLink[place];
                if (other != null)
                {
                    stillWired = other.Drive;
                }
            }
            if (_burstLle == link.Drive)
            {
                _burstLle = stillWired;
            }
            if (stillWired == null)
            {
                BurstFastSerialInputsEnabled = false;
                BurstReceiveWholeByte = false;
            }
        }

        // CIA1 wrote its serial data register: hand the whole byte to the CIA of every wired
        // drive, only while FSDIR routes host→drive. The fast serial lines are shared by all
        // devices on the bus, so every fast drive sees the byte; the drive's ROM decides
        // whether it is meant for it. With no drive wired the byte goes nowhere.
        private void OnHostBurstByteSent(byte data)
        {
            if (!FsDir)
            {
                return;
            }

            // For the bus trace: one record for the byte. It names one drive; with more than
            // one wired, all of them see the byte and the record names the one wired last.
            ILleFastSerialDrive? named = _burstLle;
            if (named != null)
            {
                _iecBus.NoteFastByte(named.DeviceNumber, data, false);
            }
            for (int place = 0; place < _lleBurstLink.Length; place++)
            {
                BurstLink? link = _lleBurstLink[place];
                if (link != null)
                {
                    link.Drive.Cia.DeliverFastSerialByte(data);
                }
            }
        }

        // Whether any entry of a per-place switch table is set.
        private static bool AnySet(bool[] flags)
        {
            for (int i = 0; i < flags.Length; i++)
            {
                if (flags[i])
                {
                    return true;
                }
            }
            return false;
        }

        // The hand-over of burst bytes from one wired drive's CIA to CIA1. A small object of
        // its own, so the handler knows WHICH drive wrote and can be removed again at the detach.
        private sealed class BurstLink
        {
            private readonly C128Machine _machine;

            public BurstLink(C128Machine machine, ILleFastSerialDrive drive)
            {
                _machine = machine;
                Drive = drive;
            }

            public ILleFastSerialDrive Drive { get; }

            // The drive's CIA wrote its serial data register: hand the whole byte to CIA1.
            // Every wired drive's bytes reach the computer, as on the shared lines of the bus
            // (this handler is on the drive's CIA only while the drive is wired).
            public void OnDriveByteSent(byte data)
            {
                _machine._iecBus.NoteFastByte(Drive.DeviceNumber, data, true);
                _machine._cia1.DeliverFastSerialByte(data);
            }
        }

        /// <inheritdoc/>
        // The C128 supports the full catalogue: HLE drives 1541/1571/1581, the genuine
        // 1571 (lle1571, for CP/M over burst), the directory floppy, and MPS printers.
        IReadOnlyList<IecDeviceKindInfo> IIecBusMachine.AvailableIecKinds => _bay.AvailableIecKinds;

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceSlotInfo> IIecBusMachine.IecDevices => _bay.IecDevices;

        /// <inheritdoc/>
        bool IIecBusMachine.AttachIecDevice(int deviceNumber, string kindId) => _bay.AttachIecDevice(deviceNumber, kindId);

        /// <summary>
        /// Attaches a device kind at a device number with options: the ROM bytes of a real-ROM
        /// drive (a caller that holds them needs no ROM file in the data folder), the folder
        /// of the directory drive, the disk file and size of the CMD HD.
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number.</param>
        /// <param name="kindId">The kind id.</param>
        /// <param name="options">The options of the kind.</param>
        /// <returns><c>true</c> when attached.</returns>
        public bool AttachIecDevice(int deviceNumber, string kindId, IecDeviceOptions options) => _bay.AttachIecDevice(deviceNumber, kindId, options);

        /// <inheritdoc/>
        bool IIecBusMachine.DetachIecDevice(int deviceNumber) => _bay.DetachIecDevice(deviceNumber);

        /// <inheritdoc/>
        protected override void WritePersistentState(IMachineStateWriter writer)
        {
            _bay.WriteState(writer);
            writer.Write(IecTransportStateKey, _kernalTrapEnabled ? "fast" : "bitlevel");
        }

        /// <inheritdoc/>
        protected override void ReadPersistentState(IMachineStateReader reader)
        {
            _bay.ReadState(reader);
            if (reader.TryRead(IecTransportStateKey, out string mode) && !string.IsNullOrEmpty(mode))
            {
                _kernalTrapEnabled = !string.Equals(mode, "bitlevel", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        // Persisted-state key for the IEC transport mode (not "iec.<n>", so the device-map
        // reader skips it cleanly).
        private const string IecTransportStateKey = "iec.transport";

        // ── IPrinterMachine (captured IEC printer output) ──

        /// <inheritdoc/>
        public event PrinterListChangedHandler? PrintersChanged;

        /// <inheritdoc/>
        IReadOnlyList<IPrinterDevice> IPrinterMachine.Printers => _bay.Printers;

        /// <inheritdoc/>
        IReadOnlyList<PortPrinter> IPrinterPortMachine.PrinterPorts => _bay.PrinterPorts;

        // ── KERNAL LOAD / SAVE trap (HLE disk fast-path) ──

        /// <summary>
        /// Intercepts the KERNAL <c>LOAD</c> entry (<c>$FFD5</c>) and serves the request
        /// straight from the HLE drive, then returns as if the routine ran. Identical to
        /// the C64 fast-path — the C128 KERNAL keeps the C64-compatible $FFD5 ABI.
        /// </summary>
        /// <remarks>
        /// At entry the accumulator holds the verify flag and X/Y hold the requested load
        /// address; the device, secondary address, and filename are in zero page. Only a
        /// disk device (8-11) with a disk mounted is fast-pathed; any other device, an
        /// empty drive, and the verify path decline so the real KERNAL handles them. The
        /// file name is read in the KERNAL's name bank ($C7) and the file is written into
        /// the KERNAL's data bank ($C6), as the real routine does. On
        /// success the file body (its 2-byte load-address header stripped) is DMA'd into
        /// RAM, the end-of-load pointer ($AE/$AF) and X/Y are set to one past the last
        /// byte, carry is cleared, and an RTS resumes the caller.
        /// </remarks>
        /// <returns><c>true</c> when the load was handled; <c>false</c> to fall through to the KERNAL.</returns>
        private bool KernalLoadTrap()
        {
            if (!_kernalTrapEnabled)
            {
                return false;
            }

            // Route to the addressed HLE drive (devices 8-11). Other devices (tape,
            // screen) and an empty / absent drive fall through to the real KERNAL.
            int device = Peek(ZpDeviceNumber);
            int unit = device - FirstDriveDevice;
            if (!_bay.IsValidUnit(unit) || !_bay.Drives[unit].HasDisk)
            {
                return false;
            }
            IECDiskDrive drive = _bay.Drives[unit];

            // Verify (A != 0) is not fast-pathed — let the real KERNAL handle it.
            if (_cpu.Registers.State.A != 0)
            {
                return false;
            }

            // The data bank and the name bank must be bank numbers the KERNAL's table has;
            // with anything else the real KERNAL does the load its own way.
            int dataBank = Peek(ZpDataBank);
            int nameBank = Peek(ZpFileNameBank);
            if (dataBank >= s_kernalBankConfigurations.Length || nameBank >= s_kernalBankConfigurations.Length)
            {
                return false;
            }

            // Build the PETSCII filename from FNADR / FNLEN, read in the name's bank.
            int nameLen = Peek(ZpFileNameLen);
            string name = ReadFileNameInBank(nameBank, nameLen);

            int secondary = Peek(ZpSecondaryAddr);

            // Fetch the file, or the directory program for "$". Both carry a 2-byte load-address
            // header. LOAD"",8 has no name: an error.
            byte[]? file = name.Length == 0 ? null : drive.LoadFile(name);

            if (file == null || file.Length < 2)
            {
                // Also a LOAD that failed is said in the bus trace: no bit moved on the bus.
                _iecBus.NoteShortcut(IecShortcut.Load, device, name, 0, "FILE NOT FOUND");
                ReturnFromKernal(KernalFileNotFound);
                return true;
            }

            // Resolve the load address: secondary 0 relocates to the caller's X/Y;
            // secondary 1 (",8,1") uses the file's own address.
            int start = secondary == 0
                ? (_cpu.Registers.State.X | (_cpu.Registers.State.Y << 8))
                : (file[0] | (file[1] << 8));

            // DMA the body (everything past the 2-byte header) into RAM.
            int bodyLen = file.Length - 2;
            for (int i = 0; i < bodyLen; i++)
            {
                PokeInKernalBank(dataBank, (start + i) & 0xFFFF, file[2 + i]);
            }
            int end = (start + bodyLen) & 0xFFFF;

            // The file went into memory without a bit on the IEC bus: say so in the bus trace,
            // which would otherwise show a LOAD that did nothing on the bus.
            _iecBus.NoteShortcut(IecShortcut.Load, device, name, bodyLen, string.Empty);

            // KERNAL LOAD returns the end address (one past the last byte) in X/Y and
            // $AE/$AF, with carry clear for success.
            Poke(ZpLoadEnd, (byte)(end & 0xFF));
            Poke(ZpLoadEnd + 1, (byte)((end >> 8) & 0xFF));
            LeaveAsTheKernalsLoadDoes(start, bodyLen > 0 ? file[file.Length - 1] : (byte)0);
            _cpu.Registers.State.X = (byte)(end & 0xFF);
            _cpu.Registers.State.Y = (byte)((end >> 8) & 0xFF);
            ReturnFromKernal(errorCode: -1);
            return true;
        }

        // What the KERNAL's own LOAD over the serial bus leaves behind in its work places,
        // which BASIC (ST) and programs look at afterwards. Measured 2026-12-27 on this machine
        // with the US KERNAL 318020-05 and LOAD"TEST",8,1 of a three-byte file at $2000 from
        // the built-in drive: ST = $40 (the last byte came with end of file), $A4 = the last
        // byte received, $AC/$AD = the address the load started at, $B8 (logical file) = 0,
        // $B9 (secondary address) = $60 (the KERNAL reads the file on channel 0). The serial
        // lines in $DD00 and timer B of CIA 1 were the same both ways and are left alone.
        // NOT made equal, as what they hold was not found out: $92, $9E and $9F
        // (C128DiskLoadTests.LoadFromBasic_Intercepted_LeavesWhatTheKernalsOwnLoadLeaves).
        private void LeaveAsTheKernalsLoadDoes(int start, byte lastByte)
        {
            Poke(ZpStatus, KernalStatusEndOfFile);
            Poke(ZpLastSerialByte, lastByte);
            Poke(ZpLoadStart, (byte)(start & 0xFF));
            Poke(ZpLoadStart + 1, (byte)((start >> 8) & 0xFF));
            Poke(ZpLogicalFile, 0x00);
            Poke(ZpSecondaryAddr, KernalLoadChannel);
        }

        /// <summary>
        /// Intercepts the KERNAL <c>SAVE</c> (<c>$FFD8</c>) and writes the file straight
        /// to the addressed HLE drive when one with a writable disk is fitted. Identical
        /// to the C64 fast-path.
        /// </summary>
        /// <remarks>
        /// On entry A is the zero-page address of a 2-byte pointer to the start of memory,
        /// and X/Y are the end address + 1. The bytes <c>[start, end)</c> are read from
        /// RAM, prefixed with the 2-byte little-endian load address (the on-disk PRG
        /// header) and handed to the drive. A non-disk device, an empty drive, a missing
        /// name, or a read-only image declines (returns to the real KERNAL, or reports
        /// WRITE ERROR), so nothing is silently lost.
        /// </remarks>
        /// <returns><c>true</c> when the save was handled; <c>false</c> to fall through to the KERNAL.</returns>
        private bool KernalSaveTrap()
        {
            if (!_kernalTrapEnabled)
            {
                return false;
            }

            int device = Peek(ZpDeviceNumber);
            int unit = device - FirstDriveDevice;
            if (!_bay.IsValidUnit(unit) || !_bay.Drives[unit].HasDisk)
            {
                return false;
            }
            IECDiskDrive drive = _bay.Drives[unit];

            // SAVE requires a file name; with none, let the real KERNAL raise its
            // "MISSING FILE NAME" error.
            int nameLen = Peek(ZpFileNameLen);
            if (nameLen == 0)
            {
                return false;
            }
            // As in the LOAD trap: the name and the data are read in the KERNAL's banks.
            int dataBank = Peek(ZpDataBank);
            int nameBank = Peek(ZpFileNameBank);
            if (dataBank >= s_kernalBankConfigurations.Length || nameBank >= s_kernalBankConfigurations.Length)
            {
                return false;
            }
            string name = ReadFileNameInBank(nameBank, nameLen);

            // A = zero-page address of the start-of-memory pointer; X/Y = end + 1.
            int startPtr = _cpu.Registers.State.A;
            int start = Peek((uint)startPtr) | (Peek((uint)((startPtr + 1) & 0xFF)) << 8);
            int end = _cpu.Registers.State.X | (_cpu.Registers.State.Y << 8);
            if (end < start)
            {
                _iecBus.NoteShortcut(IecShortcut.Save, device, name, 0, "WRITE ERROR");
                ReturnFromKernal(KernalWriteError);
                return true;
            }

            // Build the on-disk PRG: 2-byte load address + the memory image.
            int bodyLen = end - start;
            byte[] file = new byte[bodyLen + 2];
            file[0] = (byte)(start & 0xFF);
            file[1] = (byte)((start >> 8) & 0xFF);
            for (int i = 0; i < bodyLen; i++)
            {
                file[2 + i] = PeekInKernalBank(dataBank, (start + i) & 0xFFFF);
            }

            // A read-only image (not IWritableDiskImage) returns false → WRITE ERROR,
            // matching a write-protected disk rather than silently succeeding.
            if (!drive.SaveFile(name, file))
            {
                _iecBus.NoteShortcut(IecShortcut.Save, device, name, 0, "WRITE ERROR");
                ReturnFromKernal(KernalWriteError);
                return true;
            }

            // The file went to the disk without a bit on the IEC bus: say so in the bus trace.
            _iecBus.NoteShortcut(IecShortcut.Save, device, name, bodyLen, string.Empty);

            Poke(ZpStatus, 0x00);
            ReturnFromKernal(errorCode: -1);
            return true;
        }

        // The file name of a LOAD or SAVE (FNADR, length given), read in the KERNAL bank it
        // lives in. BASIC 7.0 keeps its strings in RAM bank 1, so the name of LOAD"TEST",8,1
        // is not where the processor's present configuration looks: measured 2026-12-26 at
        // the $FFD5 trap, US KERNAL: configuration $00 (ROMs in), FNADR $FEFA, name bank
        // ($C7) 1, data bank ($C6) 0; read through the present configuration $FEFA gave $FF
        // bytes of the KERNAL ROM, and the trap answered FILE NOT FOUND.
        private string ReadFileNameInBank(int bank, int length)
        {
            int pointer = Peek(ZpFileNamePtr) | (Peek(ZpFileNamePtr + 1) << 8);
            StringBuilder name = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                name.Append((char)PeekInKernalBank(bank, (pointer + i) & 0xFFFF));
            }
            return name.ToString();
        }

        // Reads one byte the way the KERNAL's fetch routine does ($02A2 in common RAM, called
        // from $F7D0): the MMU configuration of the bank number is put in $FF00, the byte is
        // read, and the configuration is put back.
        private byte PeekInKernalBank(int bank, int address)
        {
            byte before = Peek(MmuConfigurationAddress);
            Poke(MmuConfigurationAddress, s_kernalBankConfigurations[bank]);
            byte value = Peek((uint)address);
            Poke(MmuConfigurationAddress, before);
            return value;
        }

        // Writes one byte the way the KERNAL's store routine does ($02AF in common RAM,
        // called from $F7DA): configuration of the bank number in, byte written, put back.
        private void PokeInKernalBank(int bank, int address, byte value)
        {
            byte before = Peek(MmuConfigurationAddress);
            Poke(MmuConfigurationAddress, s_kernalBankConfigurations[bank]);
            Poke((uint)address, value);
            Poke(MmuConfigurationAddress, before);
        }

        /// <summary>
        /// Finishes a trapped KERNAL call: sets the success / error result then emulates
        /// the routine's <c>RTS</c> so the caller resumes one byte past its <c>JSR</c>.
        /// </summary>
        /// <param name="errorCode">
        /// A KERNAL error code (carry set, A = code) when non-negative; a negative value
        /// signals success (carry clear, registers left as the caller set them).
        /// </param>
        private void ReturnFromKernal(int errorCode)
        {
            if (errorCode >= 0)
            {
                _cpu.Registers.State.C = true;            // carry set = error
                _cpu.Registers.State.A = (byte)errorCode;
            }
            else
            {
                _cpu.Registers.State.C = false;           // carry clear = success
            }

            // Emulate RTS: pull the 16-bit return address (lo, then hi) from the page-1
            // stack and resume one byte past it.
            byte sp = _cpu.Registers.State.SP;
            int lo = Peek((uint)(0x0100 | ((sp + 1) & 0xFF)));
            int hi = Peek((uint)(0x0100 | ((sp + 2) & 0xFF)));
            _cpu.Registers.State.SP = (byte)((sp + 2) & 0xFF);
            _cpu.Registers.State.PC = (ushort)(((hi << 8) | lo) + 1);
        }

        // A control port changed: push both ports' switch lines into CIA1's external-input masks.
        private void OnControlPortChanged(ControllerPort port)
        {
            ApplyJoystickMasks();
        }

        // Push the current joystick switch state into CIA1's external-input masks
        // (Port A = control port 2, Port B = control port 1).
        private void ApplyJoystickMasks()
        {
            // The mouse pulls the lines of its own port low as well (left button = FIRE,
            // right button = UP); with no mouse plugged in this is CommodoreControlPorts.Drive.
            _mouse.DriveControlPorts(_cia1, _controlPort1.State, _controlPort2.State);
        }

        // A mouse button (or a direction line in joystick mode) changed, or the mouse changed port.
        private void OnMouseLinesChanged(Commodore1351Mouse mouse)
        {
            ApplyJoystickMasks();
        }

        // Reflect the wired-OR bus CLK/DATA onto CIA2 port A inputs: PA6 = CLK in,
        // PA7 = DATA in. A line asserted (pulled low) reads back as 0, so clear that
        // mask bit; the other bits stay 1 so the port-A outputs read back unchanged.
        // Mirrors the C64 exactly.
        private void UpdateIecInputMask()
        {
            byte mask = 0xFF;
            if (_iecController.ClockIn)
            {
                mask &= unchecked((byte)~0x40);   // PA6 low
            }
            if (_iecController.DataIn)
            {
                mask &= unchecked((byte)~0x80);   // PA7 low
            }
            _cia2.SetPortAInputMask(mask);

            // ── Fast-serial (burst) input pins on CIA1 (Phase 4) ──
            // Present the bus onto CIA1's fast-serial input pins, gated by FSDIR exactly as the clean-room
            // reference's bus update: cnt = fsdir || srq, sp = fsdir || data (lines active-LOW, so a
            // released line reads as 1). When the C128 is TALKING burst (FSDIR=1) the input pins are
            // forced HIGH so the bus cannot clock CIA1's shift register; when LISTENING (FSDIR=0)
            // they follow the live bus. FLAG senses the SRQ clock and is not direction-gated.
            if (BurstFastSerialInputsEnabled)
            {
                if (BurstReceiveWholeByte)
                {
                    // Whole-byte RECEIVE: never clock CIA1's shift register from the bus (hold SP/CNT
                    // released). The byte arrives via DeliverFastSerialByte instead. FLAG still senses the
                    // SRQ edge (the drive drives it during its bit-level SEND — detection relies on that).
                    bool srqAssertedWb = _iecController.SrqIn;
                    _cia1.SetSpInput(true);
                    _cia1.SetCntInput(true);
                    _cia1.SetFlagInput(!srqAssertedWb);
                }
                else
                {
                    bool fsdir = FsDir;
                    bool dataAsserted = _iecController.DataIn;
                    bool srqAsserted = _iecController.SrqIn;
                    _cia1.SetSpInput(fsdir || !dataAsserted);
                    _cia1.SetCntInput(fsdir || !srqAsserted);
                    _cia1.SetFlagInput(!srqAsserted);
                }
            }
        }

        /// <summary>
        /// The C128 fast-serial DIRECTION line (FSDIR) — MMU Mode Configuration Register bit 3
        /// (clean-room reference: <c>FSDIR = bit 3 of the MMU MCR</c>). True when the C128 is
        /// the fast-serial TALKER.
        /// </summary>
        public bool FsDir => (_mmu.ModeConfigurationRegister() & McrFsDirBit) != 0;

        /// <summary>
        /// Re-derive the host's fast-serial bus contribution from CIA1's CNT/SP output pins, gated by
        /// FSDIR exactly as the clean-room reference's bus update: the C128 pulls SRQ only when (FSDIR &amp; CNT
        /// pin low) and DATA only when (FSDIR &amp; SP pin low); otherwise those fast lines are
        /// released (the slow CIA2 contribution to DATA is independent, on the other bus device).
        /// </summary>
        private void UpdateFastSerialOut()
        {
            if (!BurstFastSerialInputsEnabled)
            {
                return;
            }
            bool fsdir = FsDir;
            // Whole-byte mode: the fast capability/data bytes travel CIA-to-CIA (DeliverFastSerialByte),
            // so the fast SP/CNT pins must NOT drive the shared DATA/SRQ wires while a slow ATN command
            // is in progress — otherwise the fast DATA bit corrupts the concurrent slow command's DATA
            // sampling (the proven $48 TALK → $90 left-shift after the turnaround). Release the fast
            // lines whenever ATN is asserted; the slow command then owns DATA/CLK uncontested.
            if (BurstReceiveWholeByte && _iecController.AtnIn)
            {
                _iecFast.SetDataOut(false);
                _iecFast.SetSrq(false);
                return;
            }
            // ORDER MATTERS: each _iecFast setter settles the bus immediately, and the drive shifts
            // its receive register on the SRQ (CNT) edge sampling the CURRENT bus DATA. So present
            // DATA (the data bit) BEFORE SRQ (the clock) — otherwise the SRQ rising edge clocks the
            // drive while DATA still holds the PREVIOUS bit, and every received bit reads released
            // (=1) → the drive receives $FF instead of the real byte. Mirrors the drive-input
            // SP-before-CNT rule.
            _iecFast.SetDataOut(fsdir && !_hostSp);
            _iecFast.SetSrq(fsdir && !_hostCnt);
        }

        // ── ROM helpers (mirror the C64 machine) ──

        /// <summary>
        /// Builds a ROM-slot status entry: Resolved when bytes were supplied, Missing
        /// (and Required) when null — so the host can warn that the machine is running
        /// on an inert placeholder.
        /// </summary>
        /// <param name="slot">Slot id (basic-lo / basic-hi / kernal / chargen).</param>
        /// <param name="description">Human-readable slot description with accepted filenames.</param>
        /// <param name="data">The loaded ROM bytes, or null when the image was not found.</param>
        /// <returns>The slot result.</returns>
        private static RomSlotResult RomStatus(string slot, string description, byte[]? data)
        {
            if (data != null && data.Length > 0)
            {
                return new RomSlotResult(slot, RomSlotState.Resolved, required: true, description, null, data, null, "loaded");
            }

            return new RomSlotResult(slot, RomSlotState.Missing, required: true, description,
                null, System.Array.Empty<byte>(), null,
                "not found — drop the genuine Commodore C128 ROM into the C128 ROMs folder");
        }

        /// <summary>
        /// Resolves a ROM slot honouring a ROM Manager override (<c>roms.override.json</c>)
        /// and the canonical ROMs folder via <see cref="RomManager"/>, falling back to the
        /// legacy filename auto-load. Returns <c>null</c> when nothing is found (the machine
        /// then runs on an inert placeholder for that slot).
        /// </summary>
        /// <param name="slot">The ROM slot id (<c>basic-lo</c> / <c>basic-hi</c> / <c>kernal</c> / <c>chargen</c>).</param>
        /// <param name="candidateFilenames">Legacy candidate filenames for the fallback.</param>
        /// <returns>The ROM bytes, or <c>null</c>.</returns>
        private static byte[]? ResolveRom(string slot, params string[] candidateFilenames)
        {
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(C128Machine));
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, slot, StringComparison.OrdinalIgnoreCase)
                    && results[i].Data != null && results[i].Data.Length > 0)
                {
                    return results[i].Data;
                }
            }

            return AutoLoadRom(candidateFilenames);
        }

        private static byte[]? AutoLoadRom(params string[] candidateFilenames)
        {
            string romsRoot = RetroCorePaths.GetMachineHome("C128");
            if (TryLoadFirmwareByFilename(typeof(C128Machine), romsRoot, candidateFilenames,
                    out byte[] data, out _) && data.Length > 0)
            {
                return data;
            }
            return null;
        }

        private static byte[] Fit(byte[]? source, int size)
        {
            byte[] result = new byte[size];
            if (source != null)
            {
                int n = source.Length < size ? source.Length : size;
                System.Array.Copy(source, result, n);
            }
            return result;
        }

        // ── Bus construction ──

        /// <summary>
        /// All the constructed components the private instance constructor consumes —
        /// returned as a single record so banking can be declared fluently in
        /// <see cref="BuildComponents"/> (the chips must exist before the bus is built
        /// because the MMU drives the banking model and the I/O block is a bus device).
        /// </summary>
        private sealed class C128Components
        {
            public required SystemBus.SystemBus Bus { get; init; }
            public required PagedMemoryMapper PagedMemory { get; init; }
            public required CpuMOS6502 Cpu { get; init; }
            public required Mos6510CpuPort CpuPort { get; init; }
            public required C128ProcessorPortWindow CpuPortWindow { get; init; }
            public required MOS8722 Mmu { get; init; }
            public required MOS6569 Vic { get; init; }
            public required MOS8563 Vdc { get; init; }
            public required MOS6581 Sid { get; init; }
            public required MOS6526 Cia1 { get; init; }
            public required MOS6526 Cia2 { get; init; }
            public required C128IoBlock IoBlock { get; init; }
            public required byte[] CharGen { get; init; }

            /// <summary>The 4 KB buffer behind the CPU's $D000-$DFFF character-ROM window (a copy of the low half of <see cref="CharGen"/>).</summary>
            public required byte[] CharRomWindow { get; init; }

            /// <summary>The 4 KB Z80 BIOS image (visible to the Z80 at $0000-$0FFF); an inert all-zero placeholder when not supplied.</summary>
            public required byte[] Z80Bios { get; init; }

            /// <summary><see langword="true"/> when a real (non-placeholder) 4 KB Z80 BIOS image was supplied.</summary>
            public required bool Z80BiosAvailable { get; init; }

            /// <summary><see langword="true"/> when a real (non-placeholder) 16 KB C64-mode ROM was supplied and its overlays were installed.</summary>
            public required bool C64ModeAvailable { get; init; }
        }

        /// <summary>
        /// Compose the bus and chip set, declaring ALL banking + page relocation
        /// fluently through <see cref="MachineBuilder"/>. The MOS 8722 MMU implements
        /// <see cref="IBankController"/> / <see cref="IIoVisibilityController"/> /
        /// <see cref="IPageTranslator"/>, so its register writes drive the paged
        /// memory model with no post-Build glue.
        /// </summary>
        private static C128Components BuildComponents(byte[]? basicLoRom, byte[]? basicHiRom,
            byte[]? kernalRom, byte[]? charGenRom, byte[]? c64Rom, byte[]? z80BiosRom)
        {
            byte[] basicLo = Fit(basicLoRom, 0x4000);
            byte[] basicHi = Fit(basicHiRom, 0x4000);
            byte[] kernal = Fit(kernalRom, 0x4000);
            byte[] charGen = Fit(charGenRom, 0x2000);

            // ── Z80 BIOS (dual-CPU framework) ──
            // The 4 KB Z80 BIOS is visible to the Z80 at $0000-$0FFF. Fit to exactly
            // 4 KB; an all-zero placeholder when the (Commodore-copyright) image is
            // absent — the Z80 still runs (NOP stream), the framework mechanics are
            // exercised either way.
            bool z80BiosAvailable = z80BiosRom != null && z80BiosRom.Length > 0;
            byte[] z80Bios = Fit(z80BiosRom, 0x1000);

            // ── C64-mode (GO64) ROM split ──
            // The single 16 KB C64-mode image holds C64 BASIC V2 in the first 8 KB
            // (mapped at $A000-$BFFF) and the C64 KERNAL in the second 8 KB (mapped at
            // $E000-$FFFF) — exactly the two ROMs a real Commodore 64 carries. GO64
            // toggles these overlays in over the (forced all-RAM) native banking.
            bool c64ModeAvailable = c64Rom != null && c64Rom.Length >= 0x4000;
            byte[] c64Full = Fit(c64Rom, 0x4000);
            byte[] c64Basic = new byte[0x2000];
            byte[] c64Kernal = new byte[0x2000];
            System.Array.Copy(c64Full, 0x0000, c64Basic, 0, 0x2000);
            System.Array.Copy(c64Full, 0x2000, c64Kernal, 0, 0x2000);

            // ── Chips that participate in banking or the I/O block ──
            Mos6510CpuPort cpuPort = new Mos6510CpuPort();
            cpuPort.SetAddressRange(0x0000, 0x0001);

            MOS8722 mmu = new MOS8722();
            C128ProcessorPortWindow cpuPortWindow = new C128ProcessorPortWindow(cpuPort, mmu);
            mmu.SetMemBanks(2);   // 128 KB = 2 × 64 KB banks (native default)

            MOS6569 vic = new MOS6569(0xD000);
            MOS8563 vdc = new MOS8563(0xD600, version: DefaultVdcVersion);
            MOS6581 sid = new MOS6581(0xD400);
            MOS6526 cia1 = new MOS6526("CIA1");
            cia1.SetAddressRange(0xDC00, 0xDCFF);
            MOS6526 cia2 = new MOS6526("CIA2");
            cia2.SetAddressRange(0xDD00, 0xDDFF);

            // The TOD pins of both chips get the mains frequency. Without this a CIA counts a
            // tenth of a second for every 100 000 of its clocks, and with the 985 248 clocks a
            // second of this machine its clock then loses 1.5 seconds in every 100 (measured
            // 2026-12-27: 128.1 s on the clock of GEOS in 130.0 emulated seconds).
            cia1.SetTodPinRate((uint)PalClock, MainsHz);
            cia2.SetTodPinRate((uint)PalClock, MainsHz);

            C128IoBlock ioBlock = new C128IoBlock(vic, sid, mmu, vdc, cia1, cia2, charGen);

            // ── Memory map, declared fluently ──
            //
            // Base RAM is a flat 64 KB (priority 1). The ROM-or-RAM regions, page
            // relocation, gated I/O and the always-visible MMU window all sit on top
            // of it through the paged-memory model. No overlays, no hole-carving.
            //
            //   $0000-$0001  8502 on-chip port (device, highest-priority windowed I/O)
            //   $0000-$00FF  PAGE0 relocation window (zero page → MMU $D507/$D508)
            //   $0100-$01FF  PAGE1 relocation window (stack    → MMU $D509/$D50A)
            //   $4000-$7FFF  BASIC-LO ROM or RAM     (MMU CR bit 1)
            //   $8000-$BFFF  BASIC-HI ROM or RAM     (MMU CR bits 2-3)
            //   $C000-$FFFF  KERNAL  ROM or RAM      (MMU CR bits 4-5)
            //   $D000-$DFFF  I/O block (gated)       (MMU CR bit 0)
            //   $FF00-$FF04  MMU load-config window  (always visible — wins over KERNAL;
            //                RAM in C64 mode, see C128MmuWindow)
            MachineBuilder builder = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502);

            builder.Memory()
                // Banked base RAM: 128 KB = 2 × 64 KB blocks (priority 1). The CPU only
                // ever names $0000-$FFFF; the extra 64 KB block ($10000-$1FFFF) is reached
                // only through the MMU RAM-bank select (configuration-register bits 6-7)
                // + the page-0/1 block pointers. Installed slow-path so the paged mapper
                // sees it (the fast path would shadow the banking otherwise — the builder
                // promotes it to a slow-path RAM device automatically). Bank routing +
                // common-RAM windows are applied by the paged mapper via the MMU's
                // IRamBankController (SetRamBankController, wired below).
                .Ram(0x0000, 0x1FFFF, "RAM")

                // ROM-or-RAM regions — the MMU toggles ROM body vs transparent RAM live.
                .BankedRegion(MOS8722.RegionBasicLo, 0x4000, 0x7FFF).Rom(basicLo).OrRam().ControlledBy(mmu)
                .BankedRegion(MOS8722.RegionBasicHi, 0x8000, 0xBFFF).Rom(basicHi).OrRam().ControlledBy(mmu)
                // The KERNAL is a single 16 KB chip at $C000-$FFFF; its $C000 start maps
                // to ROM offset 0. The $D000-$DFFF I/O hole and the $FF00-$FF04 MMU
                // window are handled by higher-priority devices (gated I/O + windowed
                // I/O), so the ROM body can cover the whole $C000-$FFFF range here.
                .BankedRegion(MOS8722.RegionKernal, 0xC000, 0xFFFF).Rom(kernal).OrRam().ControlledBy(mmu)

                // Page relocation — zero page and the stack relocate via the MMU.
                .RelocatableRegion(MOS8722.RegionPage0, 0x0000, 0x00FF).ControlledBy(mmu)
                .RelocatableRegion(MOS8722.RegionPage1, 0x0100, 0x01FF).ControlledBy(mmu)

                // Gated I/O — the $D000-$DFFF I/O block answers only while the MMU has
                // I/O banked in (CR bit 0 = 0); otherwise it yields to ROM/RAM.
                .GatedIoRegion(ioBlock).ControlledBy(mmu, MOS8722.RegionIo)

                // Always-visible windows — the 8502 on-chip port at $00/$01 (RAM for the
                // Z80, see C128ProcessorPortWindow) and the
                // MMU load-config registers at $FF00-$FF04 (the latter wins over the
                // KERNAL ROM body at those five bytes through the paging priority).
                .AlwaysVisibleIo(cpuPortWindow, 0x0000, 0x0001)
                .AlwaysVisibleIo(new C128MmuWindow(mmu, ioBlock), 0xFF00, 0xFF04);

            SystemBus.SystemBus bus = builder.Build();
            PagedMemoryMapper pagedMemory = builder.PagedMemory
                ?? throw new InvalidOperationException("C128 banking build did not produce a PagedMemoryMapper.");

            // Wire the MMU as the RAM-bank selector so a plain base-RAM access lands in
            // the block chosen by configuration-register bits 6-7 (honouring the RCR
            // common-RAM windows). Without this the second 64 KB block is unreachable and
            // every bank-1 access aliases bank 0 — which is why C128 CP/M Plus (whose TPA
            // lives in RAM bank 1) rendered repeated-glyph garbage instead of reaching A>.
            pagedMemory.SetRamBankController(mmu);

            // The RAM under $D000-$DFFF is this same RAM: the I/O block reaches it through the
            // paged memory when C64 mode banks the I/O out (one RAM, not a copy in the block).
            ioBlock.AttachRam(pagedMemory, mmu);
            cpuPortWindow.AttachRam(pagedMemory);

            // ── C64-mode (GO64) ROM overlays — installed DISABLED ──
            // These TIER-0 overlays sit above EVERYTHING the paged model produces
            // (native RAM AND the always-visible $FF00-$FF04 MMU window), so when GO64
            // toggles them on the C64 BASIC / KERNAL are seen at $A000 / $E000 exactly
            // as on a real C64 — and the C64 KERNAL ROM correctly covers $FF00-$FF04
            // (there is no MMU window in C64 mode). They stay OFF in native mode, so the
            // C128's own banking is completely unaffected.
            bus.InstallOverlay(0xA000, 0xBFFF, c64Basic, readOnly: true, C64BasicOverlay, enabled: false);
            bus.InstallOverlay(0xE000, 0xFFFF, c64Kernal, readOnly: true, C64KernalOverlay, enabled: false);

            // ── Z80 BIOS overlay — installed DISABLED ──
            // A TIER-0 READ-ONLY overlay over $0000-$0FFF holding the 4 KB Z80 BIOS.
            // Enabled ONLY while the Z80 is the active CPU (SwitchActiveCpu), so the 8502
            // sees normal zero-page RAM there in native mode and the framework is
            // completely inert until $D505 bit 0 selects the Z80. Read-only → Z80 writes
            // to $0000-$0FFF fall through to the RAM underneath, not to the ROM.
            bus.InstallOverlay(0x0000, 0x0FFF, z80Bios, readOnly: true, Z80BiosOverlay, enabled: false);

            // ── Character-ROM window at $D000-$DFFF — installed DISABLED ──
            // A TIER-0 READ-ONLY overlay holding the low 4 KB of the 8 KB character ROM (the
            // C128 native character set — the same low 4 KB the VIC fetches, which renders the
            // 40-column text cleanly). Enabled by UpdateCharRomOverlay whenever the map selects
            // the char ROM in the $D000-$DFFF hole (I/O off + system ROM). This is what the
            // KERNAL reads to build the VDC 80-column font; without it the KERNAL ROM body
            // showed through and the copied font was garbage. Its own 4 KB buffer is copied so a
            // later ROM reload does not silently diverge (ROM reloads are cold, not live).
            byte[] charRomWindow = new byte[0x1000];
            System.Array.Copy(charGen, 0, charRomWindow, 0, System.Math.Min(0x1000, charGen.Length));
            bus.InstallOverlay(0xD000, 0xDFFF, charRomWindow, readOnly: true, CharRomOverlay, enabled: false);

            // ── Z80 colour-RAM alias at $1000-$13FF — installed DISABLED ──
            // A TIER-0 READ-WRITE overlay whose window IS the I/O block's 1 KB colour-RAM array, so
            // $1000-$13FF and $D800-$DBFF are the same physical bytes. Enabled by
            // UpdateZ80ColorRamOverlay only while the Z80 is active AND I/O is banked in (CR bit 0 =
            // 0) — the C128 Z80 memory map shows colour
            // RAM here, unlike the 8502. Read-WRITE because C128 CP/M's console de-interleave STORES
            // its screen-attribute scratch through this window; redirecting those writes to colour
            // RAM (instead of main RAM) is exactly what keeps them off the keyboard decode table at
            // $1290, so the keyboard decodes real characters instead of ^D.
            bus.InstallOverlay(0x1000, 0x13FF, ioBlock.ColorRam, readOnly: false, Z80ColorRamOverlay, enabled: false);

            CpuMOS6502 cpu = new CpuMOS6502(bus, CpuLevel6502.NMOS, new CpuOptions { Timing = CpuTiming.Accurate });

            return new C128Components
            {
                C64ModeAvailable = c64ModeAvailable,
                Bus = bus,
                PagedMemory = pagedMemory,
                Cpu = cpu,
                CpuPort = cpuPort,
                CpuPortWindow = cpuPortWindow,
                Mmu = mmu,
                Vic = vic,
                Vdc = vdc,
                Sid = sid,
                Cia1 = cia1,
                Cia2 = cia2,
                IoBlock = ioBlock,
                CharGen = charGen,
                CharRomWindow = charRomWindow,
                Z80Bios = z80Bios,
                Z80BiosAvailable = z80BiosAvailable,
            };
        }
    }
}
