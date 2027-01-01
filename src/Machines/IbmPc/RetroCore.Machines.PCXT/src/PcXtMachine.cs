//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;
using RetroCore.Devices.ATA;
using RetroCore.Chips.Ibm.Diagnostics;
using RetroCore.Chips.Ibm.Sound;
using RetroCore.Chips.Ibm.Video;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.Intel.PIC;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Intel.PPI;
using RetroCore.Chips.Nec.Floppy.UPD765;
using RetroCore.Common;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;
using RetroCore.SystemBus;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.PcFamily;

namespace RetroCore.Machines.PCXT
{
    /// <summary>
    /// IBM PC/XT-class machine — the integration capstone that
    /// composes a <see cref="Cpu8086"/> with the full PC/XT motherboard chip set
    /// over the canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// and the fluent <see cref="MachineBuilder"/>:
    /// <para>
    /// - <see cref="I8259"/> master PIC (ports 0x20-0x21) — the XT has a single PIC.
    /// - <see cref="I8253"/> PIT (ports 0x40-0x43) — system timer / DRAM refresh / speaker.
    /// - <see cref="I8255PPI"/> PPI (ports 0x60-0x63) — keyboard + DIP switches + Port-61h.
    /// - <see cref="I8237A"/> DMA (ports 0x00-0x0F) + 74LS670 page latches (0x81-0x87).
    /// - <see cref="IbmPcVideoCard"/> MDA (ports 0x3B0-0x3BF, VRAM 0xB0000) + CGA (ports 0x3D0-0x3DF, VRAM 0xB8000); both installed, active one selected by <c>--video=</c>.
    /// - <see cref="UPD765FDC"/> floppy controller (ports 0x3F0-0x3F7), DMA channel 2, IRQ6.
    /// - <see cref="PCSpeaker"/> driven by PIT counter 2 + Port-61h.
    /// - <see cref="PostCodePort"/> diagnostic port 0x80.
    /// </para>
    /// <para>
    /// <b>Memory map:</b> 640 KB main RAM (0x00000-0x9FFFF), video RAM
    /// (0xA0000-0xBFFFF, slow-path so the video card can read it), and the system
    /// BIOS ROM at the top of the 1 MB space sized to the resolved ROM image. The
    /// BIOS is resolved <i>externally</i> through the <see cref="RomManager"/> — no
    /// BIOS is embedded (the legacy GLaBIOS array carried a GPLv3 licence that
    /// conflicts with this MIT package). When no BIOS file is present the machine
    /// still constructs and runs (it just does not POST), so CI without a ROM can
    /// exercise the smoke test.
    /// </para>
    /// <para>
    /// <b>Boot bring-up is a follow-up.</b> This drop wires every chip per the
    /// legacy <c>Emulated.Machines/Intel/Generic8086</c> machine and gets the
    /// machine to compile, construct, reset, and run; achieving a booted BIOS POST
    /// screen requires the CPU's hardware-interrupt delivery path (see the wiring
    /// note on <see cref="WirePicToCpu"/>), which the scaffold <see cref="Cpu8086"/>
    /// does not yet poll.
    /// </para>
    /// </summary>
    [Machine(
        CpuClockHz = 4_770_000,
        FolderName = "PCXT",
        WindowTitle = "PC/XT Emulator",
        Description = "IBM PC/XT-class machine — Intel 8086 CPU, 640 KB RAM, 8259 PIC, 8253 PIT, 8255 PPI, 8237A DMA, MDA/CGA video (MC6845), uPD765 floppy, PC speaker, POST port. External BIOS via RomManager.",
        ScreenWidth = 640,
        ScreenHeight = 200,
        XFactor = 1,
        YFactor = 1,
        Id = "pcxt",
        DisplayName = "IBM PC/XT",
        Family = "x86",
        Vendor = "IBM-compatible",
        Tags = new[] { "pc", "xt", "8086", "8088", "x86", "1981" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "System BIOS ROM (e.g. pcxtbios.rom / glabios.rom / bios.rom)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.img, .ima, .dsk)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .vhd)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "DOS programs (.com, .exe, .bat)")]
    // ── ROM manifest (resolved by the generic RomManager at construction) ──
    // The BIOS is NOT required: a missing file leaves the BIOS region zero-filled
    // so the machine still constructs + runs (it just does not POST). The host
    // surfaces the resolution outcome through MachineBase.RomReport. There is
    // deliberately NO embedded BIOS — the legacy GLaBIOS image is GPLv3, which
    // conflicts with this MIT package; the user supplies their own BIOS dump.
    // The system BIOS slots and the bios option (the BIOS choice) are in PcXtMachine.Bios.cs.
    // XT-IDE hard-disk OPTION ROM (Approach A — `--hdd-bios=rom`). NOT required:
    // the default is the HLE approach which needs no external ROM. When supplied,
    // the resolved image (e.g. the XTIDE Universal BIOS built for port 0x300) is
    // installed read-only in the adapter window so GLaBIOS's POST scan runs its
    // init and it drives the real XtIdeAdapter at 0x300. It is never bundled — the
    // user supplies their own dump (XUB is GPL).
    [MachineRom("xtide",
        Required = false,
        Description = "XT-IDE hard-disk option ROM (e.g. XTIDE Universal BIOS) — drives the XT-IDE controller at 0x300. Only used when --hdd-bios=rom.",
        Files = new[] { "ide_xt.bin", "xtide.bin", "idexub.bin", "XTIDE.BIN", "IDE_XT.BIN" },
        Sizes = new[] { 8192, 12288, 16384 },
        TestedMd5 = "21110ceb683d33154de3c55e7be5190c")]
    // User-configurable runtime options, surfaced by the generic config window +
    // machine.info. Mirror the --hdd-bios= switch in ConfigureFromArgs. The display is
    // no option: it is the MDA or CGA card in the card list (the older video=mda|cga is
    // read as a change to the card list, ApplyOldSettings); the BIOS is the bios option
    // (PcXtMachine.Bios.cs).
    [MachineOption(Name = "hdd-bios", Default = "hle",
        Values = "rom|hle",
        Description = "Fixed-disk BIOS path: hle (host high-level emulation of INT 13h, the default) or rom (the real XT-IDE option ROM running INT 13h in guest code).")]
    // The host network the network cards in the card list are wired to, the same three
    // settings as the PC/AT (one spelling and meaning on every machine: HostNetworkOptions).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        ValueLabels = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueLabels,
        ValueDescriptions = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueDescriptions,
        ValueParameters = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueParameters,
        RequiresReset = false,
        Description = "Host networking for the network cards in the card list (an NE2000): none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + RetroCore.Machines.Base.Network.HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to; pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetCard, Default = "",
        RequiresReset = false,
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetCardHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    [MachineHelp("Pcxt", "Pc")]
    public sealed partial class PcXtMachine : PcFamilyMachineBase, IGraphicsMachine, IInputMachine, IAudioMachine, IConfigurableMachine
    {
        // ── Hardware constants ──────────────────────────────────────────────

        /// <summary>IBM PC/XT CPU clock — 4.77 MHz.</summary>
        private const int NominalCpuClockHz = 4_770_000;

        /// <summary>8253 PIT input clock — 1.193182 MHz (PC/XT standard).</summary>
        private const double PitClockHz = 1_193_182.0;

        /// <summary>uPD765 FDC clock: the rate the chip's timing (seeks, head load, disk rotation, byte pacing) is built for.</summary>
        private const double FdcClockHz = UPD765FDC.ClockHz;

        /// <summary>MC6845/MDA character clock used for video timing.</summary>
        private const double VideoClockHz = 1_790_000.0;

        /// <summary>Audio sample rate fed to the PC speaker + mixer.</summary>
        private const int AudioSampleRate = 44_100;

        /// <summary>Approximate CPU cycle time in microseconds at 4.77 MHz, used by the XT keyboard timing.</summary>
        private const double CpuCycleTimeUs = 0.21;

        // ── XT keyboard controller timing (external motherboard logic) ──────
        // This is NOT part of the 8255 PPI chip — it is the discrete keyboard
        // controller logic on the PC/XT motherboard. Ported verbatim from the
        // legacy PcXtMachine.

        /// <summary>20 ms minimum clock-LOW time before a keyboard reset is recognised (IBM PC/XT spec).</summary>
        private const double KbResetThresholdUs = 20_000.0;

        /// <summary>1 ms delay before the keyboard returns its 0xAA BAT success code.</summary>
        private const double KbResetDelayUs = 1_000.0;

        /// <summary>
        /// Time from the clear of a scan code (port 61h bit 7) until the next one can stand in port A, in
        /// microseconds: 765.
        /// </summary>
        /// <remarks>
        /// The keyboard sends a code bit by bit. Personal Computer XT Technical Reference, March 1986, pages 4-32
        /// and 4-33, "Clock and Data Signals" (written for the 101/102-key keyboard; the pages of the 83-key keyboard
        /// give no times):
        ///  - the system answers the request of the keyboard by letting the data line go. On the system board the
        ///    line is held low for as long as a code waits (drawing on page 4-5), so the clear is that answer.
        ///  - the first clock pulse comes 60 to 120 microseconds after it. Taken here: 90.
        ///  - nine bits follow, a start bit and the eight of the code. The clock is high 25 to 50 microseconds for
        ///    each. Taken here: 37.5.
        /// ASSUMPTION: the clock is low for as long as it is high. The manual does not give the low time, only that it
        /// is more than 5 microseconds (a bit stands 2.5 before and after its pulse). With that the time is between 325
        /// and, with equal halves, 1020 microseconds.
        /// </remarks>
        private const double KbSendTimeUs = 90.0 + (9 * 2 * 37.5);

        /// <summary>Keyboard scan-code ring-buffer size (power of two for cheap wrap).</summary>
        private const int KbQueueSize = 32;

        // ── Chips ───────────────────────────────────────────────────────────

        private readonly Cpu8086 _cpu;
        private readonly RetroCore.SystemBus.SystemBus _bus;
        private readonly I8259 _pic;
        private readonly I8255PPI _ppi;
        private readonly I8253 _pit;
        private readonly I8237A _dma;
        // The two IBM display chips. Each sits on its own ISA card (MdaDisplayAdapterCard,
        // CgaDisplayAdapterCard in RetroCore.Devices.Isa), which puts the chip's ports, its
        // display buffer and its clock on the bus when the card list fits it (a real PC can
        // carry both, on disjoint ports and buffers). The default card list has the CGA card
        // (Ronny's decision D6 of 2026-11-18).
        private readonly IbmPcVideoCard _videoMda;
        private readonly IbmPcVideoCard _videoCga;
        private readonly MdaDisplayAdapterCard _mdaCard;
        private readonly CgaDisplayAdapterCard _cgaCard;
        private readonly UPD765FDC _fdc;
        private readonly PostCodePort _postPort;
        private readonly PCSpeaker _speaker;
        private readonly SoundMixer _mixer;

        // ── Primary XT-IDE hard-disk channel (ports 0x300-0x30F, IRQ5) ──────
        // Created after base() runs (AddController needs the StorageManager). Empty
        // until a hard-disk image is mounted. The XT HDD I/O range + IRQ5 are the
        // de-facto XT-IDE convention; GLaBIOS has no XT-IDE option ROM so it will
        // not auto-boot from this — the goal is the block-device-manager connection.
        private readonly AtaBus _ideChannel;
        private readonly XtIdeAdapter _ideAdapter;

        // ── Hard-disk boot strategy (see docs/xt-hdd-boot-analysis.md) ──────
        // Two selectable INT 13h fixed-disk approaches:
        //   HLE — a C# INT 13h servicer (PcXtHardDiskBios) reached via a
        //         synthetic option ROM that sets the BDA fixed-disk count, plus a
        //         CPU software-INT trap on vector 0x13 (the DEFAULT).
        //   Rom — a user-supplied XT-IDE Universal BIOS option ROM that drives the
        //         real XtIdeAdapter at 0x300 (no C# trap, no synthetic ROM).
        private HddBiosMode _hddBiosMode = HddBiosMode.Hle;
        private readonly PcXtHardDiskBios _hddBios;

        // Per-unit CHS geometry captured at MountHardDisk time so the INT 13h
        // servicer (AH=08h / AH=15h / CHS→LBA) reports the exact geometry the
        // image was mounted with. Index = unit (0 = master = C:, 1 = slave = D:).
        private readonly int[] _hddCylinders = new int[2];
        private readonly int[] _hddHeads = new int[2];
        private readonly int[] _hddSectorsPerTrack = new int[2];
        private readonly long[] _hddTotalSectors = new long[2];

        // The base of the synthetic HLE option ROM window. 0xD0000 is free on the
        // XT map (main RAM ends 0x9FFFF, video 0xA0000-0xBFFFF, BIOS at the top),
        // and is on a 2 KB boundary so GLaBIOS's option-ROM POST scan reaches it.
        private const uint HleOptionRomBase = 0xD0000u;

        // Size of the synthetic HLE option ROM image: 2 KB (four 512-byte blocks), the size
        // of the smallest ROM chip a card carried (a 2716) and one block of the BIOS's scan
        // ("C8000 through F4000 are scanned in 2K blocks", XT Technical Reference 1983, ROM
        // BIOS, "Adapter Cards with System-Accessible ROM Modules"). IBM's BIOS of 11/08/82
        // adds a found ROM's length to its scan address and then checksums BASIC from where
        // the scan stopped, so a ROM that is not a whole number of 2 KB blocks moves that
        // checksum off BASIC: with the old 512-byte image it reported "F6200 ROM" for all
        // four BASIC chips (found 2026-11-20).
        private const int HleOptionRomSize = 0x800;

        // The option-ROM window installed at 0xD0000 is sized to the LARGEST image we
        // may host (a user XT-IDE ROM can be up to 16 KB; the HLE image is 2 KB).
        // The window is installed exactly once (InstallFastMemory ranges cannot be
        // removed and the FIRST matching range wins on overlap, so re-installing a
        // second range at the same base would be shadowed by the first). We instead
        // keep the backing array and swap its CONTENT when the HDD-bios mode changes.
        private const int OptionRomWindowSize = 16 * 1024;

        // The persistent backing array of the option-ROM window (16 KB). Its content
        // is the HLE image in hle-mode and the resolved XT-IDE image in rom-mode; the
        // unused tail is zero (GLaBIOS reads the size byte at [2] and only scans /
        // checksums that many 512-byte blocks, so the zero padding is ignored).
        private byte[]? _optionRomBacking;

        // True once the option-ROM window has been installed on the bus (once only).
        private bool _hleOptionRomInstalled;

        // ── DMA page-register latches (74LS670 on the motherboard) ──────────
        // External page-register latches — NOT part of the 8237A chip. One byte
        // per channel (0-3). Port mapping: 0x87=ch0, 0x83=ch1, 0x81=ch2, 0x82=ch3.
        // Created in Compose so the I/O page-latch lambda can close over the same
        // array the machine adopts as its backing store.
        private readonly byte[] _dmaPageRegisters;

        // The card device on each DMA channel (AttachSlotDma); channel 2 is the board's floppy
        // controller, wired directly in WireDma, and takes no card.
        private readonly IDmaPeripheral?[] _dmaPeripherals = new IDmaPeripheral?[4];

        // The XT's eight 8-bit ISA slots (IBM 5160 Technical Reference, System Board).
        private static readonly IsaSlotWidth[] XtSlotWidths =
        {
            IsaSlotWidth.Bits8, IsaSlotWidth.Bits8, IsaSlotWidth.Bits8, IsaSlotWidth.Bits8,
            IsaSlotWidth.Bits8, IsaSlotWidth.Bits8, IsaSlotWidth.Bits8, IsaSlotWidth.Bits8,
        };

        // ── XT keyboard controller state ────────────────────────────────────

        private bool _kbClockLow;
        private double _kbLowTimeUs;
        private bool _kbResetPending;
        private double _kbResetDelayUs;
        // What the serial line from the keyboard is doing, and how long the sending of a code still takes.
        private KeyboardLine _kbLine;
        private double _kbSendTimeLeftUs;

        // True while the host is in text-input (layout-correct) mode. In that mode
        // printable characters arrive via TextInput, which synthesises its own
        // Shift make/break per character; the physical Shift key must therefore be
        // IGNORED so it does not collide with the synthetic Shift (e.g. Nordic
        // Shift+7 = '/' would otherwise be seen by DOS as Shift+'/' = '?').
        private bool _textInputMode;

        private readonly byte[] _kbQueue = new byte[KbQueueSize];
        private int _kbQueueHead;
        private int _kbQueueTail;
        private int _kbQueueCount;

        // Per-slot ROM overrides captured by ConfigureFromArgs (--rom:bios=PATH).
        private readonly System.Collections.Generic.Dictionary<string, string> _romOverrides =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Storage backing mode (set by --storage=ram|disk). When true, a file mounted
        // through the hdd slot is loaded into RAM (copy-on-write) and guest writes are
        // DISCARDED on unmount/stop — a scratch disk for try-it scenarios. When false
        // (default) the file is mounted write-through so FDISK/FORMAT PERSIST. Floppies
        // are always RAM-backed regardless (their images are never written back today).
        private bool _ephemeralStorage;

        // The resolved BIOS span on the bus, computed once from the ROM size so
        // Reset/diagnostics know where the reset vector (0xFFFF0) physically lives.
        private uint _biosStart;
        private uint _biosEnd;

        // ── Public typed accessors ──────────────────────────────────────────

        /// <summary>Strongly-typed accessor for the Intel 8086 CPU.</summary>
        public Cpu8086 Intel8086 => _cpu;

        /// <summary>The 8259 master PIC (ports 0x20-0x21).</summary>
        public I8259 Pic => _pic;

        /// <summary>The 8253 programmable interval timer (ports 0x40-0x43).</summary>
        public I8253 Pit => _pit;

        /// <summary>The 8255 programmable peripheral interface (ports 0x60-0x63).</summary>
        public I8255PPI Ppi => _ppi;

        /// <summary>The 8237A DMA controller (ports 0x00-0x0F).</summary>
        public I8237A Dma => _dma;

        // The display the BIOS is told to use by the display switches (SW5-6), set from the
        // cards in the slots: monochrome when the MDA card is fitted (with or without a CGA card,
        // the MDA is then the first screen), colour 80x25 when only the CGA card is.
        private PcVideoAdapter ActiveAdapter => _mdaCard.Fitted || !_cgaCard.Fitted ? PcVideoAdapter.Mda : PcVideoAdapter.Cga;

        // The chip the machine shows as its screen: the MDA when its card is fitted, else the
        // CGA. With no display card in a slot this is the CGA chip, which then draws nothing.
        private IbmPcVideoCard ActiveVideo => _mdaCard.Fitted ? _videoMda : _videoCga;

        /// <summary>The display chip the machine shows as its screen: the MDA (ports 0x3B0-0x3BF, buffer at 0xB0000) when the MDA card is in a slot, else the CGA (ports 0x3D0-0x3DF, buffer at 0xB8000).</summary>
        public IbmPcVideoCard Video => ActiveVideo;

        /// <summary>The MDA card (card id <c>mda</c>), built once around the MDA chip; fitted when the card list has it.</summary>
        public MdaDisplayAdapterCard MdaCard => _mdaCard;

        /// <summary>The CGA card (card id <c>cga</c>), built once around the CGA chip; fitted when the card list has it.</summary>
        public CgaDisplayAdapterCard CgaCard => _cgaCard;

        /// <summary>The uPD765 floppy disk controller (ports 0x3F0-0x3F7).</summary>
        public UPD765FDC Fdc => _fdc;

        /// <summary>The primary XT-IDE hard-disk channel (ports 0x300-0x30F, IRQ5).</summary>
        public AtaBus IdeChannel => _ideChannel;

        /// <summary>
        /// The active hard-disk INT 13h boot strategy — <see cref="HddBiosMode.Hle"/>
        /// (C# INT 13h servicer + synthetic option ROM, the default) or
        /// <see cref="HddBiosMode.Rom"/> (user-supplied XT-IDE option ROM).
        /// Selected via <c>--hdd-bios=hle|rom</c>.
        /// </summary>
        public HddBiosMode HardDiskBiosMode => _hddBiosMode;

        /// <summary>The HLE INT 13h fixed-disk servicer (Approach B). Exposed for tests + direct servicing.</summary>
        public PcXtHardDiskBios HardDiskBios => _hddBios;

        /// <summary>The PC speaker (driven by PIT counter 2 + Port-61h).</summary>
        public PCSpeaker Speaker => _speaker;

        /// <summary>The POST diagnostic port (0x80).</summary>
        public PostCodePort PostPort => _postPort;

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => ActiveVideo;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>
        /// Parameterless constructor required by reflection-based machine discovery
        /// (the catalogue's <c>Activator.CreateInstance</c>). Builds the bus + CPU +
        /// the full PC/XT chip set, wires every interconnect, resolves the BIOS via
        /// <see cref="RomManager"/>, registers the scheduled chips, and finishes by
        /// calling <see cref="Reset"/> — so a caller gets a ready-to-run machine
        /// without remembering to reset it (the missing-Reset() gotcha = black screen
        /// + dead keyboard in the host).
        /// </summary>
        public PcXtMachine()
            : this(new byte[4],
                   out I8259 pic, out I8255PPI ppi, out I8253 pit, out I8237A dma,
                   out IbmPcVideoCard videoMda, out IbmPcVideoCard videoCga, out UPD765FDC fdc, out PostCodePort postPort)
        {
        }

        // The real ctor. The parameterless ctor allocates the DMA page-register
        // array up front and threads it in so Compose's I/O page-latch lambda can
        // close over the SAME array this instance adopts as its backing store.
        // Compose builds the SystemBus (with every I/O chip + the page latches),
        // and the out-params hand the typed chip references back for storage.
        private PcXtMachine(
            byte[] dmaPageRegisters,
            out I8259 pic,
            out I8255PPI ppi,
            out I8253 pit,
            out I8237A dma,
            out IbmPcVideoCard videoMda,
            out IbmPcVideoCard videoCga,
            out UPD765FDC fdc,
            out PostCodePort postPort)
            : base(
                Compose(dmaPageRegisters, out pic, out ppi, out pit, out dma, out videoMda, out videoCga, out fdc, out postPort, out var builtBus),
                new Cpu8086(builtBus),
                XtSlotWidths)
        {
            _dmaPageRegisters = dmaPageRegisters;
            _bus = builtBus;
            _cpu = (Cpu8086)Cpu;
            _pic = pic;
            _ppi = ppi;
            _pit = pit;
            _dma = dma;
            _videoMda = videoMda;
            _videoCga = videoCga;
            _fdc = fdc;
            _postPort = postPort;

            CpuClockHz = NominalCpuClockHz;   // the machine-wide declared clock
            _cpu.ClockSpeed = NominalCpuClockHz;

            // PC speaker + sound mixer (PC speaker has no I/O ports, so it is
            // discovered via the mixer, not the bus). 4.77 MHz CPU clock, 44.1 kHz.
            _speaker = new PCSpeaker("PC Speaker");
            _speaker.Initialize(cpuFrequencyHz: NominalCpuClockHz, audioSampleRate: AudioSampleRate, magnitude: 0.25f);
            _speaker.SetSampleRate(AudioSampleRate);
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _mixer.AddChip(_speaker);
            _speaker.RegisterWithSoundMixer(_mixer);

            // ── Wire all the interconnects (replicates the legacy machine) ──
            WirePicToCpu();
            WireFdc();
            WirePit();
            WireDma();
            // The display cards, built once around the two chips; the card list fits them.
            _mdaCard = new MdaDisplayAdapterCard(_videoMda, VideoClockHz);
            _cgaCard = new CgaDisplayAdapterCard(_videoCga, VideoClockHz);
            AddBoardCard(_mdaCard, "The machine has one MDA chip, and the MDA card in another slot has it, so a second MDA card is not emulated.");
            AddBoardCard(_cgaCard, "The machine has one CGA chip, and the CGA card in another slot has it, so a second CGA card is not emulated.");
            InitializePpi();

            // Resolve + install the external BIOS (no-op when absent → no POST).
            ResolveAndInstallBios();

            // ── Scheduler (HARD RULE #0: the scheduler owns Tick) ──
            // POST is passive (no scheduling). The DMA controller is event-driven
            // (DREQ/HLDA), so it is NOT registered — but it IS clocked once per CPU
            // tick in Run for the channel-0 DRAM-refresh TC counter the legacy used.
            EnableDeviceScheduler(NominalCpuClockHz);
            RegisterDeviceByFrequency(_pit, PitClockHz, "8253 PIT");
            RegisterDeviceByFrequency(_fdc, FdcClockHz, "uPD765 FDC");

            // The SW2 switches tell the BIOS there are two floppy drives (see
            // Sw2ValueForAdapter), so both are physically there, with or without a disk:
            // 360 KB drives, 40 tracks, two heads, as in the IBM PC/XT. GLaBIOS's POST
            // recalibrates and seek-tests every drive the switches declare; a drive that is not
            // there never reports track 0, and the controller ends that recalibrate with an
            // equipment check (uPD765 datasheet, RECALIBRATE), which GLaBIOS shows as
            // "POST Error 0800 FDD".
            _fdc.InstallDrive(0, tracks: 40, heads: 2);
            _fdc.InstallDrive(1, tracks: 40, heads: 2);
            // The display chips are clocked by their cards while fitted (IbmPcDisplayCard).
            RegisterDeviceByFrequency(_speaker, NominalCpuClockHz, "PC Speaker");
            // LAST on purpose. The DMA controller is event-driven (DREQ/HLDA), but the
            // channel-0 DRAM-refresh TC counter that POST relies on has to advance every tick,
            // and the run loop used to do that by hand immediately after ProcessTick.
            // Registering at the scheduler's own base rate gives an interval of 1 — one call
            // per tick — and registering it here keeps it after every other device, exactly
            // where the hand-call sat.
            RegisterDeviceByFrequency(_dma, NominalCpuClockHz, "8237 DMA");

            // Primary XT-IDE hard-disk channel (created after base() so AddController
            // can wire the StorageManager when an image is mounted). Empty until then.
            // The XT HDD lives at I/O 0x300-0x30F on IRQ5 (the XT-IDE convention).
            _ideChannel = new AtaBus();
            // The channel lets a drive's busy time pass on its clock; without it a command
            // written to the drive is never carried out (AtaBus.ClockHz).
            RegisterDeviceByFrequency(_ideChannel, AtaBus.ClockHz, "IDE channel");
            _ideAdapter = new XtIdeAdapter(_ideChannel, 0x0300, "XT-IDE (primary)");
            _bus.AttachIODevice(_ideAdapter);
            DebugBuses.Register("IDE", BusKind.Ata, _ideChannel, "ISA");   // discoverable by the bus-debug UI / tests; the adapter is an ISA card
            // ATA /INTRQ → XT PIC IRQ5 (the PC/XT hard-disk interrupt line).
            _ideChannel.OnInterruptChange += asserted => _pic.SetIRQ(5, asserted);

            // ── HLE INT 13h fixed-disk servicer (Approach B) ────────────────
            // Built once here; the geometry/read/write callbacks close over the
            // StorageManager-backed XT-IDE images. The CPU software-INT trap and
            // the synthetic option ROM are applied by ApplyHddBiosMode (called
            // below) according to the selected --hdd-bios mode.
            _hddBios = new PcXtHardDiskBios(
                _cpu,
                geometry: TryGetHddGeometry,
                read: ReadHddImage,
                write: WriteHddImage,
                memRead: address => _bus.ReadMemory(address),
                memWrite: (address, value) => _bus.WriteMemory(address, value));

            // Declare the floppy + hard-disk storage slots so the host can mount images.
            RegisterStorageSlots();

            // Apply the default hard-disk boot strategy (HLE): install the
            // synthetic option ROM + wire the INT 13h software-trap.
            ApplyHddBiosMode();

            // The ISA slots (PcFamilyMachineBase, the same card list as the PC/AT): the serial
            // cards are built, then the default cards go in (DefaultCardLines). The NE1000 station
            // addresses are kept in the machine's home folder, as on the PC/AT.
            InstallSerialPorts();
            ApplyDefaultCards();
            DebugBuses.Register("ISA", BusKind.Isa, Isa.Activity);
            RegisterCardNonVolatileMemory();
            LoadNonVolatileMemory();

            Logger.Log("[PC/XT] Constructed (PC/XT chip set wired; BIOS via RomManager).", Logger.LogLevel.Machine);

            // Reset LAST — a ready-to-run machine without the caller remembering.
            Reset();
        }

        // ── Bus + chip composition ──────────────────────────────────────────
        //
        // The parameterless ctor cannot reference `this` before base() runs, so
        // the chips and bus are constructed by this static helper and threaded in
        // through the chained-`this` private ctor. The DMA page-register lambda
        // closes over a page-register array that the private ctor adopts.

        // Real composition: build the bus with all chips installed, returning the
        // bus (also via the out param so the chained base() can hand it to the CPU)
        // and the chip instances via out-params. Called from the parameterless ctor.
        private static RetroCore.SystemBus.SystemBus Compose(
            byte[] dmaPageRegisters,
            out I8259 pic,
            out I8255PPI ppi,
            out I8253 pit,
            out I8237A dma,
            out IbmPcVideoCard videoMda,
            out IbmPcVideoCard videoCga,
            out UPD765FDC fdc,
            out PostCodePort postPort,
            out RetroCore.SystemBus.SystemBus builtBus)
        {
            pic = new I8259(0x0020, 2, "8259 Master PIC");
            ppi = new I8255PPI(0x0060, 4, "8255 PPI");
            pit = new I8253(0x0040, 4, "8253 PIT");
            dma = new I8237A(0x0000, 0x10, "8237A DMA");
            // The two display chips. Neither goes on the bus here: each card puts its chip's
            // ports (0x3B0-0x3BF MDA / 0x3D0-0x3DF CGA) and its display buffer (0xB0000 /
            // 0xB8000) on the bus when the card list fits it.
            videoMda = new IbmPcVideoCard(PcVideoAdapter.Mda, "MDA");
            videoCga = new IbmPcVideoCard(PcVideoAdapter.Cga, "CGA");
            fdc = new UPD765FDC(0x03F0, 8, "NEC uPD765A FDC");
            postPort = new PostCodePort(0x0080, "POST Diagnostic Port");

            I8237A dmaLocal = dma;

            // 74LS670 DMA page latches: 0x87=ch0, 0x83=ch1, 0x81=ch2, 0x82=ch3.
            LambdaIOReadHandler readPage = (uint port) =>
            {
                int channel = GetDMAChannelFromPagePort(port);
                return channel >= 0 ? dmaPageRegisters[channel] : (byte)0xFF;
            };
            LambdaIOWriteHandler writePage = (uint port, byte value) =>
            {
                int channel = GetDMAChannelFromPagePort(port);
                if (channel >= 0) dmaPageRegisters[channel] = value;
            };

            _ = dmaLocal; // dmaLocal is reserved for future DMA-aware page decoding.

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.X86)
                .Memory()
                    // 640 KB main RAM. Nothing on the system board answers at 0xA0000-0xBFFFF:
                    // the display buffers are on the display cards (IbmPcDisplayCard).
                    .Ram(0x00000, 0x9FFFF, "Main RAM 640KB")
                .IO()
                    // x86 separate I/O port space (IN/OUT). All these chips are IIODevice.
                    .Chip(pic)
                    .Chip(ppi)
                    .Chip(dma)
                    .Chip(pit)
                    .Chip(fdc)
                    .Chip(postPort)
                    // DMA page registers (74LS670 motherboard latches).
                    .Chip(new PcXtDmaPagePorts(readPage, writePage))
                .Build();

            builtBus = bus;
            return bus;
        }

        // ── Interrupt wiring ────────────────────────────────────────────────

        /// <summary>
        /// Wire the 8259 PIC interrupt line to the CPU's INTR input, and the CPU's
        /// interrupt-acknowledge (INTA) cycle back to the PIC's vector.
        /// </summary>
        /// <remarks>
        /// This mirrors the legacy machine exactly:
        ///  - PIC asserts/releases INTR via <see cref="Cpu8086.SetInterruptLine(bool)"/>.
        ///  - the CPU fetches the vector during INTA via <see cref="Cpu8086.OnInterruptAcknowledge"/>,
        ///    which calls the PIC's <c>GetInterruptVector</c> (moving the request from the IRR to the ISR).
        /// The CPU services the request before its next instruction when IF is set.
        /// </remarks>
        private void WirePicToCpu()
        {
            // PIC → CPU INTR line.
            _pic.OnIRQ += asserted => _cpu.SetInterruptLine(asserted);

            // CPU INTA cycle → PIC vector.
            _cpu.OnInterruptAcknowledge = () => _pic.GetInterruptVector();
        }

        // ── FDC wiring ──────────────────────────────────────────────────────

        private void WireFdc()
        {
            // FDC IRQ6 → PIC.
            _fdc.OnIRQ += asserted => _pic.SetIRQ(6, asserted);
            // FDC DRQ → DMA channel 2.
            _fdc.OnDRQ += requesting => _dma.SetDREQ(2, requesting);
        }

        // ── PIT wiring ──────────────────────────────────────────────────────

        private void WirePit()
        {
            // PIT output routing (edge semantics ported verbatim):
            //   counter 0 → IRQ0 system timer (OUT0 drives IR0; the 8259 latches the rising edge).
            //   counter 1 → DMA channel 0 DRAM-refresh request.
            //   counter 2 → PC speaker square-wave input.
            _pit.OnClockOut += (counterId, state) =>
            {
                if (counterId == 0)
                {
                    // OUT0 is wired straight to IR0 (XT Technical Reference, System Board), and
                    // the edge-triggered 8259 latches a request on its rising edge: high = active.
                    // The level used to be inverted, which only looks right for a square wave
                    // (mode 3); in mode 0 OUT0 rises once, at terminal count, and IBM's BIOS
                    // timer check (8253 TIMER CHECKOUT) waits for exactly that interrupt - with
                    // the inverted level it never came and the BIOS stopped with error 101.
                    // The PC/AT has wired it this way all along.
                    _pic.SetIRQ(0, state);
                }
                else if (counterId == 1)
                {
                    // DRAM refresh — each LOW pulse triggers a channel-0 DMA request.
                    _dma.SetDREQ(0, !state);
                }
                else if (counterId == 2)
                {
                    // Speaker square-wave input.
                    _speaker.SetSquareWaveInput(state);
                }
            };

            // GATE init per IBM PC architecture:
            //   counter 0 (system timer) — GATE tied HIGH.
            //   counter 1 (DRAM refresh) — GATE tied HIGH.
            //   counter 2 (speaker)      — GATE controlled by Port-61h bit 0.
            _pit.SetGate(0, true);
            _pit.SetGate(1, true);
            _pit.SetGate(2, false);
        }

        // ── DMA wiring ──────────────────────────────────────────────────────

        private void WireDma()
        {
            // The machine provides 20-bit addressing by combining the 16-bit DMA
            // offset with the 74LS670 page register for the active channel.
            _dma.OnMemoryRead = offset => _bus.ReadMemory(GetDMAPhysicalAddress(_dma.ActiveChannel, offset));
            _dma.OnMemoryWrite = (offset, data) => _bus.WriteMemory(GetDMAPhysicalAddress(_dma.ActiveChannel, offset), data);
            // Channel 2 is the board's floppy controller; the others are the slots' (AttachSlotDma).
            _dma.OnIORead = channel => channel == 2 ? _fdc.DmaRead() : _dmaPeripherals[channel]?.DmaRead() ?? (byte)0xFF;
            _dma.OnIOWrite = (channel, data) =>
            {
                if (channel == 2) _fdc.DmaWrite(data);
                else _dmaPeripherals[channel]?.DmaWrite(data);
            };
            // Auto-grant the bus immediately (no CPU bus-arbitration model here).
            _dma.OnHRQ = state => _dma.SetHLDA(state);
            _dma.OnEOP = channel =>
            {
                if (channel == 2) _fdc.TerminalCount();
                else _dmaPeripherals[channel]?.TerminalCount();
            };
        }

        // ── PPI / Port-61h / keyboard controller / DIP-switch mux ───────────

        /// <summary>
        /// Initialise the 8255 PPI for the IBM PC/XT keyboard and system control,
        /// and install the Port-61h handler that drives the PC speaker, the XT
        /// keyboard controller logic, and the DIP-switch multiplexer. Ported
        /// verbatim from the legacy machine.
        /// </summary>
        private void InitializePpi()
        {
            // Control word 0x99: Mode 0, Port A input (keyboard), Port B output
            // (system control), Port C lower input (DIP switches).
            _ppi.WritePort(0x63, 0x99);

            // Port B initial state 0xC0: bit 7 = don't clear keyboard, bit 6 =
            // don't hold keyboard clock; others 0.
            _ppi.WritePort(0x61, 0xC0);

            // Port C DIP switches: select the bits for the active video adapter
            // (MDA = 0x30 bits 5-4 = 11b; CGA 80x25 = 0x20 bits 5-4 = 10b).
            ApplyVideoDipSwitches();

            // Port-61h write handler: speaker control + XT keyboard controller +
            // DIP-switch multiplexer.
            _ppi.OnPortBChanged += portBValue =>
            {
                // PC speaker: bit 0 = PIT counter-2 GATE, bit 1 = speaker data.
                bool gateEnable = (portBValue & 0x01) != 0;
                _pit.SetGate(2, gateEnable);
                _speaker.SetControlBits(portBValue);

                // XT keyboard controller (external motherboard logic):
                //   bit 7 (PBKB) = keyboard reset/clear (1 = clear).
                //   bit 6 (PBKC) = keyboard clock line (1 = enable, 0 = hold LOW).
                bool kbReset = (portBValue & 0x80) != 0;
                bool kbClockHigh = (portBValue & 0x40) != 0;

                // Bit 7 high clears the shift register behind port A and the interrupt request
                // (Technical Reference, March 1986, drawing on page 4-5). The BIOS pulses it in INT 09h
                // after it has read the code. From here the keyboard needs time to send another code;
                // that code must not come at once, in the middle of INT 09h, or the BIOS pairs a code
                // with the SHIFT of the one behind it.
                if (kbReset)
                {
                    _ppi.SetPortAInput(0x00);
                    _pic.SetIRQ(1, false);
                    if (_kbLine == KeyboardLine.CodeWaiting)
                    {
                        _kbLine = KeyboardLine.Sending;
                        _kbSendTimeLeftUs = KbSendTimeUs;
                    }
                }

                if (!kbClockHigh)
                {
                    // Clock pulled LOW — start (or continue) the reset timer.
                    if (!_kbClockLow)
                    {
                        _kbClockLow = true;
                        _kbLowTimeUs = 0.0;
                    }
                }
                else
                {
                    // Clock released HIGH — if it was LOW long enough, schedule BAT.
                    if (_kbClockLow)
                    {
                        _kbClockLow = false;
                        if (_kbLowTimeUs >= KbResetThresholdUs && !_kbResetPending)
                        {
                            _kbResetPending = true;
                            _kbResetDelayUs = KbResetDelayUs;
                        }
                        _kbLowTimeUs = 0.0;
                    }
                }

                // DIP-switch multiplexer: Port B bit 3 selects which DIP bank is
                // routed to Port C (external motherboard mux, NOT the 8255).
                bool selectSW2 = (portBValue & 0x08) != 0;
                if (selectSW2)
                {
                    // SW2: video mode (bits 1-0) + floppy count (bits 3-2). The video
                    // field depends on the active adapter (MDA = 11b, CGA 80x25 = 10b),
                    // so route the adapter-correct value here.
                    _ppi.SetPortCInput(Sw2ValueForAdapter());
                }
                else
                {
                    // Switches 1-4 (Sw1BankValue).
                    _ppi.SetPortCInput(Sw1BankValue);
                }
            };
        }

        // ── Video DIP-switch selection (MDA vs CGA) ─────────────────────────

        // Switches 1-4 as port C bits 0-3 (XT Technical Reference 1984, System Board, 8255A I/O
        // bit map: "PA bit = 0 implies switch ON"): bit 0 = switch 1, "Loop on POST" when 0, so
        // it is 1 (switch OFF, a normal POST); bit 1 = switch 2, co-processor installed when 1,
        // so 0 (none); bits 2-3 = switches 3-4, planar RAM size, 11b = all banks. Until
        // 2026-11-20 this was 0Ch, which set switch 1 ON: IBM's BIOS then ran its POST over and
        // over (it ends POST with a jump back to its start when equipment bit 0 is clear) and
        // stopped in the second round with error 101. The free BIOSes do not read that switch.
        private const byte Sw1BankValue = 0x0D;

        /// <summary>
        /// Puts the switch bank the 8255's port C shows at power-up (port B bit 3 = 0, switches
        /// 1-4, <see cref="Sw1BankValue"/>) on port C; the display switches (5-6, from
        /// <see cref="ActiveAdapter"/>, the display cards fitted) and the drive switches (7-8)
        /// are served by the port B multiplexer (<see cref="Sw2ValueForAdapter"/>).
        /// </summary>
        private void ApplyVideoDipSwitches()
        {
            _ppi.SetPortCInput(Sw1BankValue);
        }

        // The SW2-bank Port C value (selected when Port B bit 3 = 1). Layout: bits 1-0
        // = video mode, bits 3-2 = floppy count. Both adapters report 2 floppies (01b):
        //   MDA  = bits 1-0 = 11b + bits 3-2 = 01b = 0x07.
        //   CGA  = bits 1-0 = 10b (CGA 80x25) + bits 3-2 = 01b = 0x06.
        private byte Sw2ValueForAdapter()
        {
            return ActiveAdapter == PcVideoAdapter.Cga ? (byte)0x06 : (byte)0x07;
        }

        // ── DMA page-register helpers (74LS670) ─────────────────────────────

        private static int GetDMAChannelFromPagePort(uint port)
        {
            return port switch
            {
                0x87 => 0, // channel 0
                0x83 => 1, // channel 1
                0x81 => 2, // channel 2 (floppy)
                0x82 => 3, // channel 3
                _ => -1
            };
        }

        /// <summary>
        /// Compute the 20-bit physical address for a DMA transfer by combining the
        /// channel's 8-bit page register with the 16-bit DMA offset.
        /// </summary>
        /// <param name="channel">DMA channel 0-3 (the active channel).</param>
        /// <param name="dmaOffset">The 16-bit offset the 8237A is presenting.</param>
        /// <returns>The 20-bit physical address <c>(page &lt;&lt; 16) | offset</c>.</returns>
        public uint GetDMAPhysicalAddress(int channel, ushort dmaOffset)
        {
            if (channel < 0 || channel > 3) return dmaOffset;
            return (uint)(_dmaPageRegisters[channel] << 16) | dmaOffset;
        }

        // ── BIOS resolution (external, via RomManager) ──────────────────────

        // ResolveAndInstallBios is in PcXtMachine.Bios.cs (the BIOS choice).

        // ── Storage ─────────────────────────────────────────────────────────

        // Controller id under which the uPD765 FDC is registered with the
        // MachineBase block-device manager (StorageManager). AddController wires the
        // manager's block callbacks into the chip so floppy sectors flow through the
        // single backing store instead of a chip-owned temp file.
        private const string FdcControllerId = "xt-fdc";

        // Controller-id prefix under which each XT-IDE hard disk is registered with
        // the block-device manager (StorageManager). The unit number is appended
        // ("xt-ide0" = master = C:, "xt-ide1" = slave = D:).
        private const string HddControllerPrefix = "xt-ide";

        // Register the floppy (and, when mounted, hard-disk) storage slots, routing
        // all disk I/O through the MachineBase block-device manager. The FDC is added
        // as a controller so its sector reads/writes flow through StorageManager.
        private void RegisterStorageSlots()
        {
            // Wire the FDC into the block-device manager (calls the chip's
            // IStorageCallbackReceiver.WireStorageCallbacks).
            AddController(FdcControllerId, _fdc);

            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    "floppy", MachineMediaType.Disks, 4,
                    "uPD765 floppy drives A:-D:", new[] { ".img", ".ima", ".dsk" }),
                mountHandler: (unit, stream, name, readOnly) =>
                    MountFloppy((byte)unit, ReadStreamFully(stream), name, readOnly),
                mountFileHandler: (unit, path, readOnly) =>
                    MountFloppyFile((byte)unit, path, readOnly),
                unmountHandler: unit => { EjectFloppyDisk(unit); return true; },
                isMountedHandler: unit => _fdc.IsDriveReady(unit));
            Storage.SetMountNote("floppy", unit => DriveFile.WriteProtectNote(StorageManager, FdcControllerId, unit));

            // Primary XT-IDE hard disks (master = C:, slave = D:). Mounting an image
            // attaches a drive to the channel and wires its StorageManager backing.
            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    "hdd", MachineMediaType.HardDisks, 2,
                    "XT-IDE hard disks (C:/D:)", new[] { ".img", ".hdd", ".vhd" }),
                mountHandler: (unit, stream, name, readOnly) =>
                    MountHardDisk((byte)unit, ReadStreamFully(stream), name, readOnly),
                mountFileHandler: (unit, path, readOnly) =>
                {
                    try
                    {
                        // --storage=ram → load the file into RAM; guest writes are kept in a
                        // copy-on-write buffer and DISCARDED on unmount/stop (scratch disk).
                        if (_ephemeralStorage)
                            return MountHardDisk((byte)unit, System.IO.File.ReadAllBytes(path), System.IO.Path.GetFileName(path), readOnly);

                        // Default: file-backed mount — guest writes flush straight to the file
                        // so the FDISK partition table + FORMAT result PERSIST across machine.stop
                        // and app restarts.
                        return MountHardDiskFile((byte)unit, path, readOnly);
                    }
                    catch (Exception ex) { Logger.Log($"[PC/XT] HDD mount failed: {ex.Message}", Logger.LogLevel.Warning); return false; }
                },
                // The hard disks mount directly through MountHardDisk (which talks to the
                // StorageManager), bypassing the slot registry's own mount tracking, so
                // report the true mounted state from the StorageManager controller id.
                isMountedHandler: unit => StorageManager != null
                    && StorageManager.IsMounted(HddControllerPrefix + ((byte)unit).ToString(System.Globalization.CultureInfo.InvariantCulture), 0));
        }

        /// <summary>
        /// Puts a floppy image that is in memory into a drive. What the guest writes stays in memory;
        /// <see cref="MountFloppyFile"/> keeps it in the file.
        /// </summary>
        /// <param name="drive">Drive number 0-3 (0 = A:).</param>
        /// <param name="imageBytes">The raw disk image.</param>
        /// <param name="imageName">A display name for the image.</param>
        /// <param name="writeProtected">When true, guest writes are dropped.</param>
        /// <returns><c>true</c> when the image was mounted and the drive bound.</returns>
        public bool MountFloppy(byte drive, byte[] imageBytes, string imageName, bool writeProtected = false)
        {
            if (StorageManager == null || drive > 3 || imageBytes == null || imageBytes.Length == 0)
                return false;
            return StorageManager.MountFromData(FdcControllerId, drive, imageName, imageBytes, writeProtected)
                && InsertMountedFloppy(drive, writeProtected);
        }

        /// <summary>
        /// Puts a floppy image file into a drive (0 = A:, 1 = B:, ...). Each sector the guest writes goes
        /// into the file at once, unless the machine keeps its disks in memory (<c>--storage=ram</c>).
        /// </summary>
        /// <param name="drive">Drive number 0-3.</param>
        /// <param name="path">The image file.</param>
        /// <param name="writeProtected">Whether the diskette is write-protected; it also is when the file is marked read-only.</param>
        /// <returns><c>true</c> when the diskette is in.</returns>
        public bool MountFloppyFile(byte drive, string path, bool writeProtected = false)
        {
            if (drive > 3) return false;
            if (_ephemeralStorage)
            {
                try { return MountFloppy(drive, System.IO.File.ReadAllBytes(path), System.IO.Path.GetFileName(path), writeProtected); }
                catch (System.IO.IOException ex) { Logger.Log($"[PC/XT] floppy mount failed: {ex.Message}", Logger.LogLevel.Warning); return false; }
            }
            return DriveFile.Mount(StorageManager, FdcControllerId, drive, path, writeProtected,
                isProtected => InsertMountedFloppy(drive, isProtected), () => _fdc.EjectDisk(drive));
        }

        // Puts what the storage manager holds for the drive into it; the controller takes the format from the size.
        private bool InsertMountedFloppy(byte drive, bool writeProtected)
        {
            long imageSize = StorageManager.GetDeviceInfo(FdcControllerId, drive)!.Size;
            return imageSize > 0 && _fdc.MountStorageBackedDrive(drive, imageSize, writeProtected);
        }

        private static byte[] ReadStreamFully(System.IO.Stream stream)
        {
            if (stream == null) return Array.Empty<byte>();
            using System.IO.MemoryStream ms = new System.IO.MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// Puts a floppy disk image file into the given drive (0 = A:, 1 = B:, ...); see
        /// <see cref="MountFloppyFile"/>.
        /// </summary>
        /// <param name="drive">Drive number 0-3.</param>
        /// <param name="imagePath">Absolute path to the disk image (.img/.ima/.dsk).</param>
        /// <returns><c>true</c> when the image was loaded.</returns>
        public bool LoadFloppyDisk(int drive, string imagePath)
        {
            if (drive < 0 || drive > 3) return false;
            return MountFloppyFile((byte)drive, imagePath);
        }

        /// <summary>Eject the disk from the given drive (0 = A:, 1 = B:, ...).</summary>
        /// <param name="drive">Drive number 0-3.</param>
        public void EjectFloppyDisk(int drive) => DriveFile.Eject(StorageManager, FdcControllerId, drive, () => _fdc.EjectDisk(drive));

        // ── XT-IDE hard disks ───────────────────────────────────────────────

        /// <summary>
        /// Attach an XT-IDE hard-disk image to the primary channel (unit 0 = master =
        /// C:, unit 1 = slave = D:) and wire its StorageManager backing so guest reads
        /// and writes hit the image. The geometry is derived from the image size.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master) or 1 (slave).</param>
        /// <param name="imageBytes">The raw disk image (a multiple of 512 bytes).</param>
        /// <param name="imageName">A display name for the image.</param>
        /// <param name="writeProtected">When true, guest writes are dropped.</param>
        /// <returns><c>true</c> when the drive was attached and the image mounted.</returns>
        public bool MountHardDisk(byte unit, byte[] imageBytes, string imageName, bool writeProtected = false)
        {
            if (StorageManager == null || unit > 1 || imageBytes == null || imageBytes.Length < AtaDevice.SectorSize)
                return false;

            string id = HddControllerPrefix + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AtaDiskConfig config = AtaDiskConfig.FromBytes(imageBytes.Length, model: "RETROCORE XT IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: unit);
            _ideChannel.AttachDevice(disk, unit);

            // AddController wires the StorageManager block callbacks into the drive;
            // then mount the image so those callbacks have backing data.
            if (!AddController(id, disk)) return false;
            bool ok = StorageManager.MountFromData(id, 0, imageName, imageBytes, writeProtected);
            if (ok)
            {
                // Capture the exact geometry the image was mounted with so the HLE
                // INT 13h servicer reports a consistent C/H/S + total-sector count.
                _hddCylinders[unit] = config.Cylinders;
                _hddHeads[unit] = config.Heads;
                _hddSectorsPerTrack[unit] = config.SectorsPerTrack;
                _hddTotalSectors[unit] = config.TotalSectors;
                Logger.Log($"[PC/XT] XT-IDE unit {unit} mounted: {imageName} ({imageBytes.Length} bytes, {config.Cylinders}/{config.Heads}/{config.SectorsPerTrack} C/H/S).", Logger.LogLevel.Machine);
            }
            return ok;
        }

        /// <summary>
        /// Attach an XT-IDE hard disk backed DIRECTLY by a host file. Every guest write
        /// (the FDISK partition table, the FORMAT boot sector / FATs / system files) is
        /// flushed through to the file, so the installed disk PERSISTS across
        /// <c>machine.stop</c> and full application restarts. This is the path the host
        /// uses for <c>machine.mount hdd &lt;file&gt;</c>; the <see cref="MountHardDisk(byte, byte[], string, bool)"/>
        /// byte-array overload is for in-memory / unit-test images that intentionally do
        /// NOT persist.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master = C:) or 1 (slave = D:).</param>
        /// <param name="filePath">Absolute path to the disk-image file (size a multiple of 512 bytes).</param>
        /// <param name="writeProtected">When true the file is opened read-only and guest writes are dropped.</param>
        /// <returns><c>true</c> when the drive was attached and the file mounted write-through.</returns>
        public bool MountHardDiskFile(byte unit, string filePath, bool writeProtected = false)
        {
            if (StorageManager == null || unit > 1 || string.IsNullOrEmpty(filePath))
                return false;
            if (!System.IO.File.Exists(filePath))
                return false;

            long length = new System.IO.FileInfo(filePath).Length;
            if (length < AtaDevice.SectorSize)
                return false;

            string id = HddControllerPrefix + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AtaDiskConfig config = AtaDiskConfig.FromBytes(length, model: "RETROCORE XT IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: unit);
            _ideChannel.AttachDevice(disk, unit);

            // AddController wires the StorageManager block callbacks into the drive;
            // Mount (NOT MountFromData) opens the file via the FileSystemStorageBackend,
            // whose handle flushes every WriteBlock to the file — so the mounted image
            // IS the file and the install survives a stop/restart.
            if (!AddController(id, disk)) return false;
            bool ok = StorageManager.Mount(id, 0, filePath, writeProtected);
            if (ok)
            {
                // Geometry is derived purely from the file size, so re-mounting an
                // already-partitioned file yields the same C/H/S the guest wrote with.
                _hddCylinders[unit] = config.Cylinders;
                _hddHeads[unit] = config.Heads;
                _hddSectorsPerTrack[unit] = config.SectorsPerTrack;
                _hddTotalSectors[unit] = config.TotalSectors;
                Logger.Log($"[PC/XT] XT-IDE unit {unit} mounted (file-backed, PERSISTENT): {filePath} ({length} bytes, {config.Cylinders}/{config.Heads}/{config.SectorsPerTrack} C/H/S).", Logger.LogLevel.Machine);
            }
            return ok;
        }

        /// <summary>
        /// Create a blank (zero-filled) XT-IDE hard-disk image of the given size, mount
        /// it on the primary channel, and return the backing byte array (so a host can
        /// persist it). Use this to make a fresh disk the guest can partition (FDISK)
        /// and format.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master = C:) or 1 (slave = D:).</param>
        /// <param name="megabytes">Disk size in MiB (rounded down to a whole sector).</param>
        /// <returns>The blank image bytes when created + mounted, otherwise <c>null</c>.</returns>
        public byte[]? CreateHardDiskImage(byte unit, int megabytes)
        {
            if (megabytes <= 0) return null;
            long bytes = (long)megabytes * 1024 * 1024;
            // Round down to a whole 512-byte sector.
            bytes -= bytes % AtaDevice.SectorSize;
            if (bytes < AtaDevice.SectorSize) return null;

            byte[] image = new byte[bytes];   // zero-filled = an unpartitioned blank disk
            return MountHardDisk(unit, image, $"blank-{megabytes}MB", writeProtected: false) ? image : null;
        }

        // ── HLE INT 13h fixed-disk plumbing (Approach B) ────────────────────

        // Geometry/mounted-state provider for the INT 13h servicer. Returns the
        // C/H/S + total-sector count captured at MountHardDisk time. A unit with
        // no mounted image returns false → the servicer reports "not ready".
        private bool TryGetHddGeometry(int unit, out int cylinders, out int heads, out int sectorsPerTrack, out long totalSectors)
        {
            cylinders = 0; heads = 0; sectorsPerTrack = 0; totalSectors = 0;
            if (unit < 0 || unit > 1) return false;
            if (StorageManager == null) return false;

            string id = HddControllerPrefix + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!StorageManager.IsMounted(id, 0)) return false;

            cylinders = _hddCylinders[unit];
            heads = _hddHeads[unit];
            sectorsPerTrack = _hddSectorsPerTrack[unit];
            totalSectors = _hddTotalSectors[unit];
            return totalSectors > 0;
        }

        // Read raw image bytes for a unit through the block-device manager.
        private byte[] ReadHddImage(int unit, long byteOffset, int count)
        {
            string id = HddControllerPrefix + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StorageManager!.ReadBlock(id, 0, byteOffset, count);
        }

        // Write raw image bytes for a unit through the block-device manager.
        private void WriteHddImage(int unit, long byteOffset, byte[] data)
        {
            string id = HddControllerPrefix + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            StorageManager!.WriteBlock(id, 0, byteOffset, data);
        }

        // Apply the currently-selected hard-disk boot strategy.
        //   HLE — install the synthetic option ROM (so GLaBIOS sets the BDA
        //         fixed-disk count) and wire the INT 13h software-trap so every
        //         DL>=0x80 call is serviced in C#.
        //   Rom — clear the INT 13h trap (the user-supplied XT-IDE option ROM
        //         drives the real controller) and install that ROM if resolved.
        // The synthetic ROM, once installed, stays mapped (InstallFastMemory is
        // not reversible); in rom-mode we simply leave the INT 13h trap unset so
        // its init's BDA write is the only residual effect (harmless — the real
        // option ROM also sets the count).
        private void ApplyHddBiosMode()
        {
            EnsureOptionRomWindow();

            if (_hddBiosMode == HddBiosMode.Hle)
            {
                LoadHleOptionRom();
                // Vector-0x13 software-INT trap → the C# fixed-disk servicer.
                // Floppy calls (DL<0x80) return false → fall through to GLaBIOS.
                _cpu.OnSoftwareInterrupt = vector => vector == 0x13 && _hddBios.TryServiceInt13();
            }
            else
            {
                // ROM mode: no C# INT 13h trap — the option ROM owns fixed disks.
                _cpu.OnSoftwareInterrupt = null;
                LoadXtIdeOptionRom();
            }
        }

        // Install the shared 16 KB option-ROM window at 0xD0000 exactly once. The
        // backing array persists so LoadHleOptionRom / LoadXtIdeOptionRom can swap
        // its content when the HDD-bios mode changes (re-installing a second
        // fast-memory range at the same base would be shadowed by the first).
        private void EnsureOptionRomWindow()
        {
            if (_hleOptionRomInstalled) return;
            _optionRomBacking = new byte[OptionRomWindowSize];
            _bus.InstallFastMemory(HleOptionRomBase, HleOptionRomBase + (uint)OptionRomWindowSize - 1, _optionRomBacking, isReadOnly: true, name: "XT HDD option ROM window");
            _hleOptionRomInstalled = true;
            Logger.Log($"[PC/XT] HDD option-ROM window installed at 0x{HleOptionRomBase:X5} ({OptionRomWindowSize} bytes).", Logger.LogLevel.Machine);
        }

        // Copy an image into the option-ROM window backing array, zero-padding the
        // remainder. The window is read-only on the bus but the machine owns the
        // backing array directly, so a content swap is just an Array copy.
        private void SetOptionRomContent(byte[] image)
        {
            byte[] backing = _optionRomBacking!;
            System.Array.Clear(backing, 0, backing.Length);
            int n = image.Length < backing.Length ? image.Length : backing.Length;
            System.Array.Copy(image, 0, backing, 0, n);
        }

        // Load the synthetic 2 KB HLE option ROM into the option-ROM window at
        // 0xD0000 so GLaBIOS's POST option-ROM scan runs its init (which sets the BDA
        // fixed-disk count 40:75h = 1). The init code is real 8086 machine code;
        // the actual INT 13h servicing is done by the C# software-INT trap, so
        // the ROM only needs the signature + a count-setting init stub.
        private void LoadHleOptionRom()
        {
            byte[] rom = BuildHleOptionRom();
            SetOptionRomContent(rom);
            Logger.Log($"[PC/XT] HLE INT 13h option ROM loaded at 0x{HleOptionRomBase:X5} ({HleOptionRomSize} bytes).", Logger.LogLevel.Machine);
        }

        // Offset within the synthetic option ROM where the INT 19h boot stub lives.
        // The init routine (at offset 3) hooks IVT[0x19] to ROM_segment:this offset.
        private const int HleStubOffset = 0x40;

        // Construct the synthetic option-ROM image. Layout (option-ROM spec):
        //   [0] 0x55, [1] 0xAA          — signature.
        //   [2] 0x04                    — size in 512-byte blocks (four: 2 KB).
        //   [3..] init code (FAR-CALLed by GLaBIOS at offset 3 during POST).
        //   [0x40..] the INT 19h boot stub the init hooks into IVT[0x19].
        //   then padded with zeros, and the last byte set so the 8-bit sum of all
        //   2048 bytes == 0 (the option-ROM checksum requirement — GLaBIOS skips ROMs
        //   whose byte-sum is non-zero).
        //
        // WHY the INT 19h hook is needed: the shipped GLaBIOS is built with
        // INT_19_BOOT_HD = 0 (GLABIOS.ASM line 283), so its bootstrap only IPLs
        // the floppy (drive 00h) and NEVER flips to drive 80h — even though it
        // detects the hard disk during POST (HDD_POST issues INT 13h AH=00 +
        // GET_DISK_PARAMS, which our trap services, hence the "C: [9 MB]" line).
        // A real fixed-disk option ROM solves exactly this by revectoring INT 19h
        // to its own bootstrap; we do the same. The stub prioritises the hard disk
        // and falls back to the floppy, so floppy boot still works when no HD MBR
        // is present (our INT 13h trap returns "not ready" for an unmounted unit,
        // which trips the stub's fall-back path).
        private static byte[] BuildHleOptionRom()
        {
            byte[] rom = new byte[HleOptionRomSize];
            rom[0] = 0x55;
            rom[1] = 0xAA;
            rom[2] = (byte)(HleOptionRomSize / 512); // length in 512-byte blocks

            // ── Init routine at offset 3 ────────────────────────────────────
            // Sets BDA 40:75h = 1 (one fixed disk) and hooks IVT[0x19] →
            // CS:HleStubOffset so the bootstrap's INT 19h reaches our stub.
            //   push ds / push ax
            //   ; BDA 40:75h = 1
            //   mov  ax, 0x0040 ; mov ds, ax ; mov byte [0x0075], 1
            //   ; IVT[0x19] = CS:HleStubOffset  (vector 0x19 → linear 0x64)
            //   xor  ax, ax ; mov ds, ax
            //   mov  word [0x0064], HleStubOffset
            //   mov  ax, cs ; mov word [0x0066], ax
            //   pop  ax / pop ds / retf
            int i = 3;
            rom[i++] = 0x1E;                                                  // push ds
            rom[i++] = 0x50;                                                  // push ax
            rom[i++] = 0xB8; rom[i++] = 0x40; rom[i++] = 0x00;                // mov ax, 0x0040
            rom[i++] = 0x8E; rom[i++] = 0xD8;                                 // mov ds, ax
            rom[i++] = 0xC6; rom[i++] = 0x06; rom[i++] = 0x75; rom[i++] = 0x00; rom[i++] = 0x01; // mov byte [0x0075], 1
            rom[i++] = 0x31; rom[i++] = 0xC0;                                 // xor ax, ax
            rom[i++] = 0x8E; rom[i++] = 0xD8;                                 // mov ds, ax
            rom[i++] = 0xC7; rom[i++] = 0x06; rom[i++] = 0x64; rom[i++] = 0x00; rom[i++] = (byte)HleStubOffset; rom[i++] = 0x00; // mov word [0x0064], HleStubOffset
            rom[i++] = 0x8C; rom[i++] = 0xC8;                                 // mov ax, cs
            rom[i++] = 0xA3; rom[i++] = 0x66; rom[i++] = 0x00;                // mov [0x0066], ax
            rom[i++] = 0x58;                                                  // pop ax
            rom[i++] = 0x1F;                                                  // pop ds
            rom[i++] = 0xCB;                                                  // retf

            // ── INT 19h boot stub at HleStubOffset ──────────────────────────
            // Dual-drive IPL in REAL PC/XT order: try the floppy (00h) FIRST,
            // then fall back to the hard disk (80h). Reads the MBR to 0000:7C00
            // via INT 13h (the BIOS services 00h; our C# trap services 80h),
            // checks the 0xAA55 signature at 0x7DFE (the hard disk only, as IBM's fixed-disk
            // BIOS does; see EmitTryDrive), then JMP 0000:7C00. On
            // total failure, INT 18h (resident BASIC, or the BIOS's "no boot disk" text).
            //
            // WHY floppy-first: this matches a real IBM PC/XT (A:→C:). With the
            // HD tried first, a freshly FDISK-partitioned-but-not-yet-FORMATted
            // hard disk would IPL its half-built MBR and hang at "Missing
            // operating system" — never returning to the floppy so the user
            // could run FORMAT. Floppy-first keeps the FDISK→FORMAT install
            // workflow intact: when a DOS floppy is in A: it boots; when A: is
            // empty (INT 13h returns CF=1, "not ready") it falls through to C:.
            BuildHleBootStub(rom, HleStubOffset);

            // Compute the checksum byte so the 8-bit sum of all 512 bytes is zero.
            int sum = 0;
            for (int b = 0; b < HleOptionRomSize - 1; b++)
            {
                sum += rom[b];
            }
            rom[HleOptionRomSize - 1] = (byte)((0x100 - (sum & 0xFF)) & 0xFF);
            return rom;
        }

        // Emit the INT 19h boot stub into rom at the given offset. The stub tries
        // drive 0x00 (floppy A:) FIRST, then drive 0x80 (hard disk C:) — the real
        // PC/XT A:→C: boot order. In each case: reset (AH=0), read sector 1 of
        // cyl 0 head 0 to ES:BX=0000:7C00 (AX=0201h), verify 0xAA55 at 0:7DFE, and
        // far-jump to 0000:7C00. The forward conditional jumps target the "next
        // drive" / "fail" labels; their rel8 displacements are computed here.
        private static void BuildHleBootStub(byte[] rom, int start)
        {
            int i = start;

            // Common preamble.
            rom[i++] = 0xFB;                                  // sti
            rom[i++] = 0xFC;                                  // cld
            rom[i++] = 0x31; rom[i++] = 0xC9;                 // xor cx, cx
            rom[i++] = 0x8E; rom[i++] = 0xD9;                 // mov ds, cx (DS=0)
            rom[i++] = 0x8E; rom[i++] = 0xC1;                 // mov es, cx (ES=0)

            // The "try one drive" sequence is emitted twice (drive 0x00 FLOPPY
            // first, then drive 0x80 HARD DISK). Each emits its own three forward
            // jumps to a shared target (the fall-back label for the first block,
            // the fail label for the second). We compute the target after laying
            // out both blocks.

            // --- Drive 0x00 (floppy A:) block --- (jumps target tryHdLabel)
            int driveFd = EmitTryDrive(rom, ref i, 0x00, out int fdJc1, out int fdJc2, out int fdJne);

            int tryHdLabel = i;
            // Patch the floppy block's three forward jumps to tryHdLabel: when the
            // floppy reset fails (CF), the read fails (CF), or the 0xAA55 signature
            // is absent (JNE), fall through and try the hard disk.
            PatchRel8(rom, fdJc1, tryHdLabel);
            PatchRel8(rom, fdJc2, tryHdLabel);
            if (fdJne >= 0) PatchRel8(rom, fdJne, tryHdLabel);

            // --- Drive 0x80 (hard disk C:) block --- (jumps target failLabel)
            int driveHd = EmitTryDrive(rom, ref i, 0x80, out int hdJc1, out int hdJc2, out int hdJne);

            int failLabel = i;
            PatchRel8(rom, hdJc1, failLabel);
            PatchRel8(rom, hdJc2, failLabel);
            PatchRel8(rom, hdJne, failLabel);

            // Boot failed: INT 18h, as IBM's own fixed-disk BIOS does ("UNABLE TO IPL FROM
            // THE DISKETTE OR FIXED DISK ... INT 18H ; RESIDENT BASIC", XT Technical Reference
            // 1983, Fixed Disk BIOS listing, BOOT_STRAP). An INT 19h hook must not return:
            // IBM's POST of 11/08/82 has nothing sensible after its INT 19h, and the CPU ran
            // off into the vector table when this stub ended in IRET (found 2026-11-20).
            // GLaBIOS's INT 18h handler prints its own "no boot disk" text.
            rom[i++] = 0xCD; rom[i++] = 0x18;                 // int 18h (boot failed)

            _ = driveHd; _ = driveFd; // (labels reserved for readability/debug)
        }

        // Emit one "reset + read MBR + verify signature + jmp 0:7C00" sequence for
        // the given drive number. The three forward conditional jumps (JC after
        // reset, JC after read, JNE after the signature compare) are emitted with a
        // placeholder rel8 of 0; their byte positions are returned so the caller
        // can patch them to the right target. Returns the sequence start offset.
        private static int EmitTryDrive(byte[] rom, ref int i, byte drive, out int jc1, out int jc2, out int jne)
        {
            int seqStart = i;

            // mov dl, drive ; mov ah, 0 ; int 13h ; jc <target>
            rom[i++] = 0xB2; rom[i++] = drive;               // mov dl, drive
            rom[i++] = 0xB4; rom[i++] = 0x00;                // mov ah, 0
            rom[i++] = 0xCD; rom[i++] = 0x13;                // int 13h (reset)
            rom[i++] = 0x72; jc1 = i; rom[i++] = 0x00;       // jc target (rel8 patched later)

            // mov ax,0201h ; mov bx,7C00h ; mov cx,0001h ; mov dh,0 ; mov dl,drive
            rom[i++] = 0xB8; rom[i++] = 0x01; rom[i++] = 0x02; // mov ax, 0201h
            rom[i++] = 0xBB; rom[i++] = 0x00; rom[i++] = 0x7C; // mov bx, 7C00h
            rom[i++] = 0xB9; rom[i++] = 0x01; rom[i++] = 0x00; // mov cx, 0001h
            rom[i++] = 0xB6; rom[i++] = 0x00;                // mov dh, 0
            rom[i++] = 0xB2; rom[i++] = drive;               // mov dl, drive
            rom[i++] = 0xCD; rom[i++] = 0x13;                // int 13h (read)
            rom[i++] = 0x72; jc2 = i; rom[i++] = 0x00;       // jc target

            // Only the fixed disk's sector is tested for 0AA55h. IBM PC XT Technical Reference
            // (April 1983), Fixed Disk BIOS listing, BOOT_STRAP: a diskette read that works
            // goes straight to "IPL WAS SUCCESSFUL" (JMP BOOT_LOCN); the 0AA55H compare ("TEST
            // FOR GENERIC BOOT BLOCK") follows the fixed-disk read only. The system BIOS's
            // INT 19h (05/09/86, F000:E6F2) does not test it either. CP/M-86 1.10's boot
            // sectors carry no such mark, and with the test here they fell to ROM BASIC.
            if (drive < 0x80)
            {
                jne = -1;
                rom[i++] = 0xEA; rom[i++] = 0x00; rom[i++] = 0x7C; rom[i++] = 0x00; rom[i++] = 0x00; // jmp 0000:7C00
                return seqStart;
            }

            // cmp word [7DFE], 0AA55h ; jne <target>
            rom[i++] = 0x81; rom[i++] = 0x3E; rom[i++] = 0xFE; rom[i++] = 0x7D; rom[i++] = 0x55; rom[i++] = 0xAA; // cmp word [7DFE], 0AA55h
            rom[i++] = 0x75; jne = i; rom[i++] = 0x00;       // jne target

            // jmp 0000:7C00 (far) — boot!
            rom[i++] = 0xEA; rom[i++] = 0x00; rom[i++] = 0x7C; rom[i++] = 0x00; rom[i++] = 0x00; // jmp 0000:7C00

            return seqStart;
        }

        // Patch an already-emitted rel8 conditional jump (byte at jumpOperandPos
        // holds the rel8) so it branches to absoluteTarget. rel8 = target - (operand
        // position + 1), the offset relative to the byte AFTER the rel8 operand.
        private static void PatchRel8(byte[] rom, int jumpOperandPos, int absoluteTarget)
        {
            int rel = absoluteTarget - (jumpOperandPos + 1);
            rom[jumpOperandPos] = (byte)rel;
        }

        // ROM mode (Approach A): load the user-supplied XT-IDE option ROM (resolved
        // via RomManager, slot "xtide") into the option-ROM window at 0xD0000 so
        // GLaBIOS's POST scan runs its init, which then drives the real XtIdeAdapter
        // at 0x300. If the slot is unresolved we zero the window (no signature → no
        // boot) and log a clear warning. Any image larger than the 16 KB window is
        // truncated (no real XT-IDE BIOS exceeds 16 KB).
        private void LoadXtIdeOptionRom()
        {
            byte[] xtide = Array.Empty<byte>();
            System.Collections.Generic.IReadOnlyList<RomSlotResult> report = RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (r.IsSatisfied && string.Equals(r.Slot, "xtide", StringComparison.OrdinalIgnoreCase))
                {
                    xtide = r.Data;
                    break;
                }
            }

            if (xtide == null || xtide.Length == 0)
            {
                // No image: blank the window so GLaBIOS finds no 0x55,0xAA signature
                // there (so the stale HLE image, if previously loaded, cannot boot).
                SetOptionRomContent(Array.Empty<byte>());
                Logger.Log("[PC/XT] --hdd-bios=rom selected but no XT-IDE option ROM ('xtide' slot) resolved — hard disk will NOT boot. Supply an XT-IDE option ROM built for port 0x300.", Logger.LogLevel.Warning);
                return;
            }

            SetOptionRomContent(xtide);
            Logger.Log($"[PC/XT] XT-IDE option ROM loaded at 0x{HleOptionRomBase:X5} ({xtide.Length} bytes).", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        public override bool TryLoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;

            if (path.EndsWith(".img", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".ima", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase))
            {
                return LoadFloppyDisk(0, path);
            }
            return false;
        }

        // ── IConfigurableMachine ────────────────────────────────────────────

        /// <summary>
        /// Forward command-line arguments to the machine. Supported:
        /// <para>
        /// - <c>--rom:bios=PATH</c> — override the BIOS slot with a specific file, then re-resolve.
        /// - <c>--bios=PATH</c> — alias for the BIOS override.
        /// - <c>--floppy=PATH</c> / <c>--disk=PATH</c> — mount a floppy in drive A:.
        /// - <c>--bios=ibm-1986-05|ibm-1986-01|ibm-1982|glabios|turbo-xt|own</c> — the system BIOS (default ibm-1986-05; PcXtMachine.Bios.cs); <c>--bios=PATH</c> loads that file as the own BIOS.
        /// - <c>--video=mda</c> / <c>--video=cga</c> — the older display setting, now a change to the card list: the MDA or CGA card goes in place of the other one, or in the first free slot.
        /// - <c>--hdd-bios=hle</c> — service hard-disk INT 13h in C# via a synthetic option ROM (default).
        /// - <c>--hdd-bios=rom</c> — drive the XT-IDE controller with a user-supplied XT-IDE option ROM (slot 'xtide').
        /// </para>
        /// </summary>
        /// <param name="args">Command-line arguments.</param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            bool romChanged = false;
            bool hddBiosChanged = false;
            // The older card settings of an old .ini line or saved setting (only --video= here).
            System.Collections.Generic.Dictionary<string, string>? oldCardSettings = null;
            // The card list arguments (--isaN=..., the same as on the PC/AT; PcFamilyMachineBase)
            // and the host network the cards' frames go to (--net=, --net-device=).
            System.Collections.Generic.List<string>? cardArgs = null;
            bool netSeen = false;
            string netMode = string.Empty;
            string netDevice = string.Empty;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (IsaCardSetup.IsSetupArg(a))
                {
                    cardArgs ??= new System.Collections.Generic.List<string>();
                    cardArgs.Add(a);
                }
                else if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryRead(a, ref netMode, ref netDevice))
                {
                    netSeen = true;
                }
                else if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryReadCard(a, Ethernet))
                {
                    // Which card the network options are for; used below, when the cards are fitted.
                }
                else if (a.StartsWith("--rom:", StringComparison.OrdinalIgnoreCase))
                {
                    // Generic per-slot ROM override: --rom:<slot>=PATH (e.g. --rom:bios=...,
                    // --rom:xtide=... for the XT-IDE option ROM in rom-mode). The slot name is
                    // the text between "--rom:" and "=", matched case-insensitively against the
                    // machine's [MachineRom] slots when RomManager re-resolves.
                    int eq = a.IndexOf('=');
                    if (eq > "--rom:".Length)
                    {
                        string slot = a.Substring("--rom:".Length, eq - "--rom:".Length).Trim();
                        string path = a.Substring(eq + 1).Trim();
                        if (slot.Length > 0 && path.Length > 0) { _romOverrides[slot] = path; romChanged = true; }
                    }
                }
                else if (a.StartsWith("--bios=", StringComparison.OrdinalIgnoreCase))
                {
                    // A BIOS choice (--bios=ibm-1986-05, glabios, ...; PcXtMachine.Bios.cs), or
                    // the older form --bios=PATH, which becomes the own BIOS from that file.
                    string value = a.Substring("--bios=".Length).Trim();
                    if (value.Length > 0 && SetBiosChoice(value)) romChanged = true;
                }
                else if (a.StartsWith("--floppy=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--floppy=".Length).Trim();
                    if (System.IO.File.Exists(path)) LoadFloppyDisk(0, path);
                }
                else if (a.StartsWith("--disk=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--disk=".Length).Trim();
                    if (System.IO.File.Exists(path)) LoadFloppyDisk(0, path);
                }
                else if (a.StartsWith("--video=", StringComparison.OrdinalIgnoreCase))
                {
                    // The older video setting (before the display cards, 2026-11-20): now a
                    // change to the card list (ApplyOldSettings).
                    oldCardSettings ??= new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    oldCardSettings[OldVideoSetting] = a.Substring("--video=".Length).Trim();
                }
                else if (a.StartsWith("--storage=", StringComparison.OrdinalIgnoreCase))
                {
                    // --storage=ram|memory|ephemeral → scratch (writes discarded);
                    // --storage=disk|file|persistent → write-through (default).
                    string mode = a.Substring("--storage=".Length).Trim();
                    if (string.Equals(mode, "ram", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mode, "memory", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mode, "ephemeral", StringComparison.OrdinalIgnoreCase))
                        _ephemeralStorage = true;
                    else if (string.Equals(mode, "disk", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mode, "file", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mode, "persistent", StringComparison.OrdinalIgnoreCase))
                        _ephemeralStorage = false;
                }
                else if (a.StartsWith("--hdd-bios=", StringComparison.OrdinalIgnoreCase))
                {
                    string mode = a.Substring("--hdd-bios=".Length).Trim();
                    HddBiosMode requested = _hddBiosMode;
                    if (string.Equals(mode, "rom", StringComparison.OrdinalIgnoreCase))
                        requested = HddBiosMode.Rom;
                    else if (string.Equals(mode, "hle", StringComparison.OrdinalIgnoreCase))
                        requested = HddBiosMode.Hle;

                    if (requested != _hddBiosMode)
                    {
                        _hddBiosMode = requested;
                        hddBiosChanged = true;
                    }
                }
            }

            bool cardsChanged = (cardArgs != null || oldCardSettings != null)
                && ApplyCardArgs(cardArgs ?? new System.Collections.Generic.List<string>(), oldCardSettings, null);
            if (netSeen)
            {
                Ethernet.ApplyHostNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);

            // The modems' phone book (modem-phonebook), read at each call the modems place.
            ApplyModemPhoneBook(args);

            // When the display cards change, the display switches follow them (ActiveAdapter);
            // the BIOS reads them again at the next POST.
            if (cardsChanged)
            {
                ApplyVideoDipSwitches();
            }

            // Re-resolve the ROM slots FIRST (before applying the HDD-bios mode) so a
            // --rom:xtide= override is reflected in RomReport by the time
            // InstallXtIdeOptionRom (called from ApplyHddBiosMode in rom-mode) reads it.
            if (romChanged) ResolveAndInstallBios();

            // On a hard-disk-bios mode change, re-apply the strategy (install/clear
            // the synthetic ROM + the INT 13h software-trap appropriately).
            if (hddBiosChanged)
            {
                ApplyHddBiosMode();
            }

            // Any of these changes re-runs POST so the BIOS reads the new configuration
            // (BIOS image / display cards and their switches / HDD-bios mode).
            if (romChanged || hddBiosChanged || cardsChanged)
            {
                Reset();
            }
        }

        // ── IInputMachine (host key → XT scan code) ─────────────────────────

        /// <summary>
        /// Host key DOWN → IBM PC/XT make code. The XT keyboard sends a make code
        /// on press and the make code OR'd with 0x80 on release.
        /// </summary>
        /// <param name="key">The host key.</param>
        void IInputMachine.KeyDown(HostKey key)
        {
            // In text-input mode TextInput synthesises Shift per character, so the
            // physical Shift key would double-apply (and the left Shift's 0x2A
            // collides with the synthetic 0x2A). Drop it here; raw mode keeps it.
            if (_textInputMode && (key == HostKey.LeftShift || key == HostKey.RightShift))
            {
                return;
            }

            // The original 83-key PC/XT keyboard has NO E0-extended set — the arrows and
            // Home/End ARE the numeric keypad (there are no separate gray keys), so the XT
            // emits the BARE keypad make code (the 2-arg overload ignores the extended flag).
            // The E0 prefix is an AT/enhanced-keyboard feature (see PcAtMachineBase).
            if (PcScanCodeSet1.TryMapHostKey(key, out byte scan))
            {
                SendKeyScanCode(scan);
            }
        }

        /// <summary>
        /// Host key UP → IBM PC/XT break code (make code | 0x80).
        /// </summary>
        /// <param name="key">The host key.</param>
        void IInputMachine.KeyUp(HostKey key)
        {
            // Symmetric to KeyDown — drop the physical Shift break in text mode.
            if (_textInputMode && (key == HostKey.LeftShift || key == HostKey.RightShift))
            {
                return;
            }

            // 83-key XT keyboard: bare keypad break codes, no E0 (see KeyDown).
            if (PcScanCodeSet1.TryMapHostKey(key, out byte scan))
            {
                SendKeyScanCode((byte)(scan | 0x80));
            }
        }

        /// <summary>
        /// Accept a layout-correct character from the host and translate it to an
        /// XT make+break pair when it maps to a printable scan code. The XT keyboard
        /// is scan-code based, not ASCII; characters that require Shift on a US
        /// layout (uppercase letters and the shifted symbols such as
        /// <c>:</c> <c>!</c> <c>?</c> <c>+</c> …) are wrapped in a left-Shift
        /// make/break pair so the BIOS sees the same key sequence a real typist
        /// would produce.
        /// </summary>
        /// <remarks>
        /// Characters with no US scan code but a Code Page 437 byte (the Nordic
        /// <c>æ ø å Æ Ø Å</c>, accented letters, box-drawing, …) are entered via the
        /// IBM BIOS ALT+numpad method (<see cref="SendAltNumpadCode"/>) — hold ALT,
        /// type the decimal CP437 code on the numeric keypad, release ALT. This works
        /// with the stock US BIOS keyboard table, no <c>KEYB</c> driver required.
        /// </remarks>
        /// <param name="c">The character typed.</param>
        void IInputMachine.TextInput(char c)
        {
            byte scan;
            bool needsShift;
            if (TryMapChar(c, out scan, out needsShift))
            {
                // Synthesise with the RIGHT Shift (make 0x36, break 0xB6), NOT the
                // left Shift. The left-Shift break code is 0x2A|0x80 = 0xAA, which is
                // ALSO the XT keyboard BAT (self-test) byte — the guest BIOS does not
                // treat that 0xAA as "Shift released", so the Shift flag would stick
                // ON and every following character would come out shifted (uppercase
                // letters, ',' -> '<', ';' -> ':', '/' -> '?'). Right Shift's break
                // 0xB6 has no such collision, so the release always registers.
                const byte shiftMake = 0x36;
                const byte shiftBreak = 0x36 | 0x80;

                if (needsShift)
                {
                    SendKeyScanCode(shiftMake);
                }
                SendKeyScanCode(scan);
                SendKeyScanCode((byte)(scan | 0x80));
                if (needsShift)
                {
                    SendKeyScanCode(shiftBreak);
                }
                return;
            }

            // Non-ASCII (no US scan code): enter the Code Page 437 byte via ALT+numpad.
            byte cp437;
            if (TryMapToCp437(c, out cp437))
            {
                SendAltNumpadCode(cp437);
            }
        }

        // Numpad make codes for digits 0-9 (XT scan-code set 1), indexed by digit.
        private static readonly byte[] NumpadDigitScanCodes =
        {
            0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49,
        };

        // Enter an arbitrary byte (0-255) with the IBM BIOS ALT+numpad method: hold
        // the left ALT (make 0x38), tap the decimal digits on the numeric keypad, then
        // release ALT (break 0xB8). The BIOS accumulates the value while ALT is held
        // and, on ALT release, places the resulting Code Page 437 byte in the keyboard
        // buffer — exactly how a user types e.g. ALT+1 4 5 for 'æ'.
        private void SendAltNumpadCode(byte value)
        {
            const byte altMake = 0x38;
            const byte altBreak = 0x38 | 0x80;

            SendKeyScanCode(altMake);

            // Emit the decimal digits most-significant first (e.g. 145 -> 1,4,5).
            int v = value;
            int hundreds = v / 100;
            int tens = (v / 10) % 10;
            int ones = v % 10;
            if (hundreds > 0)
            {
                SendKeyScanCode(NumpadDigitScanCodes[hundreds]);
                SendKeyScanCode((byte)(NumpadDigitScanCodes[hundreds] | 0x80));
            }
            if (hundreds > 0 || tens > 0)
            {
                SendKeyScanCode(NumpadDigitScanCodes[tens]);
                SendKeyScanCode((byte)(NumpadDigitScanCodes[tens] | 0x80));
            }
            SendKeyScanCode(NumpadDigitScanCodes[ones]);
            SendKeyScanCode((byte)(NumpadDigitScanCodes[ones] | 0x80));

            SendKeyScanCode(altBreak);
        }

        // Map a Unicode character to its Code Page 437 byte (Nordic + common accented
        // letters). Shared with every x86 machine — see PcScanCodeSet1.
        private static bool TryMapToCp437(char c, out byte cp437)
            => PcScanCodeSet1.TryMapToCp437(c, out cp437);

        /// <summary>
        /// Record the host input-routing mode. In text-input mode the physical
        /// Shift key is ignored (see <see cref="_textInputMode"/>) because
        /// <see cref="IInputMachine.TextInput(char)"/> emits its own Shift make/break
        /// per character; in raw mode the physical Shift flows through normally.
        /// </summary>
        /// <param name="textInputActive">
        /// <see langword="true"/> when the host is in text-input mode.
        /// </param>
        void IInputMachine.SetTextInputMode(bool textInputActive)
        {
            _textInputMode = textInputActive;
        }

        // ── XT keyboard scan-code delivery ──────────────────────────────────
        //
        // The keyboard sends a scan code bit by bit into a shift register on the system board
        // (Technical Reference, March 1986, drawing on page 4-5). When all bits are in, the code stands
        // in port A and IRQ1 is raised. The data line is then held low, and the keyboard keeps the codes
        // that follow in its own buffer until the BIOS pulses port 61h bit 7. Reading port 60h clears
        // nothing; that is how the keyboard controller of the PC/AT works.
        //
        // Three states: Ready, CodeWaiting (a code stands in port A) and Sending (the time after a clear
        // in which no new code can be complete yet). A key of the host counts as the moment its code is
        // complete, so with the line ready it goes to port A at once.

        /// <summary>Raised for each XT scan code actually clocked into the keyboard port (diagnostic).</summary>
        /// <param name="scanCode">The make or break code delivered to Port A.</param>
        public delegate void ScanCodeDeliveredHandler(byte scanCode);

        /// <summary>Fires when a scan code is delivered to the hardware — for keyboard diagnostics/tests.</summary>
        public event ScanCodeDeliveredHandler? OnScanCodeDelivered;

        /// <summary>
        /// Send an IBM PC/XT scan code. With the line ready it goes straight to port A. Else it waits in
        /// the buffer of the keyboard, behind the codes already there, and comes <see cref="KbSendTimeUs"/>
        /// after the clear of the code in front of it.
        /// </summary>
        /// <param name="scanCode">The IBM PC/XT scan code (make or break).</param>
        public void SendKeyScanCode(byte scanCode)
        {
            if (_kbClockLow || _kbLine != KeyboardLine.Ready)
            {
                if (_kbClockLow && _kbLine == KeyboardLine.Ready)
                {
                    // No sending while the system holds the clock line low (page 4-32).
                    _kbLine = KeyboardLine.Sending;
                    _kbSendTimeLeftUs = KbSendTimeUs;
                }

                if (_kbQueueCount < KbQueueSize)
                {
                    _kbQueue[_kbQueueHead] = scanCode;
                    _kbQueueHead = (_kbQueueHead + 1) & (KbQueueSize - 1);
                    _kbQueueCount++;
                }
                return;
            }
            PresentScanCode(scanCode);
        }

        // Clock a scan code into Port A and raise IRQ1. It stays latched (IRQ1 high)
        // until the BIOS acknowledges via the port-61h bit-7 strobe.
        private void PresentScanCode(byte scanCode)
        {
            OnScanCodeDelivered?.Invoke(scanCode);
            _ppi.SetPortAInput(scanCode);
            _kbLine = KeyboardLine.CodeWaiting;
            _pic.SetIRQ(1, true);
        }

        // Per-CPU-cycle XT keyboard timing — the clock-LOW reset countdown, the BAT
        // (0xAA) delay, and the time a scan code takes on the line. Kept cheap; invoked
        // once per instruction from Run.
        private void ServiceKeyboardTiming(int cycles)
        {
            double elapsedUs = cycles * CpuCycleTimeUs;
            if (_kbClockLow)
            {
                _kbLowTimeUs += elapsedUs;
            }

            if (_kbResetPending)
            {
                _kbResetDelayUs -= elapsedUs;
                if (_kbResetDelayUs <= 0.0)
                {
                    _kbResetPending = false;
                    _kbResetDelayUs = 0.0;
                    // Keyboard self-test passed → 0xAA.
                    SendKeyScanCode(0xAA);
                }
            }

            if (_kbLine == KeyboardLine.Sending)
            {
                if (_kbClockLow)
                {
                    // The system holds the clock line low: the keyboard cannot send (page 4-32). It
                    // starts from the first bit when the line is high again.
                    _kbSendTimeLeftUs = KbSendTimeUs;
                    return;
                }

                _kbSendTimeLeftUs -= elapsedUs;
                if (_kbSendTimeLeftUs > 0.0) return;
                if (_kbQueueCount == 0)
                {
                    _kbLine = KeyboardLine.Ready;
                    return;
                }

                byte next = _kbQueue[_kbQueueTail];
                _kbQueueTail = (_kbQueueTail + 1) & (KbQueueSize - 1);
                _kbQueueCount--;
                PresentScanCode(next);
            }
        }

        // Printable char → set-1 make code + whether Shift is required. Shared.
        private static bool TryMapChar(char c, out byte scanCode, out bool needsShift)
            => PcScanCodeSet1.TryMapChar(c, out scanCode, out needsShift);

        // ── Lifecycle ───────────────────────────────────────────────────────

        // ── ISA slots (PcFamilyMachineBase) ────────────────────────────────

        /// <summary>
        /// The cards a new machine has (Ronny's decisions D6 of 2026-11-18 and of 2026-11-16):
        /// the CGA card in slot 1, a parallel printer adapter in slot 5 (378h, IRQ 7, as on the
        /// PC/AT), and the NE1000 network card in slot 6 at 320h on IRQ 3 (300h is the XT-IDE
        /// adapter's, and no serial card is fitted, so IRQ 3 is free).
        /// </summary>
        protected override string[] DefaultCardLines => s_defaultCardLines;

        private static readonly string[] s_defaultCardLines =
        {
            "--isa1=" + CgaDisplayAdapterCard.CardId,
            "--isa5=parallel",
            "--isa6=ne1000,io=320,irq=3",
        };

        // The older setting the card list replaces: video=mda|cga picked the display before the
        // display chips were cards (2026-11-20).
        private const string OldVideoSetting = "video";

        // The network settings are each network card's own now; the machine's one set of them is
        // still read, and given to the cards, from older saved settings.
        private static readonly string[] s_optionsCoveredByCards = { OldVideoSetting, "net", "net-device", "net-card", "net-forward" };

        /// <inheritdoc/>
        public override System.Collections.Generic.IReadOnlyList<string> OptionsCoveredByCards => s_optionsCoveredByCards;

        /// <inheritdoc/>
        /// <remarks>
        /// <c>video=mda</c> or <c>video=cga</c>, the display setting from before the display chips
        /// were cards: that card goes in the slot of the other display card, or in the first
        /// free slot when the list has none; a list that has it already is kept. Any other value
        /// is left out and named.
        /// </remarks>
        public override System.Collections.Generic.List<string> ApplyOldSettings(IsaCardSetup setup, System.Collections.Generic.IReadOnlyDictionary<string, string> settings)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            System.Collections.Generic.List<string> left = new System.Collections.Generic.List<string>();
            setup.TakeMachineNetwork(settings, CardCatalogue, left);
            if (!settings.TryGetValue(OldVideoSetting, out string? value) || value == null) return left;
            string wanted;
            string other;
            if (string.Equals(value, "mda", StringComparison.OrdinalIgnoreCase)) { wanted = MdaDisplayAdapterCard.CardId; other = CgaDisplayAdapterCard.CardId; }
            else if (string.Equals(value, "cga", StringComparison.OrdinalIgnoreCase)) { wanted = CgaDisplayAdapterCard.CardId; other = MdaDisplayAdapterCard.CardId; }
            else
            {
                left.Add("video=" + value + " is not a display card (mda or cga); the card list is left as it is.");
                return left;
            }
            setup.ForgetMoves();
            int otherSlot = 0;
            for (int s = 1; s <= setup.SlotCount; s++)
            {
                if (string.Equals(setup.CardIn(s), wanted, StringComparison.OrdinalIgnoreCase)) return left;
                if (otherSlot == 0 && string.Equals(setup.CardIn(s), other, StringComparison.OrdinalIgnoreCase)) otherSlot = s;
            }
            if (otherSlot > 0)
            {
                setup.SetCard(otherSlot, wanted);
                return left;
            }
            IsaCardInfo? info = CardCatalogue.Find(wanted);
            int free = info == null ? 0 : setup.FindFreeSlot(info);
            if (free > 0) setup.SetCard(free, wanted);
            else left.Add("video=" + value + ": no free slot for the " + wanted + " card.");
            return left;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The XT has one 8259: slot pins IRQ 2 to IRQ 7 go to its inputs 2 to 7 (IBM 5160
        /// Technical Reference, I/O Channel).
        /// </remarks>
        protected override void DriveSlotIrqLine(int line, bool level)
        {
            if (line < 2 || line > 7)
            {
                throw new ArgumentOutOfRangeException(nameof(line), line, "No XT slot pin carries IRQ " + line + ".");
            }
            _pic.SetIRQ(line, level);
        }

        /// <inheritdoc/>
        protected override void AttachSlotDma(int channel, IDmaPeripheral device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (channel < 1 || channel > 3 || channel == 2)
            {
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    "A card can take DMA channel 1 or 3; channel 0 is the memory refresh and channel 2 the board's floppy controller.");
            }
            if (_dmaPeripherals[channel] != null)
            {
                throw new InvalidOperationException($"DMA channel {channel} already has a device.");
            }
            _dmaPeripherals[channel] = device;
        }

        /// <inheritdoc/>
        protected override void DetachSlotDma(int channel)
        {
            if (channel == 1 || channel == 3)
            {
                _dma.SetDREQ(channel, false);
                _dmaPeripherals[channel] = null;
            }
        }

        /// <inheritdoc/>
        protected override void SetSlotDmaRequest(int channel, bool level) => _dma.SetDREQ(channel, level);

        /// <inheritdoc/>
        protected override void AddSlotSound(ISoundChip chip) => _mixer.AddChip(chip);

        /// <inheritdoc/>
        protected override void RemoveSlotSound(ISoundChip chip) => _mixer.RemoveChip(chip);

        /// <summary>
        /// Reset the machine: reset the CPU (which comes up fetching from the x86
        /// reset vector 0xFFFF0 = CS:IP F000:FFF0), and clear the XT keyboard
        /// controller state. RAM and ROM contents are preserved, and time goes on.
        /// </summary>
        public override void Reset()
        {
            _cpu.Reset();

            // Clear XT keyboard controller state.
            _kbClockLow = false;
            _kbLowTimeUs = 0.0;
            _kbResetPending = false;
            _kbResetDelayUs = 0.0;
            _kbLine = KeyboardLine.Ready;
            _kbSendTimeLeftUs = 0.0;
            _kbQueueHead = 0;
            _kbQueueTail = 0;
            _kbQueueCount = 0;

            RunState = MachineRunState.Stopped;

            Logger.Log(
                $"[PC/XT] Reset — CS:IP={_cpu.Registers.State.CS:X4}:{_cpu.Registers.State.IP:X4} (linear 0x{_cpu.LinearPC:X5}); BIOS at 0x{_biosStart:X5}-0x{_biosEnd:X5}.",
                Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Run up to <paramref name="maxInstructions"/> 8086 instructions. Each
        /// instruction advances the device scheduler one CPU tick (HARD RULE #0 —
        /// the scheduler owns the chip Tick), pulses the event-driven DMA channel-0
        /// DRAM-refresh counter, and services the XT keyboard timing. Bails early
        /// when <see cref="MachineBase.Stop"/> is requested or the CPU halts (HLT).
        /// </summary>
        /// <param name="maxInstructions">Upper bound on retired instructions this invocation.</param>
        /// <returns>The number of instructions actually retired.</returns>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu)) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // The chips move by CPU cycles, as on the PC/AT: each instruction costs
                        // its clock count, and the scheduler, whose base rate is the CPU clock,
                        // advances by exactly that many ticks, so every chip sees elapsed time =
                        // cycles / CPU clock. IBM's own XT BIOS needs this: its timer check
                        // (8253 TIMER CHECKOUT, XT Technical Reference 1983, BIOS listing) waits
                        // 22 LOOPs for timer 0 to count 16h and interrupt; with one tick per
                        // instruction the timer ran about 14 times too slow and the BIOS stopped
                        // with error 101. The host budgets each frame in CPU cycles
                        // (EmulationEngine.RunOneFrameOfCycles), which is why this loop used to
                        // tick once per instruction and no longer has to.
                        int cycles = _cpu.ExecuteOne();

                        // The debugger stopped the CPU: at a breakpoint in front
                        // of an instruction, where nothing ran and cycles is 0, or right after the
                        // instruction that hit a data breakpoint. The chips get what it took and the
                        // run ends here, as in MachineBase.RunScheduled.
                        if (_cpu.StopMode != RetroCore.CPU.Base.StopMode.NONE)
                        {
                            DeviceScheduler!.ProcessTicks(cycles);
                            ServiceKeyboardTiming(cycles);
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        // A halted CPU still lets time pass (one clock per step) so the timer
                        // can wake it.
                        if (cycles < 1) cycles = 1;

                        // Scheduler owns peripheral timing — including the DMA controller,
                        // which is registered last so it is still clocked after every other
                        // device. Xt8086SchedulerPacingTests guards the rate.
                        DeviceScheduler!.ProcessTicks(cycles);

                        // XT keyboard controller timing (clock-LOW reset + BAT delay), by the
                        // same clocks.
                        ServiceKeyboardTiming(cycles);

                        // Count whole instructions only. A REP string instruction runs one repetition
                        // per ExecuteOne call so the chips move on and an interrupt can come between two
                        // repetitions (80386 PRM, REP); until it is finished the CPU sits on it with
                        // RepContinuing set, and the call that finishes it counts once. Counting every
                        // call made a long string eat the instruction budget (2026-11-20).
                        if (!_cpu.Registers.State.RepContinuing)
                        {
                            executed++;
                        }

                        // HLT handling. A halted CPU with interrupts enabled is the
                        // normal idle loop (STI; HLT) — keep running so the scheduler
                        // ticks the PIT and the timer IRQ wakes the CPU (the CPU's
                        // ExecuteOne services the pending IRQ and clears Halted). Only
                        // a halt with interrupts disabled (CLI; HLT) is a genuine
                        // dead-stop that nothing but reset/NMI can wake — end the run.
                        if (_cpu.Registers.State.Halted && !_cpu.Registers.State.IF)
                        {
                            EnterHalted("HLT (interrupts disabled)");
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
                // Writes the network card addresses made for this machine to their file (the
                // framework looks at most once per autosave interval).
                ServiceNonVolatileMemory(executed);
            }
            return executed;
        }

        // A throwaway scheduler tick handed to the event-driven DMA each cycle. The
        // 8237A only uses the tick for its internal refresh counter; the exact
        // nanosecond stamp does not matter, so a default tick is fine.
        private static readonly RetroCore.Abstractions.Scheduling.SchedulerTick DmaTick =
            new RetroCore.Abstractions.Scheduling.SchedulerTick(0, 0);

        // States of the serial line from the keyboard to port A.
        private enum KeyboardLine
        {
            Ready,
            CodeWaiting,
            Sending,
        }
    }
}
