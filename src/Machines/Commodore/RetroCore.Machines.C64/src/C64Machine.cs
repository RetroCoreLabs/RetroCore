//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.Base;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.PLA.C64;
using RetroCore.Chips.MOS.Sound.SID;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64.Keyboard;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Emulates the Commodore 64 (Commodore, 1982).
    /// </summary>
    /// <remarks>
    /// MOS6502/6510 @ ~1 MHz, 64 KB RAM. The defining feature is the PLA + 6510-port
    /// memory banking:
    ///
    /// - $0000-$0001 — 6510 CPU I/O port (drives LORAM / HIRAM / CHAREN).
    /// - $0002-$9FFF — RAM.
    /// - $A000-$BFFF — BASIC ROM (overlay) or RAM.
    /// - $C000-$CFFF — RAM.
    /// - $D000-$DFFF — I/O (VIC-II / SID / colour RAM / CIA1 / CIA2) or character ROM or RAM,
    ///   resolved by <see cref="C64IoBlock"/>.
    /// - $E000-$FFFF — KERNAL ROM (overlay) or RAM.
    ///
    /// The 6510 port's <see cref="Mos6510CpuPort.OnPortOutputChanged"/> drives
    /// <see cref="ApplyBanking"/>, which asks the <see cref="C64Pla"/> what each
    /// region should show and toggles the BASIC / KERNAL overlays and the I/O-block
    /// mode accordingly.
    ///
    /// The BASIC / KERNAL / CHARGEN ROMs are Commodore copyright and are not
    /// embedded; inert placeholder ROMs are used unless real images are supplied.
    /// The VIC video fetch, keyboard matrix, IEC serial bus and cartridge port are
    /// wired in a later pass — this class establishes the bus, the chip set and the
    /// banking.
    /// </remarks>
    [Machine(
        CpuClockHz = 985_248,
        FolderName = "C64",
        WindowTitle = "Commodore 64",
        Id = "c64",
        DisplayName = "Commodore 64",
        Description = "Commodore 64 — MOS 6510 @ 0.985 MHz (PAL), VIC-II video, SID audio, dual CIA (Commodore, 1982). Needs genuine BASIC/KERNAL/CHARGEN ROMs in the machine ROMs folder to boot.",
        Family = "6502",
        Vendor = "Commodore",
        Tags = new[] { "micro", "6502", "6510", "c64", "commodore", "home-computer", "1982" },
        ScreenWidth = 392, ScreenHeight = 272,
        XFactor = 2, YFactor = 2)]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "BASIC / KERNAL / CHARGEN ROM images")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk images (.d64, .d71, .d81)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs (.prg)")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Cartridge images (.crt)")]
    [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt")]
    // Declarative ROM slots so the host ROM Manager lists + can override the (Commodore-copyright,
    // not-shipped) BASIC / KERNAL / CHARGEN images. The parameterless ctor resolves these via
    // RomManager (override-aware), falling back to the legacy filename auto-load.
    [MachineRom("basic", Required = true,
        Description = "Commodore 64 BASIC V2 ROM (8 KB).",
        Files = new[] { "c64-basic.rom", "basic.901226-01.bin" }, Sizes = new[] { 0x2000 })]
    [MachineRom("kernal", Required = true,
        Description = "Commodore 64 KERNAL ROM (8 KB).",
        Files = new[] { "c64-kernal.rom", "kernal.901227-03.bin" }, Sizes = new[] { 0x2000 })]
    [MachineRom("chargen", Required = true,
        Description = "Commodore 64 character generator ROM (4 KB).",
        Files = new[] { "c64-chargen.rom", "characters.901225-01.bin" }, Sizes = new[] { 0x1000 })]
    // The character ROM versions the machine knows, recognised by SHA-1 in any 4 KB file of the ROM
    // folder. The Commodore ones are listed on the zimmers.net C64 firmware page under the file name
    // given; the checksums were measured on those files 2026-11-17. The free replacement is the copy
    // in the repository's old ROM tree (Emulated.Machines/ROMS/C64_OpenRom/chargen_openroms.rom).
    // A version not listed here can still be used: name it c64-chargen.NAME.rom and it is offered
    // as NAME. See README.md, ROMs.
    [MachineRomVariant("chargen", "standard", Label = "Standard (901225-01)",
        Sha1 = "adc7c31e18c7c7413d54802ef2f4193da14711aa",
        Description = "The usual C64 character ROM (zimmers.net characters.901225-01.bin).")]
    [MachineRomVariant("chargen", "swedish", Label = "Swedish (325018-02)",
        Sha1 = "20df25e0ba1c88f31689c1521397c96968967fac",
        Description = "Character ROM from a Swedish C64 (zimmers.net characters.325018-02.bin).")]
    [MachineRomVariant("chargen", "swedish-c2g007", Label = "Swedish, labelled C2D007 (325018-02)",
        Sha1 = "446ae58f7110d74d434301491209299f66798d8a",
        Description = "Another Swedish C64 character ROM (zimmers.net characters.325018-02.C2G007.bin).")]
    [MachineRomVariant("chargen", "danish", Label = "Danish (901225-01-DK)",
        Sha1 = "41b2ee311b022980144cf8abbf74c00494f34265",
        Description = "Character ROM from a Danish C64 (zimmers.net characters.901225-01-DK.bin).")]
    [MachineRomVariant("chargen", "spanish", Label = "Spanish C64C (325056-03)",
        Sha1 = "4f57259fff9ef1963a4e87165a6f35ca23864c76",
        Description = "Character ROM from a Spanish C64C (zimmers.net characters.325056-03.bin).")]
    [MachineRomVariant("chargen", "japanese", Label = "Japanese (906143-02)",
        Sha1 = "0fad19dbcdb12461c99657b2979dbb5c2e47b527",
        Description = "Character ROM from a Japanese C64 (zimmers.net characters.906143-02.bin).")]
    [MachineRomVariant("chargen", "turkish", Label = "Turkish",
        Sha1 = "b6e04fc98061085f1020d505a3ce5b41ef8047cb",
        Description = "Character ROM from a Turkish C64 (zimmers.net characters.turkish.bin).")]
    [MachineRomVariant("chargen", "open-roms", Label = "Open ROMs (free replacement)",
        Sha1 = "466e399a5e994b52f6cef6019b32b9f6b504cd14",
        Description = "A free replacement character set from the MEGA65 open-roms project (github.com/MEGA65/open-roms).")]
    [MachineOption(Name = "character-rom", RomVariants = "chargen", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which character ROM the machine uses: the usual c64-chargen.rom, or another version found in the ROMs folder (recognised by its checksum, or named c64-chargen.NAME.rom). Applied at start. In an .ini script: machine.start c64 --args \"--character-rom=danish\".")]
    public sealed class C64Machine : MachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine, IProgramLoadable, ICartridgeMachine, IIecBusMachine, IIecTransportMachine, IPrinterMachine, IPrinterPortMachine, IConfigurableMachine, IScreenTextMachine
    {
        private const float PalClock = 985_248.0f;
        private const int AudioSampleRate = 44_100;

        // ── KERNAL LOAD trap (HLE disk fast-path) ──
        // The published KERNAL jump-table entries. BASIC and user loaders reach the
        // disk through JSR $FFD5 (LOAD); trapping the entry itself (rather than the
        // $0330 vector it dispatches through) is robust to the vector contents.
        private const int KernalLoadEntry = 0xFFD5;

        // SAVE jump-table entry. On entry A = the zero-page address of a 2-byte pointer
        // to the start of memory to save; X/Y = the end address + 1 (C64 Programmer's
        // Reference Guide). The filename / device come from the same SETNAM/SETLFS zero
        // page the LOAD trap reads.
        private const int KernalSaveEntry = 0xFFD8;

        // KERNAL zero-page the LOAD trap reads. At the $FFD5 entry the verify flag is
        // still in A and the requested load address is still in X/Y (the routine has
        // not yet copied them to $93 / $C3-$C4), so those come from the registers.
        private const int ZpStatus = 0x90;        // ST   — KERNAL I/O status
        private const int ZpFileNameLen = 0xB7;   // FNLEN
        private const int ZpSecondaryAddr = 0xB9; // SA   — secondary address
        private const int ZpDeviceNumber = 0xBA;  // FA   — current device
        private const int ZpFileNamePtr = 0xBB;   // FNADR (lo/hi) — filename pointer
        private const int ZpLoadEnd = 0xAE;       // end-of-load pointer (lo/hi)

        // Error code the KERNAL returns in A (carry set) for a missing file.
        private const byte KernalFileNotFound = 4;

        // Error code for a failed write (disk full / write-protected): "WRITE ERROR".
        private const byte KernalWriteError = 5;

        // IEC disk drives the machine exposes: device numbers 8..11 (a real C64 bus
        // addresses up to four drives). Unit 0 = device 8, unit 1 = device 9, etc.
        private const int FirstDriveDevice = 8;
        private const int DriveCount = 4;

        // IStorageMountable slot id for the disk drives.
        private const string DriveSlotId = "drive";

        // ── BASIC / KERNAL zero-page + buffer addresses used by the program loader ──
        // The PRG load address a BASIC program is stored at ($0801 right after the
        // 2-byte line-link area). When a loaded image starts here we fix the BASIC
        // pointers and can auto-RUN it.
        private const int BasicProgramStart = 0x0801;

        // BASIC text/variable pointers (little-endian word pairs in zero page).
        // After loading a BASIC program these must point one past the last byte so
        // RUN / LIST / variable allocation see the correct end of program.
        private const int ZpVarTab = 0x002D;   // start of variables   (end of program)
        private const int ZpAryTab = 0x002F;   // start of arrays
        private const int ZpStrEnd = 0x0031;   // end of arrays

        // The memory as it is when the power comes on: bytes 0-1 of every 8 are $00, 2-5 are $FF and
        // 6-7 are $00, and in $4000-$7FFF and $C000-$FFFF it is the other way round. Read out of a real
        // C64C (board 250469 R4); the pattern differs from board to board. Some tape loaders and disk programs refuse to run when a stretch of memory
        // holds one value only, because they take that for a freezer cartridge.
        private const int PowerOnPatternLength = 8;
        private const int PowerOnPatternFirstSet = 2;
        private const int PowerOnPatternLastSet = 5;
        private const int PowerOnPatternInvertBit = 0x4000;

        // KERNAL keyboard buffer (KEYD) + its fill count (NDX). Stuffing PETSCII
        // here and setting the count makes the running BASIC idle loop "type" for
        // us — the deterministic auto-RUN path (no matrix-scan timing dependency).
        private const int KernalKeyboardBuffer = 0x0277;   // KEYD, 10 bytes
        private const int KernalKeyboardCount = 0x00C6;    // NDX
        private const int KernalKeyboardBufferSize = 10;

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;

        private readonly Mos6510CpuPort _cpuPort;

        // The DRAM at $0000-$0001. The CPU always reads its own port there; only the VIC sees this.
        private readonly byte[] _ramUnderPort = new byte[2];
        private readonly C64Pla _pla = new C64Pla();
        private readonly C64UltimaxMemory _ultimaxMemory;
        private readonly MOS6569 _vic;
        // Mains frequency where a PAL C64 is used; it drives the time-of-day clocks.
        private const uint MainsHz = 50;

        private readonly MOS6581 _sid;
        private readonly MOS6526 _cia1;
        private readonly MOS6526 _cia2;
        private readonly C64IoBlock _ioBlock;
        private readonly C64KeyboardMatrix _keyboard;
        private byte _keyboardColumns;          // what CIA1 port A drives onto the columns (0 = selected)
        // The two joystick control ports (CommodoreControlPorts).
        private readonly ControllerPort _controlPort1;
        private readonly ControllerPort _controlPort2;
        private readonly SoundMixer _mixer;

        private readonly byte[] _basicRom;
        private readonly byte[] _kernalRom;
        private readonly byte[] _charGen;

        // The switch that picks the character ROM (the character-rom option).
        private const string CharacterRomArg = "--character-rom=";

        // The character ROM the machine was built with, kept so --character-rom=default can put it
        // back after another version was chosen.
        private readonly byte[] _charGenAsBuilt;

        // VIC video bank base (set by CIA2 port A bits 0-1, inverted). 0 = bank 0.
        private int _vicBankBase;

        // Cartridge lines (no cartridge fitted ⇒ both high).
        private bool _game = true;
        private bool _exrom = true;

        // Cartridge ROM buffers, referenced by toggleable overlays installed once in
        // the ctor and filled on insert. ROML lives at $8000-$9FFF; ROMH maps to
        // $A000-$BFFF (16K cart) or $E000-$FFFF (Ultimax) — one buffer, two overlay
        // targets, only one ever enabled at a time. Read-only overlays survive
        // ColdReset's RAM wipe, so the cart stays plugged in across a cold reboot.
        private readonly byte[] _cartRomLow = new byte[0x2000];
        private readonly byte[] _cartRomHigh = new byte[0x2000];
        private string? _cartName;

        // Bank-switched cartridge state. _crt retains every bank; _cartType is the CRT
        // hardware type (0 = Normal/Ultimax, 5 = Ocean, 19 = MagicDesk); _cartBank is
        // the bank currently mapped into the ROML/ROMH buffers. A bank-select write to
        // the $DE00 expansion register (routed via C64IoBlock.OnExpansionWrite) swaps the
        // bank's bytes into the buffers and re-evaluates banking.
        private C64CrtImage? _crt;
        private int _cartType;
        private int _cartBank;

        // CRT hardware types we bank-switch (others map bank 0 only — best-effort).
        private const int CartTypeNormal = 0;
        private const int CartTypeOcean = 5;
        private const int CartTypeC64Gs = 15;
        private const int CartTypeDinamic = 17;
        private const int CartTypeMagicDesk = 19;
        private const int CartTypeEasyFlash = 32;

        // ── EasyFlash (type 32) state ──
        // EasyFlash has 256 bytes of cartridge RAM in I/O2 ($DF00-$DFFF), read and
        // written directly by the cartridge code (EAPI scratch). It survives a soft
        // reset; it is (re)allocated on insert. Kept null until an EasyFlash is fitted.
        private byte[]? _easyFlashRam;

        // EasyFlash mode register ($DE02) shadow — bit0 GAME, bit1 !EXROM, bit2 mode,
        // bit7 LED. We only need it to recompute the GAME/EXROM lines on each write.
        private byte _easyFlashModeReg;

        // The EasyFlash "boot jumper". Real hardware has a physical jumper that forces
        // the boot (Ultimax) configuration; the common default is OFF. We model it OFF
        // (matching VICE's default resource value) — no UI to flip it yet.
        private const int EasyFlashJumper = 0;

        // EasyFlash mode-register → cartridge-config decode table. Index =
        // (jumper << 3) | (modeReg & 0x07); the value is a C64 cartridge config code:
        //   0 = 8K game (EXROM low, GAME high), 1 = 16K game (EXROM low, GAME low),
        //   2 = RAM/cart-off (EXROM high, GAME high), 3 = Ultimax (EXROM high, GAME low).
        // Derived from the EasyFlash hardware mode decode (VICE easyflash.c,
        // easyflash_memconfig[] + easyflash_io1_store): bit3 = jumper, bit2 = mode,
        // bit1 = !exrom, bit0 = game.
        private static readonly byte[] EasyFlashMemConfig =
        {
            // jumper off, mode 0 — game/exrom bits 00,01,10,11
            3, 3, 1, 1,
            // jumper off, mode 1
            2, 3, 0, 1,
            // jumper on, mode 0
            2, 3, 0, 1,
            // jumper on, mode 1
            2, 3, 0, 1,
        };

        // ── Disk drives (HLE) ──
        // The shared IEC drive bay: owns the four HLE drive "brains" (LOAD"$"/LOAD"name",
        // devices 8..11), the printers (4..7), the kind-per-address device-slot map and the
        // mounted-image metadata. The C64 forwards its IIecBusMachine / IPrinterMachine /
        // IStorageMountable members to it, so this glue is not duplicated per machine. The C64
        // uses standard (non-burst) serial, so the genuine-ROM lle1571 kind is excluded (see
        // C64IecKinds) and no special wiring hooks are supplied.
        private IecDriveBay _bay = null!;
        private bool _kernalTrapEnabled = true;

        // The authentic IEC serial bus: CIA2 port A drives the controller side
        // (ATN/CLK/DATA out + CLK/DATA in), the drives sit on the bus as serial
        // peripherals, and the real KERNAL bit-bangs the byte-level handshake. This
        // path is exercised when the KERNAL LOAD trap is disabled.
        private readonly IECBus _iecBus;
        private readonly IecController _iecController;

        /// <summary>
        /// Construct a PAL Commodore 64, auto-resolving the BASIC / KERNAL / CHARGEN
        /// ROMs from the machine home folder.
        /// </summary>
        /// <remarks>
        /// This is the parameterless constructor the host's machine catalogue uses
        /// (<c>Activator.CreateInstance</c>). It probes
        /// <c>&lt;MyDocuments&gt;\RetroCore\Machines\C64\ROMs</c> for the three ROM
        /// images; any image that is missing falls back to an inert placeholder, so
        /// the machine still constructs (and wiring tests pass) without ROMs present.
        /// </remarks>
        public C64Machine()
            : this(ResolveRom("basic", "c64-basic.rom", "basic.901226-01.bin"),
                   ResolveRom("kernal", "c64-kernal.rom", "kernal.901227-03.bin"),
                   ResolveRom("chargen", "c64-chargen.rom", "characters.901225-01.bin"))
        {
        }

        /// <summary>Construct a PAL Commodore 64 with the supplied ROM images (or placeholders).</summary>
        /// <param name="basicRom">8 KB BASIC ROM, or null for an inert placeholder.</param>
        /// <param name="kernalRom">8 KB KERNAL ROM, or null for an inert placeholder.</param>
        /// <param name="charGenRom">4 KB character ROM, or null for an inert placeholder.</param>
        public C64Machine(byte[]? basicRom = null, byte[]? kernalRom = null, byte[]? charGenRom = null)
            : this(BuildComponents(), basicRom, kernalRom, charGenRom)
        {
        }

        private C64Machine((SystemBus.SystemBus bus, CpuMOS6502 cpu) components,
            byte[]? basicRom, byte[]? kernalRom, byte[]? charGenRom)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            _cpu.ClockSpeed = PalClock;

            _basicRom = Fit(basicRom, 0x2000);
            _kernalRom = Fit(kernalRom, 0x2000);
            _charGen = Fit(charGenRom, 0x1000);
            _charGenAsBuilt = (byte[])_charGen.Clone();
            byte[] charGen = _charGen;

            // Report ROM status so the host can warn when we are running on inert placeholders
            // (the BASIC/KERNAL/CHARGEN images are Commodore copyright and are not shipped).
            SetRomReport(new[]
            {
                RomStatus("basic", "BASIC ROM — c64-basic.rom / basic.901226-01.bin", basicRom),
                RomStatus("kernal", "KERNAL ROM — c64-kernal.rom / kernal.901227-03.bin", kernalRom),
                RomStatus("chargen", "Character ROM — c64-chargen.rom / characters.901225-01.bin", charGenRom),
            });

            // ── Chips ──
            _cpuPort = new Mos6510CpuPort();
            _cpuPort.SetAddressRange(0x0000, 0x0001);

            _vic = new MOS6569(0xD000);
            _sid = new MOS6581(0xD400);
            _cia1 = new MOS6526("CIA1");
            _cia1.SetAddressRange(0xDC00, 0xDCFF);
            _cia2 = new MOS6526("CIA2");
            _cia2.SetAddressRange(0xDD00, 0xDDFF);
            // The TOD pins of both chips get the mains frequency: 50 Hz, as this is the PAL machine.
            _cia1.SetTodPinRate((uint)CpuClockHz, MainsHz);
            _cia2.SetTodPinRate((uint)CpuClockHz, MainsHz);

            _keyboard = new C64KeyboardMatrix(_charGen);

            _ioBlock = new C64IoBlock(_vic, _sid, _cia1, _cia2, charGen);

            FillMemoryAsAtPowerOn();

            // ── Memory map ──
            // BASIC + KERNAL ROMs as toggled overlays over the underlying RAM.
            _bus.InstallOverlay(0xA000, 0xBFFF, _basicRom, readOnly: true, "BASIC", enabled: true);
            _bus.InstallOverlay(0xE000, 0xFFFF, _kernalRom, readOnly: true, "KERNAL", enabled: true);

            // Cartridge ROM overlays (disabled until a .crt is inserted). ApplyBanking
            // enables exactly the ones the PLA selects for the current GAME/EXROM lines:
            // ROML at $8000, and ROMH at either $A000 (16K cart) or $E000 (Ultimax).
            _bus.InstallOverlay(0x8000, 0x9FFF, _cartRomLow, readOnly: true, "CART_ROML", enabled: false);
            _bus.InstallOverlay(0xA000, 0xBFFF, _cartRomHigh, readOnly: true, "CART_ROMH_A000", enabled: false);
            _bus.InstallOverlay(0xE000, 0xFFFF, _cartRomHigh, readOnly: true, "CART_ROMH_E000", enabled: false);

            // The 6510 port ($00-$01) and the I/O block ($D000-$DFFF) are devices,
            // not fast RAM, so the builder's RAM is carved around them.
            _bus.AttachMemoryDevice(_cpuPort);
            _bus.AttachMemoryDevice(_ioBlock);

            // Register the chips for lifecycle / tooling discovery.
            _bus.RegisterDevice(_vic);
            _bus.RegisterDevice(_sid);
            _bus.RegisterDevice(_cia1);
            _bus.RegisterDevice(_cia2);
            _bus.RegisterDevice(_keyboard);

            // ── Keyboard matrix ──
            // The KERNAL's SCNKEY drives a column-select byte onto CIA1 Port A
            // ($DC00) and reads the row byte back from CIA1 Port B ($DC01). A
            // pressed key pulls its row bit to 0.
            _cia1.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    _keyboard.SetKeyboardColumn(value);
                    _keyboardColumns = value;
                }
                UpdateLightPen();
            };
            _cia1.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_B)
                {
                    // A read counts as a scan and moves the queue of typed keys on; a peek must not.
                    value = _cia1.IsPeeking ? _keyboard.PeekRows(_keyboardColumns) : _keyboard.ReadKeyboardRow();
                }
            };

            // ── Joysticks ──
            // The two control ports on CIA1 (port 1 on Port B, port 2 on Port A; see
            // CommodoreControlPorts for the manual pages). The shared controller code maps the
            // host's pads and keys onto them; a change pushes both ports' lines into the CIA.
            _controlPort1 = AddControllerPort(CommodoreControlPorts.Port1, OnControlPortChanged);
            _controlPort2 = AddControllerPort(CommodoreControlPorts.Port2, OnControlPortChanged);

            // ── IEC serial bus (controller side) ──
            // Created before the CIA2 port-A handler below captures the controller.
            // The drives are attached further down once they exist.
            _iecBus = new IECBus();
            DebugBuses.Register("IEC", BusKind.Iec, _iecBus);   // discoverable by the bus-debug UI / tests
            _iecController = new IecController();
            _iecBus.AddDevice(_iecController);

            // ── VIC video memory fetch ──
            // The VIC reads its own 16 KB bank (selected by CIA2 port A, inverted).
            // The character ROM is mirrored into the VIC's view at $1000-$1FFF and
            // $9000-$9FFF; everything else is the DRAM underneath (never the CPU's
            // ROM overlays or I/O). The colour nibble (bits 8-11, used by c-accesses)
            // comes from the parallel colour RAM, indexed by the low 10 address bits.
            _vic.SetMemoryFetcher(VicFetch);
            _vic.SetBusCallbacks(IsCharacterRomForVic, () => _cpu.PeekDataBus());
            _ioBlock.OpenBus = _vic.FirstHalfByte;
            _ultimaxMemory = new C64UltimaxMemory(_pla, _vic.FirstHalfByte);
            _cia2.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    // Bits 0-1: VIC 16 KB bank select (inverted).
                    _vicBankBase = ((~value) & 0x03) << 14;

                    // Bits 3/4/5: IEC ATN / CLK / DATA out. The C64's 7406 inverters
                    // make a written 1 pull the bus line low (asserted), so the bit
                    // value maps straight to "asserted". All three are driven in one
                    // bus update — a single $DD00 write changes the lines together, so
                    // the drives must not see fake intermediate states (ATN before CLK).
                    _iecController.SetLines(
                        atn: (value & 0x08) != 0,
                        clk: (value & 0x10) != 0,
                        data: (value & 0x20) != 0);
                }
            };

            // ── Banking ──
            _cpuPort.OnPortOutputChanged += _ => ApplyBanking();

            // The CPU does not put the value for $00/$01 on the bus, so the DRAM there takes the byte
            // the VIC read in the first half of the same cycle.
            _cpuPort.OnPortWritten += register => _ramUnderPort[register] = _vic.FirstHalfByte();

            // ── Interrupt wiring ──
            // Each source drives its own bit and the CPU line is the OR of them — a WIRED-OR,
            // which is what the hardware is. See SetIrqSource: calling SetCpuIrq from both
            // sources let whichever reported "not asserted" last wipe the other's pending IRQ.
            _cia1.OnInterruptChanged += asserted => SetIrqSource(IrqSources.Cia1, asserted);
            _vic.OnInterruptChanged += asserted => SetIrqSource(IrqSources.Vic, asserted);
            _cia2.OnInterruptChanged += asserted => SetCpuIrq(IrqType.NMI, asserted);

            // ── Device scheduler ──
            // Every C64 I/O chip is φ2-clocked at the CPU rate, so they all tick
            // once per CPU cycle. Register them with the scheduler at interval 1
            // and pump it from Run() — no chip is hand-ticked from the CPU loop.
            // Setting the scheduler's clock also lets the host scale its
            // instructions-per-frame budget to the C64's real ~1 MHz rate.
            EnableDeviceScheduler(PalClock);
            RegisterDeviceByFrequency(_vic, CpuClockHz, "VIC-II");
            RegisterDeviceByFrequency(_sid, CpuClockHz, "SID");
            RegisterDeviceByFrequency(_cia1, CpuClockHz, "CIA1");
            RegisterDeviceByFrequency(_cia2, CpuClockHz, "CIA2");
            // LAST on purpose: the scheduler fires due devices in registration order, and the
            // run loop used to clock the IEC bus after ProcessTick. Registering it here keeps
            // that order, so a drive sees the chip state of the same cycle, not the one before.
            RegisterDeviceByFrequency(_iecBus, CpuClockHz, "IEC bus");

            // ── Sound mixer ──
            // The SID is an ISoundChip; AddChip also registers it back with the
            // mixer. The host pulls samples from Mixer on its audio callback.
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _sid.SetSampleRate(AudioSampleRate);
            _mixer.AddChip(_sid);

            // ── Disk drives + KERNAL LOAD trap ──
            // The shared bay creates the four HLE drives on the bus (empty; mount a .d64/.d71/
            // .d81 or a host folder via IStorageMountable) + seeds the default device map (four
            // 1541s). The LOAD trap intercepts JSR $FFD5 and serves the request straight from the
            // addressed drive (skipping the slow serial loop). The C64 runs standard serial, so
            // the burst-only lle1571 is excluded and no special wiring hooks are supplied.
            _bay = new IecDriveBay(
                _iecBus, FirstDriveDevice, DriveCount, DriveSlotId,
                "Commodore disk drives (devices 8-11)", new[] { ".d64", ".d71", ".d81" },
                C64IecKinds, OnIecChanged, () => PrintersChanged?.Invoke());
            // The drives answer storage through MachineBase like every other machine's slots: one
            // registration of the bay into the shared registry, no private IStorageMountable copy.
            Storage.RegisterSlots(_bay);

            // Feed the wired-OR CLK/DATA back into CIA2 port A (bits 6/7) on every edge.
            _iecBus.OnBusChanged += _ => UpdateIecInputMask();
            UpdateIecInputMask();
            _cpu.RegisterPcTrap((ushort)KernalLoadEntry, KernalLoadTrap);
            _cpu.RegisterPcTrap((ushort)KernalSaveEntry, KernalSaveTrap);

            // The constant most programs that use ANE count on, as the notes of the ane program in the
            // C64 test collection work out from the programs themselves; not every C64 has it.
            _cpu.AneConstant = 0xEF;
            _cpu.AttachBusClock(ClockChips);

            ApplyBanking();
            Reset();
        }

        /// <summary>
        /// Advances every chip that runs on the φ2 clock (VIC, SID, both CIAs) and the IEC bus by
        /// one clock. The CPU calls it before each of its bus accesses, so a register read or
        /// written in the fourth clock of an instruction sees the chip as it is in that clock.
        /// </summary>
        /// <returns>
        /// The RDY pin of the 6510, which is wired to the VIC's BA output: low while the VIC is
        /// about to take, or has taken, the bus from the CPU.
        /// </returns>
        private bool ClockChips()
        {
            DeviceScheduler!.ProcessTick();
            return !_vic.BaActive;
        }

        /// <summary>Read a byte from the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to read.</param>
        /// <returns>The byte the CPU would see.</returns>
        public byte Peek(uint address) => _bus.ReadMemory(address);

        /// <summary>Write a byte to the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to write.</param>
        /// <param name="value">Value to write.</param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address, value);

        /// <summary>The current I/O-window mode (diagnostic).</summary>
        public C64IoMode IoMode => _ioBlock.Mode;

        /// <summary>The CPU program counter (diagnostic).</summary>
        public ushort ProgramCounter => (ushort)_cpu.Registers.State.PC;

        /// <summary>The 6510 CPU core, strongly typed (hides the base <see cref="MachineBase.Cpu"/> for diagnostic / debugger / test access).</summary>
        public new CpuMOS6502 Cpu => _cpu;

        /// <summary>The first HLE disk drive (device 8) serving <c>LOAD</c> requests (diagnostic / test access).</summary>
        public IECDiskDrive Drive => _bay.Drives[0];

        /// <summary>The IEC serial bus the CIA2 controller drives (diagnostic / test access).</summary>
        public IECBus IecBus => _iecBus;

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
        /// Whether the KERNAL <c>LOAD</c> trap (the HLE disk fast-path) is active.
        /// When off, loads fall through to the real KERNAL serial routines.
        /// </summary>
        public bool KernalTrapEnabled
        {
            get => _kernalTrapEnabled;
            set => _kernalTrapEnabled = value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Backed by <see cref="KernalTrapEnabled"/>: the fast trap is the trap-enabled state,
        /// the authentic bit-level bus is the trap-disabled state. The C64 supports both.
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

        /// <summary>The VIC-II framebuffer (ARGB), or null before the first frame.</summary>
        public uint[]? Framebuffer => _vic.GetDisplayBuffer();

        /// <summary>
        /// The primary display chip (the VIC-II) the host UI renders.
        /// </summary>
        IDisplayChip IGraphicsMachine.Display => _vic;

        /// <summary>
        /// Reads the 40 x 25 text screen the VIC-II shows now (its video matrix, see
        /// <c>Vic2Base.ReadTextScreen</c>). Used by <c>machine.screen.text</c>.
        /// </summary>
        /// <returns>25 rows of 40 characters, or none while the VIC is in bitmap mode.</returns>
        public string[] ReadScreenText() => _vic.ReadTextScreen();

        /// <summary>
        /// The C64 keyboard matrix — call <see cref="IInputMachine.KeyDown"/> /
        /// <see cref="IInputMachine.KeyUp"/> on the machine, or drive it directly.
        /// </summary>
        public C64KeyboardMatrix Keyboard => _keyboard;

        // ── IInputMachine / IMatrixKeyboardMachine / IVirtualKeyboardMachine ──

        /// <summary>Press a host key into the keyboard matrix.</summary>
        /// <param name="key">UI-neutral host key.</param>
        /// <remarks>
        /// The C64 has no dedicated cursor-left or cursor-up key — they are
        /// SHIFT + cursor-right / SHIFT + cursor-down. Synthesise the Shift cell
        /// alongside the base cursor cell so the PC arrow keys move all four ways.
        /// </remarks>
        void IInputMachine.KeyDown(HostKey key)
        {
            switch (key)
            {
                case HostKey.Left:
                    _keyboard.KeyDown(HostKey.LeftShift);
                    _keyboard.KeyDown(HostKey.Right);
                    break;
                case HostKey.Up:
                    _keyboard.KeyDown(HostKey.LeftShift);
                    _keyboard.KeyDown(HostKey.Down);
                    break;
                case HostKey.PageUp:
                    // RESTORE — not a matrix key; it is wired straight to the CPU
                    // NMI line (RUN/STOP + RESTORE warm-starts BASIC).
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
            switch (key)
            {
                case HostKey.Left:
                    _keyboard.KeyUp(HostKey.Right);
                    _keyboard.KeyUp(HostKey.LeftShift);
                    break;
                case HostKey.Up:
                    _keyboard.KeyUp(HostKey.Down);
                    _keyboard.KeyUp(HostKey.LeftShift);
                    break;
                default:
                    _keyboard.KeyUp(key);
                    break;
            }
        }

        /// <summary>Queue one layout-correct character into the matrix (paste / live text-input path).</summary>
        /// <param name="c">Character as typed on the host.</param>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <summary>The C64 keyboard projected as a virtual on-screen layout.</summary>
        /// <returns>A layout reproducing the C64 matrix.</returns>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => _keyboard.BuildKeyboardLayout("Commodore 64");

        /// <summary>Map a host key to its on-screen matrix cell (for press highlighting).</summary>
        /// <param name="key">Host key to resolve.</param>
        /// <param name="matrixColumn">On success, the matrix column.</param>
        /// <param name="matrixRow">On success, the matrix row.</param>
        /// <returns><see langword="true"/> when the key has a matrix cell.</returns>
        bool IVirtualKeyboardMachine.TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            RetroCore.Chips.Base.MatrixKey? cell = _keyboard.GetKey(key);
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

        // ── IProgramLoadable ──

        // .prg plus the PC64 PRG containers .p00..p99 (a single dropped C64 program).
        // Only the PRG family is loadable/runnable — .s00/.u00/.r00 are not programs.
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
        /// A PRG is a 2-byte little-endian load address followed by the program
        /// bytes. The bytes are DMA'd into RAM at that address (writes fall through
        /// the read-only BASIC/KERNAL overlays to the DRAM underneath). When the
        /// load address is the BASIC start (<c>$0801</c>) the BASIC end-of-program
        /// pointers (VARTAB / ARYTAB / STREND) are fixed up so RUN / LIST work, and
        /// — when <paramref name="autoRun"/> is set — "RUN" + RETURN is stuffed into
        /// the KERNAL keyboard buffer so the running BASIC idle loop starts it.
        ///
        /// Auto-RUN only applies to BASIC programs; an image loaded to any other
        /// address (a machine-language blob, the <c>,8,1</c> case) is placed in RAM
        /// but not started — there is no portable entry point to call.
        /// </remarks>
        /// <param name="data">The PRG image (header + data); at least 3 bytes.</param>
        /// <param name="autoRun">Start the program after loading (BASIC only).</param>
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

            // DMA the body into RAM. Poke goes through the bus; the ROM overlays are
            // read-only, so writes to $A000-$BFFF / $E000-$FFFF land in the DRAM
            // underneath — exactly what a real LOAD does. (A program that targets the
            // $D000-$DFFF I/O window directly is not supported via this fast path.)
            int endAddr = loadAddr;
            for (int i = 0; i < length; i++)
            {
                int addr = (loadAddr + i) & 0xFFFF;
                Poke((uint)addr, data[2 + i]);
                endAddr = addr + 1;
            }

            // The KERNAL LOAD leaves the end address in $AE/$AF, and programs read it there.
            Poke(ZpLoadEnd, (byte)(endAddr & 0xFF));
            Poke(ZpLoadEnd + 1, (byte)((endAddr >> 8) & 0xFF));

            // BASIC program → fix the end-of-program pointers and optionally RUN.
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

        // Push "RUN" + RETURN into the KERNAL keyboard buffer (KEYD) and set the
        // fill count (NDX). The BASIC READY idle loop drains KEYD, so this starts the
        // freshly-loaded program with no dependency on host-key matrix timing.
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

        /// <summary>Mounts a disk image or a host folder into the first drive (unit 0, device 8).</summary>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the path could not be read.</returns>
        public bool MountDrive(string path) => _bay.MountDrive(0, path);

        /// <summary>Mounts a disk image or a host folder into a drive unit (unit 0 → device 8).</summary>
        /// <remarks>
        /// A folder is served live as a <see cref="FolderDiskImage"/> (its <c>.prg</c> files appear
        /// in the <c>LOAD"$"</c> directory); a file is parsed as a CBM image (<c>.d64</c> / <c>.d71</c>)
        /// or a 1581 image (<c>.d81</c>).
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

        // ── IEC device slots (IIecBusMachine, forwarded to the shared bay) ──

        /// <summary>Notify hosts and mark the persisted IEC map dirty after an attach/detach.</summary>
        private void OnIecChanged()
        {
            RaiseStorageChanged();
            MarkPersistentStateDirty();
        }

        /// <summary>The IEC kinds the C64 offers — HLE drives + MPS printers, but NOT the burst-only lle1571.</summary>
        private static IReadOnlyList<IecDeviceKindInfo> C64IecKinds()
        {
            IReadOnlyList<IecDeviceKindInfo> all = IecDeviceFactory.Catalogue;
            List<IecDeviceKindInfo> kinds = new List<IecDeviceKindInfo>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (!string.Equals(all[i].KindId, IecDeviceFactory.KindLle1571, System.StringComparison.OrdinalIgnoreCase))
                {
                    kinds.Add(all[i]);
                }
            }
            return kinds;
        }

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceKindInfo> IIecBusMachine.AvailableIecKinds => _bay.AvailableIecKinds;

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceSlotInfo> IIecBusMachine.IecDevices => _bay.IecDevices;

        /// <inheritdoc/>
        bool IIecBusMachine.AttachIecDevice(int deviceNumber, string kindId) => _bay.AttachIecDevice(deviceNumber, kindId);

        /// <inheritdoc/>
        bool IIecBusMachine.DetachIecDevice(int deviceNumber) => _bay.DetachIecDevice(deviceNumber);

        // Persisted-state key for the IEC transport mode. Not "iec.<n>", so the IecBusManager's
        // device-map reader (which parses the suffix as a device number) skips it cleanly.
        private const string IecTransportStateKey = "iec.transport";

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

        // ── IPrinterMachine (captured IEC printer output) ──

        /// <inheritdoc/>
        public event PrinterListChangedHandler? PrintersChanged;

        /// <inheritdoc/>
        IReadOnlyList<IPrinterDevice> IPrinterMachine.Printers => _bay.Printers;

        /// <inheritdoc/>
        IReadOnlyList<PortPrinter> IPrinterPortMachine.PrinterPorts => _bay.PrinterPorts;

        // ── ICartridgeMachine ──

        /// <inheritdoc/>
        public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => System.Array.Empty<CartridgeDescriptor>();

        /// <inheritdoc/>
        public string[] CartridgeFileExtensions => new[] { ".crt" };

        /// <inheritdoc/>
        public CartridgeInfo? CurrentCartridge =>
            _cartName == null ? null : new CartridgeInfo(_cartName, isBuiltIn: false, DescribeCartridge());

        /// <summary>The C64 bundles no built-in cartridges; this always returns <c>false</c>.</summary>
        /// <param name="id">
        /// Ignored.
        /// </param>
        /// <returns>
        /// Always <c>false</c>.
        /// </returns>
        public bool InsertBuiltInCartridge(string id) => false;

        /// <summary>
        /// Inserts a <c>.crt</c> cartridge image, driving the GAME/EXROM lines and
        /// mapping ROML/ROMH, then cold-reboots so the KERNAL runs its power-on
        /// cartridge probe (the CBM80 cold-start vector).
        /// </summary>
        /// <param name="path">
        /// Path to the <c>.crt</c> image.
        /// </param>
        /// <returns>
        /// <c>true</c> when inserted; <c>false</c> when the file is missing or not a valid <c>.crt</c>.
        /// </returns>
        public bool InsertCartridgeFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            C64CrtImage crt;
            try
            {
                crt = new C64CrtImage(File.ReadAllBytes(path));
            }
            catch (System.ArgumentException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }

            _crt = crt;
            _cartType = crt.HardwareType;
            _cartName = string.IsNullOrEmpty(crt.Name) ? Path.GetFileName(path) : crt.Name;
            _game = crt.Game;
            _exrom = crt.Exrom;

            // Map bank 0 into the overlay buffers (a Normal/Ultimax cart has only bank 0).
            MapCartridgeBank(0);

            // EasyFlash boots in its config-init state: bank 0, mode register 0. With
            // jumper off + mode 0 + game/exrom bits 0 the decode is Ultimax (config 3),
            // which is exactly how an EasyFlash cold-starts (its $8000 boot stub runs).
            // Allocate the 256-byte cartridge RAM ($DF00-$DFFF). VICE seeds it with a
            // non-zero power-up pattern; we use 0xFF (a benign, documented fallback).
            if (_cartType == CartTypeEasyFlash)
            {
                _easyFlashRam = new byte[0x100];
                for (int i = 0; i < _easyFlashRam.Length; i++)
                {
                    _easyFlashRam[i] = 0xFF;
                }
                _easyFlashModeReg = 0;
                ApplyEasyFlashMode();   // sets _game/_exrom from the mode register
            }

            // A bank-switched cartridge listens on the $DE00 expansion register.
            // Ocean / MagicDesk / EasyFlash select via WRITES to $DE00 (I/O1);
            // C64GS / Dinamic select via READS, so they also need the read hook.
            // EasyFlash additionally maps cartridge RAM into I/O2 reads ($DF00).
            if (IsBankSwitchedType(_cartType))
            {
                _ioBlock.OnExpansionWrite = CartridgeIoWrite;
            }
            if (_cartType == CartTypeC64Gs || _cartType == CartTypeDinamic
                || _cartType == CartTypeEasyFlash)
            {
                _ioBlock.OnExpansionRead = CartridgeIoRead;
            }

            ColdReset();
            return true;
        }

        /// <summary>
        /// Builds the details the host shows for the inserted cartridge, from the parsed CRT header
        /// and the live cartridge lines and bank.
        /// </summary>
        /// <returns>
        /// The details, in display order.
        /// </returns>
        private CartridgeDetail[] DescribeCartridge()
        {
            List<CartridgeDetail> rows = new List<CartridgeDetail>(5);
            string type = _cartType.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string? typeName = CartTypeName(_cartType);
            rows.Add(new CartridgeDetail("Hardware type", typeName == null ? type : type + " (" + typeName + ")"));

            // Only the types MapCartridgeBank is driven for switch banks; any other banked image
            // keeps bank 0 mapped, which the user needs to know when a game misbehaves.
            int banks = _crt == null ? 0 : _crt.BankCount;
            string banking;
            if (IsBankSwitchedType(_cartType))
            {
                banking = "switched through the $DE00 register";
            }
            else if (banks > 1)
            {
                banking = "not emulated for this type, only bank 0 is mapped";
            }
            else
            {
                banking = "none";
            }
            rows.Add(new CartridgeDetail("Banking", banking));
            rows.Add(new CartridgeDetail("Banks", banks.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ", bank " + _cartBank.ToString(System.Globalization.CultureInfo.InvariantCulture) + " mapped"));

            // Line state: false = asserted (low), the CRT and PLA convention used throughout.
            rows.Add(new CartridgeDetail("EXROM / GAME", LineText(_exrom) + " / " + LineText(_game)));
            rows.Add(new CartridgeDetail("Memory mode", CartridgeModeName(_exrom, _game)));
            return rows.ToArray();
        }

        /// <summary>
        /// Names the CRT hardware types this machine knows (the CartType constants).
        /// </summary>
        /// <param name="type">
        /// The CRT hardware type.
        /// </param>
        /// <returns>
        /// The name, or <c>null</c> for a type the machine has no constant for.
        /// </returns>
        private static string? CartTypeName(int type)
        {
            switch (type)
            {
                case CartTypeNormal: return "Normal";
                case CartTypeOcean: return "Ocean";
                case CartTypeC64Gs: return "C64GS";
                case CartTypeDinamic: return "Dinamic";
                case CartTypeMagicDesk: return "Magic Desk";
                case CartTypeEasyFlash: return "EasyFlash";
                default: return null;
            }
        }

        /// <summary>
        /// Tells whether a CRT hardware type has its bank switching emulated here. The same set
        /// <see cref="InsertCartridgeFromFile"/> hooks to the $DE00 expansion register.
        /// </summary>
        /// <param name="type">
        /// The CRT hardware type.
        /// </param>
        /// <returns>
        /// <c>true</c> for Ocean, C64GS, Dinamic, Magic Desk and EasyFlash.
        /// </returns>
        private static bool IsBankSwitchedType(int type)
        {
            return type == CartTypeOcean || type == CartTypeMagicDesk
                || type == CartTypeC64Gs || type == CartTypeDinamic
                || type == CartTypeEasyFlash;
        }

        /// <summary>
        /// Describes one cartridge line.
        /// </summary>
        /// <param name="high">
        /// The line level: <c>true</c> = high (released), <c>false</c> = low (asserted).
        /// </param>
        /// <returns>
        /// The line state as text.
        /// </returns>
        private static string LineText(bool high) => high ? "high" : "low";

        /// <summary>
        /// Names the memory configuration the EXROM and GAME lines select, using the decode in the
        /// EasyFlash config table comment above: EXROM low + GAME high = 8K game, both low = 16K
        /// game, both high = no cartridge ROM, EXROM high + GAME low = Ultimax.
        /// </summary>
        /// <param name="exrom">
        /// EXROM level, <c>true</c> = high.
        /// </param>
        /// <param name="game">
        /// GAME level, <c>true</c> = high.
        /// </param>
        /// <returns>
        /// The configuration name.
        /// </returns>
        private static string CartridgeModeName(bool exrom, bool game)
        {
            if (!exrom)
            {
                return game ? "8K game" : "16K game";
            }
            return game ? "cartridge ROM off" : "Ultimax";
        }

        // Copy a bank's ROML/ROMH bytes into the overlay buffers and record the bank.
        // Called on insert (bank 0) and on every bank-select write.
        private void MapCartridgeBank(int bank)
        {
            if (_crt == null)
            {
                return;
            }
            _cartBank = bank;
            System.Array.Copy(_crt.RomLowBank(bank), _cartRomLow, _cartRomLow.Length);
            System.Array.Copy(_crt.RomHighBank(bank), _cartRomHigh, _cartRomHigh.Length);
        }

        // Decode a write to the cartridge expansion register ($DE00-$DFFF) for the
        // bank-switched mapper types. The new bank's bytes are swapped into the ROML/ROMH
        // buffers and banking is re-evaluated (MagicDesk can also un-map the cartridge).
        private void CartridgeIoWrite(uint address, byte value)
        {
            if (_crt == null)
            {
                return;
            }

            // EasyFlash spans both I/O1 ($DE00-$DEFF, its bank + mode registers) and
            // I/O2 ($DF00-$DFFF, its 256-byte cartridge RAM). Handle it first so the
            // I/O1-only guard below does not drop its RAM writes.
            if (_cartType == CartTypeEasyFlash)
            {
                EasyFlashWrite(address, value);
                return;
            }

            // Ocean, MagicDesk and C64GS decode their register in I/O1 ($DE00-$DEFF).
            if (address < 0xDE00 || address > 0xDEFF)
            {
                return;
            }

            if (_cartType == CartTypeC64Gs)
            {
                // C64GS: ANY access (read or write) to I/O1 latches the low 6 bits of
                // the ADDRESS OFFSET as the bank — the written value is irrelevant.
                // ROML at $8000 in 8K game config (EXROM low / GAME high, fixed by the
                // header). VICE gs.c gs_io1_store: currbank = addr & 0x3f.
                MapCartridgeBank((int)(address & 0x3F));
                ApplyBanking();
            }
            else if (_cartType == CartTypeOcean)
            {
                // Ocean: bits 0-5 select an 8 KB bank; EXROM/GAME stay as the header set them.
                int bank = value & 0x3F;
                MapCartridgeBank(bank);
                ApplyBanking();
            }
            else if (_cartType == CartTypeMagicDesk)
            {
                // MagicDesk: bit 7 set disables the cartridge (EXROM high → RAM at $8000);
                // bits 0-6 select an 8 KB bank at $8000 (GAME stays high = 8K config).
                bool disabled = (value & 0x80) != 0;
                _exrom = disabled;          // true = de-asserted (cartridge hidden)
                _game = true;
                if (!disabled)
                {
                    MapCartridgeBank(value & 0x7F);
                }
                ApplyBanking();
            }
        }

        // Decode a READ of the cartridge expansion area ($DE00-$DFFF) for the mappers
        // that bank-switch on read (C64GS, Dinamic) and serve EasyFlash's I/O2 RAM.
        // The read is side-effecting for C64GS/Dinamic — the addressed bank is latched —
        // so it must run on the real CPU read path (routed via C64IoBlock.OnExpansionRead).
        private byte CartridgeIoRead(uint address)
        {
            if (_crt == null)
            {
                return 0xFF;
            }

            // EasyFlash: I/O2 ($DF00-$DFFF) is the 256-byte cartridge RAM; I/O1 reads
            // are open bus (its registers are write-only). VICE easyflash.c
            // easyflash_io2_read: return easyflash_ram[addr & 0xff].
            if (_cartType == CartTypeEasyFlash)
            {
                if (address >= 0xDF00 && _easyFlashRam != null)
                {
                    return _easyFlashRam[(int)(address & 0xFF)];
                }
                return 0xFF;   // I/O1 registers are write-only → open bus on read
            }

            // C64GS / Dinamic select their bank in I/O1 ($DE00-$DEFF). A read of I/O2
            // is not theirs — leave it open bus. The bank latch uses the OFFSET within
            // the $DE00 page (0..0xFF), matching VICE's addr & address_mask convention.
            if (address < 0xDE00 || address > 0xDEFF)
            {
                return 0xFF;
            }
            int offset = (int)(address & 0xFF);

            if (_cartType == CartTypeC64Gs)
            {
                // C64GS: a READ also latches offset&0x3F as the bank (any I/O1 access
                // selects). VICE gs.c gs_io1_read: currbank = addr & 0x3f; returns 0.
                MapCartridgeBank(offset & 0x3F);
                ApplyBanking();
                return 0x00;
            }

            if (_cartType == CartTypeDinamic)
            {
                // Dinamic: a READ of $DE00-$DE0F selects bank = offset&0x0F for BOTH
                // ROML and ROMH (8K game config). Reads of $DE10-$DEFF do nothing. VICE
                // dinamic.c dinamic_io1_read: if ((addr & 0x0f) == addr) set bank;
                // returns 0. (No disable/reset register — purely a bank latch.)
                if (offset <= 0x0F)
                {
                    MapCartridgeBank(offset & 0x0F);
                    ApplyBanking();
                }
                return 0x00;
            }

            return 0xFF;
        }

        // EasyFlash $DE00-$DFFF decode. $DE00 (A1=0) = bank register (low 6 bits);
        // $DE02 (A1=1) = mode register (LED + mode + EXROM/GAME); $DF00-$DFFF = the
        // 256-byte cartridge RAM. Both ROML and ROMH follow the bank register. VICE
        // easyflash.c easyflash_io1_store / easyflash_io2_store.
        private void EasyFlashWrite(uint address, byte value)
        {
            // I/O2 ($DF00-$DFFF): cartridge RAM.
            if (address >= 0xDF00)
            {
                if (_easyFlashRam != null)
                {
                    _easyFlashRam[(int)(address & 0xFF)] = value;
                }
                return;
            }

            // I/O1 ($DE00-$DEFF): A1 selects bank ($DE00) vs mode ($DE02) register.
            // (The hardware decodes only A1, so $DE00/$DE01 = bank, $DE02/$DE03 = mode,
            // mirrored across the page — matching addr & 2 in VICE.)
            if ((address & 0x02) == 0)
            {
                // Bank register: low 6 bits (64 banks of 8K). Both ROML and ROMH banks
                // follow it. VICE: easyflash_register_00 = value & EASYFLASH_BANK_MASK.
                MapCartridgeBank(value & 0x3F);
                ApplyBanking();
            }
            else
            {
                // Mode register: keep LED (bit7) + mode (bit2) + !EXROM (bit1) + GAME
                // (bit0). VICE: easyflash_register_02 = value & 0x87.
                _easyFlashModeReg = (byte)(value & 0x87);
                ApplyEasyFlashMode();
            }
        }

        // Translate the EasyFlash mode register into the GAME/EXROM lines via the
        // hardware decode table, then re-evaluate banking. The table yields a C64
        // cartridge-config code (0=8K,1=16K,2=RAM/off,3=Ultimax) which maps to the
        // two expansion lines exactly as the PLA expects.
        private void ApplyEasyFlashMode()
        {
            int index = (EasyFlashJumper << 3) | (_easyFlashModeReg & 0x07);
            int config = EasyFlashMemConfig[index];

            // Cartridge-config → expansion lines (true = high/de-asserted):
            //   0 = 8K game   : EXROM low,  GAME high
            //   1 = 16K game  : EXROM low,  GAME low
            //   2 = RAM/off   : EXROM high, GAME high
            //   3 = Ultimax   : EXROM high, GAME low
            switch (config)
            {
                case 0: _exrom = false; _game = true; break;
                case 1: _exrom = false; _game = false; break;
                case 2: _exrom = true; _game = true; break;
                default: _exrom = true; _game = false; break;   // 3 = Ultimax
            }
            ApplyBanking();
        }

        /// <summary>
        /// Ejects the inserted cartridge, releases the GAME/EXROM lines and cold-reboots
        /// to a stock C64.
        /// </summary>
        /// <returns>
        /// <c>true</c> when a cartridge was ejected; <c>false</c> when the slot was empty.
        /// </returns>
        public bool EjectCartridge()
        {
            if (_cartName == null)
            {
                return false;
            }
            _cartName = null;
            _crt = null;
            _cartType = 0;
            _cartBank = 0;
            _game = true;
            _exrom = true;
            _ioBlock.OnExpansionWrite = null;   // stop intercepting $DE00-$DFFF
            _ioBlock.OnExpansionRead = null;    // stop the read-select / I/O2-RAM hook
            _easyFlashRam = null;               // drop EasyFlash cartridge RAM
            _easyFlashModeReg = 0;
            System.Array.Clear(_cartRomLow, 0, _cartRomLow.Length);
            System.Array.Clear(_cartRomHigh, 0, _cartRomHigh.Length);
            ColdReset();
            return true;
        }

        // ── KERNAL LOAD trap ──

        /// <summary>
        /// Intercepts the KERNAL <c>LOAD</c> entry (<c>$FFD5</c>) and serves the
        /// request straight from the HLE drive, then returns as if the routine ran.
        /// </summary>
        /// <remarks>
        /// At entry the accumulator holds the verify flag and X/Y hold the requested
        /// load address; the device, secondary address, and filename are in zero page.
        /// Only a disk device (8-11) that actually has a disk mounted is fast-pathed —
        /// any other device (tape, screen), an empty / absent drive, and the verify
        /// path decline so the real KERNAL handles them (an absent drive then reports
        /// DEVICE NOT PRESENT, exactly as on hardware). On success the body of the file
        /// (its 2-byte load-address header stripped) is DMA'd into RAM at the resolved
        /// address, the end-of-load pointer ($AE/$AF) and X/Y are set to one past the
        /// last byte, carry is cleared, and an RTS resumes the caller — so BASIC's
        /// post-load relink runs exactly as after a real load.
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

            // Resolve the load address: secondary 0 relocates to the caller's X/Y
            // (BASIC's $0801); secondary 1 (",8,1") uses the file's own address.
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
        /// Intercepts the KERNAL <c>SAVE</c> ($FFD8) and writes the file straight to the
        /// addressed HLE drive when one with a writable disk is fitted.
        /// </summary>
        /// <remarks>
        /// On entry A is the zero-page address of a 2-byte pointer to the start of memory,
        /// and X/Y are the end address + 1. The bytes <c>[start, end)</c> are read from RAM,
        /// prefixed with the 2-byte little-endian load address (the on-disk PRG header) and
        /// handed to the drive. A non-disk device, an empty drive, a missing name, or a
        /// read-only image declines (returns to the real KERNAL, or reports WRITE ERROR),
        /// so nothing is silently lost.
        /// </remarks>
        /// <returns><c>true</c> when the save was handled; <c>false</c> to fall through to the KERNAL.</returns>
        private bool KernalSaveTrap()
        {
            if (!_kernalTrapEnabled)
            {
                return false;
            }

            // Only the HLE drives (devices 8-11) with a disk fitted are fast-pathed;
            // tape / empty drive fall through to the real KERNAL.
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

        // GAME low with EXROM high: the cartridge has taken over most of the memory map.
        private bool IsUltimax()
        {
            return !_game && _exrom;
        }

        // The character ROM is in the VIC's view at $1000-$1FFF and $9000-$9FFF, except in Ultimax mode
        // ("The C64 PLA Dissected", T. Giesel: terms p6 and p7 for #CHARROM).
        private bool IsCharacterRomForVic(ushort vicAddress)
        {
            return !IsUltimax() && ((_vicBankBase | (vicAddress & 0x3FFF)) & 0x7000) == 0x1000;
        }

        // VIC memory-fetch callback: char ROM mirror, then DRAM, plus the colour
        // nibble for c-accesses.
        private ushort VicFetch(ushort vicAddress)
        {
            int full = (_vicBankBase | (vicAddress & 0x3FFF)) & 0xFFFF;

            byte data;
            if (IsCharacterRomForVic(vicAddress))
            {
                // $1000-$1FFF / $9000-$9FFF in the VIC's view = the character ROM.
                data = _charGen[full & 0x0FFF];
            }
            else if (IsUltimax() && (vicAddress & 0x3000) == 0x3000)
            {
                // Ultimax: the last 4 KB of every VIC bank are ROMH (term p23). The CPU's address lines
                // A12-A15 are pulled high while the VIC has the bus, so it is the upper half of ROMH.
                data = _cartRomHigh[0x1000 | (vicAddress & 0x0FFF)];
            }
            else if (full >= 0xD000 && full <= 0xDFFF)
            {
                data = _ioBlock.UnderRam[full & 0x0FFF];
            }
            else if (full < _ramUnderPort.Length)
            {
                data = _ramUnderPort[full];
            }
            else
            {
                data = _bus.ReadVideoMemory((uint)full);
            }

            byte color = _ioBlock.ColorRam[full & 0x03FF];
            return (ushort)(data | (color << 8));
        }

        // ── IConfigurableMachine ──

        /// <summary>
        /// Applies command-line switches. Supports <c>--character-rom=NAME</c>, which picks the
        /// character ROM: <c>default</c> for the one the machine was built with, or a version found
        /// in the ROMs folder (the <c>character-rom</c> option).
        /// </summary>
        /// <param name="args">
        /// The switches the host forwarded (for example <c>machine.start c64 --args "--character-rom=danish"</c>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the chosen character ROM is not in the ROMs folder; the message names the file.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null)
            {
                return;
            }
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(CharacterRomArg, StringComparison.OrdinalIgnoreCase))
                {
                    SelectCharacterRom(args[i].Substring(CharacterRomArg.Length).Trim());
                }
            }
        }

        /// <summary>
        /// Puts a version of the character ROM into the machine: the one it was built with
        /// (<c>default</c>), or a version found in the ROMs folder.
        /// </summary>
        /// <remarks>
        /// Writes the 4 KB the VIC, the I/O block and the on-screen keyboard read. The C64 copies
        /// nothing out of the character ROM at start (the VIC reads it on every character), so no
        /// restart is needed. Nothing is changed when the version cannot be found.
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
            byte[] chosen = string.Equals(id, RomVariantCatalogue.DefaultChoice, StringComparison.OrdinalIgnoreCase)
                ? _charGenAsBuilt
                : RomVariantCatalogue.Find(typeof(C64Machine), "chargen", id).Data;
            if (chosen.Length != _charGen.Length)
            {
                throw new ArgumentException("The character ROM '" + id + "' is " + chosen.Length
                    + " bytes; the C64 character ROM is " + _charGen.Length + " bytes.");
            }
            Array.Copy(chosen, _charGen, _charGen.Length);
        }

        // ── MachineBase overrides ──

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpuPort.Reset();
            _vic.Reset();
            _sid.Reset();
            _cia1.Reset();
            _cia2.Reset();
            _keyboard.Reset();
            _iecBus.Reset();        // release all bus lines + reset the drive FSMs
            ApplyJoystickMasks();   // CIA reset cleared the external masks; a held stick is still held
            UpdateIecInputMask();   // re-seed CIA2 PA6/7 from the (now idle) bus
            ApplyBanking();
            // Reset the CPU first (clears latches), THEN raise RESET so it survives
            // to the first ExecuteOne, which services it and fetches the reset vector.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            // Throttle accumulator — one DelayClockSpeedTicks per ~30 K cycles,
            // so the host loop paces the emulation to the C64's ~1 MHz clock.
            int throttleAcc = 0;
            const int ThrottleBatchSize = 30000;
            while (executed < maxInstructions && !StopRequested)
            {
                // The chips are advanced inside this call, one clock per bus access: see ClockChips.
                int cycles = _cpu.ExecuteOne();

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

        // ── Banking ──

        /// <summary>
        /// Re-evaluate the memory map for the current 6510-port + cartridge lines
        /// and toggle the BASIC / KERNAL overlays and the I/O-block mode.
        /// </summary>
        private void ApplyBanking()
        {
            bool loram = _cpuPort.Loram;
            bool hiram = _cpuPort.Hiram;
            bool charen = _cpuPort.Charen;

            C64BankSource roml = _pla.Resolve(0x8000, loram, hiram, charen, _game, _exrom);
            C64BankSource basic = _pla.Resolve(0xA000, loram, hiram, charen, _game, _exrom);
            C64BankSource io = _pla.Resolve(0xD000, loram, hiram, charen, _game, _exrom);
            C64BankSource kernal = _pla.Resolve(0xE000, loram, hiram, charen, _game, _exrom);

            _bus.SetMemoryIntercept(IsUltimax() ? _ultimaxMemory : null);
            _bus.SetOverlayEnabled("BASIC", basic == C64BankSource.BasicRom);
            _bus.SetOverlayEnabled("KERNAL", kernal == C64BankSource.KernalRom);

            // Cartridge overlays. ROML at $8000; ROMH lands at $A000 for a 16K cart
            // or at $E000 in Ultimax — the PLA's resolve at each address tells us which.
            _bus.SetOverlayEnabled("CART_ROML", roml == C64BankSource.CartridgeRomLo);
            _bus.SetOverlayEnabled("CART_ROMH_A000", basic == C64BankSource.CartridgeRomHi);
            _bus.SetOverlayEnabled("CART_ROMH_E000", kernal == C64BankSource.CartridgeRomHi);

            _ioBlock.Mode = io switch
            {
                C64BankSource.Io => C64IoMode.Io,
                C64BankSource.CharRom => C64IoMode.CharGen,
                _ => C64IoMode.Ram
            };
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
            UpdateLightPen();
        }

        // The VIC's light pen input is wired to CIA1 port B bit 4, which is also the fire button of
        // control port 1. Any of the three can pull it low: the port's output, the button or a key.
        private void UpdateLightPen()
        {
            _vic.SetLightPen((_cia1.PeekPortB() & 0x10) == 0);
        }

        // Reflect the wired-OR bus CLK/DATA onto CIA2 port A inputs: PA6 = CLK in,
        // PA7 = DATA in. A line asserted (pulled low) reads back as 0, so clear that
        // mask bit; the other bits stay 1 so the port-A outputs read back unchanged.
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
        }

        /// <summary>
        /// The chips that can pull the shared IRQ line down.
        /// </summary>
        [System.Flags]
        private enum IrqSources
        {
            /// <summary>Nothing asserting.</summary>
            None = 0,

            /// <summary>CIA 1 — the 60 Hz timer behind the cursor blink and keyboard scan.</summary>
            Cia1 = 1 << 0,

            /// <summary>VIC-II — raster and sprite-collision interrupts.</summary>
            Vic = 1 << 1,
        }

        /// <summary>Which sources are currently asserting IRQ.</summary>
        private IrqSources _irqSources;

        /// <summary>
        /// Assert or release ONE source's IRQ line, driving the CPU from the OR of them all.
        /// </summary>
        /// <param name="source">
        /// The chip whose line changed.
        /// </param>
        /// <param name="asserted">
        /// <see langword="true"/> while that chip is pulling IRQ down.
        /// </param>
        /// <remarks>
        /// IRQ is a WIRED-OR: several chips pull the same line down and it is released only when
        /// the LAST of them lets go. CIA 1 and the VIC used to call <see cref="SetCpuIrq"/>
        /// directly, which cleared the CPU's IRQ unconditionally — so whichever chip reported
        /// "not asserted" last wiped an interrupt the other was still asserting.
        ///
        /// On the C128 that exact defect made GO64 produce a C64 with no cursor and no keyboard
        /// (2026-09-04): the 60 Hz interrupt never reached the CPU, and the cursor blink and the
        /// keyboard scan both live in that handler. The C64 carried the SAME pattern. It has not
        /// been seen to misbehave here — a raster interrupt has to be in use for a second source
        /// to toggle at all — so this is a latent fault being closed, not a reported one.
        ///
        /// VICE models it as a COUNT: <c>interrupt_set_irq</c> keeps <c>pending_int[int_num]</c>
        /// per source and clears the global IRQ only when <c>--nirq == 0</c>
        /// (<c>src/interrupt.h</c>). A mask says the same thing for the fixed handful of sources
        /// this machine has. Nothing is ported; only the real wired-OR behaviour is reproduced.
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
            if (asserted)
            {
                _cpu.RaiseInterrupt(type);
            }
            else
            {
                _cpu.ClearInterrupt(type);
            }
        }

        // Auto-resolve a ROM image from the machine home folder's ROMs directory,
        // trying each candidate filename in order. Returns null (→ inert placeholder)
        // when none of the files are present, so the machine still constructs.
        /// <summary>
        /// Builds a ROM-slot status entry: Resolved when bytes were supplied, Missing (and Required)
        /// when null — so the host can warn that the machine is running on an inert placeholder.
        /// </summary>
        /// <param name="slot">Slot id (basic / kernal / chargen).</param>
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
                "not found — drop the genuine Commodore ROM into the C64 ROMs folder");
        }

        /// <summary>
        /// Resolves a ROM slot honouring a ROM Manager override (<c>roms.override.json</c>) and the
        /// canonical ROMs folder via <see cref="RomManager"/>, falling back to the legacy filename
        /// auto-load so existing setups are unchanged. Returns <c>null</c> when nothing is found
        /// (the machine then runs on an inert placeholder for that slot).
        /// </summary>
        /// <param name="slot">The ROM slot id (<c>basic</c> / <c>kernal</c> / <c>chargen</c>).</param>
        /// <param name="candidateFilenames">Legacy candidate filenames for the fallback.</param>
        /// <returns>The ROM bytes, or <c>null</c>.</returns>
        private static byte[]? ResolveRom(string slot, params string[] candidateFilenames)
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(C64Machine));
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
            string romsRoot = RetroCorePaths.GetMachineHome("C64");
            if (TryLoadFirmwareByFilename(typeof(C64Machine), romsRoot, candidateFilenames,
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

        /// <inheritdoc/>
        public override void ColdReset()
        {
            // A power cycle: every byte of RAM gets its power-on value, so no program survives it.
            _bus.ClearVolatileMemory();
            FillMemoryAsAtPowerOn();
            Reset();
        }

        // Fill the memory with what it holds when the power comes on. A reset does not come here: the
        // memory of a real machine keeps its contents through a reset.
        private void FillMemoryAsAtPowerOn()
        {
            byte[] underIo = _ioBlock.UnderRam;
            for (int address = 0; address <= 0xFFFF; address++)
            {
                int place = address % PowerOnPatternLength;
                bool set = place >= PowerOnPatternFirstSet && place <= PowerOnPatternLastSet;
                bool inverted = (address & PowerOnPatternInvertBit) != 0;
                byte value = set != inverted ? (byte)0xFF : (byte)0x00;
                if (address < _ramUnderPort.Length)
                {
                    _ramUnderPort[address] = value;
                }
                else if (address >= 0xD000 && address <= 0xDFFF)
                {
                    underIo[address - 0xD000] = value;
                }
                else
                {
                    _bus.WriteMemory((uint)address, value);
                }
            }
        }

        // ── Bus construction ──

        private static (SystemBus.SystemBus bus, CpuMOS6502 cpu) BuildComponents()
        {
            // RAM everywhere except the 6510 port ($00-$01) and the I/O window
            // ($D000-$DFFF), which are devices. BASIC/KERNAL ROM overlays sit on top
            // of the RAM at $A000-$BFFF and $E000-$FFFF.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(0x0002, 0xCFFF, "RAM_low")
                    .Ram(0xE000, 0xFFFF, "RAM_high")
                .Build();

            CpuMOS6502 cpu = new CpuMOS6502(bus);
            return (bus, cpu);
        }
    }
}
