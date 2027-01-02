//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Abstractions.Text;
using RetroCore.Buses.Econet;
using RetroCore.Buses.Econet.Aun;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.Motorola.ADLC.MC6854;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.Chips.Mullard;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;
using BusBuilder = RetroCore.SystemBus;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// Emulates the Acorn BBC Micro (Model A / Model B).
    /// </summary>
    /// <remarks>
    /// MOS6502 @ 2 MHz with the SHEILA I/O block at <c>$FE00-$FEFF</c> driving the
    /// HD6845 CRTC, SAA5050 teletext (MODE 7), two MOS6522 VIAs, the SN76489 sound
    /// chip and the MC6850 cassette/serial ACIA. 16 sideways ROM slots live at
    /// <c>$8000-$BFFF</c>; the OS, BASIC, DFS and ADFS ROMs are resolved from the
    /// machine's <c>ROMs/</c> folder (none ship in the package).
    ///
    /// Memory map (Model B):
    ///  - <c>$0000-$7FFF</c> 32 KB RAM
    ///  - <c>$8000-$BFFF</c> sideways ROM window (one of 16 banks)
    ///  - <c>$C000-$FBFF</c> OS ROM (low part)
    ///  - <c>$FC00-$FDFF</c> FRED / JIM (unmapped in v1)
    ///  - <c>$FE00-$FEFF</c> SHEILA I/O
    ///  - <c>$FF00-$FFFF</c> OS ROM (high part, vectors)
    /// </remarks>
    // The base class IS the Model B catalogue entry (the default + regression-gate
    // variant), keeping the historical id "bbcmicro" so existing scripts/config/tests
    // that reference it keep working. The other family members are thin sealed
    // subclasses in BBCMicroVariants.cs, each pinning its own [Machine] id — the same
    // unsealed-base + per-variant-subclass pattern ZX Spectrum and CoCo use.
    // bbcmicro.co.uk has no API; the provider reads its search page. About 4600 games as .ssd disc images (measured 2026-10-31). The Internet Archive has no BBC library.
    [Machine(
        CpuClockHz = 2_000_000,
        Id = "bbcmicro",
        DisplayName = "BBC Micro Model B",
        FolderName = "BBCMicro",
        WindowTitle = "BBC Micro Model B Emulator",
        Description = "Acorn BBC Micro Model B (1981). MOS6502 @ 2 MHz, 32 KB RAM, MODE 7 teletext, 16 sideways ROM slots, system + user VIA.",
        Family = "6502",
        Vendor = "Acorn Computers",
        ScreenWidth = 640, ScreenHeight = 500,
        XFactor = 1, YFactor = 1,
        Tags = new[] { "acorn", "bbc", "mos6502", "8-bit", "british", "mode7", "model-b" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "BBC Micro ROMs: OS 1.20, BASIC II, Acorn 1770 DFS, ADFS, sideways ROMs")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "BBC disk images (.ssd, .dsd) — DFS/ADFS")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette images (.uef)")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Sideways ROM images (.rom)")]
    [MachineRom("os", Required = true,
        Description = "BBC Micro OS ROM (16 KB) — OS 1.20.",
        Files = new[] { "os12.rom", "OS12.ROM", "os-1.20.rom", "bbc_os.rom", "OS120.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "0a59a5ba15fe8557b5f7fee32bbd393a")]
    [MachineRom("basic", Required = true,
        Description = "BBC BASIC ROM (16 KB) — BASIC II. Loaded into the highest-priority language slot.",
        Files = new[] { "basic2.rom", "BASIC2.ROM", "basic.rom", "Basic2.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "2cc67be4624df4dc66617742571a8e3d")]
    [MachineRom("dfs", Required = false,
        Description = "Acorn 1770 DFS ROM (16 KB) — DFS 2.x for the WD1770 disc interface.",
        Files = new[] { "dfs.rom", "DFS.ROM", "dfs226.rom", "DNFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "f083f49d6fe66344c650d7e74249cb96")]
    [MachineRom("adfs", Required = false,
        Description = "Acorn ADFS ROM (16 KB) — Advanced Disc Filing System.",
        Files = new[] { "adfs.rom", "ADFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "ca5b3d96db9756f70f06e69401f286f5")]
    [MachineRom("anfs", Required = false,
        Description = "Acorn ANFS ROM (16 KB) — Advanced Network Filing System. NOTE: ANFS 4.x is a Master-128-era ROM and de-registers itself on a Model B; use the 'nfs' slot (DNFS) for Model B Econet.",
        Files = new[] { "anfs421.rom", "ANFS421.ROM", "anfs.rom", "ANFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "03371d224a8f048c129335682434d025")]
    [MachineRom("nfs", Required = false,
        Description = "Acorn DNFS / NFS ROM (16 KB) — the Model B Econet client (DFS + NET, *NET / *I AM).",
        Files = new[] { "dnfs.rom", "DNFS.rom", "DNFS_8271_reference.rom", "nfs.rom", "NFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "5daed103918277e2065dd7e8d23e57a5")]
    [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".rom")]
    // ── Econet networking (AUN over UDP). The machine OWNS the link as a device; every host
    // (Sdl3 / Avalonia / CLI) gets it for free via these generic options + ConfigureFromArgs. ──
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "econet-host", Default = "",
        Description = "Econet file-server host / IP to bridge to over AUN/UDP. Empty = Econet networking off.", RequiresReset = false)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "econet-port", Default = "32768", Kind = MachineOptionKind.Int, Min = 1, Max = 65535,
        Description = "Server UDP port (the AUN standard is 32768).", RequiresReset = false)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "econet-server", Default = "254", Kind = MachineOptionKind.Int, Min = 1, Max = 254,
        Description = "The file server's Econet station number (the default file server is 254).", RequiresReset = false)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "econet-station", Default = "auto", Values = EconetStationValues,
        ValueDescriptions = "auto=The last number of this host's IP address (the AUN convention).",
        Description = "This machine's Econet station: 'auto' = this host's IP last octet (the AUN convention), or 1-254.", RequiresReset = false)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "econet-format", Default = "aun", Values = "aun|raw",
        Description = "AUN wire format: 'aun' (RISC OS / BeebEm-AUN / PiEconetBridge / RetroFS) or 'raw' (BeebEm native).", RequiresReset = false)]
    // NOTE: unsealed so the per-variant subclasses in BBCMicroVariants.cs can extend it.
    [MachineHelp("Bbc")]
    public class BBCMicroMachine : MachineBase, IGraphicsMachine, IAudioMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, ICartridgeMachine, IEconetMachine, IConfigurableMachine,
        IPrinterMachine, IPrinterPortMachine, IScreenTextMachine, ITapeDeckMachine
    {
        // BBC Model B: 2 MHz CPU, 50 Hz display.
        private const int NominalCpuClockHz = 2_000_000;
        private const int FrameRateHz = 50;
        private const int CpuCyclesPerFrame = NominalCpuClockHz / FrameRateHz;   // 40000
        private const int AudioSampleRate = 44100;

        /// <summary>
        /// The values <c>econet-station</c> takes: <c>auto</c> or a station 1-254. Written out so
        /// the configuration window shows a dropdown instead of a text box (a fixed set of values
        /// is a dropdown - Ronny, 2026-10-29).
        /// </summary>
        public const string EconetStationValues =
            "auto|1|2|3|4|5|6|7|8|9|10|11|12|13|14|15|16|17|18|19|"
            + "20|21|22|23|24|25|26|27|28|29|30|31|32|33|34|35|36|37|38|39|"
            + "40|41|42|43|44|45|46|47|48|49|50|51|52|53|54|55|56|57|58|59|"
            + "60|61|62|63|64|65|66|67|68|69|70|71|72|73|74|75|76|77|78|79|"
            + "80|81|82|83|84|85|86|87|88|89|90|91|92|93|94|95|96|97|98|99|"
            + "100|101|102|103|104|105|106|107|108|109|110|111|112|113|114|115|116|117|118|119|"
            + "120|121|122|123|124|125|126|127|128|129|130|131|132|133|134|135|136|137|138|139|"
            + "140|141|142|143|144|145|146|147|148|149|150|151|152|153|154|155|156|157|158|159|"
            + "160|161|162|163|164|165|166|167|168|169|170|171|172|173|174|175|176|177|178|179|"
            + "180|181|182|183|184|185|186|187|188|189|190|191|192|193|194|195|196|197|198|199|"
            + "200|201|202|203|204|205|206|207|208|209|210|211|212|213|214|215|216|217|218|219|"
            + "220|221|222|223|224|225|226|227|228|229|230|231|232|233|234|235|236|237|238|239|"
            + "240|241|242|243|244|245|246|247|248|249|250|251|252|253|254";

        /// <summary>
        /// Default Econet station number until the host configures one (set <see cref="EconetStation"/>.StationNumber before joining a bus).
        /// </summary>
        private const int DefaultEconetStation = 254;

        // The Econet ADLC line status is refreshed on a free-running poll at the Econet byte rate.
        // 128 CPU cycles at 2 MHz are 64 us, one byte at 125 kbit/s. No document found for this
        // value; the inactive-idle bit toggles at this cadence, which the DNFS line-claim needs.
        private const int EconetPollCycles = 128;

        // Cassette feeds a byte to the ACIA at ~1200 baud / 10 bits per byte = 120
        // bytes/s, i.e. one byte every NominalCpuClockHz / 120 cycles. The deck's time counter uses the same rate.
        private const int CpuCyclesPerCassetteByte = NominalCpuClockHz / BbcCassette.BytesPerSecond;

        // MODE 7 teletext screen RAM base on the Model B.
        private const uint Mode7ScreenBase = 0x7C00;

        private readonly BBCMicroMachineConfig _config;
        private readonly BusBuilder.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly SidewaysRomBank _sidewaysRom;
        // B+ only: the banked $0000-$BFFF memory (shadow + private RAM). Null on
        // every other variant, which use the flat-RAM + sideways-ROM bus instead.
        private readonly BbcBPlusMemory? _bplusMem;
        // Master 128 only: the banked $0000-$DFFF memory (shadow + ANDY + Hazel). Null elsewhere.
        private readonly BbcMasterMemory? _masterMem;
        // Master 128 only: the HD146818 CMOS/RTC, bit-banged via the system VIA.
        private readonly BbcMasterCmosRtc? _rtc;
        // Master 128 only: the start-up settings the user can choose, in the battery memory of _rtc.
        private readonly BbcMasterStartSettings? _startSettings;
        // Master 128 only: the levels of the clock chip's two strobe pins, AS and DS, and whether the chip
        // stands on the slow data bus.
        private bool _clockAddressStrobe;
        private bool _clockDataStrobe;
        private bool _clockDrivesBus;
        private readonly MC6845CRTC _crtc;
        private readonly MOS6522VIA _systemVia;
        private readonly MOS6522VIA _userVia;

        // The printer port on the user VIA (every variant but the Model A, null there) and the lists
        // IPrinterMachine and IPrinterPortMachine hand out (empty without the port).
        private readonly BbcPrinterPort? _printerPort;
        private readonly PrinterPortList _printerList;
        private readonly MC6850ACIA _acia;
        private readonly SAA5050 _teletext;
        private readonly BbcVideoUla _ula;
        private readonly BbcVideoOutput _video;
        private readonly Upd7002Adc _adc;
        private readonly SN76489 _psg;
        private readonly Sheila _sheila;
        private readonly MC6854ADLC _adlc;            // Econet HDLC frame controller ($FEA0)
        private readonly EconetController _econet;     // this machine's seat on an Econet bus
        private EconetUdpLink? _econetLink;            // machine-owned AUN/UDP bridge (built from the econet-* options)

        // Joystick fire buttons (analogue port PB0/PB1 → system VIA PB4/PB5, active low).
        // Index = host port (0 / 1).
        private readonly bool[] _fireButtons = new bool[2];
        private readonly SoundMixer _mixer;
        private readonly BbcKeyboardMatrix _keyboard;
        private readonly BbcCassette _cassette = new BbcCassette();
        private int _cassetteCycleAccum;
        private readonly BbcAcorn1770Interface _floppy = new BbcAcorn1770Interface();

        // System VIA Port A is the shared keyboard / sound data bus; PB drives an
        // 8-output addressable latch. Track the latest PA value and the latch lines.
        private byte _lastViaPortA;
        // Keyboard start-up links (DIP/solder links read by the OS at reset to pick
        // the default screen MODE + filing system). They sit at row 0 of columns
        // 2-9 in the keyboard matrix; a set bit = link fitted (reads as pressed).
        private byte _startupLinks;
        private readonly bool[] _addressableLatch = new bool[8];
        private bool _autoScanEnabled = true;     // latch bit 3 = 0 → keyboard auto-scan on
        private bool _soundWriteEnable = true;     // latch bit 0 = sound chip /WE (active low)
        private readonly HashSet<HostKey> _pressedHostKeys = new HashSet<HostKey>();

        // User sideways-ROM cartridge (ICartridgeMachine): the socket it occupies
        // (-1 = none) and its display name. Distinct from the OS-loaded BASIC / DFS /
        // ADFS ROMs, which are installed by Build() and never ejected.
        private int _cartridgeSlot = -1;
        private string? _cartridgeName;

        // Size of the user cartridge FILE (an 8 KB image is mirrored to fill the 16 KB socket) and
        // the header read from it, kept for the cartridge details the host shows.
        private int _cartridgeFileSize;
        private SidewaysRomHeader? _cartridgeHeader;

        // The BBC bundles no built-in cartridges (its DFS / ADFS arrive as [MachineRom]
        // slots, not user cartridges), so the built-in catalogue is empty.
        private static readonly CartridgeDescriptor[] NoBuiltInCartridges = Array.Empty<CartridgeDescriptor>();

        // Wire-OR IRQ: the 6502 IRQ line is shared by several sources, so a source
        // releasing its line must not clear another's. Track the active set and
        // drive the CPU IRQ from whether ANY source is asserted.
        private IrqSources _irqMask;
        private NmiSources _nmiMask;     // wired-OR NMI: floppy + Econet
        private bool _adlcIrqRaw;        // the ADLC /IRQ state, before the INTON/INTOFF NMI mask
        private int _frameCycleAccum;    // CPU-cycle accumulator for the 50 Hz frame
        // The chip / ADLC / CRTC cycle accumulators lived here. All three are now scheduler
        // intervals set in RegisterScheduledDevices, so nothing counts cycles by hand.
        //
        // So did _emulatedNanoseconds, a monotonic clock kept for the FDC's timed /DRQ and
        // /INTRQ. The scheduler puts real emulated nanoseconds in the SchedulerTick it passes
        // to Clock, so the FDC gets them without the machine maintaining a second clock that
        // could drift from the first.

        [Flags]
        private enum IrqSources : byte
        {
            None = 0,
            SystemVia = 1 << 0,
            UserVia = 1 << 1,
            Acia = 1 << 2,
        }

        // The 6502 NMI is shared (wired-OR) by the 1770 floppy (/INTRQ + /DRQ) and the
        // Econet ADLC. Econet raises NMI — NOT IRQ — and it is masked by the INTON/INTOFF
        // flip-flop (Service Manual, Model B+, page 24): the ADLC /IRQ reaches the CPU as NMI only
        // while INTON is selected (reading $FE20); reading $FE18 (INTOFF) masks it.
        [Flags]
        private enum NmiSources : byte
        {
            None = 0,
            Floppy = 1 << 0,
            Econet = 1 << 1,
        }

        /// <summary>
        /// Construct a Model B BBC Micro (the default / regression-gate variant).
        /// </summary>
        public BBCMicroMachine() : this("b") { }

        /// <summary>
        /// Construct a BBC Micro of the given variant ("a", "b", "b+64", "b+128", "master").
        /// </summary>
        /// <param name="configId">
        /// Variant id — "a", "b", "b+64", "b+128", or "master".
        /// </param>
        public BBCMicroMachine(string configId) : this(Build(configId, null)) { }

        /// <summary>
        /// Construct a BBC Micro with explicit per-slot ROM path overrides.
        /// </summary>
        /// <param name="configId">
        /// Variant id — "a", "b", "b+64", "b+128", or "master".
        /// </param>
        /// <param name="romOverrides">
        /// Optional per-slot ROM path overrides (e.g. from <c>--rom:os=path</c>).
        /// </param>
        public BBCMicroMachine(string configId, IReadOnlyDictionary<string, string>? romOverrides)
            : this(Build(configId, romOverrides)) { }

        private BBCMicroMachine(BuildResult r) : base(r.Bus, r.Cpu)
        {
            // The machine-wide declared clock. NominalCpuClockHz stays a const as well because
            // the frame and cassette budgets below are compile-time constants derived from it,
            // and a const cannot be computed from an instance property. (EnableDeviceScheduler
            // in RegisterScheduledDevices sets this property too, to the same value.)
            CpuClockHz = NominalCpuClockHz;

            _config = r.Config;
            _bus = r.Bus;
            _cpu = r.Cpu;
            _sidewaysRom = r.SidewaysRom;
            _bplusMem = r.BPlusMemory;
            _masterMem = r.MasterMemory;
            _rtc = r.Rtc;
            _crtc = r.Crtc;
            _systemVia = r.SystemVia;
            _userVia = r.UserVia;
            // The Model B, the B+ and the Master all drive a Centronics printer from the user
            // VIA's port A, strobe on CA2 and ACK on CA1 (BbcPrinterPort cites each one's manual).
            // The Model A has no user VIA.
            if (_config.Variant != BBCMicroMachineVariant.ModelA)
            {
                _printerPort = new BbcPrinterPort(_userVia);
                _printerList = new PrinterPortList(_printerPort.Printer);
            }
            else
            {
                _printerList = new PrinterPortList();
            }
            _acia = r.Acia;
            _teletext = r.Teletext;
            _ula = r.Ula;
            _adc = r.Adc;
            _psg = r.Psg;
            _sheila = r.Sheila;
            _adlc = r.Adlc;

            // This machine's Econet seat. The station number is a placeholder until the
            // host configures it (set EconetStation.StationNumber before joining a bus).
            _econet = new EconetController(DefaultEconetStation);

            SetRomReport(r.Report);

            // Audio: register the PSG with a mixer the host pulls from.
            _mixer = new SoundMixer(AudioSampleRate, 512);
            _mixer.AddChip(_psg);

            // The single composite display the host pulls from: it routes between the
            // SAA5050 (MODE 7) and the Video ULA bitmap path each frame, reading screen
            // RAM and the screen-size index (system-VIA latch bits 4-5) through here.
            // Screen fetch: on the B+ / Master this follows the shadow-display bit (the
            // video hardware reads the shadow bank when shadow mode is on, independent of
            // the CPU); on every other variant it is a plain main-RAM read.
            _video = new BbcVideoOutput(
                _crtc, _ula, _teletext,
                _bplusMem != null
                    ? (addr => _bplusMem.ReadDisplayByte(addr))
                    : _masterMem != null
                        ? (addr => _masterMem.ReadDisplayByte(addr))
                        : (addr => _bus.ReadMemory(addr & 0x7FFF)),
                () => (_addressableLatch[4] ? 2 : 0) | (_addressableLatch[5] ? 1 : 0));

            // The Master 128 adds a numeric keypad (matrix columns 10-12).
            _keyboard = new BbcKeyboardMatrix(masterKeypad: _masterMem != null)
            {
                // The MOS keeps the byte of OSBYTE 166 + n at $0236 + n; the keyboard status is OSBYTE 202.
                KeyboardStatus = () => Bus.ReadMemory(0x0236 + 202 - 166),
            };

            WireInterrupts();
            WireVideo();
            WireKeyboardAndSound();
            WireJoystick();
            WireFloppy();
            WireEconet();
            RegisterStorageSlots();
            RegisterChipsForDiscovery();

            // Master 128 only: register the HD146818 CMOS for transparent persistence and
            // restore the saved *CONFIGURE settings (the RTC's Reset() preserves the CMOS,
            // battery-backed, so the post-load Reset below does not wipe it).
            if (_rtc != null)
            {
                _startSettings = new BbcMasterStartSettings(_rtc);
                RegisterNonVolatileMemory(_startSettings);
                LoadNonVolatileMemory();
            }

            // Service the RESET pin now so callers that build the machine via
            // Activator.CreateInstance (the generic CLI runner, the Avalonia host)
            // get a ready-to-run, already-booting machine without having to remember
            // Reset() first. Matches AppleIMachine / Dragon32Machine. WITHOUT this the
            // host starts the CPU at PC=0 on un-reset silicon → it never reaches the
            // reset vector, so nothing boots: no banner renders and the keyboard never
            // runs (which looks like "missing graphics + keyboard" in the host).

            // Hand every clocked chip to the DeviceScheduler. Must precede Reset().
            RegisterScheduledDevices();

            Reset();
        }

        /// <summary>
        /// The variant this instance emulates.
        /// </summary>
        public BBCMicroMachineConfig Config => _config;

        /// <summary>
        /// Strongly-typed accessor for the 6502 CPU.
        /// </summary>
        public CpuMOS6502 MOS6502 => _cpu;

        /// <summary>
        /// The HD6845 CRT controller.
        /// </summary>
        public MC6845CRTC Crtc => _crtc;

        /// <summary>
        /// The system VIA ($FE40) — keyboard, sound latch, screen-start, vsync.
        /// </summary>
        public MOS6522VIA SystemVia => _systemVia;

        /// <summary>
        /// The user VIA ($FE60) — printer + user port.
        /// </summary>
        public MOS6522VIA UserVia => _userVia;

        /// <summary>
        /// The Centronics printer port on the user VIA, or null on a variant that does not have
        /// it (the Model A, which has no user VIA).
        /// </summary>
        public BbcPrinterPort? PrinterPort => _printerPort;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on the printer port, on the Model B, the B+ and the Master; none on the
        /// Model A.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// On the Model B, the B+ and the Master one port, id <c>parallel</c>: the Centronics
        /// printer port. None on the Model A.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <inheritdoc/>
        /// <remarks>
        /// The variant is fixed when the machine is built, so the list never changes and the
        /// event is never raised.
        /// </remarks>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        /// <summary>
        /// The Econet MC6854 ADLC ($FEA0).
        /// </summary>
        public MC6854ADLC Adlc => _adlc;

        /// <summary>
        /// This machine's seat on an Econet bus. Set its <c>StationNumber</c> to configure
        /// the station, then attach it to a shared <c>EconetBus</c> via
        /// <c>bus.AddDevice(machine.EconetStation)</c> to join the network.
        /// </summary>
        public EconetController EconetStation => _econet;

        /// <summary>
        /// Applies the generic machine options — the host calls this after construction with the
        /// saved <c>--econet-*</c> tokens. Econet networking is machine-owned: any host (Sdl3 / Avalonia
        /// / CLI) brings it up just by passing these options; nothing host-specific is required.
        /// On a Master 128 the start-up settings are taken first (<see cref="BbcMasterStartSettings"/>).
        /// </summary>
        /// <param name="args">
        /// The validated <c>--name=value</c> tokens.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A start-up setting of the Master 128 has a value it does not know.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            _startSettings?.Configure(args);

            string host = string.Empty;
            int port = 32768;
            int server = 254;
            string station = "auto";
            string format = "aun";

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (TryOpt(a, "--econet-host=", out string vHost)) host = vHost;
                else if (TryOpt(a, "--econet-port=", out string vPort) && int.TryParse(vPort, out int p)) port = p;
                else if (TryOpt(a, "--econet-server=", out string vSrv) && int.TryParse(vSrv, out int s)) server = s;
                else if (TryOpt(a, "--econet-station=", out string vStn)) station = vStn;
                else if (TryOpt(a, "--econet-format=", out string vFmt)) format = vFmt;
            }

            if (string.IsNullOrWhiteSpace(host))
            {
                _econetLink?.Dispose();   // Econet off
                _econetLink = null;
                return;
            }

            ConfigureEconet(host, port, server, station, format);
        }

        /// <summary>
        /// Brings up (or re-points) the machine-owned Econet AUN link to a file server.
        /// </summary>
        private void ConfigureEconet(string host, int port, int server, string stationSpec, string formatSpec)
        {
            _econetLink?.Dispose();
            _econetLink = null;

            int localStation = string.Equals(stationSpec, "auto", StringComparison.OrdinalIgnoreCase)
                ? DeriveStationFromHostIp(host)
                : (int.TryParse(stationSpec, out int s) && s >= 1 && s <= 254 ? s : 1);

            _econet.StationNumber = localStation;
            _sheila.EconetStationId = (byte)localStation;

            EconetWireFormat fmt = string.Equals(formatSpec, "raw", StringComparison.OrdinalIgnoreCase)
                ? EconetWireFormat.BeebEmRaw
                : EconetWireFormat.Aun;

            try
            {
                EconetUdpLink link = new EconetUdpLink(_econet, 0, fmt);
                link.MapStation(server, new AunEndpoint(host, port));
                _econetLink = link;
            }
            catch
            {
                // A bind/socket failure just leaves Econet off; the machine still runs normally.
                _econetLink = null;
            }
        }

        /// <summary>
        /// The AUN convention: the station number IS the source IP's last octet, as the file server
        /// sees it. For a loopback server the source is 127.0.0.1 → station 1; otherwise it is this
        /// host's own IPv4 last octet (preferring an address in the server's /24). Falls back to 1.
        /// </summary>
        /// <param name="serverHost">
        /// The file-server host the link will reach.
        /// </param>
        /// <returns>
        /// The derived station number (1-254).
        /// </returns>
        private static int DeriveStationFromHostIp(string serverHost)
        {
            // A loopback file server sees the client as 127.0.0.1, whose last octet is 1.
            if (serverHost.StartsWith("127.", StringComparison.Ordinal)
                || string.Equals(serverHost, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            // Prefer a local IPv4 in the server's /24 (so the octet matches what the server records);
            // otherwise take the first non-loopback IPv4's last octet.
            string subnetPrefix = string.Empty;
            int lastDot = serverHost.LastIndexOf('.');
            if (lastDot > 0) subnetPrefix = serverHost.Substring(0, lastDot + 1);

            try
            {
                System.Net.IPAddress[] addresses = System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName());
                int fallback = 0;
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    string ip = addresses[i].ToString();
                    if (ip.StartsWith("127.", StringComparison.Ordinal)) continue;
                    int dot = ip.LastIndexOf('.');
                    if (dot < 0 || !int.TryParse(ip.Substring(dot + 1), out int octet) || octet < 1 || octet > 254) continue;

                    if (subnetPrefix.Length > 0 && ip.StartsWith(subnetPrefix, StringComparison.Ordinal))
                        return octet;   // exact subnet match wins
                    if (fallback == 0) fallback = octet;
                }
                if (fallback != 0) return fallback;
            }
            catch
            {
                // Fall through to the default station below.
            }
            return 1;
        }

        private static bool TryOpt(string arg, string key, out string value)
        {
            if (arg != null && arg.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                value = arg.Substring(key.Length);
                return true;
            }
            value = string.Empty;
            return false;
        }

        /// <summary>
        /// The SAA5050 teletext generator (MODE 7).
        /// </summary>
        public SAA5050 Teletext => _teletext;

        /// <summary>
        /// The Video ULA ($FE20/$FE21) — bitmap mode, palette and pixel decode.
        /// </summary>
        public BbcVideoUla VideoUla => _ula;

        /// <summary>
        /// The composite video output the host pulls frames from (MODE 7 + bitmap MODES 0-6).
        /// </summary>
        public BbcVideoOutput Video => _video;

        /// <summary>
        /// The uPD7002 ADC ($FEC0) — analogue joystick channels.
        /// </summary>
        public Upd7002Adc Adc => _adc;

        /// <summary>
        /// The SN76489 sound chip.
        /// </summary>
        public SN76489 Sound => _psg;

        /// <summary>
        /// The sideways-ROM window ($8000-$BFFF).
        /// </summary>
        public SidewaysRomBank SidewaysRom => _sidewaysRom;

        /// <summary>
        /// The SHEILA I/O dispatcher ($FE00-$FEFF).
        /// </summary>
        public Sheila Sheila => _sheila;

        /// <summary>
        /// The B+ banked memory ($0000-$BFFF) when this is a Model B+ 64K, else <c>null</c>. The shadow + private RAM paging.
        /// </summary>
        public BbcBPlusMemory? BPlusMemory => _bplusMem;

        /// <summary>
        /// The Master 128 banked memory ($0000-$DFFF; shadow + ANDY + Hazel) when this is a Master, else <c>null</c>.
        /// </summary>
        public BbcMasterMemory? MasterMemory => _masterMem;

        /// <summary>
        /// The Master 128's HD146818 CMOS/RTC when this is a Master, else <c>null</c>.
        /// </summary>
        public BbcMasterCmosRtc? Rtc => _rtc;

        /// <summary>
        /// The keyboard matrix.
        /// </summary>
        public BbcKeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// The cassette player.
        /// </summary>
        public BbcCassette Cassette => _cassette;

        /// <summary>
        /// The Acorn 1770 floppy interface (DFS / ADFS).
        /// </summary>
        public BbcAcorn1770Interface Floppy => _floppy;

        /// <summary>
        /// Keyboard start-up links (KBD0..KBD7 at row 0 of columns 2..9), read by the
        /// OS at reset to choose the default screen MODE (low 3 bits) and filing
        /// system. A set bit = link fitted.
        /// </summary>
        public byte StartupLinks
        {
            get => _startupLinks;
            set => _startupLinks = value;
        }

        // ── IGraphicsMachine / IAudioMachine ─────────────────────────────────────

        /// <inheritdoc/>
        public IDisplayChip Display => _video;

        /// <summary>
        /// Render one video field through the composite output — MODE 7 teletext or a
        /// bitmap field depending on the Video ULA mode. The run loop calls this once
        /// per 50 Hz frame; hosts/tests can call it to force a render.
        /// </summary>
        public void RenderVideoFrame() => _video.RenderFrame();

        /// <inheritdoc/>
        public ISoundMixer Mixer => _mixer;

        // ── IInputMachine / IMatrixKeyboardMachine ───────────────────────────────

        /// <inheritdoc/>
        void IInputMachine.KeyDown(HostKey key)
        {
            // BREAK is not in the scan matrix — it is wired to the CPU reset line.
            //  - plain BREAK = SOFT reset: the resident BASIC program is preserved
            //    (unlinked but `OLD`-recoverable), like a real BBC BREAK.
            //  - CTRL/SHIFT + BREAK = HARD reset: a full power-on that clears RAM, so
            //    the program is gone — the MOS runs its complete power-up init.
            if (key == HostKey.Pause)
            {
                if (IsResetModifierHeld())
                    ColdReset();
                else
                    SoftBreak();
                return;
            }

            _keyboard.KeyDown(key);
            _pressedHostKeys.Add(key);
            KeyUpdate();
        }

        /// <inheritdoc/>
        void IInputMachine.KeyUp(HostKey key)
        {
            _keyboard.KeyUp(key);
            _pressedHostKeys.Remove(key);
            KeyUpdate();
        }

        // NOTE: IInputMachine.TextInput is deliberately NOT overridden (it keeps the
        // interface default no-op) — exactly like the C64. The BBC is a scanned-matrix
        // keyboard (IMatrixKeyboardMachine), so the host feeds typed text through
        // QueueChar and live keys through KeyDown/KeyUp; it suppresses the SDL TEXTINPUT
        // double-type itself. Overriding TextInput here made a printable key arrive
        // BOTH as a positional matrix key (PC SHIFT-8 = BBC "(") AND as the queued
        // character ("*"), which is what jammed shifted symbols and RETURN.

        /// <inheritdoc/>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <summary>
        /// Plain BBC BREAK: a soft reset that pulses only the 6502 RESET line. Main RAM
        /// (and the resident BASIC program) is preserved and the chips are left running,
        /// so the MOS takes its SOFT-break path and does not run the power-on
        /// initialisation that NEWs the program. (Service Manual, Model B+, page 13: the
        /// BREAK key triggers the general reset pulse, while the system VIA has its own
        /// reset at power-on only, so the software can tell the two apart.) CTRL/SHIFT-BREAK go through
        /// <c>ColdReset</c> instead — see the <c>KeyDown</c> Pause handler.
        /// </summary>
        public void SoftBreak()
        {
            // The RST line clears the keyboard-side IO: the 74LS259 addressable latch
            // (auto-scan enable, sound /WE, and the caps/shift-lock lamps on outputs
            // 6/7) goes to 0, and any in-flight key state is dropped. This is pure
            // machine-side state, NOT a chip reset — the chips and main RAM are left
            // alone so the MOS takes its soft-break path and the resident BASIC program
            // survives (a full chip reset makes the MOS run its power-on init, which
            // NEWs the program — that was the "BREAK deleted my code" bug).
            _pressedHostKeys.Clear();
            _keyboard.ClearQueue();
            Array.Clear(_addressableLatch, 0, _addressableLatch.Length);
            _autoScanEnabled = false;
            _soundWriteEnable = true;
            _lastViaPortA = 0;
            _keyboard.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, false);
            _keyboard.SetIndicatorState(BbcKeyboardMatrix.ShiftLockIndicatorId, false);

            // Pulse only the 6502 RESET line (Service Manual, Model B+, page 13); main RAM
            // is not touched.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
        }

        /// <summary>
        /// True when a CTRL or SHIFT key is currently held (selects the hard CTRL/SHIFT-BREAK reset over a plain soft BREAK).
        /// </summary>
        private bool IsResetModifierHeld()
            => _pressedHostKeys.Contains(HostKey.LeftCtrl)
               || _pressedHostKeys.Contains(HostKey.RightCtrl)
               || _pressedHostKeys.Contains(HostKey.LeftShift)
               || _pressedHostKeys.Contains(HostKey.RightShift);

        // ── IVirtualKeyboardMachine ──────────────────────────────────────────────

        /// <inheritdoc/>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            // Null → the keyboard's own variant-aware Name ("BBC Master Keyboard" with
            // the numeric keypad, "BBC Micro Keyboard" otherwise). The keypad keys are
            // part of the matrix on the Master, so they flow into the layout automatically.
            => _keyboard.BuildKeyboardLayout(null);

        /// <inheritdoc/>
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

        /// <inheritdoc/>
        bool IVirtualKeyboardMachine.TryGetIndicatorState(string id, out bool on)
            => _keyboard.TryGetIndicatorState(id, out on);

        // ── ICartridgeMachine ────────────────────────────────────────────────────
        // A BBC "cartridge" is a sideways ROM image (.rom) inserted into a spare one of
        // the 16 paged ROM sockets. The OS only initialises a sideways ROM (claims its
        // workspace, registers its * commands) during the reset ROM scan, so inserting
        // or ejecting cold-reboots — matching the declared [CartridgeSupport]
        // (SupportsHotSwap = false, RequiresReset = true).

        /// <inheritdoc/>
        public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => NoBuiltInCartridges;

        /// <inheritdoc/>
        public string[] CartridgeFileExtensions => new[] { ".rom" };

        /// <inheritdoc/>
        public CartridgeInfo? CurrentCartridge =>
            _cartridgeSlot < 0 ? null : new CartridgeInfo(_cartridgeName ?? "Sideways ROM", isBuiltIn: false, DescribeCartridge());

        /// <inheritdoc/>
        public bool InsertBuiltInCartridge(string id) => false;   // no built-in cartridges on the BBC

        /// <inheritdoc/>
        public bool InsertCartridgeFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

            byte[] file = File.ReadAllBytes(path);
            byte[]? image = NormaliseSidewaysImage(file);
            if (image == null) return false;                 // not a 16 KB (or mirrorable 8 KB) ROM

            int slot = FindFreeSidewaysSlot();
            if (slot < 0) return false;                      // every socket is occupied

            EjectCartridgeCore();                            // replace any current user cartridge
            _sidewaysRom.LoadBank(slot, image);
            _cartridgeSlot = slot;
            _cartridgeName = Path.GetFileName(path);
            _cartridgeFileSize = file.Length;
            _cartridgeHeader = SidewaysRomHeader.Read(image);

            // Cold-reboot so the OS ROM scan finds + initialises the new sideways ROM.
            ColdReset();
            return true;
        }

        /// <inheritdoc/>
        public bool EjectCartridge()
        {
            if (_cartridgeSlot < 0) return false;
            EjectCartridgeCore();
            ColdReset();
            return true;
        }

        /// <summary>
        /// Remove the user cartridge from its sideways socket (no reset). Leaves the OS-loaded ROMs alone.
        /// </summary>
        private void EjectCartridgeCore()
        {
            if (_cartridgeSlot < 0) return;
            _sidewaysRom.LoadBank(_cartridgeSlot, null);
            _cartridgeSlot = -1;
            _cartridgeName = null;
            _cartridgeFileSize = 0;
            _cartridgeHeader = null;
        }

        /// <summary>
        /// Builds the details the host shows for the user cartridge: its socket, size and ROM header.
        /// </summary>
        /// <returns>
        /// The details, in display order.
        /// </returns>
        private CartridgeDetail[] DescribeCartridge()
        {
            List<CartridgeDetail> rows = new List<CartridgeDetail>(6);
            rows.Add(new CartridgeDetail("Socket", _cartridgeSlot.ToString(CultureInfo.InvariantCulture)));

            string size = ByteSizeFormatter.Format(_cartridgeFileSize);
            if (_cartridgeFileSize != SidewaysRomBank.BankSize)
            {
                size += " (mirrored to fill the 16 KB socket)";
            }
            rows.Add(new CartridgeDetail("Size", size));

            SidewaysRomHeader? header = _cartridgeHeader;
            if (header == null)
            {
                return rows.ToArray();
            }

            string binary = "binary " + header.Version.ToString(CultureInfo.InvariantCulture);
            rows.Add(new CartridgeDetail("Title", header.Title));
            rows.Add(new CartridgeDetail("Version", header.VersionText.Length > 0
                ? header.VersionText + " (" + binary + ")"
                : binary));
            rows.Add(new CartridgeDetail("Copyright", header.HasCopyrightMarker
                ? header.Copyright
                : "missing, so the operating system will ignore this ROM"));
            rows.Add(new CartridgeDetail("ROM type",
                "&" + header.Type.ToString("X2", CultureInfo.InvariantCulture)
                + ": service entry " + CartridgeInspection.YesNo(header.HasServiceEntry)
                + ", language " + CartridgeInspection.YesNo(header.HasLanguageEntry)
                + ", second processor relocation " + CartridgeInspection.YesNo(header.HasTubeRelocation)));
            return rows.ToArray();
        }

        /// <summary>
        /// Find the highest unoccupied sideways socket. Higher sockets win the OS
        /// service-call scan (15 → 0), so a utility ROM at a high slot gets its
        /// <c>*</c> commands recognised ahead of lower ones.
        /// </summary>
        /// <returns>
        /// The free socket number 0..15, or -1 when every socket is full.
        /// </returns>
        private int FindFreeSidewaysSlot()
        {
            for (int slot = SidewaysRomBank.SlotCount - 1; slot >= 0; slot--)
                if (!_sidewaysRom.IsSlotOccupied(slot))
                    return slot;
            return -1;
        }

        /// <summary>
        /// Normalise a sideways-ROM image to exactly 16 KB: a 16 KB image passes through,
        /// an 8 KB image is mirrored into both halves of the window (as an 8 KB ROM
        /// appears in a 16 KB socket), and any other size is rejected.
        /// </summary>
        /// <param name="bytes">
        /// The raw ROM file bytes.
        /// </param>
        /// <returns>
        /// A 16 KB image, or <c>null</c> when the size is not supported.
        /// </returns>
        private static byte[]? NormaliseSidewaysImage(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            if (bytes.Length == SidewaysRomBank.BankSize) return bytes;

            if (bytes.Length == SidewaysRomBank.BankSize / 2)
            {
                byte[] full = new byte[SidewaysRomBank.BankSize];
                Array.Copy(bytes, 0, full, 0, bytes.Length);
                Array.Copy(bytes, 0, full, bytes.Length, bytes.Length);   // mirror 8 KB into the upper half
                return full;
            }

            return null;
        }

        // ── MachineBase ──────────────────────────────────────────────────────────

        /// <summary>
        /// Reads the MODE 7 screen as text through the SAA5050 (<see cref="SAA5050.ReadTextScreen"/>),
        /// from the same display memory the teletext picture is drawn from. A debug read.
        /// </summary>
        /// <returns>
        /// 25 rows of 40 characters, or an empty array while a bitmap mode (MODES 0-6) is
        /// shown.
        /// </returns>
        public string[] ReadScreenText()
        {
            return _ula.TeletextMode ? _teletext.ReadTextScreen() : Array.Empty<string>();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _sidewaysRom.Reset();
            _bplusMem?.Reset();
            _masterMem?.Reset();
            _rtc?.Reset();
            _clockAddressStrobe = false;
            _clockDataStrobe = false;
            _clockDrivesBus = false;
            _crtc.Reset();
            _systemVia.Reset();
            _userVia.Reset();
            _printerPort?.Reset();
            _acia.Reset();
            _teletext.Reset();
            _ula.Reset();
            _video.Reset();
            _adc.Reset();
            _psg.Reset();
            _adlc.Reset();
            _sheila.Reset();
            _floppy.Reset();

            // Release both joystick fire buttons (PB4/PB5 idle high).
            _fireButtons[0] = _fireButtons[1] = false;
            RefreshFireButtons();

            _irqMask = IrqSources.None;
            _nmiMask = NmiSources.None;
            _adlcIrqRaw = false;
            _frameCycleAccum = 0;

            // Keyboard / addressable-latch state: power-on leaves the latch clear (all
            // bits 0). With bit 3 = 0 the keyboard is in CPU addressed-read mode (auto-
            // scan off); the OS sets bit 3 during init to enable the auto-scan interrupt.
            // The sound /WE (bit 0) is released.
            _pressedHostKeys.Clear();
            _keyboard.ClearQueue();
            Array.Clear(_addressableLatch, 0, _addressableLatch.Length);
            _autoScanEnabled = false;
            _soundWriteEnable = true;
            _lastViaPortA = 0;

            // Latch outputs 6/7 are clear at power-on → both lock lamps unlit; the cassette
            // lamp follows the motor relay (running while a tape is mounted).
            _keyboard.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, false);
            _keyboard.SetIndicatorState(BbcKeyboardMatrix.ShiftLockIndicatorId, false);
            _keyboard.SetIndicatorState(BbcKeyboardMatrix.CassetteIndicatorId, _cassette.MotorRunning);

            // The 6502 Reset() clears latches but does NOT read the reset vector;
            // pulling the RESET line makes the next ExecuteOne load PC from $FFFC.
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);

            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0) return 0;

            long executed = RunScheduled(new BoardStep(this), maxInstructions);

            // Periodically flush the Master CMOS to disk if *CONFIGURE changed it — the
            // framework coalesces a burst of writes into one save and is a no-op on the
            // other variants (no battery-backed memory registered). Stop() also saves.
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        // One instruction, and the time it took for every chip. At a breakpoint no instruction runs: the CPU gives 0
        // cycles, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // Keep the 6502 IRQ latch in sync with the merged interrupt LEVEL.
            // The 6502 CLEARS its IRQ latch when it services the IRQ
            // (CheckAndServiceInterrupt), so a source that is still asserting —
            // e.g. a held keyboard CA2 that latched while the vsync IRQ was
            // already pending — must re-assert the level every instruction, or it
            // is lost the moment the first source is serviced. The real pin is a
            // level, not an edge (MCS6500 Hardware Manual, section 1.4.1.2.10); this
            // gives the same, machine-side.
            if (_irqMask != IrqSources.None)
                _cpu.RaiseInterrupt(IrqType.IRQ);

            // B+ / Master shadow-screen paging routes $3000-$7FFF accesses by the
            // executing instruction's address (PrePC). Capture it before the
            // instruction runs; null on every other variant (no overhead).
            if (_bplusMem != null)
                _bplusMem.CurrentInstructionAddress = (ushort)_cpu.Registers.PC;
            else if (_masterMem != null)
                _masterMem.CurrentInstructionAddress = (ushort)_cpu.Registers.PC;

            int cycles = _cpu.ExecuteOne();

            // The CRTC character clock follows the Video ULA clock-rate bit:
            // 2 MHz (every CPU cycle) in the high-frequency 80-column bitmap /
            // text modes, 1 MHz (every 2 cycles) in the 40-column modes and
            // MODE 7 (bit 4 of its control register; Advanced User Guide, 19.1.4).
            // The correct rate matters now that rendering is driven per scanline
            // off the CRTC: an 80-column field must complete one field per 50 Hz
            // frame, not run at half speed. The VIAs / ADC / sound stay at 1 MHz.
            // The CRTC character clock follows the Video ULA clock-rate bit: 2 MHz
            // (every CPU cycle) in the high-frequency 80-column modes, 1 MHz (every
            // 2 cycles) in the 40-column modes and MODE 7. The VIAs / ADC / sound /
            // FDC stay at 1 MHz.
            // Everything clocked is registered with the DeviceScheduler in
            // RegisterScheduledDevices; one scheduler tick is one 2 MHz CPU cycle.
            // This single call replaces the CRTC, ADLC, VIA, ADC, PSG and FDC
            // hand-ticks that used to be written out here. Hand-ticking a chip from
            // the run loop is forbidden — the scheduler owns it.
            DeviceScheduler?.ProcessTicks(cycles);

            // Cassette: while the motor runs, feed the next tape byte into the
            // ACIA receiver at the cassette baud rate.
            if (_cassette.MotorRunning && _cassette.HasData)
            {
                _cassetteCycleAccum += cycles;
                if (_cassetteCycleAccum >= CpuCyclesPerCassetteByte)
                {
                    _cassetteCycleAccum -= CpuCyclesPerCassetteByte;
                    if (_cassette.TryReadByte(out byte tapeByte))
                        _acia.ReceiveData(tapeByte);
                }
            }

            // Render one teletext field per 50 Hz frame.
            _frameCycleAccum += cycles;
            if (_frameCycleAccum >= CpuCyclesPerFrame)
            {
                _frameCycleAccum -= CpuCyclesPerFrame;
                // Render through the composite output: MODE 7 teletext or a
                // Video ULA bitmap field, picked from the ULA control register.
                _video.RenderFrame();

                // Drive the keyboard once per frame (a rate chosen here):
                // advance the queued-key state machine one step so a typed
                // character is held "pressed" for a few frames then released,
                // and refresh CA2 so the freshly-pressed key raises the
                // keyboard interrupt even while the CPU is idle waiting for it.
                _keyboard.NotifyScanned();
                KeyUpdate();

                // Service the Econet UDP link once per frame, ON the emulation thread, so any
                // frames the file server sends back are injected into the ADLC serialised with
                // the CPU. No-op until the econet-* options bring the link up.
                _econetLink?.Poll();
            }
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly BBCMicroMachine _machine;

            public BoardStep(BBCMicroMachine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/>.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one 2 MHz CPU cycle, and <c>Run</c> advances it with
        /// <c>ProcessTicks(cycles)</c>. Registration order is preserved from the hand-ticks this
        /// replaces, because the scheduler fires due devices in the order they were registered:
        /// CRTC, then the ADLC poll, then the 1 MHz group of system VIA, user VIA, ADC, PSG, FDC.
        ///
        /// Two chips could not be registered directly and have wrappers below:
        ///  - the CRTC, whose rate is 1 or 2 MHz depending on a bit the guest can change at any
        ///    time, which a fixed scheduler interval cannot express.
        ///  - the SN76489, which is clocked at 4 MHz — FASTER than the CPU. A scheduler tick is a
        ///    CPU cycle and the interval is clamped to a minimum of 1, so asking for 4 MHz here
        ///    would silently give 2 MHz, at half speed. The wrapper bursts four ticks per 1 MHz
        ///    fire, exactly as the old loop did.
        ///
        /// The ADLC also needs one, but only because its entry point is <c>PollLine</c> rather
        /// than a chip tick.
        ///
        /// Left in the run loop deliberately: the cassette byte feed (gated on the motor), and the
        /// per-frame block that renders the field, scans the keyboard and services the Econet link
        /// — those are machine-level work, not chip clocking.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(NominalCpuClockHz);

            const double ChipClockHz = NominalCpuClockHz / 2.0;   // 1 MHz peripheral clock

            RegisterDeviceByFrequency(new CrtcCharacterClock(_crtc, _ula), NominalCpuClockHz, "CRTC-charclock");
            RegisterDeviceByFrequency(new AdlcLinePoll(_adlc), (double)NominalCpuClockHz / EconetPollCycles, "ADLC-linepoll");
            RegisterDeviceByFrequency(_systemVia, ChipClockHz, "SystemVIA");
            RegisterDeviceByFrequency(_userVia, ChipClockHz, "UserVIA");
            RegisterDeviceByFrequency(_adc, ChipClockHz, "uPD7002-ADC");
            RegisterDeviceByFrequency(new PsgQuadClock(_psg), ChipClockHz, "SN76489");
            RegisterDeviceByFrequency(_floppy, ChipClockHz, "FDC-1770");
            if (_rtc != null) RegisterDeviceByFrequency(_rtc, 32_768, "HD146818");   // its own crystal
        }

        // ── Wiring ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Wire the three IRQ sources (system VIA, user VIA, ACIA) onto the single
        /// 6502 IRQ line as a wired-OR. The floppy is NOT here — it drives NMI, not IRQ.
        /// </summary>
        private void WireInterrupts()
        {
            // Each chip raises/lowers its own line; SetIrq merges them. The CRTC vsync
            // and the 100 Hz centisecond timer both arrive through the system VIA.
            _systemVia.OnInterruptChanged += asserted => SetIrq(IrqSources.SystemVia, asserted);
            _acia.OnIRQ += asserted => SetIrq(IrqSources.Acia, asserted);

            // The Model A shipped without the user-port VIA: leave $FE60-$FE7F open bus
            // and do NOT wire its IRQ. Every other variant has it.
            if (_config.Variant == BBCMicroMachineVariant.ModelA)
            {
                _sheila.UserViaFitted = false;
            }
            else
            {
                _userVia.OnInterruptChanged += asserted => SetIrq(IrqSources.UserVia, asserted);
            }
        }

        /// <summary>
        /// Update one source's line in the NMI merge mask and drive the CPU NMI pin from
        /// "any source asserted". The BBC OR-wires the 1770 floppy and the Econet ADLC onto
        /// the single 6502 NMI.
        /// </summary>
        /// <param name="source">
        /// The NMI source whose line changed.
        /// </param>
        /// <param name="asserted">
        /// True if that source is now asserting NMI.
        /// </param>
        private void SetNmi(NmiSources source, bool asserted)
        {
            NmiSources prev = _nmiMask;
            if (asserted) _nmiMask |= source;
            else _nmiMask &= ~source;

            bool wasActive = prev != NmiSources.None;
            bool nowActive = _nmiMask != NmiSources.None;
            if (nowActive == wasActive) return;

            if (nowActive) _cpu.RaiseInterrupt(IrqType.NMI);
            else _cpu.ClearInterrupt(IrqType.NMI);
        }

        /// <summary>
        /// Re-evaluate the Econet NMI from the ADLC /IRQ AND the INTON/INTOFF mask: the ADLC
        /// only reaches the CPU (as NMI) while INTON is selected. Turning INTON on with the
        /// ADLC /IRQ already pending therefore fires the delayed NMI.
        /// </summary>
        private void UpdateEconetNmi()
        {
            SetNmi(NmiSources.Econet, _adlcIrqRaw && _sheila.EconetInterruptEnabled);
        }

        /// <summary>
        /// Wire the MC6854 ADLC to SHEILA (<c>$FEA0-$FEBF</c>) and bridge it to this
        /// machine's Econet seat: a frame the ADLC assembles is transmitted onto the bus,
        /// and a frame the bus delivers is injected back into the ADLC's receiver.
        /// </summary>
        private void WireEconet()
        {
            _sheila.AttachAdlc(_adlc);
            _adlc.OnFrameTransmitted += frame => _econet.Transmit(frame);
            _econet.OnFrameForHost += frame => _adlc.InjectFrame(frame);

            // The machine lists the bus its station is on, whoever built the link: its own
            // econet-* options (ConfigureEconet) or a host. A link that is disposed takes the
            // station off its bus, and the entry goes with it.
            _econet.BusChanged += OnEconetBusChanged;

            // Econet raises NMI (not IRQ), gated by the SHEILA INTON/INTOFF mask. Track the
            // raw ADLC /IRQ and re-evaluate the gated NMI when either it or the mask changes.
            _adlc.OnIRQ += asserted => { _adlcIrqRaw = asserted; UpdateEconetNmi(); };
            _sheila.OnEconetInterruptEnableChanged += _ => UpdateEconetNmi();
        }

        /// <summary>
        /// Keeps the machine's list of debuggable buses on the Econet bus its station is on: the
        /// bus it left comes off the list and the bus it joined goes on, under the name "Econet".
        /// </summary>
        /// <param name="previous">
        /// The bus the station left, or null.
        /// </param>
        /// <param name="current">
        /// The bus the station joined, or null.
        /// </param>
        private void OnEconetBusChanged(EconetBus? previous, EconetBus? current)
        {
            DebugBuses.Remove(previous);
            DebugBuses.Register("Econet", BusKind.Econet, current);
        }

        /// <summary>
        /// Update one source's line in the IRQ merge mask and drive the CPU IRQ pin
        /// from "any source asserted".
        /// </summary>
        /// <remarks>
        /// This only touches the CPU on the None↔active EDGE. That is intentional but
        /// NOT sufficient on its own: the 6502 clears its IRQ latch when it services
        /// the interrupt, so a source that is still asserting after another is serviced
        /// would be dropped. The run loop compensates by re-asserting the merged level
        /// every instruction while <see cref="_irqMask"/> is non-empty (see
        /// <see cref="Run"/>) — together they make the IRQ behave level-sensitively.
        /// </remarks>
        /// <param name="source">
        /// The single source whose line changed.
        /// </param>
        /// <param name="asserted">
        /// True if that source is now asserting its IRQ.
        /// </param>
        private void SetIrq(IrqSources source, bool asserted)
        {
            IrqSources prev = _irqMask;
            if (asserted) _irqMask |= source;
            else _irqMask &= ~source;

            bool wasActive = prev != IrqSources.None;
            bool nowActive = _irqMask != IrqSources.None;
            if (nowActive == wasActive) return;   // merged line didn't change → nothing to do

            if (nowActive) _cpu.RaiseInterrupt(IrqType.IRQ);
            else _cpu.ClearInterrupt(IrqType.IRQ);
        }

        private void WireVideo()
        {
            // The CRTC vertical-sync output drives System VIA CA1 — the vsync
            // interrupt the OS waits on before clearing / redrawing the screen.
            _crtc.OnVSync += level => _systemVia.SetCa1(level);

            // The SAA5050 has no address bus of its own: it asks the host for each
            // MODE 7 cell, which we serve from the screen RAM at $7C00 — from the
            // shadow bank on the B+ when shadow display is on, else from main RAM.
            if (_bplusMem != null)
            {
                _teletext.OnReadMemory += (ushort offset, ref byte value) =>
                {
                    value = _bplusMem.ReadDisplayByte(Mode7ScreenBase + offset);
                };

                // B+ paging control through SHEILA: ROMSEL bit 7 = private-RAM select
                // (MemSel), the $FE34 bit 7 = shadow-display enable. Address bit 2 chooses
                // between the two in all of $FE30-$FE3F (Service Manual, IC36 and IC39).
                _sheila.PagingChosenByA2 = true;
                _sheila.OnRomSelWrite += value => _bplusMem.MemSel = (value & 0x80) != 0;
                _sheila.OnAccconWrite += value => _bplusMem.ShadowDisplay = (value & 0x80) != 0;
            }
            else if (_masterMem != null)
            {
                // Master 128: MODE 7 fetch follows the shadow-display bit; $FE34 decodes
                // as ACCCON (shadow + Hazel) and ROMSEL bit 7 selects the ANDY private RAM.
                _teletext.OnReadMemory += (ushort offset, ref byte value) =>
                {
                    value = _masterMem.ReadDisplayByte(Mode7ScreenBase + offset);
                };
                _sheila.OnAccconWrite += value => _masterMem.SetAcccon(value);
                _sheila.OnRomSelWrite += value => _masterMem.PrivateRamSelect = (value & 0x80) != 0;
            }
            else
            {
                _teletext.OnReadMemory += (ushort offset, ref byte value) =>
                {
                    value = _bus.ReadMemory(Mode7ScreenBase + offset);
                };
            }
        }

        /// <summary>
        /// Wire the system VIA Port A / Port B to the keyboard matrix and the sound
        /// chip — the BBC's "slow data bus".
        /// </summary>
        /// <remarks>
        /// <para><b>BBC keyboard model (how it all fits together)</b></para>
        /// <para>The matrix is 10
        /// columns x 8 rows, scanned by the system VIA, NOT memory-mapped:
        ///  - The CPU drives a column on PA0-3 and a row on PA4-6, and reads the single
        ///    addressed key back on PA7 (<see cref="UpdateKeyboardScan"/>).
        ///  - A free-running hardware AUTO-SCAN raises CA2 (a VIA interrupt) whenever any
        ///    key in rows 1-7 is down. The OS waits on that CA2 interrupt, then turns
        ///    auto-scan off and walks the columns to find which key (<see cref="KeyUpdate"/>).
        ///  - Auto-scan on/off is the addressable-latch bit 3 (<see cref="UpdateAddressableLatch"/>).
        /// Typed text is fed through the matrix's queued-key state machine, advanced once
        /// per 50 Hz frame in <see cref="Run"/> (a rate chosen here); the Port A reads
        /// here only PEEK the matrix so the OS's interrupt scan can't burn that queue.
        /// Because the matrix is 10 wide, all matrix sampling uses the per-cell
        /// <c>PeekKey</c>, never a byte-wide row read (which can't represent cols 8-9).</para>
        /// </remarks>
        private void WireKeyboardAndSound()
        {
            // System VIA Port A is the keyboard column/row out + key-state in, and
            // also the sound chip's data bus. Cache the last written PA value (the sound
            // chip latches it, and KeyUpdate needs the addressed column) and refresh the
            // addressed key on PA7 on every Port A write.
            _systemVia.OnPortAOutput += (data, mask) =>
            {
                _lastViaPortA = data;
                UpdateKeyboardScan(data);
            };

            // System VIA Port B drives the 8-output addressable latch (sound /WE,
            // keyboard auto-scan enable, speech, screen-start MSBs, LEDs). On the Master, PB6 and
            // PB7 go straight to the clock chip. The latch takes its bit over a moment later, with
            // the 1 MHz clock (Advanced Reference Manual for the Master, the page on the system VIA),
            // so the chip select of a write is there before the strobe the same write makes.
            _systemVia.OnPortBOutput += (data, mask) =>
            {
                if (_rtc != null) UpdateClockChipAddress(data);
                UpdateAddressableLatch(data);
            };

            // Cassette motor relay → the on-screen cassette-motor lamp. The chip raises a
            // signal when the relay changes; the machine forwards it to the virtual
            // keyboard's indicator store (same push pattern as the caps/shift LEDs below).
            _cassette.OnMotorChanged += running =>
                _keyboard.SetIndicatorState(BbcKeyboardMatrix.CassetteIndicatorId, running);
        }

        /// <summary>
        /// Present the key addressed by Port A (col = PA0-3, row = PA4-6) on PA7, and refresh the auto-scan interrupt.
        /// </summary>
        private void UpdateKeyboardScan(byte portA)
        {
            int col = portA & 0x0F;
            int row = (portA >> 4) & 0x07;
            bool down;
            if (row == 0 && col >= 2 && col <= 9)
            {
                // Start-up link position (KBD0..KBD7 at columns 2..9, row 0).
                down = ((_startupLinks >> (col - 2)) & 1) != 0;
            }
            else
            {
                // PEEK (no scan-queue advance): the matrix is sampled here on every
                // Port A access; the queued-key lifecycle is driven once per frame.
                // Per-CELL peek — the BBC has 10 columns, so a byte-wide row read
                // cannot address columns 8 and 9 (they would read as a phantom key).
                down = _keyboard.PeekKey(col, row);
            }
            // PA0-6 are CPU outputs and the keyboard does not pull them low; PA7 (input) is the
            // addressed key. While the clock chip of the Master has the bus, its byte stays there.
            if (!_clockDrivesBus) _systemVia.SetPortAInput((byte)(down ? 0xFF : 0x7F));
            KeyUpdate();
        }

        /// <summary>
        /// Decode a write to the System VIA addressable latch (PB0-2 = address, PB3 = data).
        /// </summary>
        private void UpdateAddressableLatch(byte portB)
        {
            int address = portB & 0x07;
            bool dataBit = (portB & 0x08) != 0;
            _addressableLatch[address] = dataBit;

            switch (address)
            {
                case 0:
                    // Sound chip /WE (active low): latch Port A into the PSG on the
                    // high→low edge of the write-enable strobe.
                    if (_soundWriteEnable && !dataBit)
                        _psg.Write(_lastViaPortA);
                    _soundWriteEnable = dataBit;
                    break;
                case 3:
                    // Keyboard auto-scan enable (addressable-latch bit 3). The BBC OS
                    // sits at the prompt with this bit SET, waiting for the free-running
                    // auto-scan to raise the CA2 keyboard interrupt; it CLEARS the bit
                    // only to drive a column on PA0-6 and read one addressed key on PA7.
                    // So bit set (1) = auto-scan ON, clear (0) = CPU addressed-read mode.
                    _autoScanEnabled = dataBit;
                    KeyUpdate();
                    break;
                case 6:
                    // CAPS LOCK LED, output 6 of the addressable latch (IC32). Active low: 0 = lit
                    // (Advanced Reference Manual for the Master, page 32). The MOS writes 0 here
                    // while CAPS LOCK is engaged. Forwarded to the virtual keyboard's lamp.
                    _keyboard.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, !dataBit);
                    break;
                case 7:
                    // SHIFT LOCK LED — IC32 output 7, active low too (same page).
                    _keyboard.SetIndicatorState(BbcKeyboardMatrix.ShiftLockIndicatorId, !dataBit);
                    break;
                    // 4/5 = screen-start MSBs.
                    // On the Master, outputs 1 and 2 are R/W and DS of the clock chip (below); on the
                    // Model B they are speech lines (unmodelled).
            }

            if (_rtc != null) UpdateClockChipData();
        }

        /// <summary>
        /// The first half of a bus cycle of the Master's clock chip: chip select and address.
        /// </summary>
        /// <remarks>
        /// The HD146818 has one bus for address and data, and here that bus is port A of the system VIA. Its
        /// control pins hang on port B (Advanced Reference Manual for the Master, page 32): PB7 is AS, PB6 is
        /// the chip select, high for selected (a transistor turns it round for the pin, page 15), and two
        /// outputs of the addressable latch are R/W (output 1) and DS (output 2).
        ///
        /// The chip latches the address at the falling edge of AS (MC146818A data sheet, page 8, "AS"; that is
        /// Motorola's 146818). The address has to stand on the bus a while before that edge, and here it goes
        /// through to the chip for as long as AS is high. A cycle without the chip select does nothing (page 8,
        /// "CS").
        /// </remarks>
        /// <param name="portB">
        /// The byte written to port B of the system VIA.
        /// </param>
        private void UpdateClockChipAddress(byte portB)
        {
            bool addressStrobe = (portB & 0x80) != 0;
            _rtc!.SetChipEnable((portB & 0x40) != 0);
            if (_rtc.ChipEnabled && (addressStrobe || _clockAddressStrobe)) _rtc.WriteAddress(_lastViaPortA);
            _clockAddressStrobe = addressStrobe;
        }

        /// <summary>
        /// The second half of a bus cycle of the Master's clock chip: the data.
        /// </summary>
        /// <remarks>
        /// MC146818A data sheet, page 8, "AD0-AD7", "DS" and "R/W", for the bus of Motorola's processors:
        ///  - R/W high is a read. The chip drives the bus while DS is high and lets go of it when DS falls.
        ///  - R/W low is a write. The chip latches the byte at the falling edge of DS.
        /// The program for the alarm in the Advanced Reference Manual (page 35) does a write in this way: DS high, the byte
        /// to port A, DS low. The table on page 32 calls DS "active low"; the program and the data sheet say high.
        /// </remarks>
        private void UpdateClockChipData()
        {
            bool isRead = _addressableLatch[1];
            bool dataStrobe = _addressableLatch[2];
            bool selected = _rtc!.ChipEnabled;

            if (selected && !isRead && _clockDataStrobe && !dataStrobe) _rtc.WriteData(_lastViaPortA);
            _clockDataStrobe = dataStrobe;

            bool drivesBus = selected && isRead && dataStrobe;
            if (drivesBus == _clockDrivesBus) return;
            _clockDrivesBus = drivesBus;
            if (drivesBus)
            {
                _systemVia.SetPortAInput(_rtc.ReadData());
            }
            else
            {
                // The keyboard has the bus again.
                UpdateKeyboardScan(_lastViaPortA);
            }
        }

        /// <summary>
        /// Sets CA2 of the system VIA to what the keyboard circuit gives now. The operating system
        /// has CA2 set up as the "a key is pressed" interrupt (Advanced User Guide 23.1).
        /// </summary>
        /// <remarks>
        /// The keyboard has a column counter. Latch output B3, "Keyboard write enable" (Advanced
        /// User Guide 23.2), decides who sets it. With auto-scan on it counts by itself through
        /// every column, so a key anywhere is found. With auto-scan off it holds the column on
        /// PA0-PA3, and only a key in that column counts. Rows 1-7 of the selected column are
        /// joined to make the signal. Row 0 is not part of it, so SHIFT, CTRL and the start-up
        /// links never interrupt.
        ///
        /// The counter goes round far faster than a key can move, so auto-scan is taken as looking
        /// at all columns at once. The single steps of CA2 as the counter passes the pressed key
        /// are not modelled.
        /// </remarks>
        private void KeyUpdate()
        {
            int column = _autoScanEnabled ? 0 : _lastViaPortA & 0x0F;
            int endColumn = _autoScanEnabled ? _keyboard.Columns : column + 1;

            // PA0-PA3 can name a column the keyboard does not have. No key is there.
            if (endColumn > _keyboard.Columns) endColumn = _keyboard.Columns;

            bool interrupt = false;
            while (!interrupt && column < endColumn)
            {
                for (int row = 1; row < 8 && !interrupt; row++) interrupt = _keyboard.PeekKey(column, row);
                column++;
            }

            _systemVia.SetCa2Input(interrupt);
        }

        /// <summary>
        /// Wire the analogue joysticks: declare the two controller ports (the shared
        /// controller code gives them their signal) and route the axes to the uPD7002 ADC
        /// and the fire buttons to the system VIA Port B.
        /// </summary>
        /// <remarks>
        /// BBC analogue joystick mapping (Advanced User Guide, chapter 26 and page 418):
        ///  - the two axes of joystick 1 / 2 feed ADC channels 0/1 and 2/3 as voltages
        ///    (Upd7002Adc.SetJoystick: full left / up = Vref, "low = right", "low = down").
        ///  - the two fire buttons are read on system VIA PB4 / PB5, active low ("normally at
        ///    logic 1 with no button pressed and change to 0 when a button is pressed"). That
        ///    joystick 1's button is PB4 is not written in the guide (Nuget/BUGS.md).
        ///  - the ADC End-Of-Conversion line drives system VIA CB1 (the OS's ADC IRQ).
        /// </remarks>
        private void WireJoystick()
        {
            // ADC End-Of-Conversion → system VIA CB1 (high while converting, falling
            // edge on completion — the edge the OS's ADC interrupt waits on).
            _adc.OnEndOfConversion += converting => _systemVia.SetCb1(converting);

            // Joystick 1 then joystick 2 (the names on the analogue port, AUG figure 26.1), so by
            // default pad 1 drives joystick 1. Each axis is a voltage on its channel, Vref at full
            // left / up down to 0 V at full right / down, in microvolts. Until 2026-11-18 the two
            // ports were joystick0 and joystick1; settings saved with those names still reach the
            // same stick (formerIds, ControllerPortList.WithCurrentIds) and are written with the
            // new names.
            AddControllerPort(new ControllerPortInfo("joystick1", "Joystick 1", ControllerPortKind.AnalogStick, fireButtons: 1,
                axisMinimum: (int)Upd7002Adc.ReferenceMicrovolts, axisMaximum: 0, formerIds: new[] { "joystick0" }), OnJoystickPortChanged);
            AddControllerPort(new ControllerPortInfo("joystick2", "Joystick 2", ControllerPortKind.AnalogStick, fireButtons: 1,
                axisMinimum: (int)Upd7002Adc.ReferenceMicrovolts, axisMaximum: 0, formerIds: new[] { "joystick1" }), OnJoystickPortChanged);

            // Power-on: no fire buttons pressed (PB4/PB5 idle high).
            RefreshFireButtons();
        }

        /// <summary>
        /// A joystick port changed: its two axes to the matching ADC channels (joystick 1 X/Y to
        /// 0/1, joystick 2 X/Y to 2/3) and its fire button to PB4 / PB5.
        /// </summary>
        /// <param name="port">
        /// The port; its place in the list is the joystick number.
        /// </param>
        private void OnJoystickPortChanged(ControllerPort port)
        {
            int stick = port.Index;
            ControllerPortState state = port.State;
            _adc.SetJoystick(stick, state);
            _fireButtons[stick] = state.IsFireDown(1);
            RefreshFireButtons();
        }

        /// <summary>
        /// Present the two fire buttons on system VIA PB4 / PB5 (active low; idle high).
        /// </summary>
        private void RefreshFireButtons()
        {
            byte portB = 0xFF;
            if (_fireButtons[0]) portB &= unchecked((byte)~0x10);   // fire 0 → PB4 low
            if (_fireButtons[1]) portB &= unchecked((byte)~0x20);   // fire 1 → PB5 low
            _systemVia.SetPortBInput(portB);
        }

        /// <summary>
        /// Register the chips that live behind the SHEILA dispatcher (CRTC, VIAs,
        /// ACIA) and the off-bus chips (SAA5050, SN76489) so the Cli chip browser
        /// (chip.list / video.list / sound.list) discovers them. SidewaysRomBank +
        /// SHEILA are already registered by MachineBuilder.Chip().
        /// </summary>
        private void RegisterChipsForDiscovery()
        {
            _bus.RegisterDevice(_crtc);
            _bus.RegisterDevice(_systemVia);
            _bus.RegisterDevice(_userVia);
            _bus.RegisterDevice(_acia);
            _bus.RegisterDevice(_ula);
            _bus.RegisterDevice(_teletext);
            _bus.RegisterDevice(_video);
            _bus.RegisterDevice(_adc);
            _bus.RegisterDevice(_psg);
            _bus.RegisterDevice(_adlc);
            _bus.RegisterDevice(_floppy);
            // On the B+ the sideways ROM is wrapped inside the banked memory device
            // (not installed as its own bus region by MachineBuilder.Chip), so it
            // would otherwise be missing from the chip browser — register it here.
            if (_bplusMem != null || _masterMem != null)
                _bus.RegisterDevice(_sidewaysRom);
            if (_rtc != null)
                _bus.RegisterDevice(_rtc);
            for (byte d = 0; d < BbcAcorn1770Interface.MaxDrives; d++)
            {
                WD17XXFDC? drive = _floppy.GetDrive(d);
                if (drive != null) _bus.RegisterDevice(drive);
            }
        }

        private void WireFloppy()
        {
            // The Master's 1770 lives at $FE24/$FE28 (different control bits + register
            // window); every other BBC uses the Acorn board at $FE80-$FE9F.
            if (_masterMem != null)
                _sheila.AttachMasterFdc(_floppy);
            else
                _sheila.AttachFloppy(_floppy);

            // The Acorn 1770 board OR's /INTRQ and /DRQ to the CPU NMI (shared with Econet).
            _floppy.OnNmi += asserted => SetNmi(NmiSources.Floppy, asserted);

            // Wire each drive's WD1770 to the StorageManager block callbacks so a
            // mounted image can be read/written sector-by-sector.
            for (byte d = 0; d < BbcAcorn1770Interface.MaxDrives; d++)
            {
                WD17XXFDC? drive = _floppy.GetDrive(d);
                if (drive != null)
                    AddController(FloppyControllerId(d), drive);
            }
        }

        private static string FloppyControllerId(byte drive) => "bbc-floppy" + drive.ToString();

        /// <summary>
        /// Mount a BBC disc image (DFS <c>.ssd</c>/<c>.dsd</c> or ADFS
        /// <c>.adf</c>/<c>.adl</c>) that is in memory into a drive. Geometry is inferred from the
        /// size + extension by the WD17XX format auto-detect. What the guest writes stays in memory;
        /// a file mounted through the storage slot is written to.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..1.
        /// </param>
        /// <param name="name">
        /// Image filename (its extension selects the format).
        /// </param>
        /// <param name="image">
        /// Raw image bytes.
        /// </param>
        /// <param name="writeProtected">
        /// Mount read-only when true.
        /// </param>
        /// <returns>
        /// True when the image was mounted and a recognised geometry inserted.
        /// </returns>
        public bool MountDisk(byte drive, string name, byte[] image, bool writeProtected = false)
        {
            if (image == null || image.Length == 0) return false;
            WD17XXFDC? fdc = _floppy.GetDrive(drive);
            if (fdc == null) return false;
            string controllerId = FloppyControllerId(drive);
            return StorageManager.MountFromData(controllerId, 0, name, image, writeProtected)
                && DriveFile.Insert(StorageManager, controllerId, 0, writeProtected, fdc.InsertMountedFloppy, fdc.RemoveFloppy);
        }

        /// <summary>
        /// Eject the disc from a drive.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..1.
        /// </param>
        /// <returns>
        /// True when the drive existed.
        /// </returns>
        public bool UnmountDisk(byte drive)
        {
            WD17XXFDC? fdc = _floppy.GetDrive(drive);
            if (fdc == null) return false;
            DriveFile.Eject(StorageManager, FloppyControllerId(drive), 0, fdc.RemoveFloppy);
            fdc.Reset();
            return true;
        }

        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor("disk", MachineMediaType.Disks, BbcAcorn1770Interface.MaxDrives,
                    "BBC floppy drive (DFS / ADFS)", new[] { ".ssd", ".dsd", ".adf", ".adl" }),
                mountHandler: (unit, stream, name, readOnly) =>
                    MountDisk((byte)unit, name ?? "disk.ssd", ReadAllBytes(stream), readOnly),
                mountFileHandler: (unit, path, readOnly) => _floppy.GetDrive((byte)unit) is WD17XXFDC drive
                    && DriveFile.Mount(StorageManager, FloppyControllerId((byte)unit), 0, path, readOnly, drive.InsertMountedFloppy, drive.RemoveFloppy),
                unmountHandler: unit => UnmountDisk((byte)unit),
                isMountedHandler: unit => StorageManager.IsMounted(FloppyControllerId((byte)unit), 0));
            Storage.SetMountNote("disk", unit => DriveFile.WriteProtectNote(StorageManager, FloppyControllerId((byte)unit), 0));

            Storage.RegisterSlot(
                new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1, "Cassette tape", new[] { ".uef" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    _cassette.LoadFromBytes(bytes);
                    return _cassette.IsMounted;
                },
                unmountHandler: _ =>
                {
                    _cassette.Unload();
                    return true;
                },
                isMountedHandler: _ => _cassette.IsMounted);
        }

        /// <summary>
        /// Gives no byte counter: the cassette deck of this machine counts in time only
        /// (<see cref="GetTapeTransport"/>).
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// Always null.
        /// </returns>
        public ITapeDeck? GetTapeDeck(string slotId, int unit) => null;

        /// <summary>
        /// Gives the cassette deck to the tape row of the storage window and to the <c>tape.*</c> commands.
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The deck for the slot <c>tape</c>, unit 0; otherwise null.
        /// </returns>
        public ITapeTransport? GetTapeTransport(string slotId, int unit)
        {
            return unit == 0 && string.Equals(slotId, "tape", StringComparison.OrdinalIgnoreCase) ? _cassette : null;
        }

        private static byte[] ReadAllBytes(Stream stream)
        {
            if (stream is MemoryStream ms) return ms.ToArray();
            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        // ── Static build (runs before base ctor; must not touch instance state) ──

        private static BuildResult Build(string configId, IReadOnlyDictionary<string, string>? romOverrides)
        {
            BBCMicroMachineVariant variant = BBCMicroMachineConfig.ParseConfigId(configId);
            BBCMicroMachineConfig config = BBCMicroMachineConfig.ForVariant(variant);

            // All variants are fully wired. Model A / Model B use the flat-RAM path; the
            // B+ models use the banked BbcBPlusMemory (shadow + private + sideways RAM)
            // and the Master uses BbcMasterMemory (ACCCON shadow/Hazel) + CMOS/RTC.
            //
            // The flat-RAM region is only used by Model A / Model B; it is capped at
            // 32 KB because the B+/Master extra RAM is BANKED, not flat, and the upper
            // half of the 16-bit space is ROM + I/O.
            uint flatRamEnd = config.RamEndAddress;
            if (flatRamEnd > 0x7FFFu)
            {
                flatRamEnd = 0x7FFFu;
            }

            // Resolve ROMs against the ACTUAL variant type, not the base, so each
            // family member loads its own [MachineRom] set ([MachineRom] is
            // Inherited=false), and a file picked for one model is stored under that
            // model. Model A declares the same set as Model B; the B+ / Master have
            // their own.
            Type romType = RomMachineType(variant);
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(romType, romOverrides);

            // OS ROM occupies $C000-$FFFF (16 KB) with the 768-byte SHEILA/FRED/JIM
            // I/O hole punched out at $FC00-$FEFF, so it splits into two bus regions.
            byte[] os = FindRom(report, "os") ?? new byte[0x4000];
            byte[] osLow = Slice(os, 0x0000, 0x3C00);    // $C000-$FBFF
            byte[] osHigh = Slice(os, 0x3F00, 0x0100);   // $FF00-$FFFF (vectors)

            bool bPlus128 = variant == BBCMicroMachineVariant.ModelBPlus128;
            bool master = variant == BBCMicroMachineVariant.Master128;

            // ROM bank layout. The Master places BASIC IV at bank 12 and DFS at bank 9
            // and ADFS at bank 13, as in the machine Acorn sold: its settings name ROM 12 as the
            // language and ROM 13 as the filing system (Application Note 203); the start-up settings
            // here choose between ROM 9 and ROM 13 (BbcMasterStartSettings). Without the language it
            // would boot to "Language?". The B+ 128K keeps ADFS off its RAM banks (0, 1, 12, 13).
            int basicSlot = master ? 12 : 15;
            int dfsSlot = master ? 9 : 14;
            int adfsSlot = master ? 13 : (bPlus128 ? 11 : 13);

            SidewaysRomBank sidewaysRom = new SidewaysRomBank();
            LoadSidewaysIfPresent(sidewaysRom, slot: basicSlot, FindRom(report, "basic"));   // language ROM
            LoadSidewaysIfPresent(sidewaysRom, slot: dfsSlot, FindRom(report, "dfs"));
            LoadSidewaysIfPresent(sidewaysRom, slot: adfsSlot, FindRom(report, "adfs"));
            // Econet client ROM is machine-type-specific:
            // the Model A/B/B+ use DNFS; only the Master 128 / ET use ANFS (ANFS 4.x
            // de-registers itself on a Model B). The 1770 DFS + ADFS load on all variants.
            if (master)
            {
                // The Master's integral ROM set (beebwiki / Roms.cfg bank layout). The
                // MOS polls all sideways banks at reset, so leaving the high banks empty
                // (open-bus $FF) makes it jump into garbage — load the real ROMs.
                LoadSidewaysIfPresent(sidewaysRom, slot: 15, FindRom(report, "terminal"));
                LoadSidewaysIfPresent(sidewaysRom, slot: 14, FindRom(report, "view"));
                LoadSidewaysIfPresent(sidewaysRom, slot: 11, FindRom(report, "edit"));
                LoadSidewaysIfPresent(sidewaysRom, slot: 10, FindRom(report, "viewsheet"));
                LoadSidewaysIfPresent(sidewaysRom, slot: 8, FindRom(report, "anfs"));
            }
            else if (!bPlus128)
            {
                LoadSidewaysIfPresent(sidewaysRom, slot: 11, FindRom(report, "nfs"));    // Model B / B+64 Econet (DNFS)
            }

            // B+ 128K sideways RAM: turn banks 0, 1, 12, 13 into writable RAM AFTER the
            // ROMs are placed (none of them sit in those banks). 4 banks x 16 KB = the
            // extra 64 KB over the B+ 64K. *SRLOAD / *SRWRITE target these.
            if (bPlus128)
            {
                sidewaysRom.MarkBankAsRam(0);
                sidewaysRom.MarkBankAsRam(1);
                sidewaysRom.MarkBankAsRam(12);
                sidewaysRom.MarkBankAsRam(13);
            }

            // Master 128 sideways RAM: banks 4-7 (Advanced Reference Manual, page 30). The ROMs above sit at 8-15.
            if (master)
            {
                sidewaysRom.MarkBankAsRam(4);
                sidewaysRom.MarkBankAsRam(5);
                sidewaysRom.MarkBankAsRam(6);
                sidewaysRom.MarkBankAsRam(7);
            }

            // The Master's HD146818 CMOS/RTC — the MOS reads it at boot for its
            // *CONFIGURE defaults (screen mode, language/FS ROM, ...). Bit-banged through
            // the system VIA (see WireMasterCmosRtc). Null on every other variant.
            BbcMasterCmosRtc? rtc = master ? new BbcMasterCmosRtc() : null;

            // The Master banked memory ($0000-$DFFF): main + shadow + private (ANDY) +
            // Hazel FS-RAM, decoded by ACCCON. It holds the MOS image for $C000-$DFFF
            // (shown when Hazel is paged out). Null on every other variant.
            BbcMasterMemory? masterMem = master
                ? new BbcMasterMemory(sidewaysRom, Slice(os, 0x0000, 0x2000))
                : null;

            MC6845CRTC crtc = new MC6845CRTC(0xFE00, 8, CrtcVariant.HD6845);
            MOS6522VIA systemVia = new MOS6522VIA("SystemVIA");
            systemVia.SetAddressRange(0xFE40, 0xFE5F);
            MOS6522VIA userVia = new MOS6522VIA("UserVIA");
            userVia.SetAddressRange(0xFE60, 0xFE7F);
            MC6850ACIA acia = new MC6850ACIA(0xFE08, 2, "ACIA");
            MC6854ADLC adlc = new MC6854ADLC(0xFEA0, 32, "ADLC");
            SAA5050 teletext = new SAA5050();
            BbcVideoUla videoUla = new BbcVideoUla();
            // The Master has the converter at SHEILA &18 with its own conversion times (Master
            // Reference Manual F.4-3 and F.6); the Model A and B at &C0 (AUG chapter 26).
            Upd7002Adc adc = master ? Upd7002Adc.ForMaster() : Upd7002Adc.ForModelB();
            SN76489 psg = new SN76489("BBC Sound") { ClockHz = 4_000_000 };
            Sheila sheila = new Sheila(crtc, systemVia, userVia, acia, sidewaysRom, videoUla, adc) { AdcAtFe18 = master };

            // The B+ 64K replaces the flat RAM + sideways-ROM pair with ONE banked
            // device covering $0000-$BFFF (main RAM + shadow screen RAM + private RAM
            // + the sideways window), because the B+ shadow paging depends on the
            // executing instruction's address, not the bus address alone — it cannot
            // be a fast-path flat region. See BbcBPlusMemory.
            // Both B+ models use the banked shadow/private memory; the B+ 128K adds the
            // sideways RAM banks (marked above) on top of the same paging.
            BbcBPlusMemory? bplusMem =
                variant == BBCMicroMachineVariant.ModelBPlus64 || variant == BBCMicroMachineVariant.ModelBPlus128
                ? new BbcBPlusMemory(sidewaysRom)
                : null;

            BusBuilder.MachineBuilder builder = new BusBuilder.MachineBuilder()
                .WithCpuType(BusBuilder.CpuArchitecture.MOS6502);

            BusBuilder.SystemBus bus;
            if (masterMem != null)
            {
                // Master: one banked device owns $0000-$DFFF (incl. the MOS image for
                // $C000-$DFFF behind Hazel); $E000-$FBFF + $FF00-$FFFF are MOS ROM.
                bus = builder
                    .Memory()
                        .Chip(masterMem, "MasterMemory")
                        .Memory()
                        .ROM(0xE000, 0xFBFF, "OS_ROM_High").LoadArray(Slice(os, 0x2000, 0x1C00))
                        .Chip(sheila, "SHEILA")
                        .Memory()
                        .ROM(0xFF00, 0xFFFF, "OS_ROM_Vectors").LoadArray(osHigh)
                    .Build();
            }
            else if (bplusMem != null)
            {
                bus = builder
                    .Memory()
                        .Chip(bplusMem, "BPlusMemory")
                        .Memory()
                        .ROM(0xC000, 0xFBFF, "OS_ROM_Low").LoadArray(osLow)
                        .Chip(sheila, "SHEILA")
                        .Memory()
                        .ROM(0xFF00, 0xFFFF, "OS_ROM_High").LoadArray(osHigh)
                    .Build();
            }
            else
            {
                bus = builder
                    .Memory()
                        // $0000-$7FFF is RAM on both. The 16 KB of a Model A is there twice: OS 1.20 finds
                        // out how much there is by writing to $4001 and looking at $0001 ($D9EE), and
                        // the MODE 7 screen it then puts at $3C00 is read by the video at $7C00.
                        .Ram(0x0000, 0x7FFF, new byte[flatRamEnd + 1], "Main RAM")
                        .Chip(sidewaysRom, "SidewaysROM")
                        .Memory()
                        .ROM(0xC000, 0xFBFF, "OS_ROM_Low").LoadArray(osLow)
                        .Chip(sheila, "SHEILA")
                        .Memory()
                        .ROM(0xFF00, 0xFFFF, "OS_ROM_High").LoadArray(osHigh)
                    .Build();
            }

            // The Master 128 uses a CMOS 65C02 (a 65SC12); every other BBC is NMOS.
            CpuLevel6502 cpuLevel = variant == BBCMicroMachineVariant.Master128
                ? CpuLevel6502.CMOS_65C02
                : CpuLevel6502.NMOS;
            CpuMOS6502 cpu = new CpuMOS6502(bus, cpuLevel);

            return new BuildResult
            {
                Config = config,
                Bus = bus,
                Cpu = cpu,
                SidewaysRom = sidewaysRom,
                BPlusMemory = bplusMem,
                MasterMemory = masterMem,
                Rtc = rtc,
                Crtc = crtc,
                SystemVia = systemVia,
                UserVia = userVia,
                Acia = acia,
                Adlc = adlc,
                Teletext = teletext,
                Ula = videoUla,
                Adc = adc,
                Psg = psg,
                Sheila = sheila,
                Report = report,
            };
        }

        /// <summary>
        /// Map a variant to the machine type whose <see cref="MachineRomAttribute"/>
        /// slots define its ROM set. Model A / Model B share the base type's slots;
        /// the B+ / Master subclasses re-declare their own (different MOS, BASIC IV,
        /// integral filing systems), so they resolve against their own type.
        /// </summary>
        /// <param name="variant">
        /// The family member being built.
        /// </param>
        /// <returns>
        /// The <see cref="MachineBase"/> subclass to resolve ROMs against.
        /// </returns>
        private static Type RomMachineType(BBCMicroMachineVariant variant)
        {
            switch (variant)
            {
                case BBCMicroMachineVariant.ModelBPlus64: return typeof(BbcModelBPlus64Machine);
                case BBCMicroMachineVariant.ModelBPlus128: return typeof(BbcModelBPlus128Machine);
                case BBCMicroMachineVariant.Master128: return typeof(BbcMaster128Machine);
                case BBCMicroMachineVariant.ModelA: return typeof(BbcModelAMachine);
                default: return typeof(BBCMicroMachine);
            }
        }

        private static void LoadSidewaysIfPresent(SidewaysRomBank bank, int slot, byte[]? image)
        {
            if (image != null && image.Length == SidewaysRomBank.BankSize)
                bank.LoadBank(slot, image);
        }

        /// <summary>
        /// Find a resolved ROM slot's bytes, or null when the slot is unsatisfied.
        /// </summary>
        private static byte[]? FindRom(IReadOnlyList<RomSlotResult> report, string slot)
        {
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (r.IsSatisfied && string.Equals(r.Slot, slot, StringComparison.OrdinalIgnoreCase))
                    return r.Data;
            }
            return null;
        }

        /// <summary>
        /// Copy <paramref name="len"/> bytes from <paramref name="src"/> at <paramref name="offset"/> into a fresh array (zero-filled if the source is short).
        /// </summary>
        private static byte[] Slice(byte[] src, int offset, int len)
        {
            byte[] dst = new byte[len];
            if (src != null && src.Length >= offset + len)
                Array.Copy(src, offset, dst, 0, len);
            return dst;
        }

        /// <summary>
        /// Bundle of everything the static <see cref="Build"/> produces, so the constructor can chain <c>base(bus, cpu)</c> and then wire.
        /// </summary>
        private sealed class BuildResult
        {
            public BBCMicroMachineConfig Config;
            public BusBuilder.SystemBus Bus = null!;
            public CpuMOS6502 Cpu = null!;
            public SidewaysRomBank SidewaysRom = null!;
            public BbcBPlusMemory? BPlusMemory;   // non-null only for the B+ 64K / 128K variants
            public BbcMasterMemory? MasterMemory;  // non-null only for the Master 128
            public BbcMasterCmosRtc? Rtc;          // non-null only for the Master 128
            public MC6845CRTC Crtc = null!;
            public MOS6522VIA SystemVia = null!;
            public MOS6522VIA UserVia = null!;
            public MC6850ACIA Acia = null!;
            public MC6854ADLC Adlc = null!;
            public SAA5050 Teletext = null!;
            public BbcVideoUla Ula = null!;
            public Upd7002Adc Adc = null!;
            public SN76489 Psg = null!;
            public Sheila Sheila = null!;
            public IReadOnlyList<RomSlotResult> Report = null!;
        }

        /// <summary>
        /// Steps the 6845 at the character-clock rate the Video ULA currently selects — 2 MHz in
        /// the 80-column modes, 1 MHz in the 40-column modes and MODE 7.
        /// </summary>
        /// <remarks>
        /// The scheduler holds a FIXED interval per device, but this rate is not fixed: the guest
        /// changes it by writing bit 4 of the Video ULA control register. So the device is
        /// registered at the faster of the two rates and drops every second call when the ULA is
        /// in its slow mode, which is what the old accumulator in the run loop did. The rate is
        /// therefore re-read on every tick and takes effect immediately.
        ///
        /// Getting this wrong is not subtle (Advanced User Guide, 19.1.4, gives the two rates): an
        /// 80-column field has to complete one field per 50 Hz frame. At half rate it does not.
        /// </remarks>
        private sealed class CrtcCharacterClock : ISchedulableDevice
        {
            private readonly MC6845CRTC _crtc;
            private readonly BbcVideoUla _ula;
            private bool _skipThisTick;

            /// <summary>
            /// Bind the CRTC to the ULA whose clock-rate bit gates it.
            /// </summary>
            /// <param name="crtc">
            /// The 6845 being clocked.
            /// </param>
            /// <param name="ula">
            /// The Video ULA supplying the character-clock rate.
            /// </param>
            public CrtcCharacterClock(MC6845CRTC crtc, BbcVideoUla ula)
            {
                _crtc = crtc;
                _ula = ula;
            }

            /// <summary>
            /// Advance the CRTC, or skip this tick when the ULA is in its 1 MHz mode.
            /// </summary>
            /// <param name="tick">
            /// Scheduler timing payload; unused — the rate comes from the ULA.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                if (_ula.HighFrequencyClock)
                {
                    // 2 MHz: one character clock per CPU cycle. Clear the divider so a mode
                    // change cannot leave a half-consumed skip behind.
                    _skipThisTick = false;
                    _crtc.Tick();
                    return;
                }

                // 1 MHz: one character clock every second CPU cycle.
                _skipThisTick = !_skipThisTick;
                if (!_skipThisTick) _crtc.Tick();
            }
        }

        /// <summary>
        /// Bursts four SN76489 ticks per 1 MHz peripheral step, because the PSG is clocked at
        /// 4 MHz — faster than the CPU.
        /// </summary>
        /// <remarks>
        /// A scheduler tick is one CPU cycle and <c>RegisterDeviceByFrequency</c> clamps the
        /// interval to a minimum of 1, so a device cannot be asked to run faster than the CPU.
        /// Requesting 4 MHz against this 2 MHz CPU would round to an interval of 1 and silently
        /// run the sound chip at HALF speed — every note flat by an octave, with no error.
        /// Bursting the four ticks at the 1 MHz boundary is exactly what the old run loop did.
        /// </remarks>
        private sealed class PsgQuadClock : ISchedulableDevice
        {
            private readonly SN76489 _psg;

            /// <summary>
            /// Bind the PSG to burst-clock.
            /// </summary>
            /// <param name="psg">
            /// The SN76489 being clocked.
            /// </param>
            public PsgQuadClock(SN76489 psg)
            {
                _psg = psg;
            }

            /// <summary>
            /// Advance the PSG four times — its 4 MHz rate against the 1 MHz chip clock.
            /// </summary>
            /// <param name="tick">
            /// Scheduler timing payload; unused — the burst size is fixed.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                _psg.Tick();
                _psg.Tick();
                _psg.Tick();
                _psg.Tick();
            }
        }

        /// <summary>
        /// Refreshes the Econet ADLC line status on a free-running poll.
        /// </summary>
        /// <remarks>
        /// The ADLC's entry point is <c>PollLine</c>, not a chip tick, so it needs a small
        /// adapter to be scheduled at all. The cadence is every 128 CPU cycles (no document found
        /// for the value), NOT on CPU register access. That is what makes the inactive-idle bit
        /// TOGGLE: cleared by a Clear-Rx-Status write, re-asserted on the next poll, which is
        /// what the DNFS line-claim expects. No-op until the Econet driver releases the ADLC
        /// receiver reset.
        /// </remarks>
        private sealed class AdlcLinePoll : ISchedulableDevice
        {
            private readonly MC6854ADLC _adlc;

            /// <summary>
            /// Bind the ADLC to poll.
            /// </summary>
            /// <param name="adlc">
            /// The ADLC whose line status is refreshed.
            /// </param>
            public AdlcLinePoll(MC6854ADLC adlc)
            {
                _adlc = adlc;
            }

            /// <summary>
            /// Refresh the ADLC line status.
            /// </summary>
            /// <param name="tick">
            /// Scheduler timing payload; unused — the cadence is the registered interval.
            /// </param>
            public void Clock(in SchedulerTick tick) => _adlc.PollLine();
        }
    }
}
