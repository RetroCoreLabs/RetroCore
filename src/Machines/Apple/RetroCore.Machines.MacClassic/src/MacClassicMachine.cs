//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Chips.Apple.Keyboard;
using RetroCore.Chips.Apple.RTC;
using RetroCore.Chips.Apple.SCSI;
using RetroCore.Chips.Apple.Video;
using RetroCore.Chips.Apple.FDD.SWIM;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Apple;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.MacClassic.Sound;
using RetroCore.SystemBus;

// References:
//   * Inside Macintosh, Volume III, Chapter 9 — "The Keyboard"
//   * MAME Mac128 emulator — https://github.com/mamedev/mame/blob/master/src/mame/apple/mac128.cpp
//   * umac emulator — https://github.com/evansm7/umac
//   * Bigmessowires Plus ROM listing — https://www.bigmessowires.com/rom-adapter/plus-rom-listing.asm
//
//   Mac 128/512: https://en.wikipedia.org/wiki/Macintosh_128K
//   Mac Plus:    https://en.wikipedia.org/wiki/Macintosh_Plus
//   Mac SE:      https://en.wikipedia.org/wiki/Macintosh_SE

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// How the compact Mac's floppy is served: the two values of the <c>floppy</c> machine option.
    /// </summary>
    public enum MacFloppyMode
    {
        /// <summary>
        /// The ROM as Apple shipped it drives the emulated floppy chip
        /// (<see cref="SWIM1Controller"/>): its own .Sony driver selects the drive, measures
        /// the spindle speed, steps the head and reads the GCR bytes the chip serves from the
        /// mounted image at real drive speed. Option value <c>chip</c>. The default.
        /// </summary>
        EmulatedChip,

        /// <summary>
        /// The ROM is patched at load (<see cref="CompactMacFloppyDriverRomPatch"/>): its .Sony
        /// driver is replaced by a small driver that hands each request to the host by writing
        /// one byte to <see cref="HostFloppyDriver"/>'s call address, and the host copies the
        /// sectors straight from the disk image. No chip involved; fast. Option value
        /// <c>patched-rom</c>.
        /// </summary>
        PatchedRom
    }

    /// <summary>
    /// Apple Macintosh model variant selector.
    /// </summary>
    public enum MacClassicModel
    {
        /// <summary>Macintosh 128K — 68000 @ 7.8 MHz, 128 KB RAM, no SCSI.</summary>
        Mac128,
        /// <summary>Macintosh 512K — 68000 @ 7.8 MHz, 512 KB RAM, no SCSI.</summary>
        Mac512,
        /// <summary>Macintosh Plus — 68000 @ 7.8 MHz, up to 4 MB RAM, NCR5380 SCSI, double-sided 800K floppy.</summary>
        MacPlus,
        /// <summary>Macintosh SE — 68000 @ 7.8 MHz, up to 4 MB RAM, NCR5380 SCSI, expansion slot, write-clears-overlay.</summary>
        MacSE
    }

    /*
      MEMORY MAP Mac 128/512

        |----------------|------------|------------|---------------------------------------------------------------------|
        | Address start  |Address End | Name       | Comment                                                             |
        |----------------|------------|------------|---------------------------------------------------------------------|
        | 0x00_0000      | 0x3F_FFFF  | RAM/ROM    | When Overlay mode is on, ROM is also available at 0x00              |
        | 0x40_0000      | 0x4F_FFFF  | ROM        | ROM is always available at this address                             |
        | 0x60_0000      | 0x6F_FFFF  | RAM        | (Mirror of RAM starting at 0x00)                                    |
        | 0x70_0000      | 0x7F_FFFF  |            | (unused)                                                            |
        | 0x80_0000      | 0x9F_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Read              |
        | 0xA0_0000      | 0xBF_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Write             |
        | 0xC0_0000      | 0xDF_FFFF  | IWM        | Integrated Woz Machine(IWM) - Disk controller                       |
        | 0xE0_0000      | 0xE7_FFFF  |            | (unused)                                                            |
        | 0xE8_0000      | 0xEF_FFFF  | VIA        | Rockwell 6522 VIA (has bugfix in the shift register's CB1 input)    |
        | 0xF0_0000      | 0xFF_FFEF  | ???        | (bus extension?)                                                    |
        | 0xFF_FFF0      | 0xFF_FFFF  | AutoVector | CPU AutoVector                                                      |
        |                |            |            |                                                                     |
        | 0xC0_0069      | 0xC0_0069  | replacement .Sony    | Magic address for Sony replacement floppy driver host-call ops (SPECIAL!!!)    |
        |----------------|------------|------------|---------------------------------------------------------------------|

    MEMORY MAP: Mac PLUS

        Changes (from 128/512): No RAM Mirror at 0x60_0000, SCSI added at 0x58_0000-0x5F_FFFF

        |----------------|------------|------------|---------------------------------------------------------------------|
        | Address start  |Address End | Name       | Comment                                                             |
        |----------------|------------|------------|---------------------------------------------------------------------|
        | 0x00_0000      | 0x3F_FFFF  | RAM/ROM    | When Overlay mode is on, ROM is also available at 0x00              |
        | 0x40_0000      | 0x4F_FFFF  | ROM        | ROM is always available at this address                             |
        | 0x50_0000      | 0x57_FFFF  |            | (unused)                                                            |
        | 0x58_0000      | 0x5F_FFFF  | NCR5380    | The Mac Plus has support for SCSI                                   |
        | 0x60_0000      | 0x7F_FFFF  |            | (unused)                                                            |
        | 0x80_0000      | 0x9F_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Read              |
        | 0xA0_0000      | 0xBF_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Write             |
        | 0xC0_0000      | 0xDF_FFFF  | IWM        | Integrated Woz Machine(IWM) - Disk controller                       |
        | 0xE0_0000      | 0xE7_FFFF  |            | (unused)                                                            |
        | 0xE8_0000      | 0xEF_FFFF  | VIA        | Rockwell 6522 VIA (has bugfix in the shift register's CB1 input)    |
        | 0xF0_0000      | 0xFF_FFEF  | ???        | (bus extension?)                                                    |
        | 0xFF_FFF0      | 0xFF_FFFF  | AutoVector | CPU AutoVector                                                      |
        |                |            |            |                                                                     |
        | 0xC0_0069      | 0xC0_0069  | replacement .Sony    | Magic address for Sony replacement floppy driver host-call ops (SPECIAL!!!)    |
        |----------------|------------|------------|---------------------------------------------------------------------|


    MEMORY MAP Mac SE

        Changes (from PLUS):
                SCC address reduced to 0x90_0000-0x9F_FFFF (read)
                SCC address reduced to 0xB0_0000-0xBF_FFFF (write)
                IWM address reduced to 0xD0_0000-0xDF_FFFF
                Write to RAM will automatically turn off overlay mode

        |----------------|------------|------------|---------------------------------------------------------------------|
        | Address start  |Address End | Name       | Comment                                                             |
        |----------------|------------|------------|---------------------------------------------------------------------|
        | 0x00_0000      | 0x3F_FFFF  | RAM/ROM    | When Overlay mode is on, ROM is also available at 0x00              |
        | 0x40_0000      | 0x4F_FFFF  | ROM        | ROM is always available at this address                             |
        | 0x50_0000      | 0x57_FFFF  |            | (unused)                                                            |
        | 0x58_0000      | 0x5F_FFFF  | NCR5380    | The Mac Plus has support for SCSI                                   |
        | 0x60_0000      | 0x6F_FFFF  | RAM        | (Mirror of RAM at 0x00)                                             |
        | 0x70_0000      | 0x8F_FFFF  |            | (unused)                                                            |
        | 0x90_0000      | 0x9F_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Read              |
        | 0xA0_0000      | 0xAF_FFFF  |            | (unused)                                                            |
        | 0xB0_0000      | 0xBF_FFFF  | SCC        | Serial Communication Controller(SCC) - Zilog 8530 Write             |
        | 0xC0_0000      | 0xCF_FFFF  |            | (unused)                                                            |
        | 0xD0_0000      | 0xDF_FFFF  | IWM        | Integrated Woz Machine(IWM) - Disk controller                       |
        | 0xE0_0000      | 0xE7_FFFF  |            | (unused)                                                            |
        | 0xE8_0000      | 0xEF_FFFF  | VIA        | Rockwell 6522 VIA (has bugfix in the shift register's CB1 input)    |
        | 0xF0_0000      | 0xFF_FFEF  | ???        | (bus extension?)                                                    |
        | 0xFF_FFF0      | 0xFF_FFFF  | AutoVector | CPU AutoVector                                                      |
        |                |            |            |                                                                     |
        | 0xC0_0069      | 0xC0_0069  | replacement .Sony    | Magic address for Sony replacement floppy driver host-call ops (SPECIAL!!!)    |
        |----------------|------------|------------|---------------------------------------------------------------------|


    Interrupt map
    =============

    CPU
        |-------|---------------------------------------|
        | Level | From                                  |
        |-------|---------------------------------------|
        | 1     | VIA                                   |
        | 2     | SCC                                   |
        | 4     | "Programmer switch" (not used)        |
        |-------|---------------------------------------|

    VIA Port A
        | Bit | Source                                                                |
        |-----|-----------------------------------------------------------------------|
        | PA0 | SCC W/REQ                                                             |
        | PA1 | Memory size selector                                                  |
        | PA2 | Headphone volume bit 0                                                |
        | PA3 | Headphone volume bit 1 (volume on Mac SE)                             |
        | PA4 | Overlay mode (1 = ROM mapped at $0, 0 = RAM mapped at $0)             |
        | PA5 | Disk SEL line                                                         |
        | PA6 | Alt video page select (1 = main $1A700, 0 = alt $12700)               |
        | PA7 | SCC W/REQ — INPUT from the SCC, never an output and never a reset     |

    VIA Port B
        | Bit | Source                                                                |
        |-----|-----------------------------------------------------------------------|
        | PB0 | RTC Data                                                              |
        | PB1 | RTC Clock                                                             |
        | PB2 | RTC Enable                                                            |
        | PB3 | Mouse switch / SCC interrupt mask                                     |
        | PB4 | Mouse X2                                                              |
        | PB5 | Mouse Y2                                                              |
        | PB6 | H-Blank input (sets VIA IRQ via CB1)                                  |
        | PB7 | Sound buffer select / overlay control on SE                           |

    SCC
        | PB_EXT (DCDB) | Mouse Y                       |
        | PA_EXT (DCDA) | Mouse X                       |
    */

    /// <summary>
    /// Apple Macintosh 128K / 512K / Plus / SE family emulator. MC68000 @
    /// 7.8336 MHz, 512x342 1-bit display, MOS 6522 VIA, Zilog Z8530 SCC,
    /// IWM (stub), Apple keyboard (M0110), Mac RTC, NCR5380 SCSI on Plus/SE.
    /// </summary>
    /// <remarks>
    /// Built on the canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// + <see cref="MachineBuilder"/>. Implements <see cref="IGraphicsMachine"/>
    /// (Mac BW framebuffer via <see cref="MacVDC"/>) and <see cref="IInputMachine"/>
    /// (host keystrokes -> Mac M0110 scancodes via the embedded MacKeyboard
    /// table).
    ///
    /// ROM must be provided externally — call <see cref="LoadRom(byte[])"/>
    /// after construction to install it. The 4128-line embedded Mac Plus V3
    /// ROM byte array carried by the legacy is NOT bundled here; hosts ship
    /// the ROM separately. Without a ROM the CPU resets to <c>$00000000</c>
    /// and immediately bus-faults — boot tests in this package skip when no
    /// ROM is supplied.
    /// </remarks>
    // The base class IS the Macintosh Plus catalogue entry (its default configId,
    // and the verified boot-to-Finder route), keeping the historical id "macclassic"
    // so existing scripts/config/tests are unaffected. The other compact-Mac models
    // are thin sealed subclasses in MacClassicVariants.cs, each pinning its own
    // [Machine] id — the same unsealed-base + per-variant-subclass pattern BBC Micro
    // and Apple II use. All share the "Macintosh" folder for ROMs / disks / config.
    [Machine(
        CpuClockHz = 7_833_600,
        FolderName = "Macintosh",
        WindowTitle = "Macintosh Plus Emulator",
        Description = "Apple Macintosh Plus (1986) — MC68000 @ 7.8336 MHz, up to 4 MB RAM, 512x342 1-bit, VIA / SCC / IWM, NCR5380 SCSI, double-sided 800K floppy. The default / verified-boot compact Mac.",
        ScreenWidth = 512,
        ScreenHeight = 342,
        // SQUARE PIXELS — 512x342 at 72 dpi on the 9 inch tube. These are the pixel-ASPECT
        // factors and this machine needs none. They were 2x2, which is a zoom wearing the aspect
        // field's clothes, and it cost the machine its scaling headroom: the logical size became
        // 1024x684, so on a 1920x1080 screen the next whole step did not fit and full screen was
        // stuck at 1x with half the display empty. At 1x1 the same machine reaches 3x.
        XFactor = 1,
        YFactor = 1,
        Mouse = MouseType.MacQuadrature,
        Id = "macclassic",
        DisplayName = "Macintosh Plus",
        Family = "MC68K",
        Vendor = "Apple Computer",
        Tags = new[] { "apple", "macintosh", "macplus", "mc68000", "compact-mac" })]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.dsk, .img, .dc42, .2mg)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .hfv)")]
    // The slot is what the ROM settings and the missing-ROM notice show. The machine finds its ROM
    // by size and checksum under any name (TryLoadRomFromDirectory); only a file the user picked
    // goes before that search.
    [MachineRom("rom", Required = true,
        Description = "Macintosh Plus ROM, 128 KB (checksum 4D1F8172). Found by its contents under any name; pick a file here to force one.",
        Files = new[] { "4D1F8172 - MacPlus v3 PV-patched.ROM", "4D1F8172 - MacPlus v3.ROM", "MacPlus.ROM", "macplus.rom", "4D1F8172.ROM", "4d1f8172.rom" },
        Sizes = new[] { 131072 })]
    // NOTE: unsealed so the per-variant subclasses in MacClassicVariants.cs can extend it.
    // IDeferredRomMachine: like the Mac IIci this machine ships no embedded ROM ("ROM must be
    // provided externally — call LoadRom"), so the shared attach path has to supply one. Without
    // that it runs on a zeroed bus and publishes nothing at all.
    [MachineOption(Name = FloppyOption, Default = "chip", Values = "chip|patched-rom",
        ValueDescriptions = "chip=Apple's ROM untouched: its own floppy driver runs the emulated IWM chip and the drives turn at real speed|patched-rom=the ROM's floppy driver is replaced at load by a small one that reads the disk image through the host: faster, no chip involved",
        Description = "How the floppy is served. chip = the ROM as shipped drives the emulated floppy chip (real timing, real drive behaviour). patched-rom = the ROM is patched at load so its floppy driver hands each sector to the host (fast). Changing it ejects the floppies and resets the machine.")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "absolute-mouse", Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Put the pointer exactly where your mouse is, instead of feeding the guest's mouse hardware. Avoids the guest's own acceleration curve and the drift you get when the host pointer hits a window edge. Turn OFF for a grabbed/full-screen host, or for software that reads the mouse hardware directly.")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "host-cursor", Kind = MachineOptionKind.Bool, Default = "false", RequiresReset = false,
        Description = "Keep the host mouse cursor visible over the display. Off by default — the Macintosh draws its own arrow, so showing both puts two arrows on the same pixel.")]
    // The two serial ports on the SCC: a terminal or a serial printer on each. Guide to the
    // Macintosh Family Hardware, 2nd ed. (1990), chapter 10: port A the modem port, port B the
    // printer port. The printer drives CTS only, so the Plus mouse keeps DCD (MacSccSerialPorts).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = MacSccSerialPorts.ModemPortName, Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.MacModemPortModemOptionDescription)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = MacSccSerialPorts.PrinterPortName, Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.MacPrinterPortModemOptionDescription)]
    // display-scaling is declared on MachineBase for every machine.
    // The modems' phone book (Nuget/TODO.md item 18): a dialled number listed here calls the host
    // and TCP port given for it; the same setting as on the PC family, read by the shared modem.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(ModemPhoneBookEntryCheck),
        Description = ModemPhoneBookOptions.Help)]
    public class MacClassicMachine : MachineBase, IGraphicsMachine, IInputMachine, IPointerInputMachine, IAbsolutePointerMachine, IConfigurableMachine, IDeferredRomMachine, IAudioMachine,
        IConsoleHost, IPrinterMachine, IPrinterPortMachine, IDisposable
    {
        #region Constants — memory map

        // RAM region — same across all models. ROM overlay maps over $0..length-1.
        internal const uint RAM_START = 0x00_0000;
        internal const uint RAM_END = 0x3F_FFFF;

        // ROM region — same across all models. 128 KB on 128/512/Plus, 256 KB on SE.
        internal const uint ROM_START = 0x40_0000;
        internal const uint ROM_END = 0x4F_FFFF;

        // SCC — read and write windows differ per variant.
        internal const uint SCC_READ_START_128 = 0x80_0000;
        internal const uint SCC_READ_END_128 = 0x9F_FFFF;
        /// <summary>Address bit that separates the SCC's write window from its read window.</summary>
        /// <remarks>
        /// $80_0000 read vs $A0_0000 write on the 128/512/Plus, $90_0000 vs $B0_0000 on the SE —
        /// bit 21 in both cases, so one mask serves every model.
        /// </remarks>
        internal const uint SCC_WRITE_MIRROR_MASK = 0x0020_0000;

        internal const uint SCC_WRITE_START_128 = 0xA0_0000;
        internal const uint SCC_WRITE_END_128 = 0xBF_FFFF;
        internal const uint SCC_READ_START_SE = 0x90_0000;
        internal const uint SCC_READ_END_SE = 0x9F_FFFF;
        internal const uint SCC_WRITE_START_SE = 0xB0_0000;
        internal const uint SCC_WRITE_END_SE = 0xBF_FFFF;

        // IWM region — wider on 128/512/Plus, narrower on SE.
        internal const uint IWM_START_128 = 0xC0_0000;
        internal const uint IWM_END_128 = 0xDF_FFFF;
        internal const uint IWM_START_SE = 0xD0_0000;
        internal const uint IWM_END_SE = 0xDF_FFFF;

        // VIA region — same across all models.
        internal const uint VIA_START = 0xE8_0000;
        internal const uint VIA_END = 0xEF_FFFF;

        // SCSI (Plus / SE only).
        internal const uint SCSI_START = 0x58_0000;
        internal const uint SCSI_END = 0x5F_FFFF;

        // RAM mirror at $60_0000 — present on 128 and 512 ONLY. Legacy passes
        // enableMirrorRam: true for exactly those two models and false for Plus and SE
        // (Emulated.Machines/Apple/Machintosh/MachineMachintosh.cs).
        internal const uint RAM_MIRROR_START = 0x60_0000;
        internal const uint RAM_MIRROR_END = 0x6F_FFFF;

        // ── Quadrature mouse ────────────────────────────────────────────────
        //
        // LOST IN THE PORT. The legacy machine drove this from
        // MachineMachintosh.Tick -> MachineMac128Memory.MouseMove; the NuGet machine did not
        // implement IPointerInputMachine at all, so the host had nothing to call and the mouse
        // was dead on all four compact Macs. Measured 2026-09-06.
        //
        // The hardware, per the Port B table at the top of this file:
        //   PB4 = mouse X2, PB5 = mouse Y2, PB3 = button (LOW while pressed)
        //   SCC DCD_A = mouse X, DCD_B = mouse Y - these are what raise the interrupt
        //
        // Direction comes from the PHASE between the two: each step toggles the DCD line, and
        // the Port B bit is set when the direction flag equals the new DCD state. Reproduced
        // exactly from MachineMac128Memory.MouseMove rather than reasoned about afresh, because
        // getting the phase backwards gives a mouse that moves the wrong way and still looks
        // like it works.

        /// <summary>Accumulated horizontal movement not yet handed to the guest, in quadrature steps.</summary>
        private int _pendingMouseDeltaX;

        /// <summary>Accumulated vertical movement not yet handed to the guest, in quadrature steps.</summary>
        private int _pendingMouseDeltaY;

        /// <summary>Current DCD-A (horizontal) quadrature phase.</summary>
        private bool _dcdA;

        /// <summary>Current DCD-B (vertical) quadrature phase.</summary>
        private bool _dcdB;

        /// <summary>Port B mouse bits: PB4 (X2) and PB5 (Y2).</summary>
        private byte _mouseQuadBits;

        /// <summary>True while the single Macintosh mouse button is held.</summary>
        private bool _mouseButtonPressed;

        /// <summary>
        /// Writes absolute pointer positions into the System's low-memory cursor globals.
        /// </summary>
        private readonly MacLowMemoryPointer _absolutePointer;

        /// <summary>
        /// True while the host wants absolute pointer delivery instead of quadrature.
        /// </summary>
        private bool _absolutePointerEnabled = true;

        /// <summary>
        /// True while the host should keep its own cursor visible over the display.
        /// </summary>
        private bool _showHostCursor;

        /// <summary>Instruction countdown to the next quadrature step.</summary>
        private int _mousePollCounter;

        /// <summary>
        /// Instructions between quadrature steps, straight from the legacy machine.
        /// </summary>
        /// <remarks>
        /// The mouse must be fed ONE transition at a time and slowly. The ROM samples the
        /// quadrature lines and infers direction from their phase, so stepping faster than it
        /// samples loses transitions and the pointer stutters or reverses.
        /// </remarks>
        private const int MousePollInterval = 2000;

        /// <summary>
        /// Largest movement kept when the host delivers events faster than the guest consumes them.
        /// </summary>
        /// <remarks>
        /// Legacy's max_mouse_delta. Without a clamp a fast flick queues thousands of steps and
        /// the pointer keeps gliding long after the hand stopped.
        /// </remarks>
        private const int MaxMouseDelta = 40;

        // host-call address used by the patched Mac Plus V3 ROM. Carved out
        // of the IWM region (legacy used $C0_0069); the IWM chip otherwise
        // owns this region and bus-error on unmapped accesses is avoided
        // because the HostFloppyDriver wins the lookup (it installs after the IWM).
        internal const uint PV_TRAP_ADDR = 0xC0_0069;

        // Floppy storage: the slot the host UI sees, and the StorageManager controller the
        // SWIM1 reads through on the chip path (unit 0 = internal drive, unit 1 = external).
        internal const string FLOPPY_SLOT_ID = "floppy";
        internal const string FLOPPY_CONTROLLER_ID = "floppy0";

        // VIA Port A bit assignments (compact Mac family).
        internal const byte PA_OVERLAY = 0x10;   // PA4 (128K/512K/Plus)
        internal const byte PA_SOUND_PAGE = 0x08; // PA3 — 1 = main sound buffer (RAM top - $300), 0 = alternate (RAM top - $5F00)
        internal const byte PA_VOLUME = 0x07;     // PA2..PA0 — the sound volume, 7 the loudest (Guide to the Macintosh Family Hardware, Table 4-2)

        /// <summary>
        /// The host sample rate the sound mixer runs at.
        /// </summary>
        private const int AudioSampleRate = 44_100;
        /// <summary>
        /// Name of the floppy-path option: <c>--floppy=chip</c> runs Apple's own ROM driver against
        /// the emulated floppy chip; <c>--floppy=patched-rom</c> swaps the ROM's driver for the small
        /// one that reads the disk image through the host.
        /// </summary>
        public const string FloppyOption = "floppy";

        internal const byte PA_SE_DRIVE_SELECT = 0x10; // PA4 on the SE (/HI.DRIVE): 0 = upper internal bay, 1 = lower
        internal const byte PB_SE_SCSI_IRQ_DISABLE = 0x40; // PB6 on the SE: 0 lets the SCSI interrupt through
        internal const byte PA_DISK_SEL = 0x20;  // PA5 — IWM/Sony SEL (head/disk-register select)
        internal const byte PA_VIDEO_PAGE = 0x40; // PA6 — 1 = main, 0 = alt
        /// <summary>
        /// PA7 — SCC W/REQ. An INPUT from the SCC, reporting that a character is waiting
        /// without raising an interrupt. It is not a reset and it is not an output.
        /// </summary>
        /// <remarks>
        /// The port used to treat this bit as "0 = pulse the SCC reset" and called
        /// <c>Reset()</c> from the Port A output handler. PA7 is low in almost every value the
        /// ROM writes to Port A (the bit belongs to the SCC, which does not drive it high), so
        /// the SCC was reset on very nearly every Port A write — wiping WR9 MIE, WR1 and WR15
        /// microseconds after the ROM had set them. Kept as a named constant so the meaning of
        /// the bit is recorded rather than merely absent.
        /// </remarks>
        internal const byte PA_SCC_WAIT_REQUEST = 0x80;

        // SCSI storage slot (Plus / SE only). SCSI IDs 0-6 are available to
        // targets; ID 7 is reserved for the NCR5380 host adapter. The slot
        // unit number maps directly to the SCSI ID.
        internal const string SCSI_SLOT_ID = "scsi";
        internal const string SCSI_CONTROLLER_ID = "scsi0";
        internal const int SCSI_HOST_ID = 7;
        internal const int SCSI_MAX_TARGETS = 7; // units 0..6

        #endregion Constants

        #region Fields

        private readonly SystemBus.SystemBus _bus;
        private readonly MC68KCpu _cpu;
        private readonly MOS6522VIA _via;
        private readonly Z8530SCC _scc;
        // The modem port and the printer port on the SCC: terminal or serial printer on each.
        private readonly MacSccSerialPorts _serialPorts;
        // Real IWM/SWIM Sony floppy controller, present in both floppy modes (no storage wired in
        // patched-ROM path). Serves Apple 3.5" GCR off the mounted image.
        private readonly SWIM1Controller _swim;
        private MacFloppyMode _floppyMode;
        // The ROM as the host gave it, and the two arrays the bus maps (the $400000 window and the
        // $000000 overlay share bytes with the arrays, not copies): a floppy-path change rewrites
        // them in place, putting the patched driver in or taking it out, and resets the machine.
        private byte[]? _romImage;
        private byte[]? _installedRom;
        private byte[]? _installedOverlay;
        // SCSI (Plus / SE only): the NCR5380 host adapter, the bus it drives and the board
        // glue that ticks both. Null on the 128/512, which have no SCSI.
        private readonly NCR5380SCSI? _scsi;
        private readonly SCSIBus? _scsiBus;
        private readonly MacScsiController? _scsiController;
        private readonly MacRTC _rtc;
        private readonly MacVDC _video;
        private readonly MacKeyboard _keyboard;
        // ADB (Mac SE only): the bus with its keyboard and mouse, and the transceiver that sits
        // between the bus and the VIA. Starts as the HLE model; TryEnablePicFirmware swaps in the
        // real 342S0440-B firmware. Null on the 128/512/Plus, which have the M0110 keyboard and
        // the quadrature mouse instead.
        private readonly ADBBus? _adbBus;
        private AppleADBModem? _adbModem;
        private bool _adbIrqAsserted;
        private readonly HostFloppyDriver _hostFloppyDriver;
        private readonly byte[] _ram;
        // SCSI hard-disk targets on the bus, indexed by SCSI ID. Non-null only
        // on Plus / SE (where _scsi != null); an entry is null when no image is
        // mounted on that ID.
        private readonly SCSIFullDevice?[]? _scsiTargets;
        private readonly MacClassicModel _model;
        private readonly string _configId;
        private readonly uint _ramBytes;

        // Overlay state — bound to VIA PA4 (clear by SE's "first RAM write" rule).
        private bool _overlayEnabled;
        private bool _sccIrqAsserted;
        private bool _viaIrqAsserted;
        // Mac SE only: the NCR5380 interrupt line and its mask on VIA PB6 (0 = pass). The board
        // combines them onto the SCC's interrupt level, so an unmasked SCSI interrupt is level 2.
        private bool _scsiIrqAsserted;
        private bool _scsiIrqEnabled;

        // VBLANK injection counter. The compact Mac wires the vertical-blank
        // signal to VIA CA1; the ROM needs periodic VBL IRQs to progress past
        // the boot diagnostics and to drive the Ticks low-mem clock. We pulse
        // CA1 once per video frame of CPU clock cycles: 7.8336 MHz / 60.15 Hz
        // (Guide to the Macintosh Family Hardware, chapter 12). Until 2026-11-01
        // this counted instructions (40,000 per frame, the legacy cadence) while
        // the device scheduler also advanced one clock per instruction, so every
        // timed device ran three to eight times too fast against the CPU; the
        // stock ROM's software-timed floppy speed loop could never agree with
        // the drive's tachometer. Both now run on the instruction's real cycles.
        private long _vblCycleCounter;
        private long _vblTicksPerFrame; // scheduler ticks per video frame: one frame is 7,833,600 / 60.15 CPU cycles
        // The board reads one sound-buffer word per scan line, 370 a frame (Inside Macintosh III,
        // "The Sound Generator"): the low byte is the 400K drive's speed. Counted here in the
        // same scheduler ticks as the frame.
        private double _scanLineCycleCounter;
        private double _scanTicksPerLine;
        private int _scanLine;
        private readonly MacDiskSpeedControl _diskSpeedControl = new MacDiskSpeedControl();

        // The sound output and the mixer the host pulls from. Built with the scheduler clock, so
        // they are assigned where that clock is decided rather than at construction.
        private MacCompactSound _sound = null!;
        private SoundMixer _mixer = null!;

        // Scheduler ticks since reset, the time base the sound output's line levels are stamped with.
        private long _soundTick;
        private byte _viaPortA = 0xFF;  // last value the ROM put on VIA port A; all ones before it writes (pulled-up inputs)
        private double _schedulerTickHz; // what one scheduler tick is: the CPU clock, or CPU clock / average instruction (fast core)

        /// <summary>
        /// Clock cycles the 68000 spends on an average instruction, used only when the CPU core is
        /// the fast build that does not count cycles (<see cref="MC68KCpu.CountsCycles"/> false).
        /// </summary>
        /// <remarks>
        /// The fast core reports one tick per instruction. Calling that tick one CPU cycle makes
        /// every device run many times too fast against the program: the ROM's floppy driver, which
        /// times its sector search in instruction loops, then gives up and ejects the disk. So in
        /// that build the scheduler's tick is one average instruction, worth this many cycles, and
        /// every device keeps its real rate relative to the program. Measured with the counting core
        /// on the stock Plus ROM's floppy boot: 11 cycles per instruction over the whole boot, 14.5
        /// inside the driver's polling loops. This is not cycle counting; it states once what a tick
        /// is worth. With the counting core the scheduler runs on real cycles and this is unused.
        /// </remarks>
        private const double AverageCyclesPerInstruction = 8.0;

        #endregion Fields

        #region Properties

        /// <summary>The configuration id this machine was constructed with ("128" / "512" / "Plus" / "SE").</summary>
        public string ConfigId => _configId;

        /// <summary>RAM size in bytes resolved from <see cref="ConfigId"/>.</summary>
        public uint RamBytes => _ramBytes;

        /// <summary>The selected Mac model.</summary>
        public MacClassicModel Model => _model;

        /// <summary>Strongly-typed CPU accessor.</summary>
        public MC68KCpu Cpu68000 => _cpu;

        /// <summary>The MOS 6522 VIA — exposed for tests + host wiring.</summary>
        public MOS6522VIA VIA => _via;

        /// <summary>
        /// The sound output: one sample per scan line from the sound buffer, through the VIA's
        /// volume bits and sound-enable pin.
        /// </summary>
        public MacCompactSound Sound => _sound;

        /// <summary>
        /// Releases what the machine holds outside the emulation: the TCP port and calls of a modem
        /// on a serial port. Called by the host when the machine is detached; the ports stay as
        /// they are, only the modems' telephone lines close.
        /// </summary>
        public void Dispose()
        {
            _serialPorts.ClosePhoneLines();
        }

        /// <summary>
        /// The mixer the host pulls the machine's sound from.
        /// </summary>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        /// <summary>The Zilog Z8530 SCC.</summary>
        public Z8530SCC SCC => _scc;

        /// <summary>The modem port (SCC channel A) and the printer port (SCC channel B).</summary>
        public MacSccSerialPorts SerialPorts => _serialPorts;

        /// <inheritdoc/>
        /// <remarks>The modem port: the machine's screen is its own display, so a host shows this
        /// only when asked.</remarks>
        IMachineConsole IConsoleHost.PrimaryConsole => _serialPorts.ModemPort;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _serialPorts.Consoles;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on each serial port set to <c>printer</c>; otherwise none.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _serialPorts.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on each serial port set to <c>printer</c>, port id the port's name
        /// (<c>modem-port</c>, <c>printer-port</c>); otherwise none.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _serialPorts.PrinterPorts;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _serialPorts.PrintersChanged += value;
            remove => _serialPorts.PrintersChanged -= value;
        }

        /// <summary>The IWM controller stub (used in <see cref="MacFloppyMode.PatchedRom"/>; in <see cref="MacFloppyMode.EmulatedChip"/> the real controller is <see cref="Swim"/>).</summary>

        /// <summary>The real IWM/SWIM Sony floppy controller — non-null only in <see cref="MacFloppyMode.EmulatedChip"/>.</summary>
        public SWIM1Controller Swim => _swim;

        /// <summary>The active floppy emulation strategy.</summary>
        public MacFloppyMode FloppyMode => _floppyMode;

        /// <summary>The ADB bus (keyboard + mouse) — non-null on the Mac SE only.</summary>
        public ADBBus? AdbBus => _adbBus;

        /// <summary>The ADB transceiver between the bus and the VIA — non-null on the Mac SE only.</summary>
        public AppleADBModem? AdbModem => _adbModem;

        /// <summary>The NCR5380 SCSI host adapter — non-null on Mac Plus / SE only.</summary>
        public NCR5380SCSI? SCSI => _scsi;

        /// <summary>The SCSI bus the host adapter and the hard-disk targets share — non-null on Mac Plus / SE only.</summary>
        public SCSIBus? ScsiBus => _scsiBus;

        /// <summary>The SCSI controller card (host adapter + bus, ticked by the scheduler) — non-null on Mac Plus / SE only.</summary>
        public MacScsiController? ScsiController => _scsiController;

        /// <summary>The Mac RTC + PRAM chip.</summary>
        public MacRTC RTC => _rtc;

        /// <summary>The Mac BW video display chip.</summary>
        public MacVDC Video => _video;

        /// <summary>The Apple M0110 keyboard.</summary>
        public MacKeyboard Keyboard => _keyboard;

        /// <summary>The patched-ROM floppy disk emulator.</summary>
        public HostFloppyDriver HostFloppyDriver => _hostFloppyDriver;

        /// <summary>True when the ROM overlay maps over $0..length-1.</summary>
        public bool OverlayEnabled => _model == MacClassicModel.MacSE && _romLoaded
            ? _bus.IsOverlayEnabled("ROM-Overlay")   // the SE's overlay switches itself off in the bus
            : _overlayEnabled;

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _video;

        #endregion Properties

        #region Constructors

        /// <summary>Default constructor: Mac Plus configuration, the ROM as shipped on the emulated floppy chip.</summary>
        public MacClassicMachine() : this("Plus")
        {
        }

        /// <summary>
        /// Construct a classic-Mac machine with the given configuration. The floppy starts on the
        /// real chip path (<see cref="MacFloppyMode.EmulatedChip"/>: Apple's untouched ROM, its own driver,
        /// the emulated IWM); the <c>floppy</c> option (<see cref="FloppyOption"/>) switches to the
        /// patched-ROM path (<see cref="MacFloppyMode.PatchedRom"/>) at run time, and the two-argument
        /// constructor picks it from the start.
        /// </summary>
        /// <param name="configId">"128" (128 KB), "512" (512 KB), "Plus" (4 MB max + SCSI), "SE" (4 MB max + SCSI + write-clears-overlay). Falls back to Plus on unknown values.</param>
        public MacClassicMachine(string configId) : this(configId, MacFloppyMode.EmulatedChip)
        {
        }

        /// <summary>
        /// Construct a classic-Mac machine with an explicit floppy path.
        /// </summary>
        /// <param name="configId">"128" / "512" / "Plus" / "SE".</param>
        /// <param name="floppyMode">
        /// <see cref="MacFloppyMode.EmulatedChip"/>: the ROM as shipped drives the emulated floppy chip.
        /// <see cref="MacFloppyMode.PatchedRom"/>: the ROM's floppy driver is replaced at load by the
        /// small driver that reads the disk image through the host (<see cref="HostFloppyDriver"/>).
        /// </param>
        public MacClassicMachine(string configId, MacFloppyMode floppyMode) : this(BuildComponents(configId, floppyMode))
        {
        }

        private MacClassicMachine(BuildResult p)
            : base(p.Bus, p.Cpu)
        {
            _bus = p.Bus;

            // 24-bit machine: the 68000 masks every address to 24 bits, so the pointer writer
            // must reach low memory the same way the CPU does.
            _absolutePointer = new MacLowMemoryPointer(p.Bus, 0x00FF_FFFFu);
            _cpu = p.Cpu;
            _ram = p.Ram;
            _model = p.Model;
            _configId = p.ConfigId;
            _ramBytes = p.RamBytes;
            _via = p.Via;
            _scc = p.Scc;
            // A modem on either port: its carrier reaches CTS (HSKi) only, the line the Macintosh uses
            // (Nuget/TODO.md item 18); DCD is the mouse on this machine. The serial clock on RTxC is
            // 3.672 MHz (Apple Technical Note DV 16); PCLK is given the same 3.672 MHz, the
            // ASSUMPTION written at MacSccClockHz below.
            _serialPorts = new MacSccSerialPorts(_scc, CharacterDevices,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.None,
                    3_672_000.0, 3_672_000.0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet });
            _swim = p.Swim;
            if (p.Model == MacClassicModel.MacSE)
            {
                _swim.DriveSelectBoard = SwimDriveSelectBoard.SePortA4;
            }
            if (p.FloppyMode == MacFloppyMode.PatchedRom && (p.Model == MacClassicModel.Mac128 || p.Model == MacClassicModel.Mac512))
            {
                throw new ArgumentException("The Macintosh 128K and 512K run their own 64 KB ROM, which has no .Sony driver header the patch knows: the floppy path on these two models is the emulated chip only (floppy=chip).");
            }
            _floppyMode = p.FloppyMode;
            _scsi = p.Scsi;
            _scsiBus = p.ScsiBus;
            // Discoverable by the bus activity window, the bus.* commands and tests. A model
            // without SCSI has no bus, and Register ignores null.
            DebugBuses.Register("SCSI", BusKind.Scsi, _scsiBus);
            _scsiController = p.ScsiController;
            _scsiTargets = _scsi != null ? new SCSIFullDevice?[SCSI_MAX_TARGETS] : null;
            _rtc = p.Rtc;
            _video = p.Video;
            _keyboard = p.Keyboard;
            _adbBus = p.AdbBus;
            _adbModem = p.AdbModem;
            _hostFloppyDriver = p.HostFloppyDriver;

            WireVideo();
            WireVia();
            WireScc();
            WireScsiInterrupt();
            WireKeyboard();
            WireAdb();
            WireHostFloppyDriver();

            _cpu.ClockSpeed = 0; // Wall-clock paced by VSYNC injection; CPU runs free.

            // Scheduler-driven chip ticking — replaces the legacy
            // per-instruction manual Tick() block in Run(). All peripherals
            // here have [Chip(0)] (no auto-detect frequency) AND their Tick()
            // bodies were calibrated for once-per-CPU-instruction firing,
            // so we register each at the CPU clock rate to preserve legacy
            // semantics. Chip-side recalibration (declaring each chip's real
            // operating frequency via [Chip(X)] and adjusting per-tick work
            // accordingly) is chip-port-LLM scope — see the §"Layer 7"
            // anti-pattern note in retrocore-machine-integration about
            // [Chip(0)] being a temporary debt.
            //
            const double MacCpuClockHz = 7_833_600.0; // Mac 128/512/Plus/SE
            // The VIA runs on the 68000's E clock, the CPU clock divided by 10 (Guide to the
            // Macintosh Family Hardware, chapter 4: 783.36 kHz; the IIci does the same). Its
            // timers count one per E-clock period, so the ROM's T2-timed floppy speed
            // measurement (ROM $418A90: $FFFF counts, about 84 ms, around fifteen tachometer
            // edges) only comes out right at this rate. Until 2026-11-01 the VIA was ticked
            // at the CPU clock, ten times too fast.
            const double MacViaClockHz = MacCpuClockHz / 10.0;
            const double AdbPicInstrHz = 3_686_400.0 / 4.0; // 342S0440-B: 3.6864 MHz crystal, one instruction per four clocks
            // The SCC's clock. Apple Technical Note DV 16 gives the internal serial clock as
            // 3.672 MHz, and the 128K/512K schematic (sheet 2) feeds the SCC's RTxCA/RTxCB pins from
            // the timing PAL's RTxC output and its PCLK pin from the SCC.CLK line. ASSUMPTION: PCLK
            // runs at the same 3.672 MHz; the scan does not show the SCC.CLK frequency.
            const double MacSccClockHz = 3_672_000.0;
            // The board's 0.9792 MHz line (the CPU clock divided by 8, on the 128K/512K schematic,
            // sheet 2, and in its HSYNC timing chart). The floppy chip, the SCSI card and the
            // keyboard are stepped on it. The floppy chip works from elapsed nanoseconds, so a step
            // every 1.02 us keeps it inside one 2 us bit cell; the SCSI targets and the keyboard
            // count steps, and their counts were set at this rate (it is what one fast-core
            // instruction is worth). Stepping them per CPU cycle cost seven times the run time once
            // the core counted cycles (measured 2026-11-03) and ran their counts eight times faster.
            // All three also sleep while idle (IWakeableDevice, 2026-11-04), so an idle Mac costs
            // almost nothing for them.
            const double MacBoardStepHz = MacCpuClockHz / 8.0;
            // The scheduler's tick: one CPU cycle with the counting core, one average instruction
            // with the fast core (see AverageCyclesPerInstruction). Every device below is registered
            // by its real frequency and the scheduler converts that to ticks.
            _schedulerTickHz = MC68KCpu.CountsCycles ? MacCpuClockHz : MacCpuClockHz / AverageCyclesPerInstruction;
            _vblTicksPerFrame = (long)Math.Round(_schedulerTickHz / 60.15);
            _scanTicksPerLine = _schedulerTickHz / 60.15 / MacDiskSpeedControl.WordsPerFrame;
            // The sound output takes one sample per scan line from the same buffer word the disk
            // speed comes from; its line levels are stamped with scheduler ticks, so it is built
            // with the scheduler's clock. The host pulls the mixed samples through IAudioMachine.
            _sound = new MacCompactSound((long)Math.Round(_schedulerTickHz));
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _sound.SetSampleRate(AudioSampleRate);
            _mixer.AddChip(_sound);
            EnableDeviceScheduler(_schedulerTickHz);
            RegisterDeviceByFrequency(_via, MacViaClockHz, "VIA (E clock = CPU/10 = 783.36 kHz)");
            RegisterDeviceByFrequency(_scc, MacSccClockHz, "SCC (3.672 MHz serial clock)");
            // The clock chip counts the seconds from its own crystal. Until 2026-12-28 it was not
            // clocked at all, so its seconds stood still.
            RegisterDeviceByFrequency(_rtc, MacRTC.CrystalHz, "Clock chip (32.768 kHz crystal)");
            // Its one-second line is on the VIA's CA2. The ROM's one-second interrupt adds one to the
            // date and time in low memory (Inside Macintosh, volume II, pages II-197 and II-198).
            _rtc.OnOneSecondLine += _via.SetCa2Input;
            // The floppy controller is ticked in both floppy modes: its byte stream, enable hold
            // and tachometer run on emulated time.
            RegisterDeviceByFrequency(_swim, MacBoardStepHz, "SWIM (stepped on the 0.9792 MHz board line)");
            // The controller card ticks the host adapter and then clocks the SCSI bus, so every
            // target's timers advance too; ticking the chip alone would never let a target answer.
            if (_scsiController != null) RegisterDeviceByFrequency(_scsiController, MacBoardStepHz, "SCSI (stepped on the 0.9792 MHz board line)");
            if (_adbModem != null)
            {
                // The ADB transceiver runs at the PIC's own instruction rate; the shim advances the
                // live transceiver by the elapsed host ticks so a firmware swap is transparent.
                RegisterDeviceByFrequency(new AppleADBModemScheduler(() => _adbModem!), AdbPicInstrHz,
                    "ADB transceiver (342S0440-B)");
            }
            else
            {
                RegisterDeviceByFrequency(_keyboard, MacBoardStepHz, "Keyboard (stepped on the 0.9792 MHz board line)");
            }

            // Declare the Sony 3.5" floppy slot so the host UI (and drag-and-drop) can attach disk
            // images. Disk I/O is HLE through the HostFloppyDriver (the .Sony driver emulation), so the
            // handler hands it the raw image bytes. (SCSI hard-disk attach needs the wired-target
            // machinery the Mac II ci uses and is not registered here yet.)
            RegisterStorageSlots();

            // The clock chip's settings bytes are "powered by a battery when the Macintosh is turned
            // off" (Inside Macintosh, volume III, page III-36). Read them back before the first
            // start; Reset leaves them alone.
            RegisterNonVolatileMemory(_rtc);
            LoadNonVolatileMemory();

            Reset();

            Logger.Log($"[MacClassic] Initialized: {_configId} ({_model}) with {_ramBytes / 1024} KB RAM (no ROM loaded — call LoadRom)",
                       Logger.LogLevel.Machine);
        }

        // Declare the Sony 3.5" floppy slot. Raw 800K/400K sector images only
        // (.dsk / .img) — DiskCopy (.dc42) and 2IMG (.2mg) carry headers neither
        // path strips. The mount target depends on the floppy mode:
        //   chip path   -> StorageManager ("floppy0"); SWIM1 GCR-encodes it on the fly.
        //   patched-ROM -> HostFloppyDriver, which does the .Sony driver's work on the image.
        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new RetroCore.Abstractions.Storage.StorageSlotDescriptor(
                    FLOPPY_SLOT_ID, RetroCore.Abstractions.Machines.MachineMediaType.Disks,
                    _hostFloppyDriver.DriveCount, "Sony 3.5\" floppy (unit 0 = internal, 1 = external)", new[] { ".dsk", ".img" }),
                mountHandler: MountFloppyStream,
                mountFileHandler: MountFloppyFile,
                unmountHandler: UnmountFloppy,
                // Tells a mount dialog up front which images this model's drive can read, so an
                // 800K disk is marked and refused in the dialog rather than mounted and then
                // rejected by the ROM with "This is not a Macintosh disk".
                mediaProblemHandler: FloppyMediaProblem,
                // The guest can eject a disk itself, so the registry must ask the drive rather
                // than trust its own bookkeeping — otherwise the host view keeps showing a disk
                // the Finder dragged to the Trash.
                isMountedHandler: IsFloppyMounted);
            Storage.SetMountNote(FLOPPY_SLOT_ID, unit => _floppyMode == MacFloppyMode.PatchedRom
                ? DriveFile.WriteProtectNote(StorageManager, HostFloppyControllerId(unit), 0)
                : DriveFile.WriteProtectNote(StorageManager, FLOPPY_CONTROLLER_ID, unit));

            // SCSI hard-disk slot — Plus / SE only (the 128/512 have no SCSI).
            // Each mount puts a full SCSI hard-disk device on the shared bus at
            // the unit's SCSI ID; its block I/O is backed by the StorageManager so
            // guest writes persist. Same stack and same slot shape as the Mac IIci.
            if (_scsi != null)
            {
                // Make sure the hard-disk factory hook is wired even when the host
                // never referenced the Devices.SCSI assembly itself. Register() is
                // idempotent.
                SCSIConfigurableHDDRegistration.Register();
                Storage.RegisterSlot(
                    new RetroCore.Abstractions.Storage.StorageSlotDescriptor(
                        SCSI_SLOT_ID, RetroCore.Abstractions.Machines.MachineMediaType.HardDisks,
                        SCSI_MAX_TARGETS, "Macintosh SCSI hard disks (IDs 0-6; ID 7 = host adapter)",
                        // .img collides with the floppy slot; the DropClassifier
                        // disambiguates by file size (large .img -> hard disk,
                        // small .img -> floppy). .hfv is hard-disk-only.
                        new[] { ".img", ".hfv" }),
                    mountHandler: MountScsiStream,
                    mountFileHandler: MountScsiFile,
                    unmountHandler: UnmountScsiTarget,
                    isMountedHandler: IsScsiTargetMounted);
            }
        }

        // Mount a floppy image. Routes to the active floppy back-end:
        //   chip path   -> StorageManager keyed ("floppy0", unit); SWIM1 reads it via
        //             its BlockReadCallback and GCR-encodes each track on demand.
        //   patched-ROM -> HostFloppyDriver, which does the .Sony driver's work on the image.
        // A mount on a unit that already holds a disk is a swap: the old disk comes out and the
        // new one goes in, and the drive sees both transitions.
        /// <summary>Bytes of a 400K single-sided disk image, the largest a 128K/512K drive reads.</summary>
        private const int SingleSidedDiskBytes = 400 * 1024;

        private bool MountFloppyStream(int unit, System.IO.Stream image, string name, bool readOnly)
        {
            if (unit < 0 || unit >= _hostFloppyDriver.DriveCount) return false;
            byte[] bytes = ReadAllBytes(image);
            if (bytes.Length == 0) return false;

            // The 128K and 512K have a 400K single-sided drive and a ROM that knows only the MFS
            // disk format. An 800K image is a double-sided HFS disk: the drive would read one side
            // and the ROM would answer "This is not a Macintosh disk: Do you want to initialize it?",
            // as the real machine does. Refuse it here, with the reason, so the host can say why
            // instead of the user reading that dialog as an emulator fault. A mount dialog asks the
            // same question through FloppyMediaProblem before it offers the file.
            string? problem = SingleSidedDriveProblem(bytes.Length, name);
            if (problem != null)
            {
                Logger.Log("[MacClassic] " + problem, Logger.LogLevel.Error);
                return false;
            }

            if (_floppyMode == MacFloppyMode.EmulatedChip)
            {
                // The storage manager releases any disk already in the unit before it takes the
                // new one. Then tell the drive its disk changed, so the SWIM1 forgets the track it
                // had encoded from the old disk and sets the disk-change latch.
                if (!StorageManager.MountFromData(FLOPPY_CONTROLLER_ID, unit, name, bytes, readOnly)) return false;
                _swim!.NotifyMediaChanged(unit);
                return true;
            }

            StorageManager.Unmount(HostFloppyControllerId(unit), 0);   // a file that was in this drive
            _hostFloppyDriver.LoadFloppyImage(unit, bytes, readOnly);
            return true;
        }

        // The storage manager's name for a drive of HostFloppyDriver; the disk is its device 0. The
        // chip path has its own name, so the emulated chip never sees these disks.
        private static string HostFloppyControllerId(int unit) => "hostfloppy" + unit;

        // A floppy from a file: what the Macintosh writes goes into the file at once, on both paths.
        private bool MountFloppyFile(int unit, string path, bool readOnly)
        {
            if (unit < 0 || unit >= _hostFloppyDriver.DriveCount || !System.IO.File.Exists(path)) return false;
            string? problem = FloppyMediaProblem(unit, path);
            if (problem != null)
            {
                Logger.Log("[MacClassic] " + problem, Logger.LogLevel.Error);
                return false;
            }

            if (_floppyMode == MacFloppyMode.PatchedRom)
            {
                return DriveFile.Mount(StorageManager, HostFloppyControllerId(unit), 0, path, readOnly,
                    isProtected => InsertHostFloppy(unit, isProtected), () => _hostFloppyDriver.EjectFloppy(unit));
            }

            bool mounted = DriveFile.Mount(StorageManager, FLOPPY_CONTROLLER_ID, unit, path, readOnly, insert: null, remove: null);
            _swim!.NotifyMediaChanged(unit);
            return mounted;
        }

        // Puts the disk the storage manager holds for this drive into the host-served drive.
        private bool InsertHostFloppy(int unit, bool isProtected)
        {
            string controller = HostFloppyControllerId(unit);
            return StorageManager.GetDeviceInfo(controller, 0) is DeviceInfo disk
                && _hostFloppyDriver.InsertDisk(unit, disk.Size, isProtected,
                    (position, block) => StorageManager.ReadBlockInto(controller, 0, position, block, 0, block.Length),
                    (position, block) => StorageManager.WriteBlock(controller, 0, position, block));
        }

        /// <summary>
        /// Says why a floppy image file cannot go into a drive of this model, or <c>null</c> when it can.
        /// </summary>
        /// <param name="unit">
        /// The drive, 0 = internal, 1 = external.
        /// </param>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// The reason for the user, or <c>null</c>.
        /// </returns>
        /// <remarks>
        /// Answers from the file's size alone, so a mount dialog can ask it for every file it lists
        /// without opening any of them. A file that cannot be measured is left to the mount itself.
        /// </remarks>
        private string? FloppyMediaProblem(int unit, string path)
        {
            if (unit < 0 || unit >= _hostFloppyDriver.DriveCount) return null;
            long length;
            try
            {
                length = new System.IO.FileInfo(path).Length;
            }
            catch (System.IO.IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            return SingleSidedDriveProblem(length, System.IO.Path.GetFileName(path));
        }

        /// <summary>
        /// The reason a 400K single-sided drive cannot read an image of <paramref name="bytes"/>
        /// bytes, or <c>null</c> when the drive reads it or this model has an 800K drive.
        /// </summary>
        /// <param name="bytes">
        /// The image size.
        /// </param>
        /// <param name="name">
        /// The image's name, for the sentence.
        /// </param>
        /// <returns>
        /// Two plain sentences: what the file is, what this model reads instead; or <c>null</c>.
        /// </returns>
        private string? SingleSidedDriveProblem(long bytes, string name)
        {
            if (_swim == null || _swim.DriveKind != SonyDriveKind.SingleSided400K || bytes <= SingleSidedDiskBytes) return null;
            return "'" + name + "' is " + (bytes / 1024) + " KB: the Macintosh " + _configId + "'s 400K single-sided drive reads 400K MFS disks only. "
                + "An 800K disk is double-sided HFS and this machine cannot read it (the real one asks to initialize it). Use a 400K System 1.x to 3.x image.";
        }

        private bool UnmountFloppy(int unit)
        {
            if (unit < 0 || unit >= _hostFloppyDriver.DriveCount) return false;
            if (_floppyMode == MacFloppyMode.EmulatedChip)
            {
                bool removed = StorageManager.Unmount(FLOPPY_CONTROLLER_ID, unit);
                _swim!.NotifyMediaChanged(unit);
                if (removed)
                {
                    // A host-side eject is the paper-clip eject of the real machine: the disk is
                    // out, the drive's disk-in-place sense says so, but nothing tells the System.
                    // Measured 2026-11-02 on a 512K with System 1.1: a minute of guest time after
                    // the eject, zero drive register writes and the Finder still showing the disk.
                    // It learns when it next reads the drive ("Please insert the disk"). The
                    // Finder's own Eject (drag the disk to the Trash) is the way the Mac expects,
                    // and the host follows that through DiskEjected.
                    Logger.Log($"[MacClassic] Disk taken out of drive {unit} by the host. The Macintosh only notices when it next reads that drive; "
                        + "to eject the way the Mac expects, drag the disk to the Trash in the Finder.", Logger.LogLevel.Device);
                }
                return removed;
            }
            DriveFile.Eject(StorageManager, HostFloppyControllerId(unit), 0, () => _hostFloppyDriver.EjectFloppy(unit));
            return true;
        }

        private bool IsFloppyMounted(int unit)
        {
            if (unit < 0 || unit >= _hostFloppyDriver.DriveCount) return false;
            if (_floppyMode == MacFloppyMode.EmulatedChip)
            {
                return StorageManager.IsMounted(FLOPPY_CONTROLLER_ID, unit);
            }
            return _hostFloppyDriver.IsMounted(unit);
        }

        // The guest ejected a disk (the .Sony Eject call in patched-ROM path, the drive's EJECT
        // command on the chip path): the disk is out of the drive, so release it on the host side too.
        // Going through the slot registry keeps its bookkeeping straight and tells the UI.
        private void OnGuestEjectedFloppy(int unit)
        {
            Storage.Unmount(FLOPPY_SLOT_ID, unit);
        }

        // Mount a SCSI hard-disk image from a stream: read it fully into the
        // StorageManager, then put a SCSI hard-disk device on the bus for it.
        private bool MountScsiStream(int unit, System.IO.Stream image, string name, bool readOnly)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController?.Wake();
            if (_scsiBus == null || _scsiTargets == null) return false;
            if (unit < 0 || unit >= SCSI_MAX_TARGETS || unit == SCSI_HOST_ID) return false;
            if (_scsiTargets[unit] != null) return false; // already mounted

            byte[] bytes = ReadAllBytes(image);
            if (!StorageManager.MountFromData(SCSI_CONTROLLER_ID, unit, name, bytes, readOnly)) return false;
            if (CreateWiredScsiTarget(unit) == null)
            {
                StorageManager.Unmount(SCSI_CONTROLLER_ID, unit);
                return false;
            }
            Logger.Log($"[MacClassic] Mounted SCSI target {unit}: '{name}' ({(readOnly ? "RO" : "RW")})", Logger.LogLevel.Machine);
            return true;
        }

        // Mount a SCSI hard-disk image from a file path, file-backed through the
        // StorageManager so guest writes land in the file.
        private bool MountScsiFile(int unit, string path, bool readOnly)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController?.Wake();
            if (_scsiBus == null || _scsiTargets == null) return false;
            if (!System.IO.File.Exists(path)) return false;
            if (unit < 0 || unit >= SCSI_MAX_TARGETS || unit == SCSI_HOST_ID) return false;
            if (_scsiTargets[unit] != null) return false;
            if (!StorageManager.Mount(SCSI_CONTROLLER_ID, unit, path, readOnly)) return false;
            if (CreateWiredScsiTarget(unit) == null)
            {
                StorageManager.Unmount(SCSI_CONTROLLER_ID, unit);
                return false;
            }
            Logger.Log($"[MacClassic] Mounted SCSI target {unit}: '{System.IO.Path.GetFileName(path)}' ({(readOnly ? "RO" : "RW")})", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Create a SCSI hard-disk device on the bus at <paramref name="unit"/> and wire its block
        /// callbacks to the machine's <see cref="MachineBase.StorageManager"/>, keyed by
        /// (<c>"scsi0"</c>, unit).
        /// </summary>
        /// <param name="unit">
        /// SCSI ID the device answers to (0 to 6).
        /// </param>
        /// <returns>
        /// The device, or null when the host has not wired the hard-disk factory.
        /// </returns>
        private SCSIFullDevice? CreateWiredScsiTarget(int unit)
        {
            if (SCSIDeviceFactory.HardDiskFactory == null)
            {
                Logger.Log("[MacClassic] SCSI mount failed: SCSIDeviceFactory.HardDiskFactory is not wired by the host.",
                           Logger.LogLevel.Warning);
                return null;
            }

            // Geometry comes from the mounted image through DeviceInfoCallback; the preset only
            // supplies the identity strings and mode pages a generic direct-access disk reports.
            SCSIDeviceConfig config = SCSIDevicePresets.Sun3Disk;
            SCSIFullDevice target = SCSIDeviceFactory.Create(_scsiBus!, (byte)unit, 0, config);
            target.DeviceStart();
            target.ControllerId = SCSI_CONTROLLER_ID;
            target.DeviceUnit = unit;
            target.BlockReadCallback = StorageManager.ReadBlock;
            target.BlockWriteCallback = StorageManager.WriteBlock;
            target.IsMountedCallback = StorageManager.IsMounted;
            target.DeviceInfoCallback = StorageManager.GetDeviceInfo;
            _scsiTargets![unit] = target;
            return target;
        }

        // Unmount: release the image and forget the device. The device object stays
        // attached to the bus until the next Reset (the bus has no public remove), but
        // with its image gone it answers TEST UNIT READY with "not ready", exactly as a
        // drive with no media would.
        private bool UnmountScsiTarget(int unit)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController?.Wake();
            if (_scsiBus == null || _scsiTargets == null) return false;
            if (unit < 0 || unit >= SCSI_MAX_TARGETS) return false;
            if (_scsiTargets[unit] == null) return false;

            _scsiTargets[unit] = null;
            StorageManager.Unmount(SCSI_CONTROLLER_ID, unit);
            Logger.Log($"[MacClassic] Unmounted SCSI target {unit}", Logger.LogLevel.Machine);
            return true;
        }

        private bool IsScsiTargetMounted(int unit)
        {
            if (_scsiTargets == null) return false;
            if (unit < 0 || unit >= SCSI_MAX_TARGETS) return false;
            return _scsiTargets[unit] != null;
        }

        /// <summary>
        /// The SCSI hard-disk device at <paramref name="unit"/>, or null when none is
        /// mounted (or the model has no SCSI). Exposed for tests and diagnostics.
        /// </summary>
        /// <param name="unit">
        /// SCSI ID (0 to 6).
        /// </param>
        /// <returns>
        /// The mounted device, or null.
        /// </returns>
        public SCSIFullDevice? GetScsiTarget(int unit)
        {
            if (_scsiTargets == null || unit < 0 || unit >= SCSI_MAX_TARGETS) return null;
            return _scsiTargets[unit];
        }

        // Read a mount stream fully into a byte array.
        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            if (stream is System.IO.MemoryStream ms)
            {
                return ms.ToArray();
            }

            using System.IO.MemoryStream copy = new System.IO.MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        #endregion Constructors

        #region Bus construction

        private readonly struct BuildResult
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly MC68KCpu Cpu;
            public readonly byte[] Ram;
            public readonly MacClassicModel Model;
            public readonly string ConfigId;
            public readonly uint RamBytes;
            public readonly MOS6522VIA Via;
            public readonly Z8530SCC Scc;
            public readonly SWIM1Controller Swim;
            public readonly MacFloppyMode FloppyMode;
            public readonly NCR5380SCSI? Scsi;
            public readonly SCSIBus? ScsiBus;
            public readonly MacScsiController? ScsiController;
            public readonly MacRTC Rtc;
            public readonly MacVDC Video;
            public readonly MacKeyboard Keyboard;
            public readonly ADBBus? AdbBus;
            public readonly AppleADBModem? AdbModem;
            public readonly HostFloppyDriver HostFloppyDriver;

            public BuildResult(SystemBus.SystemBus bus, MC68KCpu cpu, byte[] ram, MacClassicModel model,
                               string configId, uint ramBytes, MOS6522VIA via, Z8530SCC scc,
                               SWIM1Controller swim, MacFloppyMode floppyMode,
                               NCR5380SCSI? scsi, SCSIBus? scsiBus, MacScsiController? scsiController,
                               MacRTC rtc, MacVDC video, MacKeyboard keyboard, HostFloppyDriver diskEmu,
                               ADBBus? adbBus, AppleADBModem? adbModem)
            {
                Bus = bus;
                Cpu = cpu;
                Ram = ram;
                Model = model;
                ConfigId = configId;
                RamBytes = ramBytes;
                Via = via;
                Scc = scc;
                Swim = swim;
                FloppyMode = floppyMode;
                Scsi = scsi;
                ScsiBus = scsiBus;
                ScsiController = scsiController;
                Rtc = rtc;
                Video = video;
                Keyboard = keyboard;
                AdbBus = adbBus;
                AdbModem = adbModem;
                HostFloppyDriver = diskEmu;
            }
        }

        private static BuildResult BuildComponents(string configId, MacFloppyMode floppyMode)
        {
            string id = string.IsNullOrEmpty(configId) ? "PLUS" : configId.ToUpperInvariant();

            MacClassicModel model;
            uint ramBytes;
            bool hasScsi;
            string canonicalConfig;
            switch (id)
            {
                case "128":
                    model = MacClassicModel.Mac128;
                    ramBytes = 128u * 1024u;
                    hasScsi = false;
                    canonicalConfig = "128";
                    break;
                case "512":
                    model = MacClassicModel.Mac512;
                    ramBytes = 512u * 1024u;
                    hasScsi = false;
                    canonicalConfig = "512";
                    break;
                case "SE":
                    model = MacClassicModel.MacSE;
                    ramBytes = 4u * 1024u * 1024u;
                    hasScsi = true;
                    canonicalConfig = "SE";
                    break;
                case "PLUS":
                default:
                    model = MacClassicModel.MacPlus;
                    ramBytes = 4u * 1024u * 1024u;
                    hasScsi = true;
                    canonicalConfig = "Plus";
                    break;
            }

            // SCC dataCommand pin = A1, channel pin = A2 (Mac wiring).
            MOS6522VIA via = new MOS6522VIA("VIA");
            // PIN ORDER: A1 selects the CHANNEL, A2 selects data-vs-control. The compact Mac maps
            //     bCtl $9FFFF8   aCtl $9FFFFA   bData $9FFFFC   aData $9FFFFE
            // so address bit 1 is the channel and bit 2 is data/control. The port had these two
            // the wrong way round (channelPin: 2, dataCommandPin: 1), which sent every control
            // access to the data register and swapped the channels. Legacy has it right:
            // MachineMac128Memory.cs:222 — new Z8530SCC(0x80_0000, 0x9F_FFFF, 0x20, "SCC", 1, 2).
            //
            // The visible symptom was the mouse: WR9 MIE, WR1 ExtIntEnable and WR15 DCD_IE could
            // never be set, so a quadrature transition never raised an interrupt and the pointer
            // never moved, while the button - a level the ROM polls on VIA PB3, needing nothing
            // from the SCC - kept working.
            Z8530SCC scc = new Z8530SCC("SCC", channelPin: 1, dataCommandPin: 2);
            // SCSI (Plus / SE): the NCR5380 host adapter at ID 7 on its own bus, wrapped in the
            // controller card the scheduler ticks. The chip decodes its eight registers at 0..7;
            // the compact-Mac decoder below maps the board's address window onto them.
            SCSIBus? scsiBus = hasScsi ? new SCSIBus() : null;
            NCR5380SCSI? scsi = hasScsi ? new NCR5380SCSI(scsiBus!, (byte)SCSI_HOST_ID, 0) : null;
            if (scsi != null) scsi.SetAddressRange(0u, 7u);
            MacScsiController? scsiController = hasScsi ? new MacScsiController(scsi!, scsiBus!) : null;
            // One settings file per model, named after its machine id: all Macintoshes keep their
            // files in one folder, and the IIci's pram.bin holds other settings.
            string settingsModel = model switch
            {
                MacClassicModel.Mac128 => "mac128",
                MacClassicModel.Mac512 => "mac512",
                MacClassicModel.MacSE => "macse",
                _ => "macclassic",
            };
            MacRTC rtc = new MacRTC("MacRTC", isBigPram: true, nvramId: "pram-" + settingsModel);
            MacVDC video = new MacVDC("MacVDC");
            MacKeyboard keyboard = new MacKeyboard("MacKeyboard");
            // Mac SE: keyboard and mouse hang on ADB. The transceiver talks to the VIA over the
            // shift register (CB1 clock, CB2 data), the state lines on PB4/PB5 and the interrupt
            // on PB3. The HLE transceiver is a placeholder; the SE ROM only gets through its ADB
            // start-up with the real 342S0440-B firmware (TryEnablePicFirmware).
            ADBBus? adbBus = model == MacClassicModel.MacSE ? new ADBBus("ADBBus") : null;
            AppleADBModem? adbModem = adbBus != null ? new AppleADBModem(adbBus, "AppleADBModem") : null;
            HostFloppyDriver diskEmu = new HostFloppyDriver(driveCount: 2, name: "HostFloppyDriver");

            // Bus — 24-bit address space; RAM only — chips attach below. Use
            // useFastPath:false so chip overlays in IWM / SCC / VIA / SCSI
            // regions can win over bare RAM (RAM only occupies 0..ramBytes-1
            // but the chips live in $40_0000+, so this is mostly belt-and-
            // braces).
            byte[] ram = new byte[ramBytes];

            // RAM ALIASING — the part the port dropped, and the reason the 128K never boots.
            //
            // Legacy built its RAM as:
            //     _ram = new RAM(0x00_0000, 0x3F_FFFF, memsize, "RAM");
            // The object OWNS the whole 4 MB window while holding only memsize bytes, and its
            // FilterAddress masks the address down (_addressBitsMask, sized from the length). So
            // RAM REPEATS every memsize bytes across the entire $00_0000-$3F_FFFF window. That is
            // what the real hardware does: a compact Mac decodes only as many address lines as it
            // has RAM fitted, and the rest of the window is the same chips seen again.
            //
            // The port mapped RAM at RAM_START..ramBytes-1 and left the remainder UNMAPPED. It
            // even kept RAM_END = $3F_FFFF as a constant and then never used it.
            //
            // The Mac Plus has 4 MB, which fills the window exactly, so the Plus was unaffected —
            // and since all three models run the SAME Plus ROM here, the one model that could not
            // show the bug was the one being used to prove the port worked.
            //
            // Measured 2026-09-06, ROM loaded, PC sampled 4000 times after boot:
            //     Plus  53 distinct PCs, idle loop at $4007BA/$4007BC
            //     512   20 distinct PCs, the SAME idle loop
            //     128    6 distinct PCs, stuck in a tight loop at $4001AC..$4001B8
            // ROM+$1AC is the early sizing code. It probes for the address at which RAM wraps;
            // with nothing mapped above 128 KB there is no wrap to find and it never leaves.
            //
            // Reproduced here by installing back-to-back aliases of the SAME array across the
            // window — 32 of them for 128 KB, 8 for 512 KB, 1 for the 4 MB Plus. Both sizes are
            // powers of two so the arithmetic is exact, the aliases share the array (a write
            // through any alias is visible through all of them), and no new bus concept is needed.
            uint ramWindow = RAM_END - RAM_START + 1u;
            uint ramAliases = ramWindow / ramBytes;

            MemoryBuilder memory = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(RAM_START, RAM_START + ramBytes - 1u, ram, "Main_RAM");

            for (uint i = 1; i < ramAliases; i++)
            {
                uint aliasStart = RAM_START + (i * ramBytes);
                memory = memory.Ram(aliasStart, aliasStart + ramBytes - 1u, ram, "RAM_Alias_" + i);
            }

            // Second window: the $60_0000-$6F_FFFF mirror, on 128 and 512 ONLY. Legacy passes
            // enableMirrorRam true for exactly those two and false for Plus and SE
            // (Emulated.Machines/Apple/Machintosh/MachineMachintosh.cs), then calls
            // SetMirrorAddress + EnableMirrorAddress = true. This too was dropped: both
            // RAM_MIRROR_START and RAM_MIRROR_END had no other reference in the package.
            bool hasRamMirror = model == MacClassicModel.Mac128 || model == MacClassicModel.Mac512;
            if (hasRamMirror)
            {
                uint mirrorSpan = RAM_MIRROR_END - RAM_MIRROR_START + 1u;
                uint mirrorAliases = mirrorSpan / ramBytes;
                for (uint i = 0; i < mirrorAliases; i++)
                {
                    uint start = RAM_MIRROR_START + (i * ramBytes);
                    memory = memory.Ram(start, start + ramBytes - 1u, ram, "RAM_Mirror_" + i);
                }
            }

            SystemBus.SystemBus bus = memory.Build();
            // Endian flows automatically from CpuBase via [CpuDescription] on MC68KCpu.

            // Configure chip address ranges per model.
            //
            // VIA quirk: on the classic Mac the VIA is mapped at $E80000-$EFFFFF
            // with each register at +0x200 bytes (register-select on address
            // bits 9-12). The MOS6522VIA chip uses canonical consecutive-byte
            // decoding `(addr - start) & 0xF`, so attaching the chip directly
            // at the Mac range would route every register access to register 0.
            //
            // The chip stays clean; the gap-decoded layout lives in the
            // GappedAddressDecoder wrapper that translates the Mac address
            // (>> 9 & 0xF) before forwarding to the chip's contiguous 16-byte
            // window. Wire the chip at 0..0xF (its canonical layout), then
            // attach the wrapper covering the Mac VIA address range.
            via.SetAddressRange(0u, 0xFu);

            uint iwmStart, iwmEnd;
            if (model == MacClassicModel.MacSE)
            {
                scc.SetAddressRange(SCC_READ_START_SE, SCC_READ_END_SE);
                iwmStart = IWM_START_SE;
                iwmEnd = IWM_END_SE;
            }
            else
            {
                scc.SetAddressRange(SCC_READ_START_128, SCC_READ_END_128);
                iwmStart = IWM_START_128;
                iwmEnd = IWM_END_128;
            }

            // Real IWM/SWIM floppy controller (chip path only). The compact Mac
            // IWM registers sit at $C0_0000 + reg*0x200 (A9-A12 select), which is
            // exactly the SWIM1 decode ((addr - start) >> 9 & 0xF), so the chip
            // attaches directly over the IWM window. Block I/O is backed by the
            // StorageManager ("floppy0"): the chip's drive 0 (internal) reads unit 0
            // and its drive 1 (external) reads unit 1, chosen by the IWM drive-select
            // bit the ROM sets; SWIM1 reads 512-byte sectors and GCR-encodes each
            // track on demand via MacGcrCodec. The chip's clock is 7.8336 MHz on the
            // 128K/512K/Plus and 15.6672 MHz on the SE (Guide to the Macintosh Family
            // Hardware, chapter 9); it sets the one-second enable hold.
            // In patched-ROM path the chip is there too, with no storage wired to it: the ROM's
            // drive probe finds connected drives with no disk in them, and the patched-in
            // driver does the disk work through the host call instead.
            SWIM1Controller swim = new SWIM1Controller(iwmStart, iwmEnd - iwmStart + 1, "SWIM");
            swim.ControllerId = FLOPPY_CONTROLLER_ID;
            swim.ClockHz = model == MacClassicModel.MacSE ? SWIM1Controller.ClockHz15M : SWIM1Controller.ClockHz7M;
            // The 128K and 512K shipped the 400K single-sided drive, whose speed the board sets
            // through the disk-speed pulse train (see MacDiskSpeedControl); the 512Ke, Plus and
            // SE have the self-regulating 800K drive.
            swim.DriveKind = model == MacClassicModel.Mac128 || model == MacClassicModel.Mac512
                ? SonyDriveKind.SingleSided400K
                : SonyDriveKind.DoubleSided800K;
            // SCC write window is handled by the same chip via address
            // mirroring; the chip-level Z8530 ignores write-vs-read decoding
            // beyond the channel/data-command pins, so a second attach
            // covering the write window is not required.

            // The NCR5380 decodes its 8 registers from contiguous low bits;
            // the compact Mac wires them at a 0x10 stride with a pseudo-DMA
            // window. The chip stays canonical (0..7); MacScsiAddressDecoder
            // (attached below) translates the Mac bus layout. SetAddressRange
            // is informational only here.
            if (scsi != null)
            {
                scsi.SetAddressRange(0u, 0x7u);
            }

            // RTC has no MMIO window on the Mac — it's pin-driven from the
            // VIA. Wire it with a zero-size dummy range so IMemoryDevice is
            // satisfied; the chip never receives memory traffic.
            rtc.SetAddressRange(0, 0);

            // host call — a single byte inside the IWM region ($C0_0069). The
            // HostFloppyDriver owns just this byte; the IWM owns the rest of the window.
            diskEmu.SetAddressRange(PV_TRAP_ADDR, PV_TRAP_ADDR);

            bus.AttachMemoryDevice(new GappedAddressDecoder(via, VIA_START, VIA_END, shift: 9, mask: 0xF));
            // The SCC answers in TWO windows: reads at $80_0000 (SE: $90_0000) and writes at
            // $A0_0000 (SE: $B0_0000). Only the read window was ever attached, so every control
            // WRITE the ROM made fell into unmapped space.
            //
            // That is why the mouse took clicks but never moved. The button is a level on VIA PB3
            // which the ROM polls, so it needs nothing from the SCC. Movement is the quadrature
            // lines raising an SCC external/status interrupt — and that interrupt is gated on WR1
            // ExtIntEnable, WR15 DCD_IE and WR9 MIE, none of which the ROM could ever set.
            // Measured 2026-09-08 on the 128K, 512K and Plus, booted to the Finder: 400 injected
            // movements produced ZERO SCC interrupts, MIE read back clear, and the System's
            // cursor globals never left (15,15).
            //
            // The two windows differ only in address bit 21, on every model, so one mirror mask
            // covers both. Legacy did the same thing with
            // MachineMac128Memory.cs:223 — _scc.SetMirrorAddress(0xA0_0000, 0xBF_FFFF).
            // The port kept SCC_WRITE_START_128 / _END_128 as constants and then used them
            // nowhere; a comment claimed the second attach "is not required".
            bus.AttachMemoryDevice(new MirrorDecoder(scc, SCC_WRITE_MIRROR_MASK));

            // Floppy controller window, the same on both floppy paths because the path can
            // change at run time: the host call (HostFloppyDriver, the single byte $C0_0069 the patched
            // driver writes; the ROM as shipped never touches it) and then the SWIM1 controller.
            // HostFloppyDriver MUST attach BEFORE the controller because the MemoryMapper is
            // first-registration-wins and the controller covers the whole $C0_0000-$DF_FFFF
            // window — otherwise it swallows the host-call write and the patched driver never
            // dispatches (boot spins on the blinking-disk wait).
            bus.AttachMemoryDevice(diskEmu);
            bus.AttachMemoryDevice(swim);

            if (scsiController != null)
            {
                // Compact-Mac SCSI window: address bits 4-6 pick the register (reads on the
                // even base $580000, writes on the odd base $580001, as the ROM's SCSI Manager
                // keeps them), and address bit 9 is the pseudo-DMA data path that holds the
                // processor until the chip raises DRQ. See CompactMacScsiDecoder.
                bus.AttachMemoryDevice(new CompactMacScsiDecoder(scsiController, SCSI_START, SCSI_END, "SCSI"));
            }

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            return new BuildResult(bus, cpu, ram, model, canonicalConfig, ramBytes,
                                   via, scc, swim, floppyMode, scsi, scsiBus, scsiController, rtc, video, keyboard, diskEmu,
                                   adbBus, adbModem);
        }

        #endregion Bus construction

        #region Wiring

        private void WireVideo()
        {
            // Pull framebuffer bytes from main RAM. The Mac BW video is a
            // 1-bit linear bitmap; MacVDC walks the buffer one byte at a
            // time, MSB-first.
            _video.AttachRamRead(addr =>
            {
                uint idx = addr;
                if (idx < _ram.Length) return _ram[idx];
                return 0;
            });
            _video.SetVideoBaseAddress(ComputeMainVideoBaseAddress());
        }

        private uint ComputeMainVideoBaseAddress()
        {
            // 21888 bytes (0x5580) is the framebuffer payload (512 * 342 / 8 = 21888).
            // The legacy uses $5900 = 22784 bytes of framebuffer slop at the top of RAM,
            // matching Inside Macintosh's documented offset.
            return (uint)(_ram.Length - 0x5900);
        }

        private uint ComputeAltVideoBaseAddress()
        {
            return (uint)(_ram.Length - 0xD900);
        }

        private void WireVia()
        {
            // The SCC's request line rests high; low means "a character was received" (Inside Macintosh
            // III-39). The SCC does not model its request function, so the line never goes low. Left
            // low, the ROM's disk driver put a byte on the stack in every turn of its wait for a
            // sector, and the stack grew into the heap: System 7.0 stopped with "address error".
            _via.SetPortAInput(PA_SCC_WAIT_REQUEST);

            // VIA Port A — overlay (PA4 on the 128/512/Plus), alt video page (PA6), SCC W/REQ (PA7).
            _via.OnPortAOutput += (data, mask) =>
            {
                _viaPortA = data;
                // PA2..PA0 set the sound volume at once (Guide ch. 13 p. 431); PA3 picks the
                // buffer the next line is read from (ReadSoundAndSpeedWord).
                _sound.SetVolume(data & PA_VOLUME, _soundTick);
                if (_model == MacClassicModel.MacSE)
                {
                    // Mac SE: PA4 is the floppy bay select for the two internal drives (0 = upper,
                    // 1 = lower; the external drive is the chip's own second enable), not the
                    // overlay; the SE's ROM overlay ends on the first write to RAM (see LoadRom).
                    // Treating PA4 as the overlay here mapped the ROM back over RAM when the SE
                    // ROM selected a drive, and the System crashed (MemTop at $108 read as the
                    // ROM's bytes).
                    _swim.SetBoardDriveSelectLine((data & PA_SE_DRIVE_SELECT) != 0);
                }
                else
                {
                    // Overlay: PA4 high = ROM mapped at $0, low = RAM mapped at $0.
                    bool overlay = (data & PA_OVERLAY) != 0;
                    if (overlay != _overlayEnabled)
                    {
                        SetOverlay(overlay);
                    }
                }

                // Video page: PA6 high = main ($1A700 offset), low = alt ($12700 offset).
                bool mainPage = (data & PA_VIDEO_PAGE) != 0;
                _video.SetVideoBaseAddress(mainPage
                    ? ComputeMainVideoBaseAddress()
                    : ComputeAltVideoBaseAddress());

                // PA7 is NOT touched here. It is SCC W/REQ, an input the SCC drives; see
                // PA_SCC_WAIT_REQUEST. Resetting the SCC from this handler is what kept the
                // mouse from moving: the reset cleared WR9 MIE, WR1 ExtIntEnable and WR15
                // DCD_IE right after the ROM had set all three, so a quadrature transition on
                // DCD never became an interrupt. The button went on working throughout because
                // it is a level on VIA PB3 that the ROM polls, needing nothing from the SCC.
                // The SCC is reset from the machine's own Reset(), and nowhere else.

                // Disk SEL (PA5): selects which Sony disk register the IWM phase
                // lines address, and the drive head. Real IWM path only.
                _swim.SetHeadSelect((data & PA_DISK_SEL) != 0);

                // RTC enable lives on Port B (PB2) in the compact-Mac wiring,
                // not Port A — no RTC pin work here.
            };

            // VIA Port B — RTC pins (PB0..PB2). PB7 is the sound-enable line; it is not read here
            // because timer 1 can toggle the pin without a port write, so the sound output samples
            // the pin's level at every scan line instead (ReadSoundAndSpeedWord).
            _via.OnPortBOutput += (data, mask) =>
            {
                // The clock chip is on for as long as PB2 is 0: "set the serial enable line (rTCEnb)
                // to 0. Keep the serial enable line low during the entire transaction" (Inside
                // Macintosh, volume III, chapter 2, "The Real-Time Clock"). Until 2026-12-28 this
                // was the other way round, so no command of any ROM reached the chip. One write can
                // change all three lines: the chip must see its enable line and the data bit before
                // the clock edge that takes the bit in.
                _rtc.SetEnable((data & 0x04) == 0);
                _rtc.SetDataIn((data & 0x01) != 0);  // PB0
                _rtc.SetClock((data & 0x02) != 0);   // PB1
                // Mac SE: PB4/PB5 are the ADB transceiver state lines (the SE ROM writes them at
                // ROM $403946..$403962 with the ORB masked by $CF).
                if (_adbModem != null) _adbModem.SetViaState((byte)((data >> 4) & 0x03));
                // Mac SE: PB6 masks the SCSI interrupt (low = pass). A write that opens the mask
                // while the chip already interrupts must raise the level at once.
                if (_model == MacClassicModel.MacSE)
                {
                    bool enabled = (data & PB_SE_SCSI_IRQ_DISABLE) == 0;
                    if (enabled != _scsiIrqEnabled)
                    {
                        _scsiIrqEnabled = enabled;
                        UpdateCpuInterrupt();
                    }
                }

                // Update VIA Port B input so a read-back reflects the RTC
                // data line on PB0 along with the mouse-button bit.
                UpdatePortBInputs();
            };

            // CB2 output drives the keyboard data line.
            _via.OnCb2Output += state =>
            {
                // The legacy uses the shift-register byte path (OnShiftOutput)
                // rather than per-bit CB2; we keep both wired so either
                // surface works.
            };

            // Shift register output = a complete byte sent to the keyboard (M0110) or, on the
            // SE, a command byte for the ADB transceiver.
            _via.OnShiftOutput += data =>
            {
                if (_adbModem != null) _adbModem.OnByteFromHost(data);
                else _keyboard.ReceiveByte(data);
            };

            // VIA IRQ → CPU IPL 1.
            _via.OnInterruptChanged += asserted =>
            {
                _viaIrqAsserted = asserted;
                UpdateCpuInterrupt();
            };
        }

        private void WireScc()
        {
            // SCC IRQ → CPU IPL 2.
            _scc.OnInterruptChanged += asserted =>
            {
                _sccIrqAsserted = asserted;
                UpdateCpuInterrupt();
            };

            // Channel TX → ConnectionManager (future) — for now, just log
            // so we have a hook surface ready.
            _scc.OnChannelATransmit += b =>
                Logger.Log($"[MacClassic] SCC channel A TX: 0x{b:X2}", Logger.LogLevel.Device);
            _scc.OnChannelBTransmit += b =>
                Logger.Log($"[MacClassic] SCC channel B TX: 0x{b:X2}", Logger.LogLevel.Device);
        }

        private void WireKeyboard()
        {
            // Keyboard byte → VIA shift register (the M0110 protocol).
            _keyboard.OnByteSent += data => _via.QueueShiftInput(data);
        }

        // Mac SE: transceiver → VIA. The HLE model delivers whole bytes into the shift register;
        // the firmware model is wired bit by bit in TryEnablePicFirmware. Both report their
        // interrupt line, which the ROM reads on PB3 (active low).
        private void WireAdb()
        {
            if (_adbModem == null) return;
            _adbModem.OnDataToHost += b => _via.QueueShiftInput(b);
            _adbModem.OnIrqChanged += asserted =>
            {
                _adbIrqAsserted = asserted;
                UpdatePortBInputs();
            };
        }

        /// <summary>
        /// Mac SE only: replace the HLE ADB transceiver with the real 342S0440-B firmware running on
        /// its PIC, wired to the VIA bit by bit: each CB1 edge shifts one CB2 bit into the shift
        /// register, the firmware pulls command bits out of it the same way, and the VIA's CB2
        /// output is the shared data line the firmware reads.
        /// </summary>
        /// <param name="firmware">
        /// The 342S0440-B program image.
        /// </param>
        /// <returns>
        /// True when the firmware transceiver is active (also when it already was); false on a model
        /// without ADB or with no image.
        /// </returns>
        public bool TryEnablePicFirmware(byte[] firmware)
        {
            if (_adbBus == null || firmware == null || firmware.Length == 0) return false;
            if (_adbModem is AppleADBModemPic) return true;

            // The PIC is Harvard: its program lives inside; the bus only satisfies the CPU base class.
            ISystemBus picBus = new SystemBus.SystemBus();
            // The transceiver converts elapsed scheduler ticks into its own instructions, so it
            // needs to know what a tick is worth (see the scheduler set-up in the constructor).
            const double AdbPicInstrHz = 3_686_400.0 / 4.0;
            AppleADBModemPic pic = new AppleADBModemPic(picBus, _adbBus, firmware,
                picInstrPerHostTick: AdbPicInstrHz / _schedulerTickHz, name: "AppleADBModemPic");
            pic.OnShiftBitToHost += bit => _via.ExternalShiftInBit(bit);
            _via.ExternalShiftOutEnabled = true;
            pic.OnPullHostBit += () => _via.ExternalShiftOutBit();
            _via.OnCb2Output += level => pic.SetVia1Cb2(level);
            _adbBus.ApplyPicFirmwareCalibration();
            pic.OnIrqChanged += asserted =>
            {
                _adbIrqAsserted = asserted;
                UpdatePortBInputs();
            };
            _adbModem = pic;
            pic.Reset();
            UpdatePortBInputs();
            Logger.Log("[MacClassic] ADB: real 342S0440-B transceiver firmware active.", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Mac SE only: look for the 342S0440-B transceiver firmware (<c>342s0440-b.bin</c>) next to
        /// the ROM and enable it when found.
        /// </summary>
        /// <param name="dir">
        /// Machine home or ROM folder to search; the <c>ROMs</c>, <c>Firmware</c> and <c>Adb</c>
        /// sub-folders are tried as well.
        /// </param>
        /// <returns>
        /// True when the firmware was found and is active.
        /// </returns>
        public bool TryLoadAdbFirmwareFromDirectory(string dir)
        {
            if (_adbBus == null || string.IsNullOrWhiteSpace(dir)) return false;
            const string FwName = "342s0440-b.bin";
            string[] candidates =
            {
                Path.Combine(dir, FwName),
                Path.Combine(dir, "ROMs", FwName),
                Path.Combine(dir, "Firmware", FwName),
                Path.Combine(dir, "Adb", FwName),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!File.Exists(candidates[i])) continue;
                byte[] fw;
                try { fw = File.ReadAllBytes(candidates[i]); }
                catch (IOException) { continue; }
                if (TryEnablePicFirmware(fw))
                {
                    Logger.Log($"[MacClassic] ADB: loaded transceiver firmware from {candidates[i]} ({fw.Length} bytes).", Logger.LogLevel.Machine);
                    return true;
                }
            }
            Logger.Log("[MacClassic] ADB: no 342s0440-b.bin found; the Mac SE ROM will wait in its ADB start-up.", Logger.LogLevel.Warning);
            return false;
        }

        private void WireHostFloppyDriver()
        {
            // The host call Sony driver reads / writes Mac RAM (parameter blocks,
            // drive-status records, and the read/write data buffers). Wire it
            // straight through the system bus — during disk I/O the overlay is
            // off so these all resolve to RAM (RAM is based at bus address 0,
            // matching the legacy GetRamBase() == 0).
            _hostFloppyDriver.SetMemoryAccessors(
                addr => _bus.ReadMemory(addr & 0x00FF_FFFF),
                (addr, value) => _bus.WriteMemory(addr & 0x00FF_FFFF, value));

            // A guest Eject takes the disk out of the drive; the host side follows.
            _hostFloppyDriver.DiskEjected += OnGuestEjectedFloppy;

            // Real IWM path: back the SWIM1 controller with the StorageManager so
            // a mounted "floppy0" image is GCR-served to the stock ROM's .Sony
            // driver. The mount-state drives the Sony "disk-in-place" sense. Wired
            // ONCE; which unit a read reaches is decided by the chip's drive-select.
            // On the patched-ROM path the floppy slot routes mounts to HostFloppyDriver instead, so the
            // chip's drives report no disk there; the wiring itself is the same on both paths.
            _swim.BlockReadCallback = StorageManager.ReadBlock;
            _swim.BlockWriteCallback = StorageManager.WriteBlock;
            _swim.IsMountedCallback = StorageManager.IsMounted;
            _swim.DeviceInfoCallback = StorageManager.GetDeviceInfo;
            _swim.DiskEjected += OnGuestEjectedFloppy;
        }

        // Mac SE only: the NCR5380 interrupt pin reaches the processor, gated by VIA PB6, on the
        // SCC's level. The 128K/512K have no SCSI and the Plus ROM never enables the chip's
        // interrupt path, so nothing is wired there.
        private void WireScsiInterrupt()
        {
            if (_scsi == null || _model != MacClassicModel.MacSE) return;
            _scsi.OnInterrupt += asserted =>
            {
                _scsiIrqAsserted = asserted;
                UpdateCpuInterrupt();
            };
        }

        private void UpdateCpuInterrupt()
        {
            // SCC (level 2) wins over VIA (level 1) on the compact Mac; on the SE an unmasked SCSI
            // interrupt shares level 2.
            int level;
            if (_sccIrqAsserted || (_scsiIrqAsserted && _scsiIrqEnabled)) level = 2;
            else if (_viaIrqAsserted) level = 1;
            else level = 0;

            _cpu.PendingInterruptLevel = level;
            _cpu.PendingInterruptVector = 0; // auto-vectored
        }

        private void UpdatePortBInputs()
        {
            byte portB = 0;
            if (_rtc.DataOut) portB |= 0x01;           // PB0 = RTC data (input direction)
            if (_adbBus != null)
            {
                // Mac SE: PB3 = /ADB.INT from the transceiver (reads 1 while no interrupt is
                // pending). The mouse and keyboard are on ADB, so there is no button or
                // quadrature on this port; PB4/PB5 are outputs the VIA composes from ORB.
                if (!_adbIrqAsserted) portB |= 0x08;
            }
            else
            {
                // PB3 = mouse button (active-low). PB4 / PB5 = mouse X2 / Y2 quadrature.
                if (!_mouseButtonPressed) portB |= 0x08;   // active-LOW: high means released
                portB |= _mouseQuadBits;                   // PB4 / PB5
            }
            _via.SetPortBInput(portB);
        }

        #region Absolute pointer (IAbsolutePointerMachine)

        /// <inheritdoc/>
        /// <remarks>
        /// Always available on a compact Macintosh: the path writes the System's own cursor
        /// globals, which every 68k Mac ROM keeps at the same low-memory addresses.
        /// </remarks>
        /// <inheritdoc/>
        /// <remarks>
        /// With the counting 68K core the run loop advances the device scheduler by each
        /// instruction's own cycle count and the real average is whatever the ROM and the System
        /// execute; with the fast core this is the value one tick is worth. See
        /// <see cref="AverageCyclesPerInstruction"/>.
        /// </remarks>
        public override double CpuCyclesPerInstruction
        {
            get { return AverageCyclesPerInstruction; }
        }

        /// <inheritdoc/>
        public bool AbsolutePointerSupported => true;

        /// <inheritdoc/>
        /// <remarks>
        /// False: the compact Macintosh draws its OWN arrow, so leaving the host cursor visible would
        /// put two arrows on the same pixel.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        /// <summary>
        /// Applies the standard pointer options.
        /// </summary>
        /// <param name="args">
        /// Arguments from the host's saved per-machine configuration.
        /// </param>
        /// <remarks>
        /// The option NAMES and their parsing are shared with every other machine that offers
        /// them (<see cref="AbsolutePointerOptions"/>); only the defaults below belong to this
        /// machine. Absolute delivery is ON by default because it is strictly better in a window,
        /// and the host falls back to relative motion by itself for as long as the System has not
        /// yet taken ownership of its cursor globals.
        /// </remarks>
        public void ConfigureFromArgs(string[] args)
        {
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            AbsolutePointerEnabled = AbsolutePointerOptions.ParseAbsoluteMouse(args, true);
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, false);

            string floppyPrefix = "--" + FloppyOption + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(floppyPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string value = args[i].Substring(floppyPrefix.Length).Trim();
                if (string.Equals(value, "chip", StringComparison.OrdinalIgnoreCase)) SetFloppyMode(MacFloppyMode.EmulatedChip);
                else if (string.Equals(value, "patched-rom", StringComparison.OrdinalIgnoreCase)) SetFloppyMode(MacFloppyMode.PatchedRom);
                else throw new ArgumentException("macclassic: " + FloppyOption + " must be chip or patched-rom, not '" + value + "'.");
            }

            // --modem-port=terminal|printer and --printer-port=terminal|printer.
            for (int i = 0; i < args.Length; i++)
            {
                _serialPorts.TryConfigure(args[i]);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Off by default, so the machine behaves exactly as it did before this mode existed
        /// until a host asks for it. Switching it on forgets the last delivered position, so the
        /// very next call places the pointer even if the coordinate repeats one sent earlier.
        /// </remarks>
        public bool AbsolutePointerEnabled
        {
            get => _absolutePointerEnabled;
            set
            {
                if (_absolutePointerEnabled == value) return;
                _absolutePointerEnabled = value;
                _absolutePointer.Forget();
            }
        }

        /// <inheritdoc/>
        public int PointerScreenWidth => _video.Capabilities.Width;

        /// <inheritdoc/>
        public int PointerScreenHeight => _video.Capabilities.Height;

        /// <inheritdoc/>
        /// <remarks>
        /// The BUTTON still goes through the quadrature path, because a button is not a
        /// coordinate and VIA PB3 is the only way the ROM learns about it. Only the position
        /// takes the short cut. The Mac SE learns about the button from a packet of its ADB mouse.
        /// </remarks>
        public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
        {
            _mouseButtonPressed = button1;
            _adbBus?.SetMouseDelta(0, 0, button1, button2);   // the button, no movement

            if (!_absolutePointerEnabled) return false;

            // Pin to the screen here rather than trusting the caller. A scaled or letterboxed
            // host window can report a coordinate in its black bars, and an off-screen pointer
            // written into RawMouse would put the cursor somewhere the user cannot reach it.
            int width = PointerScreenWidth;
            int height = PointerScreenHeight;
            if (width <= 0 || height <= 0) return false;

            if (x < 0) x = 0; else if (x >= width) x = width - 1;
            if (y < 0) y = 0; else if (y >= height) y = height - 1;

            // Two very different answers used to share one "false": "the guest cannot own its
            // pointer yet" and "it is already on that pixel". The host treats false as "fall back
            // to relative motion", so the second one made it apply a relative delta ON TOP of a
            // position that was already correct. At a render scale of 3 most host moves land on
            // the same guest pixel, so most events took that path, the cursor ran ahead of the
            // real pointer and snapped back on the next accepted write. That is the jumping, and
            // it got worse the larger the window — which is exactly how it was reported.
            //
            // So readiness is asked separately, and an unchanged position is a success: the
            // machine HAS taken responsibility for the pointer, there was simply nothing to write.
            if (!_absolutePointer.GuestHasStarted(width, height)) return false;

            if (_absolutePointer.Deliver(x, y, width, height) && _adbBus != null) MakeSeSeeTheNewPosition(x);
            return true;
        }

        // The SE ROM's cursor routine ($418FB8) does nothing when the new position (MTemp, $828) and the
        // raw one (RawMouse, $82C) are the same, as they are after an absolute position; the routine of
        // the Plus ($401E86) goes on. One pixel between them makes the SE's routine move the pointer that
        // pixel, onto the new position.
        private void MakeSeSeeTheNewPosition(int x)
        {
            const uint RawMouseHorizontal = MacLowMemoryPointer.RawMouseAddress + 2;
            int beside = x == 0 ? 1 : x - 1;
            Bus.WriteMemory(RawMouseHorizontal, (byte)(beside >> 8));
            Bus.WriteMemory(RawMouseHorizontal + 1, (byte)beside);
        }

        #endregion Absolute pointer (IAbsolutePointerMachine)

        /// <summary>
        /// Delivers relative pointer movement and button state from the host.
        /// </summary>
        /// <param name="deltaX">Horizontal movement in host pixels; positive is right.</param>
        /// <param name="deltaY">Vertical movement in host pixels; positive is down.</param>
        /// <param name="button1">True while the mouse button is held.</param>
        /// <param name="button2">Ignored - the Macintosh mouse has one button.</param>
        /// <remarks>
        /// Only ACCUMULATES. The guest is fed one quadrature transition at a time from the run
        /// loop, because the ROM infers direction from the phase of two lines and cannot see a
        /// jump. This is called on the UI thread through the engine lock, so it must stay cheap
        /// and must not touch the chips.
        /// </remarks>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            if (_adbBus != null)
            {
                // Mac SE: the mouse is an ADB device.
                _adbBus.SetMouseDelta(deltaX, deltaY, button1, button2);
                return;
            }
            _pendingMouseDeltaX += deltaX;
            _pendingMouseDeltaY += deltaY;

            if (_pendingMouseDeltaX > MaxMouseDelta) _pendingMouseDeltaX = MaxMouseDelta;
            else if (_pendingMouseDeltaX < -MaxMouseDelta) _pendingMouseDeltaX = -MaxMouseDelta;

            if (_pendingMouseDeltaY > MaxMouseDelta) _pendingMouseDeltaY = MaxMouseDelta;
            else if (_pendingMouseDeltaY < -MaxMouseDelta) _pendingMouseDeltaY = -MaxMouseDelta;

            _mouseButtonPressed = button1;
        }

        /// <summary>
        /// Hands the guest at most one horizontal and one vertical quadrature transition.
        /// </summary>
        /// <remarks>
        /// Ported from MachineMac128Memory.MouseMove. Each step toggles the channel's DCD line
        /// and then sets the Port B bit when the movement direction matches the NEW DCD state -
        /// that phase relationship is the whole direction signal, and inverting it gives a mouse
        /// that tracks backwards while still appearing to work.
        /// </remarks>
        private void StepMouseQuadrature()
        {
            bool movedX = _pendingMouseDeltaX != 0;
            bool movedY = _pendingMouseDeltaY != 0;

            // NOTE the early return this does NOT do. Returning when nothing moved would skip
            // UpdatePortBInputs, and PB3 is the BUTTON — so a click with the mouse held still
            // never reached the guest. Caught by TheButtonIsActiveLow, 2026-09-06: PB3 stayed low
            // because Port B had never been refreshed since construction.
            if (!movedX && !movedY)
            {
                UpdatePortBInputs();
                return;
            }

            if (movedX)
            {
                bool left = _pendingMouseDeltaX < 0;
                if (left) _pendingMouseDeltaX++; else _pendingMouseDeltaX--;

                _dcdA = !_dcdA;
                _mouseQuadBits = (byte)(_mouseQuadBits & ~(1 << 4));
                if (left == _dcdA) _mouseQuadBits |= 1 << 4;
            }

            if (movedY)
            {
                bool down = _pendingMouseDeltaY > 0;
                if (down) _pendingMouseDeltaY--; else _pendingMouseDeltaY++;

                _dcdB = !_dcdB;
                _mouseQuadBits = (byte)(_mouseQuadBits & ~(1 << 5));
                if (down == _dcdB) _mouseQuadBits |= 1 << 5;
            }

            // DCD is what actually interrupts the CPU for mouse movement.
            _scc.SetDCD(_dcdA, _dcdB);
            UpdatePortBInputs();
        }

        private void SetOverlay(bool enabled)
        {
            _overlayEnabled = enabled;
            _bus.SetOverlayEnabled("ROM-Overlay", enabled);
        }

        #endregion Wiring

        #region ROM loading

        /// <summary>
        /// Install a Macintosh ROM image. The ROM is mapped at
        /// <c>$40_0000</c> and a toggleable overlay maps it over
        /// <c>$00_0000</c> while <see cref="OverlayEnabled"/> is true.
        /// Supported sizes: 64 KB / 128 KB / 256 KB / 512 KB.
        /// </summary>
        /// <param name="romBytes">ROM image bytes.</param>
        /// <returns>True when the install succeeded; false when the ROM size is not a valid Mac ROM size.</returns>
        public bool LoadRom(byte[] romBytes)
        {
            if (romBytes == null) throw new ArgumentNullException(nameof(romBytes));

            int size = romBytes.Length;
            if (size != 64 * 1024 && size != 128 * 1024 && size != 256 * 1024 && size != 512 * 1024)
            {
                Logger.Log($"[MacClassic] WARNING: ROM size {size} bytes is not 64/128/256/512 KB — refusing to install.",
                           Logger.LogLevel.Warning);
                return false;
            }

            // Keep the image as given; the floppy path decides what goes into the window.
            _romImage = (byte[])romBytes.Clone();
            romBytes = RomImageForFloppyPath(_romImage);

            // Install the ROM across the $40_0000 window the way the board decodes it.
            InstallRomWindow(romBytes);
            _installedRom = romBytes;

            // Install the same bytes at $00_0000 as a toggleable overlay
            // (enabled = overlay mode on, mapped on top of RAM).
            int overlayWindow = Math.Min(size, (int)_ramBytes);
            byte[] overlayBytes = new byte[overlayWindow];
            Array.Copy(romBytes, 0, overlayBytes, 0, overlayWindow);
            _installedOverlay = overlayBytes;
            // The 128/512/Plus leave the overlay through VIA PA4; the SE leaves it on the first
            // write to RAM address space, so its overlay switches itself off in the bus.
            _bus.InstallOverlay(RAM_START, RAM_START + (uint)overlayWindow - 1, overlayBytes,
                                readOnly: true, name: "ROM-Overlay", enabled: _overlayEnabled,
                                disableOnWrite: _model == MacClassicModel.MacSE);

            uint checksum = MacRomLoader.ComputeChecksum(romBytes);
            Logger.Log($"[MacClassic] ROM installed: {MacRomLoader.GetRomName(checksum)} ({size / 1024} KB, checksum=0x{checksum:X8})",
                       Logger.LogLevel.Machine);

            _romLoaded = true;
            return true;
        }

        // ── IDeferredRomMachine ───────────────────────────────────────────

        // The board's per-scan-line read of one sound-buffer word: word number _scanLine in the
        // buffer VIA PA3 selects (main at RAM top - $300, alternate at RAM top - $5F00; Inside
        // Macintosh III gives $1FD00 and $1A100 for the 128K, add $60000 for the 512K; the SE has
        // the main buffer only, Guide ch. 13 p. 429). The high byte is the sound sample and goes
        // to the sound output with the level of the VIA's PB7 sound-enable pin at this line. The
        // low byte is the 400K drive's speed value: after the 370th word the frame's average goes
        // to the drive, on the models whose drive listens.
        private void ReadSoundAndSpeedWord()
        {
            bool mainBuffer = _model == MacClassicModel.MacSE || (_viaPortA & PA_SOUND_PAGE) != 0;
            uint bufferBase = mainBuffer ? _ramBytes - 0x300u : _ramBytes - 0x5F00u;
            uint wordAddress = bufferBase + (uint)(_scanLine * 2);
            byte sample = _ram[wordAddress % (uint)_ram.Length];
            byte code = _ram[(wordAddress + 1u) % (uint)_ram.Length];
            _sound.ScanLine(sample, _via.PortBPin7, _soundTick);
            _scanLine++;
            if (_scanLine >= MacDiskSpeedControl.WordsPerFrame) _scanLine = 0;
            if (_swim.DriveKind == SonyDriveKind.SingleSided400K && _diskSpeedControl.AddScanLineCode(code))
            {
                _swim.SetSpeedControlLevel(_diskSpeedControl.LastFrameAverageSteps);
            }
        }

        /// <summary>
        /// The bytes that go into the ROM window for the current floppy path: a copy of the image as
        /// given on the chip path; on the patched-ROM path the image with its .Sony driver replaced
        /// by the small driver that calls the host (see <see cref="CompactMacFloppyDriverRomPatch"/>), with a
        /// real checksum. A ROM the patch does not know (an SE ROM, a 64 KB image) is used as it is
        /// and its floppy will not work on that path; that is said in the log rather than hidden.
        /// </summary>
        /// <param name="pristine">
        /// The ROM image as the host gave it.
        /// </param>
        /// <returns>
        /// A new array of the same length.
        /// </returns>
        private byte[] RomImageForFloppyPath(byte[] pristine)
        {
            if (_floppyMode == MacFloppyMode.PatchedRom)
            {
                if (CompactMacFloppyDriverRomPatch.Apply(pristine, out byte[]? patched)) return patched!;
                Logger.Log("[MacClassic] patched-rom floppy path, but no .Sony driver header was found in this ROM image; "
                    + "installing it unchanged. The floppy will not work on this path.", Logger.LogLevel.Warning);
            }
            return (byte[])pristine.Clone();
        }

        /// <summary>
        /// Switch the floppy path at run time: eject the floppies (they live in different places on
        /// the two paths), rewrite the installed ROM for the new path (patched driver in or out) and
        /// reset the machine, as the <c>floppy</c> option promises.
        /// </summary>
        /// <param name="mode">
        /// The path to switch to.
        /// </param>
        public void SetFloppyMode(MacFloppyMode mode)
        {
            if (_floppyMode == mode) return;
            if (mode == MacFloppyMode.PatchedRom && (_model == MacClassicModel.Mac128 || _model == MacClassicModel.Mac512))
            {
                throw new InvalidOperationException("The Macintosh 128K and 512K run their own 64 KB ROM, which has no .Sony driver header the patch knows: the floppy path on these two models is the emulated chip only (floppy=chip).");
            }
            for (int unit = 0; unit < _hostFloppyDriver.DriveCount; unit++)
            {
                if (IsFloppyMounted(unit)) Storage.Unmount(FLOPPY_SLOT_ID, unit);
            }
            _floppyMode = mode;
            if (_romImage != null && _installedRom != null)
            {
                byte[] image = RomImageForFloppyPath(_romImage);
                Array.Copy(image, _installedRom, _installedRom.Length);
                if (_installedOverlay != null) Array.Copy(image, _installedOverlay, _installedOverlay.Length);
                Reset();
            }
            Logger.Log($"[MacClassic] floppy path is now {(mode == MacFloppyMode.EmulatedChip ? "chip (Apple's ROM driver on the emulated IWM)" : "patched-rom (host-served disk image)")}",
                       Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Install the ROM image across the whole <c>$400000</c> to <c>$4FFFFF</c> window the way
        /// the board decodes it, so the ROM's own hardware probes see what a real machine shows them.
        /// </summary>
        /// <remarks>
        /// The ROM select covers one megabyte but the boards decode only the low address lines:
        ///  - Mac 128K / 512K: A0 to A16 go to the ROM pins and nothing above is decoded, so a
        ///    64 KB image repeats every 64 KB and a 128 KB image (the 512Ke upgrade) every 128 KB.
        ///  - Mac Plus / SE: A17 is decoded into the ROM enable while A18 and A19 are not. A 128 KB
        ///    Plus image is therefore selected only in the lower half of each 256 KB period and the
        ///    upper half is open bus; a 256 KB SE image fills the period.
        /// The Plus ROM relies on this at power-on: it compares the long words at <c>$420000</c>
        /// and <c>$440000</c> and treats the machine as a 512Ke without SCSI when they are equal.
        /// With the image mirrored everywhere that test matched and the ROM never scanned the
        /// SCSI bus.
        /// </remarks>
        /// <param name="romBytes">
        /// The ROM image (64, 128, 256 or 512 KB).
        /// </param>
        private void InstallRomWindow(byte[] romBytes)
        {
            const uint Window = ROM_END - ROM_START + 1;
            bool decodesA17 = _model == MacClassicModel.MacPlus || _model == MacClassicModel.MacSE;
            uint period = decodesA17 ? 256u * 1024u : (uint)romBytes.Length;
            if (period < (uint)romBytes.Length) period = (uint)romBytes.Length;
            uint span = Math.Min((uint)romBytes.Length, period);

            int copy = 0;
            for (uint offset = 0; offset < Window; offset += period)
            {
                uint start = ROM_START + offset;
                string name = copy == 0 ? "ROM" : "ROM-mirror-" + copy;
                _bus.InstallOverlay(start, start + span - 1, romBytes, readOnly: true, name: name, enabled: true);
                copy++;
            }
        }

        /// <summary>Set once <see cref="LoadRom(byte[])"/> has installed an image.</summary>
        private bool _romLoaded;

        /// <inheritdoc/>
        public bool IsRomLoaded => _romLoaded;

        /// <summary>
        /// Trap-write signature identifying a patched Mac Plus ROM.
        /// </summary>
        /// <remarks>
        /// The stock ROM installs but does not reach the Finder in this emulator; the patched
        /// image does, which is why it is preferred here. The same signature is what
        /// <c>MacClassicBootTests</c> selects on, so the host boots the machine with exactly the ROM
        /// the boot tests prove works.
        /// </remarks>
        private static readonly byte[] HostCallSignature = { 0x00, 0xC0, 0x00, 0x69 };

        /// <summary>Mac Plus ROM size. Only this size is considered, so a Mac II / IIci image nearby is never picked.</summary>
        private const int MacPlusRomSize = 128 * 1024;

        /// <summary>
        /// The ROM size this machine's configured model actually takes.
        /// </summary>
        /// <value>65536 for a 128K / 512K, 131072 for a Plus, 262144 for an SE.</value>
        /// <remarks>
        /// These are DIFFERENT machines, not one machine with more RAM. The 64 KB 128K/512K ROM
        /// drives a single-sided 400K IWM and no SCSI; the Plus ROM expects an 800K drive and a
        /// 5380. Loading one into the other does not produce a sad Mac — it produces a CPU running
        /// code for hardware that is not there, and the video circuit then shows raw RAM as
        /// diagonal stripes. Which is exactly what a Mac 128K did here when this used to accept any
        /// 128 KB image whatever the model.
        /// </remarks>
        private int ExpectedRomSize
        {
            get
            {
                switch (_model)
                {
                    case MacClassicModel.MacSE:
                        return 256 * 1024;

                    // The 128K and 512K take their own 64 KB ROM (28BA61CE and 28BA4E50). Until
                    // 2026-11-02 they were run on the 128 KB Plus image because no 64 KB ROM was on
                    // this box; the legacy emulator did the same. With the real ROM in the ROMs
                    // folder (Internet Archive, Macintosh ROM Archive) that stand-in is gone: the
                    // Plus ROM expects an 800K drive and a SCSI chip these machines do not have.
                    case MacClassicModel.Mac128:
                    case MacClassicModel.Mac512:
                        return 64 * 1024;

                    default:
                        return MacPlusRomSize;
                }
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Searches the machine's ROM folder, then <c>unsorted</c>, then the machine home — the same
        /// order, and for the same reason, as the boot tests: a user's ROM dumps commonly land in
        /// <c>unsorted</c> and the machine should still find them rather than showing a black window.
        /// A patched image anywhere in that search wins over a stock one found earlier.
        /// </remarks>
        public bool TryLoadRomFromDirectory(string romsRoot)
        {
            bool loaded = TryLoadRomImageFromDirectory(romsRoot);
            // Mac SE: the ROM needs the ADB transceiver firmware to get through its start-up; it
            // is supplied next to the ROM, never bundled. A missing image is logged, not fatal.
            if (loaded && _adbBus != null) TryLoadAdbFirmwareFromDirectory(romsRoot);
            return loaded;
        }

        private bool TryLoadRomImageFromDirectory(string romsRoot)
        {
            if (string.IsNullOrWhiteSpace(romsRoot)) return false;

            // The size the CONFIGURED model takes, not the Plus size for everything.
            int wanted = ExpectedRomSize;

            // A file the user picked goes before the search. One of another model's size is
            // refused, and the ROM report then names it.
            IReadOnlyList<RomSlotResult> slots = RomManager.Resolve(GetType(), null, romsRoot);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].State != RomSlotState.Overridden) continue;
                if (slots[i].Data.Length == wanted) return LoadRom(slots[i].Data);
                Logger.Log($"[MacClassic] {slots[i].ResolvedPath} is {slots[i].Data.Length / 1024} KB; the {_model} takes a {wanted / 1024} KB ROM.",
                    Logger.LogLevel.Error);
                return false;
            }

            string[] dirs =
            {
                Path.Combine(romsRoot, "ROMs"),
                Path.Combine(romsRoot, "unsorted"),
                romsRoot,
            };

            byte[]? stockFallback = null;

            // Ranked fallbacks, best first: an image whose checksum is this model's, then any
            // patched image of the right size, then any image of the right size at all.
            byte[]? checksumFallback = null;
            byte[]? pvFallback = null;

            // Every ROM-shaped file considered, with its size, so a failure can say what it DID
            // find rather than only what it wanted. "No ROM found" in a folder that visibly
            // contains ROMs is the least useful message a loader can produce.
            System.Text.StringBuilder seen = new System.Text.StringBuilder();
            int seenCount = 0;
            System.Text.StringBuilder missingDirs = new System.Text.StringBuilder();

            for (int d = 0; d < dirs.Length; d++)
            {
                if (!Directory.Exists(dirs[d]))
                {
                    if (missingDirs.Length > 0) missingDirs.Append(", ");
                    missingDirs.Append(dirs[d]);
                    continue;
                }

                string[] files;
                try { files = Directory.GetFiles(dirs[d]); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;

                    // Check the size from the directory entry BEFORE reading. The Macintosh ROM
                    // folder also holds the 512 KB Mac IIci and 1 MB Quadra images; reading those
                    // in full on every attach just to discard them is pure waste.
                    long size;
                    try { size = new FileInfo(files[f]).Length; }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }

                    if (seenCount < 12)
                    {
                        if (seen.Length > 0) seen.Append(", ");
                        seen.Append('\'').Append(Path.GetFileName(files[f])).Append("' (")
                            .Append(size / 1024).Append(" KB)");
                    }
                    seenCount++;

                    if (size != wanted) continue;

                    byte[] data;
                    try { data = File.ReadAllBytes(files[f]); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }

                    // Belt and braces: the file could have changed between the stat and the read.
                    if (data.Length != wanted) continue;

                    // THE SIZE IS NOT ENOUGH. Two different 256 KB ROMs sit in this folder:
                    //     97221136 - Mac II FDHD & IIx & IIcx.ROM
                    //     B2E362A8 - Mac SE.ROM
                    // Directory order put the Mac II one first, so the Macintosh SE was booting a
                    // Mac II ROM. Measured 2026-09-06: through the host the SE retired ZERO
                    // instructions, while standalone with its own ROM it retires 39 million and
                    // runs clean. A ROM for different silicon does not fail loudly; it hangs the
                    // CPU on the first thing it does not recognise.
                    //
                    // So the checksum CHOOSES; it does not REQUIRE. Making it a hard filter was the
                    // first attempt and it broke every ROM that is the right size but not the exact
                    // known image - a test fixture, a differently-dumped copy - which is a worse
                    // fault than the one being fixed, because those cases are silent too.
                    //
                    // A checksum match therefore wins immediately, and anything else is only
                    // remembered as a fallback for when no match turns up anywhere. The
                    // host-call-signature preference below still chooses between two images that SHARE a
                    // checksum, which is exactly the stock and patched Mac Plus pair.
                    uint expected = MacRomLoader.GetExpectedChecksum(_configId);
                    bool checksumMatches = expected != 0 && MacRomLoader.ComputeChecksum(data) == expected;

                    if (checksumMatches && ContainsSignature(data, HostCallSignature))
                    {
                        Logger.Log($"[MacClassic] Using patched ROM {files[f]} (checksum match)", Logger.LogLevel.Machine);
                        return LoadRom(data);
                    }

                    if (checksumMatches && checksumFallback == null)
                    {
                        checksumFallback = data;
                        continue;
                    }

                    if (ContainsSignature(data, HostCallSignature))
                    {
                        if (pvFallback == null) pvFallback = data;
                        continue;
                    }

                    // Keep the first stock image in case nothing better turns up anywhere.
                    if (stockFallback == null) stockFallback = data;
                }
            }

            // Best available, in order. A checksum match beats a host-call signature: the right ROM for
            // this model matters more than a patch meant for a different one.
            if (checksumFallback != null)
            {
                Logger.Log("[MacClassic] Using the ROM whose checksum matches the " + _model
                    + ", though it carries no driver patch.", Logger.LogLevel.Machine);
                return LoadRom(checksumFallback);
            }

            if (pvFallback != null)
            {
                Logger.Log("[MacClassic] No checksum match; using a patched " + (wanted / 1024)
                    + " KB ROM.", Logger.LogLevel.Warning);
                return LoadRom(pvFallback);
            }

            if (stockFallback != null)
            {
                Logger.Log("[MacClassic] No patched ROM found; falling back to a stock "
                    + (wanted / 1024) + " KB ROM. The machine will start but is not expected to "
                    + "reach the Finder.",
                    Logger.LogLevel.Warning);
                return LoadRom(stockFallback);
            }

            // Say so, loudly, and say what was actually there. Silently starting with no ROM is
            // what produced the diagonal-stripe screen on a Mac 128K: the CPU runs whatever is in
            // RAM and the video circuit paints it, which looks like a broken emulator rather than
            // a missing file. And "not found" without naming the candidates sent us hunting
            // through folders that plainly did contain ROMs.
            System.Text.StringBuilder message = new System.Text.StringBuilder();
            message.Append("[MacClassic] No ").Append(wanted / 1024)
                .Append(" KB ROM for the ").Append(_model)
                .Append(". This model cannot boot without one, and another compact Mac's ROM will "
                    + "not do — they are different machines, not one machine with more RAM.");

            message.Append(" Searched: ").Append(string.Join(", ", dirs)).Append('.');
            if (missingDirs.Length > 0)
            {
                message.Append(" (Not present: ").Append(missingDirs).Append(".)");
            }

            if (seenCount == 0)
            {
                message.Append(" No .rom or .bin files were there at all.");
            }
            else
            {
                message.Append(" Found ").Append(seenCount)
                    .Append(" ROM-shaped file(s), none of them ").Append(wanted / 1024)
                    .Append(" KB: ").Append(seen);
                if (seenCount > 12) message.Append(", …");
                message.Append('.');
            }

            message.Append(" Put a ").Append(wanted / 1024).Append(" KB ")
                .Append(_model).Append(" ROM in ").Append(dirs[0]).Append('.');

            Logger.Log(message.ToString(), Logger.LogLevel.Error);

            return false;
        }

        /// <summary>Does <paramref name="haystack"/> contain <paramref name="needle"/>?</summary>
        /// <param name="haystack">Bytes to search.</param>
        /// <param name="needle">Sequence to find.</param>
        /// <returns><see langword="true"/> when the sequence occurs.</returns>
        private static bool ContainsSignature(byte[] haystack, byte[] needle)
        {
            int last = haystack.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return true;
            }
            return false;
        }

        /// <summary>
        /// Convenience helper: read a Macintosh ROM file from disk and install it.
        /// </summary>
        /// <param name="path">Absolute or relative path to a Mac ROM image.</param>
        /// <returns>True when loaded + installed; false when the file is missing or unsupported.</returns>
        public bool LoadRomFromFile(string path)
        {
            if (!File.Exists(path))
            {
                Logger.Log($"[MacClassic] ROM not found: {path}", Logger.LogLevel.Warning);
                return false;
            }
            return LoadRom(File.ReadAllBytes(path));
        }

        #endregion ROM loading

        #region IInputMachine

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            if (_adbBus != null)
            {
                byte sc = MacKeyboard.HostKeyToScanCode(key);
                if (sc != 0xFF) _adbBus.EnqueueKey((byte)(sc & 0x7F));
                return;
            }
            _keyboard.SendKeyDown(key);
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            if (_adbBus != null)
            {
                byte sc = MacKeyboard.HostKeyToScanCode(key);
                if (sc != 0xFF) _adbBus.EnqueueKey((byte)(sc | 0x80));
                return;
            }
            _keyboard.SendKeyUp(key);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Translates a printable ASCII char into a HostKey + Shift modifier
        /// via <see cref="AsciiHostKeyMap"/> and cycles KeyDown / KeyUp through
        /// the existing scancode path. Receives both live SDL_TEXTINPUT and
        /// programmatic <c>kb.queue</c>/<c>kb.paste</c>. The wall-clock
        /// <see cref="PasteQueue"/> drip-feed gives the Mac time to poll the
        /// keyboard between events; M0110's single-event slot means faster
        /// rates may drop chars.
        /// </remarks>
        public void TextInput(char c)
        {
            if (!AsciiHostKeyMap.TryMap(c, out HostKey key, out bool needsShift)) return;
            if (needsShift) KeyDown(HostKey.LeftShift);
            KeyDown(key);
            KeyUp(key);
            if (needsShift) KeyUp(HostKey.LeftShift);
        }

        #endregion IInputMachine

        #region Lifecycle

        /// <inheritdoc/>
        public override void Reset()
        {
            // Cold-start: zero RAM, re-enable overlay, reset every chip.
            Array.Clear(_ram, 0, _ram.Length);

            _overlayEnabled = true;
            // The "ROM-Overlay" overlay only exists after LoadRom; SetOverlayEnabled
            // silently returns false if the named overlay isn't installed yet.
            _bus.SetOverlayEnabled("ROM-Overlay", true);

            _absolutePointer.Forget();

            _via.Reset();
            _sound.Reset();
            _soundTick = 0;
            _scanLine = 0;
            _scanLineCycleCounter = 0;
            _scc.Reset();
            _swim.Reset();
            _scsi?.Reset();
            _rtc.Reset();
            _video.Reset();
            _keyboard.Reset();
            _adbBus?.Reset();
            _adbModem?.Reset();
            _hostFloppyDriver.Reset();

            _sccIrqAsserted = false;
            _viaIrqAsserted = false;
            _scsiIrqAsserted = false;
            _scsiIrqEnabled = false;
            _adbIrqAsserted = false;
            UpdatePortBInputs();
            _vblCycleCounter = 0;

            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            long executed = RunScheduled(new BoardStep(this), maxInstructions);
            // Writes the settings to their file a while after software changed them (the
            // framework looks at most once per autosave interval).
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        /// <summary>
        /// One instruction and the board's share of it.
        /// </summary>
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly MacClassicMachine _machine;

            public BoardStep(MacClassicMachine machine)
            {
                _machine = machine;
            }

            /// <inheritdoc/>
            public void Execute() => _machine.StepBoard();
        }

        /// <summary>
        /// Runs one instruction, and then its clocks for the chips. In front of a breakpoint the CPU runs nothing
        /// and gives 0 clocks.
        /// </summary>
        private void StepBoard()
        {
            // Re-assert the CPU interrupt level from the current
            // VIA / SCC line state EVERY instruction. The 68000 IPL
            // pins are level-sensitive, but the CPU clears
            // PendingInterruptLevel after servicing one interrupt;
            // without re-asserting, a still-active VIA line (e.g. the
            // VBL CA1 flag the ROM polls via Ticks) is serviced only
            // once and the boot spins forever. The VIA deasserts via
            // CheckIrq when its handler clears the flag, so this does
            // not storm.
            UpdateCpuInterrupt();

            // Feed the mouse one quadrature transition every MousePollInterval
            // instructions. Legacy did exactly this from its own tick loop; the
            // rate matters, see StepMouseQuadrature.
            if (_adbBus == null && --_mousePollCounter <= 0)
            {
                _mousePollCounter = MousePollInterval;
                StepMouseQuadrature();
            }


            // patched-ROM path only: snapshot CPU registers BEFORE the
            // instruction — the patched ROM writes the trap address
            // with the .Sony parameter-block pointers already in
            // A0/A1/A2 (and the connector index in D3 for Open), and the
            // trap's WriteByte fires synchronously inside the CPU step.
            // The writing instruction is a MOVE.B #n,(An) which does not
            // touch those registers, so the pre-instruction snapshot is
            // the at-write value. The real IWM path never traps, so skip
            // this work there.
            bool patchedRom = _floppyMode == MacFloppyMode.PatchedRom;
            if (patchedRom)
            {
                _hostFloppyDriver.SetCpuRegisters(_cpu.State.A0, _cpu.State.A1, _cpu.State.A2, _cpu.State.D3);
            }

            // ExecuteOneSafe routes a Cpu68KTrapException through the
            // proper 68000 exception vector (A-line Toolbox traps,
            // illegal-instruction, bus/address error) instead of
            // throwing out of the run loop. The Mac ROM relies on
            // A-line traps for every Toolbox/OS call, so raw
            // ExecuteOne would derail on the first one.
            int cycles = _cpu.ExecuteOneSafe();

            // Propagate the host call's computed D0 back to the CPU
            // (patched-ROM path only). The pending flag ensures we only touch
            // D0 when the trap actually fired (SonyOpen returns 0).
            if (patchedRom && _hostFloppyDriver.TryTakeResult(out uint d0))
            {
                _cpu.State.D0 = d0;
            }

            // Inject the VBLANK IRQ on VIA CA1 once per frame of CPU
            // cycles. Without this the ROM stalls in its boot
            // diagnostics waiting for the vertical-blank tick. CA1 is
            // cleared by the ROM's VBL ISR (Port A access), so
            // re-pulsing is safe.
            _vblCycleCounter += cycles;
            if (_vblCycleCounter >= _vblTicksPerFrame)
            {
                _vblCycleCounter -= _vblTicksPerFrame;
                _via.TriggerIrq(IrqFlags.CA1);
            }

            // Once per scan line the board reads a sound-buffer word: its high byte is
            // the sound sample, its low byte the 400K drive's speed setting. Every
            // model makes sound, so every model fetches.
            _soundTick += cycles;
            _scanLineCycleCounter += cycles;
            while (_scanLineCycleCounter >= _scanTicksPerLine)
            {
                _scanLineCycleCounter -= _scanTicksPerLine;
                ReadSoundAndSpeedWord();
            }

            // Advance the device scheduler by the cycles this
            // instruction took, so every chip's clock (VIA timers,
            // the floppy's byte stream and tachometer, the SCSI
            // controller) runs in the CPU's own time. Replaces the
            // legacy hand-walked _via.Tick() / _scc.Tick() /
            // _iwm.Tick() / _scsi.Tick() / _keyboard.Tick() block per
            // retrocore-machine-integration §"Layer 7" anti-pattern.
            DeviceScheduler?.ProcessTicks(cycles);
        }

        #endregion Lifecycle

        // Nested types
        //
        // GappedAddressDecoder used to live here as an inline `internal sealed`
        // class, wrapping an IMemoryDevice and translating bus addresses through
        // a shifted-mask decode: ((addr - start) >> shift) & mask.
        //
        // MOVED 2026-07-27 to RetroCore.SystemBus.GappedAddressDecoder.
        // An identical second copy existed in Machines.MacIIci; both were folded
        // into the shared one so new machines can reuse a single implementation
        // rather than adding a third copy (the ND ACCP needs it for its SCN2681,
        // which sits on odd bytes at 0xDD0000 + 2N + 1 -> shift 1, mask 0xF).
        //
        // The decode arithmetic and behaviour are unchanged; only the location
        // and the accessibility (internal -> public) differ. Call sites in this
        // file are otherwise untouched.
    }
}
