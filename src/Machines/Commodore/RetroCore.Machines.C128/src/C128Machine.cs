//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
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
        XFactor = 2, YFactor = 2)]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "C128 BASIC / KERNAL / CHARGEN ROM images")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk images (.d64, .d71, .d81)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs (.prg)")]
    // Declarative ROM slots so the host ROM Manager lists + can override the (Commodore-copyright,
    // not-shipped) ROM images. The parameterless ctor resolves these via RomManager
    // (override-aware), falling back to the legacy filename auto-load.
    [MachineRom("basic-lo", Required = true,
        Description = "C128 BASIC LOW ROM (16 KB, mapped at $4000).",
        Files = new[] { "basic-4000-lo-part.bin" }, Sizes = new[] { 0x4000 })]
    [MachineRom("basic-hi", Required = true,
        Description = "C128 BASIC HIGH ROM (16 KB, mapped at $8000).",
        Files = new[] { "basic-8000-hi-part.bin" }, Sizes = new[] { 0x4000 })]
    [MachineRom("kernal", Required = true,
        Description = "C128 KERNAL/editor ROM (16 KB, mapped at $C000-$FFFF).",
        Files = new[] { "kernal.bin" }, Sizes = new[] { 0x4000 })]
    [MachineRom("chargen", Required = true,
        Description = "C128 character generator ROM (8 KB).",
        Files = new[] { "characters.bin" }, Sizes = new[] { 0x2000 })]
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
    // The C128's built-in C64-mode ROM: a single 16 KB image holding the C64 BASIC V2
    // (first 8 KB, mapped at $A000-$BFFF) and the C64 KERNAL (second 8 KB, mapped at
    // $E000-$FFFF). GO64 banks these in place of the C128 ROMs. Required only to boot
    // C64 mode — native mode does not use it — so it is not marked Required.
    [MachineRom("c64rom", Required = false,
        Description = "C128 built-in C64-mode ROM (16 KB = C64 BASIC at $A000 + C64 KERNAL at $E000).",
        Files = new[] { "c128_c64part.kernal.bin" }, Sizes = new[] { 0x4000 })]
    [MachineRom("z80bios", Required = false,
        Description = "C128 Z80 BIOS ROM (4 KB) — deferred CP/M support.",
        Files = new[] { "z80bios.bin" }, Sizes = new[] { 0x1000 })]
    public sealed class C128Machine : MachineBase, IGraphicsMachine, IMultiDisplayMachine,
        IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine,
        IProgramLoadable, IIecBusMachine, IIecTransportMachine, IPrinterMachine, IPrinterPortMachine,
        IConfigurableMachine, IMultiCpuDebugMachine, IScreenTextMachine
    {
        // PAL 8502 clock — identical to the PAL C64 VIC-II dot clock.
        private const float PalClock = 985_248.0f;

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
        // POLARITY (cross-checked against VICE src/c128/c128mmu.c): the $D505 read-back
        // decode prints "(mmu[5] & 1) ? \"8502\" : \"Z80\"" and the store handler does
        // "mmu_switch_cpu(value & 1)" where mmu_switch_cpu(0) selects the Z80 and any
        // non-zero selects the 6502. So bit 0 SET = 8502 active, bit 0 CLEAR = Z80.
        private CpuBase _activeCpu;

        // True while the Z80 is the active CPU (mirrors _activeCpu == _z80 for a cheap
        // hot-path test in Run() without a reference comparison every instruction).
        private bool _z80Active;

        // Tracks whether the $D000-$DFFF character-ROM overlay is currently enabled, so
        // UpdateCharRomOverlay only touches the bus + invalidates the paged dispatch cache
        // on an actual state flip (CP/M rewrites the configuration register on every bank switch).
        private bool _charRomOverlayEnabled;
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

        private readonly Mos6510CpuPort _cpuPort;   // the 8502 $00/$01 on-chip port
        private readonly MOS8722 _mmu;
        private readonly MOS6569 _vic;      // 40-column primary display
        private readonly MOS8563 _vdc;      // 80-column secondary display
        private readonly MOS6581 _sid;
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
        // stay at 1 MHz — see Run() for how the scheduler is ticked at half-rate.
        private bool _fast;

        // Half-cycle carry for the fast-mode scheduler. In fast mode the device
        // scheduler must advance one φ2 tick for every TWO CPU cycles; this holds the
        // fractional carry between ExecuteOne() batches so an odd cycle count never
        // drops or doubles a tick over time (keeps chip wall-rate identical to slow).
        private int _fastTickCarry;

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
        // the machine resets the 8502 into the C64 personality. (Cross-checked against
        // VICE src/c128/c128mmu.c mmu_update_config(): "if (mmu[5] & 0x40)
        // mmu_switch_to_c64mode()". Bit 6 SET = C64 mode, clear = C128 mode.)
        private const byte McrC64ModeBit = 0x40;

        // The switch that picks the character ROM (the character-rom option).
        private const string CharacterRomArg = "--character-rom=";

        // The 8722 configuration-register value that, in native mode, makes EVERY
        // ROM-or-RAM region transparent RAM while keeping the $D000-$DFFF I/O window
        // banked in (bit 0 = 0). In C64 mode the 8722 banking is bypassed and the C64
        // PLA decides via overlays on top of this all-RAM base — so the native paged
        // regions must all yield RAM. Value $3E = 0011_1110:
        //   bit0=0  I/O visible at $D000-$DFFF (the C64 I/O block lives here),
        //   bit1=1  $4000-$7FFF = RAM,
        //   bits2-3=11  $8000-$BFFF = RAM,
        //   bits4-5=11  $C000-$FFFF = RAM.
        // (Matches the C64-mode register value VICE forces — c128mmu.c
        // mmu_switch_to_c64mode forced-path "mmu[0] = 0x3e".)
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
        // visible at $0000-$0FFF (VICE src/c128/z80mem.c: mem_read_tab[0..1][0..0x0f]
        // = bios_read for the default Z80 config the reset selects). The 8502, by
        // contrast, sees normal zero-page RAM there. We model this with a TIER-0
        // read-only overlay over $0000-$0FFF that is ENABLED ONLY while the Z80 is the
        // active CPU and DISABLED while the 8502 runs. Read-only means Z80 WRITES to
        // $0000-$0FFF fall through to the RAM underneath — matching z80mem.c, where the
        // BIOS region's store handler targets RAM (z80_io_ram_bank0_store), not the ROM.
        private const string Z80BiosOverlay = "Z80_BIOS";

        // Overlay name for the character ROM in the $D000-$DFFF hole. On the C128 the
        // $D000-$DFFF window shows the CHARACTER ROM (not the KERNAL ROM body, and not
        // I/O) whenever I/O is banked out (CR bit 0 = 1) AND the high ROM region is the
        // system ROM (CR bits 4-5 = 00). This is exactly the config the KERNAL selects to
        // copy the 8563 (VDC) 80-column font out of the character ROM into VDC VRAM. Our
        // native map otherwise let the KERNAL ROM body show through that hole, so the font
        // copy read garbage and the VDC rendered a repeated-glyph mess. A TIER-0 read-only
        // overlay (wins over the paged KERNAL ROM) toggled by UpdateCharRomOverlay fixes it.
        // (Cross-checked against VICE c128mem.c: chargen_read is mapped at $D000-$DFFF for
        // the system-ROM-with-I/O-off configs; MMU.cs IsIoVisible already documents that the
        // window "is the character ROM (if the high ROM is banked in)".)
        private const string CharRomOverlay = "C128_CHARROM";

        // Overlay name for the VIC COLOUR RAM aliased into the Z80's $1000-$13FF window. On the
        // C128 the Z80 (CP/M) memory map — which is SEPARATE from the 8502's — shows the 1 KB VIC
        // colour RAM (normally at $D800-$DBFF) at $1000-$13FF whenever I/O is banked IN (CR bit 0 =
        // 0); with I/O banked out that range is ordinary main RAM. This is a Z80-ONLY aliasing —
        // the 8502 always sees main RAM there (its BASIC programs live at $1000+). Verified against
        // VICE z80mem.c (pages $10-$13: the odd z80mem configs, i.e. CR bit 0 = 0, use
        // colorram_read/colorram_store; the even configs use ram_read/ram_store) and reproduced on
        // MAME. WHY IT MATTERS: C128 CP/M's console horizontal-scroll de-interleave (Z80 BIOS
        // $0C0C→$0C2D LDIR, buffer-B dst=$1000) runs with I/O IN, so its scratch writes land in
        // colour RAM — harmless. Without this alias those writes hit main-RAM $1000-$13FF and stomp
        // the keyboard decode table at $1290 (CONIN reads $FD09=$1290 with I/O OUT = main RAM), so
        // every key decoded as ^D ($04, the screen-attribute fill). Toggled by
        // UpdateZ80ColorRamOverlay; the overlay window points at the SAME byte[] as the I/O block's
        // $D800 colour RAM, so the two addresses alias one another exactly as on hardware.
        private const string Z80ColorRamOverlay = "C128_Z80_COLORRAM";

        // MMU mode-configuration register ($D505) bit 0 — the CPU-select / /Z80EN line.
        // SET (1) = 8502 active, CLEAR (0) = Z80 active (VICE c128mmu.c, see _activeCpu
        // remarks). On a power-on/reset the MMU clears the MCR to 0, which on real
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

        // Error codes the KERNAL returns in A (carry set).
        private const byte KernalFileNotFound = 4;   // "FILE NOT FOUND"
        private const byte KernalWriteError = 5;     // "WRITE ERROR" (read-only / disk full)

        // IEC disk drives the machine exposes: device numbers 8..11 (a real C128 bus
        // addresses up to four drives). Unit 0 = device 8, unit 1 = device 9, etc.
        private const int FirstDriveDevice = 8;
        private const int DriveCount = 4;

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
        // glue is not duplicated. The C128-specific genuine-ROM lle1571 (CP/M over burst) is
        // wired through the bay's SpecialHooks (see InitIecBay): _lleAtUnit tracks the LLE
        // drive at a unit when one is attached (mount/query routes to it), and _burstLle
        // guards the CIA cross-wiring so a detached drive stops being fed. Both null in the
        // default four-1541 config, so the whole HLE path is untouched unless an lle1571 is
        // attached.
        private IecDriveBay _bay = null!;
        private bool _kernalTrapEnabled = true;
        private readonly Lle1571Drive?[] _lleAtUnit = new Lle1571Drive?[DriveCount];
        private Lle1571Drive? _burstLle;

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

            _cpuPort = components.CpuPort;
            _mmu = components.Mmu;
            _vic = components.Vic;
            _vdc = components.Vdc;
            _sid = components.Sid;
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
            _activeCpu = _cpu;            // native boot: the 8502 is the active CPU
            _z80Active = false;

            // C128 Z80 PORT I/O == memory-mapped I/O. The C128 Z80 reaches the VIC/CIA/SID/MMU via its
            // 16-bit IN/OUT (C) instructions, where BC is the FULL memory address of the chip (e.g. the
            // Z80 BIOS scans CIA1 with BC=$DC00/$DC01). So the Z80 port space must route straight to the
            // same memory the 8502 sees. The MachineBuilder defaults the bus to an 8-bit port mask
            // (which would truncate BC=$DC00 → $00); widen it to 16 bits and install a catch-all I/O
            // handler that forwards every port access to memory. The 8502 never issues port I/O, so this
            // is Z80-only in effect. Mirrors VICE z80mem.c's z80_io_* handlers.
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
            // C64 personality. (VICE c128mmu.c mmu_update_config(): bit 6 set →
            // mmu_switch_to_c64mode().) Subscribed AFTER the invalidate so the paged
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
            // cleanly at the following instruction boundary. (VICE c128mmu.c case 5:
            // mmu_switch_cpu(value & 1).)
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
            // The CAPS LOCK (ASCII/DIN) key is on bit 6 of the port. The KERNAL reads it at $C563
            // (LDA $01, AND #$40, EOR #$40, LSR, LSR, STA $D3), so 0 means down; a national KERNAL
            // takes its own key tables only then. The key is not on the host keyboard, so it stays up.
            _cpuPort.SetPin6(true);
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
            // chip keeps its 1 MHz φ2 wall-rate. (Cross-checked against VICE
            // src/c128/c128cpu.c — only the CPU speeds up; the VIC cannot fetch at
            // 2 MHz, which is why the 40-column display degrades in fast mode.)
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
                }
            };
            _cia1.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_B)
                {
                    // AND the matrix row sense in so a held key pulls its row bit low,
                    // while any line the editor is not strobing (and any joystick mask
                    // the CIA already applied) stays as the port would otherwise read.
                    value &= _keyboard.ReadKeyboardRow();
                }
            };

            // ── Joysticks ──
            // The two control ports on CIA1, wired as on the C64 (port 1 on Port B, port 2 on
            // Port A; see CommodoreControlPorts for the manual pages and the conflict in the C128
            // guide). CIA1 is on the bus whichever CPU runs, so the 8502 and the Z80 read the
            // same lines. A change pushes both ports' lines into the CIA.
            _controlPort1 = AddControllerPort(CommodoreControlPorts.Port1, OnControlPortChanged);
            _controlPort2 = AddControllerPort(CommodoreControlPorts.Port2, OnControlPortChanged);

            // ── VIC video memory fetch ──
            // The VIC reads its own 16 KB bank (selected by CIA2 port A, inverted).
            // The character ROM is mirrored into the VIC's view at $1000-$1FFF and
            // $9000-$9FFF; everything else is the DRAM underneath. The colour nibble
            // (bits 8-11) comes from the colour RAM, indexed by the low 10 bits.
            _vic.SetMemoryFetcher(VicFetch);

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
            _cia2.OnInterruptChanged += asserted => SetCpuIrq(IrqType.NMI, asserted);

            // ── Device scheduler ──
            // Every I/O chip is φ2-clocked at the 8502 rate; register them at interval
            // 1 and pump the scheduler from Run(). BOTH displays (VIC + VDC) are
            // registered so each renders its own frames.
            EnableDeviceScheduler(PalClock);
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

            // Any attached LLE-1571 drive contributes its own 6502. Unit index
            // 0..3 maps to IEC device number 8..11, so the name is drive8..11.
            for (int unit = 0; unit < DriveCount; unit++)
            {
                Lle1571Drive? drive = _lleAtUnit[unit];
                if (drive == null) continue;
                int deviceNumber = 8 + unit;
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

        /// <summary>
        /// The C128 standard keyboard matrix — call <see cref="IInputMachine.KeyDown"/> /
        /// <see cref="IInputMachine.KeyUp"/> on the machine, or drive it directly.
        /// </summary>
        public C128KeyboardMatrix Keyboard => _keyboard;

        /// <summary>The first HLE disk drive (device 8) serving <c>LOAD</c> requests (diagnostic / test access).</summary>
        public IECDiskDrive Drive => _bay.Drives[0];

        /// <summary>The IEC serial bus the CIA2 controller drives (diagnostic / test access).</summary>
        public IECBus IecBus => _iecBus;

        /// <summary>The genuine-ROM LLE 1571 wired for burst fast-serial, or <c>null</c> when none is attached (diagnostic / test access — e.g. sampling the drive 6502 PC during CP/M boot).</summary>
        public Lle1571Drive? BurstLleDrive => _burstLle;

        /// <summary>The 80-column VDC (MOS8563) — diagnostic / test access (e.g. dumping the CP/M screen).</summary>
        public MOS8563 Vdc => _vdc;

        /// <summary>CIA1 ($DC00) — keyboard/joystick + the fast-serial (burst) SP/CNT pins (diagnostic / test access).</summary>
        public MOS6526 Cia1 => _cia1;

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

            switch (key)
            {
                case HostKey.PageUp:
                    // RESTORE — not a matrix key; it is wired straight to the CPU NMI
                    // line (RUN/STOP + RESTORE warm-starts BASIC), exactly as on the C64.
                    _cpu.RaiseInterrupt(IrqType.NMI);
                    break;
                case HostKey.RightAlt:
                    // Right Alt is AltGr. On Windows AltGr also injects a LeftCtrl,
                    // which would make Ctrl+key (a colour change) instead of the AltGr
                    // character — drop that spurious Ctrl from the matrix immediately.
                    _keyboard.ForceKeyUp(HostKey.LeftCtrl);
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

            _keyboard.KeyUp(key);
        }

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

            // Power-on / reset drops back to 1 MHz. SetFastMode is a no-op when already
            // slow; force the flag + carry + clock back to the 1 MHz baseline so a warm
            // reset out of fast mode never strands the CPU at 2 MHz. (The I/O block's
            // own Reset also clears its latched $D030 and would raise the event, but the
            // machine may reset without re-resetting the block, so do it here too.)
            _fast = false;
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
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <c>--column</c> is given an unknown value, or when the character ROM chosen with <c>--character-rom</c> is not in the ROMs folder.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null)
            {
                return;
            }
            string? characterRom = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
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

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            int throttleAcc = 0;
            const int ThrottleBatchSize = 30000;
            while (executed < maxInstructions && !StopRequested)
            {
                // ── Dual-CPU dispatch ──
                // Tick ONLY the active CPU; the inactive one is frozen (its PC / cycle
                // counters never advance). _z80Active is set by CheckCpuSelect from the
                // MMU $D505 bit-0 line, so a mid-run write to $D505 swaps the executing
                // CPU on this very next step.
                if (_z80Active)
                {
                    int z80Cycles = _z80.ExecuteOne();
                    if (DeviceScheduler != null)
                    {
                        // The Z80's rate relative to the φ2 chips (CIA1 / CIA2 / SID / VIC / VDC) depends on
                        // the system clock, EXACTLY like the 8502 fast path below — it is NOT always 2:1:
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

                    throttleAcc += z80Cycles;
                    if (throttleAcc >= ThrottleBatchSize)
                    {
                        _z80.DelayClockSpeedTicks(throttleAcc);
                        throttleAcc = 0;
                    }

                    executed++;
                    continue;
                }

                int cycles = _cpu.ExecuteOne();

                // Advance every φ2-clocked chip (VIC / VDC / SID / CIA1 / CIA2) through
                // the ONE device scheduler.
                //
                // SLOW (1 MHz): one chip tick per CPU cycle — today's exact behaviour.
                //
                // FAST (2 MHz): the 8502 runs at twice the φ2 rate, but the chips do
                // NOT speed up. So advance the scheduler ONE tick per TWO CPU cycles,
                // carrying any odd cycle into the next batch (_fastTickCarry) so the
                // chip wall-rate is identical whether fast or slow. Net effect: over a
                // given number of CPU cycles the chips see HALF as many ticks in fast
                // mode, exactly cancelling the doubled instruction rate so SID / CIA
                // timers / VDC keep the same real-time cadence.
                if (DeviceScheduler != null)
                {
                    int ticks;
                    if (_fast)
                    {
                        int total = _fastTickCarry + cycles;
                        ticks = total >> 1;          // floor(total / 2)
                        _fastTickCarry = total & 1;  // remember the odd half-cycle
                    }
                    else
                    {
                        ticks = cycles;
                    }

                    for (int c = 0; c < ticks; c++)
                    {
                        // The IEC bus is a registered scheduler device now, so this one call
                        // clocks it alongside the φ2 chips, in registration order.
                        DeviceScheduler.ProcessTick();
                    }
                }

                // The VIC stalls the CPU on a Bad Line (BA → RDY) — but ONLY at 1 MHz.
                // RDY semantics: HIGH (true) = CPU runs, LOW (false) = CPU frozen.
                // In 2 MHz FAST mode the VIC-IIe cannot fetch, so it does not steal CPU
                // cycles (VICE: badline DMA is skipped while vicii.fastmode != 0) — keep
                // RDY HIGH so the CPU never freezes. At 1 MHz, RDY follows the VIC: it
                // drops on a Bad Line (BaActive) to stall the CPU for the fetch.
                _cpu.SetRdy(_fast || !_vic.BaActive);

                throttleAcc += cycles;
                if (throttleAcc >= ThrottleBatchSize)
                {
                    _cpu.DelayClockSpeedTicks(throttleAcc);
                    throttleAcc = 0;
                }

                executed++;
            }
            EnterStopped();
            return executed;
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
            return true;
        }

        // ── Internal helpers ──

        /// <summary>
        /// Apply (or clear) 2 MHz FAST mode in response to a VIC-IIe <c>$D030</c> bit-0
        /// change. Sets the CPU throttle clock to ~2× (so the host paces twice as many
        /// instructions per wall-second) and lets <see cref="Run"/> halve the
        /// device-scheduler tick rate so the chips keep their 1 MHz φ2 cadence.
        /// </summary>
        /// <param name="fast"><see langword="true"/> for ~2 MHz, <see langword="false"/> for ~1 MHz.</param>
        private void SetFastMode(bool fast)
        {
            if (fast == _fast)
            {
                return;
            }

            _fast = fast;
            // Reset the half-cycle carry on any transition so a stale odd cycle from a
            // previous fast burst cannot leak across the mode change.
            _fastTickCarry = 0;
            // Re-pace the throttle: 2 MHz target while fast, 1 MHz (PAL φ2) otherwise.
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
        /// VICE models the same thing as a COUNT rather than a mask — <c>interrupt_set_irq</c>
        /// keeps <c>pending_int[int_num]</c> per source and only clears the global IRQ when
        /// <c>--nirq == 0</c> (<c>src/interrupt.h</c>). A mask is the same idea written for the
        /// handful of fixed sources this machine has; nothing is ported, only the behaviour of
        /// the real wired-OR reproduced.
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
                SetCpuIrq(IrqType.IRQ, nowAsserted);
            }
        }

        private void SetCpuIrq(IrqType type, bool asserted)
        {
            // The C128 IRQ/NMI line is SHARED by both CPUs. VICE models it with a single
            // interrupt_cpu_status_t that both the 6502 main loop AND z80_mainloop consult, so whichever
            // core is currently clocked services the request. Only the ACTIVE CPU is ticked in our Run
            // loop, so raise/clear the interrupt on BOTH cores: the 8502 takes it in native mode, and the
            // Z80 takes it in CP/M mode. This is REQUIRED for the CP/M keyboard: at the A> prompt the Z80
            // is active with interrupts enabled in IM 2, and its CP/M BIOS scans the keyboard from the
            // periodic IRQ handler — routing the CIA1 IRQ only to the idle 8502 (the old behaviour) meant
            // the scan never ran and no key ever registered. Native operation is unaffected: the un-ticked
            // Z80 merely latches a pending flag it never services (and IFF1 stays clear) until CP/M runs.
            if (type == IrqType.NMI)
            {
                if (asserted)
                {
                    _cpu.RaiseInterrupt(IrqType.NMI);
                    _z80.SetNMI();          // Z80 NMI is edge-latched — no level de-assert needed.
                }
                else
                {
                    _cpu.ClearInterrupt(IrqType.NMI);
                }
            }
            else
            {
                if (asserted)
                {
                    _cpu.RaiseInterrupt(type);
                    // In IM 2 on the C128 the data bus reads 0 during the Z80 interrupt-ack cycle (VICE
                    // forms the vector from reg_i<<8), so present 0x00, NOT the open-bus 0xFF default.
                    _z80.SetINT(0x00);
                }
                else
                {
                    _cpu.ClearInterrupt(type);
                    _z80.ClearINT();
                }
            }
        }

        /// <summary>
        /// GO64 detection — invoked on every MMU register write. When the machine is
        /// still in native mode and the MMU mode-configuration register ($D505) has its
        /// C64-mode bit (bit 6) set, the C128 KERNAL has requested GO64; switch into the
        /// C64 personality and cold-reset the 8502.
        /// </summary>
        /// <remarks>
        /// Cross-checked against VICE <c>src/c128/c128mmu.c</c> <c>mmu_update_config()</c>:
        /// "if (mmu[5] &amp; 0x40) mmu_switch_to_c64mode()". We only act on the native→C64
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
        /// Cross-checked against VICE <c>src/c128/c128mmu.c</c>: the $D505 store handler
        /// runs <c>mmu_switch_cpu(value &amp; 1)</c> (case 5) and the read-back decode
        /// prints <c>(mmu[5] &amp; 1) ? "8502" : "Z80"</c>; <c>mmu_switch_cpu(0)</c>
        /// selects the Z80, any non-zero selects the 6502. While in C64 (GO64) mode the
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
        /// Mirrors VICE <c>z80mem.c</c> pages <c>$10-$13</c>: the odd Z80 memory configs (those with
        /// configuration-register bit 0 = 0) map <c>colorram_read</c>/<c>colorram_store</c>; the even
        /// configs map <c>ram_read</c>/<c>ram_store</c>. Re-evaluated on every CPU switch, on reset,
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
        /// map), enable the C64-mode ROM overlays through the PLA, then cold-reset the
        /// 8502 so it fetches the C64 KERNAL reset vector and runs the C64 power-on.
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

            // Evaluate the C64 banking for the current 8502 port lines + enable the
            // overlays / set the I/O-block mode.
            ApplyC64Banking();

            // Cold-reset the 8502 into the C64 personality: reset the CPU (clears
            // latches) then raise RESET so the first ExecuteOne services it and fetches
            // the C64 KERNAL reset vector at $FFFC. The C64 power-on (RAMTAS / IOINIT /
            // CINT / BASIC cold start) then prints the banner — exactly as on a C64.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);

            // A real GO64 reset clears the on-chip port to its power-on direction/value;
            // re-apply C64 banking so the overlays reflect the reset port state.
            ApplyC64Banking();

            // Native-mode char-ROM window must yield in C64 mode — the C64 PLA + the I/O block's
            // own CharGen mode own $D000-$DFFF there. UpdateCharRomOverlay disables it (mode is now C64).
            UpdateCharRomOverlay();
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
        /// VICE makes the window a per-machine option rather than a constant
        /// (<c>vicii_set_chargen_addr_options(mask, value)</c>) and its C128 picks per mode
        /// (<c>src/c128/c128mem.c</c>, <c>mem_update_config</c>):
        ///  - C64 mode: mask $7000, value $1000 — the familiar C64 shadow.
        ///  - native mode, CHAREN set: mask $FFFF value $FFFF, a pair that can never match, so
        ///    there is NO character-ROM shadow at all and the VIC sees plain DRAM.
        ///  - native mode, CHAREN clear: the narrower mask $3000, value $1000.
        ///
        /// That is the behaviour reproduced here. Nothing is ported; only the rule is the same.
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

        private ushort VicFetch(ushort vicAddress)
        {
            int full = (_vicBankBase | (vicAddress & 0x3FFF)) & 0xFFFF;

            byte data;
            if (IsCharGenWindow(full))
            {
                data = _charGen[full & 0x0FFF];
            }
            else if (full >= 0xD000 && full <= 0xDFFF)
            {
                data = _ioBlock.UnderRam[full & 0x0FFF];
            }
            else
            {
                data = _pagedMemory.ReadVideoByte((uint)full);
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
            IecDriveBay.SpecialHooks hooks = new IecDriveBay.SpecialHooks
            {
                OnAttachSpecial = AttachLleSpecial,
                OnDetachUnit = DetachLleUnit,
                IsSpecialUnit = unit => _lleAtUnit[unit] != null,
                MountSpecialUnit = MountLleUnit,
                MountSpecialStream = MountLleStream,
                UnmountSpecialUnit = UnmountLleUnit,
            };
            // The C128 supports the full catalogue: HLE 1541/1571/1581, the genuine 1571 (lle1571 for
            // CP/M over burst), the directory floppy and MPS printers.
            _bay = new IecDriveBay(
                _iecBus, FirstDriveDevice, DriveCount, DriveSlotId,
                "Commodore disk drives (devices 8-11)", new[] { ".d64", ".d71", ".d81" },
                () => IecDeviceFactory.Catalogue, OnIecChanged, () => PrintersChanged?.Invoke(), hooks);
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

        // ── LLE 1571 (genuine-ROM, CP/M over burst) — the C128's IecDriveBay special hooks ──

        /// <summary>Load a <c>.d64</c>/<c>.d71</c> image FILE into the LLE 1571 at <paramref name="unit"/>.</summary>
        /// <param name="unit">The drive unit the LLE drive sits on.</param>
        /// <param name="path">The image path.</param>
        /// <returns><c>true</c> when the image was read and mounted (the bay records the name/size).</returns>
        private bool MountLleUnit(int unit, string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                _lleAtUnit[unit]!.MountD64(new CbmDiskImage(bytes, path));
                RaiseStorageChanged();
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Load image BYTES into the LLE 1571 at <paramref name="unit"/> (the stream-mount path).</summary>
        /// <param name="unit">The drive unit the LLE drive sits on.</param>
        /// <param name="bytes">The image bytes.</param>
        /// <param name="name">Display name (recorded by the bay).</param>
        /// <returns><c>true</c> when mounted.</returns>
        private bool MountLleStream(int unit, byte[] bytes, string name)
        {
            _lleAtUnit[unit]!.MountD64(new CbmDiskImage(bytes));
            return true;
        }

        /// <summary>Eject the GCR disk from the LLE 1571 at <paramref name="unit"/>.</summary>
        /// <param name="unit">The drive unit the LLE drive sits on.</param>
        /// <returns><c>true</c> when ejected.</returns>
        private bool UnmountLleUnit(int unit)
        {
            _lleAtUnit[unit]!.MountDisk(null);
            RaiseStorageChanged();
            return true;
        }

        /// <summary>Notify hosts and mark the persisted IEC map dirty after an attach/detach.</summary>
        private void OnIecChanged()
        {
            RaiseStorageChanged();
            MarkPersistentStateDirty();
        }

        /// <summary>
        /// Bay <see cref="IecDriveBay.SpecialHooks.OnAttachSpecial"/>: wire a genuine-ROM 1571 (CP/M
        /// over burst) when one is attached. The bay has already swapped the device onto the bus for
        /// <paramref name="unit"/> and reset that unit's metadata; a plain HLE drive is left to the
        /// bay (returns <c>false</c>).
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number (8..11).</param>
        /// <param name="device">The freshly constructed device now on the bus.</param>
        /// <param name="info">The kind descriptor.</param>
        /// <param name="unit">The drive-bay unit index.</param>
        /// <returns><c>true</c> when an LLE drive was wired; <c>false</c> for a plain HLE drive.</returns>
        private bool AttachLleSpecial(int deviceNumber, IECDevice device, IecDeviceKindInfo info, int unit)
        {
            if (device is Lle1571Drive lle)
            {
                _lleAtUnit[unit] = lle;
                WireLleBurst(lle);
                // The boot posture changed (Z80-first, trap off) — re-enter the authentic CP/M
                // power-on so machine.run starts from the right state.
                Reset();
                return true;
            }

            // A plain HLE drive replacing a previously-LLE unit: clear the LLE marker and let the
            // bay track the HLE drive.
            _lleAtUnit[unit] = null;
            return false;
        }

        /// <summary>
        /// Bay <see cref="IecDriveBay.SpecialHooks.OnDetachUnit"/>: unwind the LLE / burst state when a
        /// unit is detached back to a default HLE 1541 (the bay has already put a fresh HLE drive on
        /// the bus). Restores the default non-burst, 8502-first, HLE-trap boot posture.
        /// </summary>
        /// <param name="deviceNumber">The device number detached (8..11).</param>
        /// <param name="unit">The drive-bay unit index.</param>
        private void DetachLleUnit(int deviceNumber, int unit)
        {
            if (_lleAtUnit[unit] == null)
            {
                return;
            }
            if (_burstLle == _lleAtUnit[unit])
            {
                _burstLle = null;
            }
            _lleAtUnit[unit] = null;
            BurstFastSerialInputsEnabled = false;
            BurstReceiveWholeByte = false;
            KernalTrapEnabled = true;
            Z80FirstBoot = false;
            Reset();
        }

        /// <summary>
        /// Reproduce the validated C128 CP/M burst wiring for an attached genuine-ROM
        /// 1571: the whole-byte CIA1↔drive-CIA fast-serial cross-feed, the burst flags,
        /// and the authentic Z80-first boot with the HLE KERNAL trap disabled.
        /// </summary>
        /// <param name="lle">The genuine-ROM 1571 drive to wire.</param>
        private void WireLleBurst(Lle1571Drive lle)
        {
            BurstFastSerialInputsEnabled = true;
            BurstReceiveWholeByte = true;
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            Z80FirstBoot = true;
            KernalTrapEnabled = false;
            _burstLle = lle;

            // Host CIA1 SDR write → drive CIA, only while FSDIR routes host→drive. Guarded
            // by _burstLle so a later detach stops feeding the (removed) drive.
            _cia1.OnSdrWrite += b =>
            {
                if (_burstLle == lle && FsDir)
                {
                    lle.Cia.DeliverFastSerialByte(b);
                }
            };
            // Drive CIA SDR write → host CIA1 (the burst bytes the drive streams back).
            lle.Cia.OnSdrWrite += b =>
            {
                if (_burstLle == lle)
                {
                    _cia1.DeliverFastSerialByte(b);
                }
            };
        }

        /// <inheritdoc/>
        // The C128 supports the full catalogue: HLE drives 1541/1571/1581, the genuine
        // 1571 (lle1571, for CP/M over burst), the directory floppy, and MPS printers.
        IReadOnlyList<IecDeviceKindInfo> IIecBusMachine.AvailableIecKinds => _bay.AvailableIecKinds;

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceSlotInfo> IIecBusMachine.IecDevices => _bay.IecDevices;

        /// <inheritdoc/>
        bool IIecBusMachine.AttachIecDevice(int deviceNumber, string kindId) => _bay.AttachIecDevice(deviceNumber, kindId);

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
        /// empty drive, and the verify path decline so the real KERNAL handles them. On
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

            // Build the PETSCII filename from FNADR / FNLEN.
            int nameLen = Peek(ZpFileNameLen);
            int namePtr = Peek(ZpFileNamePtr) | (Peek(ZpFileNamePtr + 1) << 8);
            StringBuilder sb = new StringBuilder(nameLen);
            for (int i = 0; i < nameLen; i++)
            {
                sb.Append((char)Peek((uint)((namePtr + i) & 0xFFFF)));
            }
            string name = sb.ToString();

            int secondary = Peek(ZpSecondaryAddr);

            // Fetch the file: "$" (or "$..." patterns) returns the directory program,
            // any other name returns that file. Both carry a 2-byte load-address header.
            byte[]? file;
            if (name.Length == 0)
            {
                file = null;                       // LOAD"",8 — missing name, error
            }
            else if (name[0] == '$')
            {
                file = drive.GetDirectoryProgram();
            }
            else
            {
                file = drive.GetFile(name);
            }

            if (file == null || file.Length < 2)
            {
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
                Poke((uint)((start + i) & 0xFFFF), file[2 + i]);
            }
            int end = (start + bodyLen) & 0xFFFF;

            // The file went into memory without a bit on the IEC bus: say so in the bus trace,
            // which would otherwise show a LOAD that did nothing on the bus.
            _iecBus.NoteBusSkipped(device, name, bodyLen);

            // KERNAL LOAD returns the end address (one past the last byte) in X/Y and
            // $AE/$AF, with STATUS clear and carry clear for success.
            Poke(ZpLoadEnd, (byte)(end & 0xFF));
            Poke(ZpLoadEnd + 1, (byte)((end >> 8) & 0xFF));
            Poke(ZpStatus, 0x00);
            _cpu.Registers.State.X = (byte)(end & 0xFF);
            _cpu.Registers.State.Y = (byte)((end >> 8) & 0xFF);
            ReturnFromKernal(errorCode: -1);
            return true;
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
            int namePtr = Peek(ZpFileNamePtr) | (Peek(ZpFileNamePtr + 1) << 8);
            StringBuilder sb = new StringBuilder(nameLen);
            for (int i = 0; i < nameLen; i++)
            {
                sb.Append((char)Peek((uint)((namePtr + i) & 0xFFFF)));
            }
            string name = sb.ToString();

            // A = zero-page address of the start-of-memory pointer; X/Y = end + 1.
            int startPtr = _cpu.Registers.State.A;
            int start = Peek((uint)startPtr) | (Peek((uint)((startPtr + 1) & 0xFF)) << 8);
            int end = _cpu.Registers.State.X | (_cpu.Registers.State.Y << 8);
            if (end < start)
            {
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
                file[2 + i] = Peek((uint)((start + i) & 0xFFFF));
            }

            // A read-only image (not IWritableDiskImage) returns false → WRITE ERROR,
            // matching a write-protected disk rather than silently succeeding.
            if (!drive.SaveFile(name, file))
            {
                ReturnFromKernal(KernalWriteError);
                return true;
            }

            Poke(ZpStatus, 0x00);
            ReturnFromKernal(errorCode: -1);
            return true;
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
            CommodoreControlPorts.Drive(_cia1, _controlPort1.State, _controlPort2.State);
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
            mmu.SetMemBanks(2);   // 128 KB = 2 × 64 KB banks (native default)

            MOS6569 vic = new MOS6569(0xD000);
            MOS8563 vdc = new MOS8563(0xD600);
            MOS6581 sid = new MOS6581(0xD400);
            MOS6526 cia1 = new MOS6526("CIA1");
            cia1.SetAddressRange(0xDC00, 0xDCFF);
            MOS6526 cia2 = new MOS6526("CIA2");
            cia2.SetAddressRange(0xDD00, 0xDDFF);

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
            //   $FF00-$FF04  MMU load-config window  (always visible — wins over KERNAL)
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

                // Always-visible windows — the 8502 on-chip port at $00/$01 and the
                // MMU load-config registers at $FF00-$FF04 (the latter wins over the
                // KERNAL ROM body at those five bytes through the paging priority).
                .AlwaysVisibleIo(cpuPort, 0x0000, 0x0001)
                .AlwaysVisibleIo(mmu, 0xFF00, 0xFF04);

            SystemBus.SystemBus bus = builder.Build();
            PagedMemoryMapper pagedMemory = builder.PagedMemory
                ?? throw new InvalidOperationException("C128 banking build did not produce a PagedMemoryMapper.");

            // Wire the MMU as the RAM-bank selector so a plain base-RAM access lands in
            // the block chosen by configuration-register bits 6-7 (honouring the RCR
            // common-RAM windows). Without this the second 64 KB block is unreachable and
            // every bank-1 access aliases bank 0 — which is why C128 CP/M Plus (whose TPA
            // lives in RAM bank 1) rendered repeated-glyph garbage instead of reaching A>.
            pagedMemory.SetRamBankController(mmu);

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
            // to $0000-$0FFF fall through to the RAM underneath (matches VICE z80mem.c
            // where the BIOS region's store handler targets RAM, not the ROM).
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
            // 0) — the C128 Z80 memory map (VICE z80mem.c pages $10-$13, odd configs) shows colour
            // RAM here, unlike the 8502. Read-WRITE because C128 CP/M's console de-interleave STORES
            // its screen-attribute scratch through this window; redirecting those writes to colour
            // RAM (instead of main RAM) is exactly what keeps them off the keyboard decode table at
            // $1290, so the keyboard decodes real characters instead of ^D.
            bus.InstallOverlay(0x1000, 0x13FF, ioBlock.ColorRam, readOnly: false, Z80ColorRamOverlay, enabled: false);

            CpuMOS6502 cpu = new CpuMOS6502(bus);

            return new C128Components
            {
                C64ModeAvailable = c64ModeAvailable,
                Bus = bus,
                PagedMemory = pagedMemory,
                Cpu = cpu,
                CpuPort = cpuPort,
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
