//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Mostek;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Sun.Sun4mBus;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.SPARC;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /*
        The microSPARC-I (TI TMS390S10) board of the SPARCstation LX (Sun 4/30) and the SPARCclassic,
        run from the real Sun boot PROM. Separate from Sun4mMachine, which runs OpenBIOS on the SS-5 layout.

        ── Authorities ──
          SPARCclassic Engine OEM Technical Manual 801-3137-10:
            Part One, Figures 6-2 to 6-4 (pages 7-7 to 7-9) - the physical address map below.
            Part Two (TMS390S10 microSPARC Reference Guide, Revision 02 of 15 December 1992):
              Table 10.1  error summary (which fault sets what, and which trap it takes)
              Table 11.1  the ASIs the processor decodes
              Table 4.22  boot mode (done by MicroSparcMmu)
          SPARC V8 manual, reset: PC 0, nPC 4, S 1, ET 0 (done by SPARCCpu.Reset).

        ── Physical map (Part One, Figures 6-2, 6-3, 6-4) ──
            0x00000000  on-card main memory
            0x10000000  SBus and I/O MMU control space
            0x70000000  boot PROM (SBus slot 4)
            0x71000000  keyboard / mouse SCC        0x71100000  serial ports A and B SCC
            0x71200000  NVRAM and clock             0x71400000  floppy controller (82077)
            0x71800000  SLAVIO configuration        0x71900000  auxiliary I
            0x71910000  auxiliary II                0x71A00000  diagnostic message
            0x71B00000  modem                       0x71D00000  processor counter
            0x71D10000  system counter              0x71E00000  processor interrupts
            0x71E10000  system interrupts           0x71F00000  system control / status
            0x78400000  DMA2 (ESP port registers at +0x00, Ethernet at +0x10)
            0x78800000  ESP SCSI                    0x78C00000  LANCE Ethernet
            0x7C800000  DMA2 parallel port
          SPARCclassic: slot 2 is unused and slot 3 holds the CG3 (Figure 6-2); see Sun4mClassicMachine.
          LX:
          0x50000000  SBus slot 2: the on-board DBRI. Its ID code (the chip's 48 bytes of FCode) at
                      +0x1000, its registers (REG0 first) at +0x10000. Both offsets are lx.bin's
                      own (dbri-prom-pa 0x1000 and dbri-regs-pa 0x10000 in the slot 2 FCode), and
                      the register one was measured: after the SBus probe the PROM writes
                      0x00000001 (R, soft reset) to PA 0x50010000.
          0x60000000  SBus slot 3: the on-board GX (cgsix), Bt458 RAMDAC at +0x200000, FHC and
                      THC at +0x300000, FBC and TEC at +0x700000, frame buffer at +0x800000
          lx.bin carries the cgsix FCode driver itself (card name SUNW,501-1672, "Testing cgsix",
          with dac-map, fhc-thc-map, fbc-map and fb-map), so slot 3 has no FCode PROM of its own.
          The slot was found by measurement: with slot 2 left out of sbus-probe-list, the PROM's
          probe of slot 3 writes THC + 0x094 at PA 0x60301094. The offsets inside the slot are the
          cgsix layout the TurboGX+ card's FCode gives (see Sun4cMachine), which the THC write
          above agrees with.

        ── ASIs (Table 11.1; "only the least significant 6 bits of the ASI are decoded") ──
            0x03 flush / probe   0x04 MMU registers   0x06 MMU diagnostics (TLB entries)
            0x08..0x0B user / supervisor instruction and data, through the MMU
            0x0C..0x0F instruction / data cache tags and data
            0x20 MMU bypass, PA[30:0] = VA[30:0]
            0x36 / 0x37 instruction / data cache flash clear   0x39 data cache diagnostics
          Every other ASI is unassigned or reserved, which is a control space error.

        ── Not modelled, each a known gap that fails loudly or is listed here ──
          - The data cache internal registers (ASI 0x39) throw. The caches themselves are modelled:
            the MMU sorts each memory access into a bus space by cacheability, and
            MicroSparcMemorySystem does the lookups, the fills and the write-through (chapters 5, 6).
            A DMA write or a table walk write to a line a cache holds throws: the guide does not
            say what it does to the line.
          - SBus write timeouts and error acknowledges are recorded in the AFSR and AFAR and raise
            the level 15 module error (Table 10.1). ASSUMPTION: the level stays up until a read of
            the AFSR clears it (BUGS.md). Error acknowledges come only from a device that declares
            access widths (the DMA2 Ethernet registers); no other slave refuses an access.
          - A floppy drive (the 82077 controller is there), parallel port DMA and the pins of a device on the port, and the IOMMU sharing the TLB.
          - LX: the GX interrupt, and the 4 MB of video memory the GX FCode may ask for (SunCgSix holds 1 MB).
          - LANCE DMA beyond what the E-cache rules say: the LANCE's holds, half-word reads and
            writes go through the DMA2 Ethernet channel (E_CSR, the E-cache, the interrupt gate,
            e_reset). After a DMA2 error (E_ERR_PEND) the LANCE times out (MERR) at once, not
            after its 25.6 us.
          - Factory settings in a new NVRAM: it starts blank apart from the IDPROM, so at the first
            power-on the PROM writes its defaults ("Incorrect configuration checksum") and the console
            is the keyboard and the GX. From then on the NVRAM keeps what is in it.
    */

    /// <summary>
    /// The board of the SPARCstation LX and the SPARCclassic: a microSPARC-I with its own MMU, the 89C100 and
    /// 89C105, and an SBus whose on-board cards make the model.
    /// </summary>
    /// <remarks>
    /// <see cref="Sun4mLxMachine"/> and <see cref="Sun4mClassicMachine"/> plug their own cards. The CPU starts at
    /// physical address 0 with the MMU in boot mode, so instruction fetches go to the PROM at
    /// <c>0x70000000</c> (TMS390S10 guide Table 4.22) until the PROM turns the MMU on.
    /// </remarks>
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Sun-4m SCSI disk images")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-4m SCSI CD-ROM images (.iso)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Sun-4m boot PROM images")]
    // Host networking for the "le" LANCE, the same two options the Sun-3 and the RISC-V machine
    // offer, read and applied by the shared HostNetworkOptions / EthernetManager code so a value
    // means the same on every machine. In an .ini startup script the net.* commands do the same
    // at run time (net.devices, net.pcap NUMBER, net.off, net.status).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        ValueLabels = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueLabels,
        ValueDescriptions = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueDescriptions,
        ValueParameters = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueParameters,
        RequiresReset = false,
        Description = "Host networking for the 'le' Ethernet (AMD Am7990 LANCE): none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + RetroCore.Machines.Base.Network.HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to — pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    // What serial port B (ttyb) is connected to: a terminal tab or a serial printer. SPARCclassic
    // Engine OEM Technical Manual (801-3137-10), Part Three, Appendix M.2, NCR89C105 (SLAVIO) Chip
    // Specification: the 89C105 holds two 85C30 serial controllers, one for the keyboard and mouse
    // and one for the general purpose tty ports (overview, p.6-25), with the TTYB control and data
    // ports in its chip-level address map (Table 6-7, p.6-24). The Sun-4m machines here all have
    // that SLAVIO serial controller.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "ttyb", Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.TtybModemOptionDescription)]
    // The modems' phone book (Nuget/TODO.md item 18): a dialled number listed here calls the host
    // and TCP port given for it; the same setting as on the PC family, read by the shared modem.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(ModemPhoneBookEntryCheck),
        Description = ModemPhoneBookOptions.Help)]
    public abstract class Sun4mMicroSparcMachine : MachineBase, IConsoleHost, IInputMachine, IPointerInputMachine, IDeferredRomMachine, IConfigurableMachine,
        IPrinterMachine, IPrinterPortMachine, IDisposable, ISparcMemoryPath
    {
        private readonly Sun4mMachineConfig _config;
        private readonly SPARCCpu _cpu;
        private readonly SystemBus.SystemBus _bus;
        private readonly MicroSparcMmu _mmu;
        private readonly Sun4mIommu _iommu;
        // The 89C105 SLAVIO and its devices, shared with the SPARCstation 4 and 5.
        private readonly Sun4mSlavio _slavio;

        // The ttyb setting (terminal or serial printer) and the printer on it.
        private readonly Z8530PrinterPorts _serialPrinters;

        // The SBus clock, which the DMA2 parallel port's transfer timing counts: half the 50 MHz
        // processor clock (microSPARC Reference Guide 9.0, sbclk = ss_clock / 2), as the counter
        // and PROM timings below use it.
        private const double SbusClockHz = 25_000_000;

        // The parallel port and ttyb, as the printer lists hand them out.
        private readonly Sun4mPrinterPorts _printers;
        private readonly SlavioIntCtl _intCtl;
        private readonly SlavioTimer _slavioTimer;
        private readonly Ncr89C105Decoder _slavioDecoder;

        // The boot PROM on the 89C105's 8-bit EBus; counts the byte cycles the CPU runs on it.
        private readonly BytewideEprom _eprom;

        // The counter/timer reads already charged as SBus wait time (SlavioTimer.RegisterReads).
        private long _chargedCounterReads;
        private readonly SlavioMisc _slavioMisc;
        private readonly MicroSparcCacheArrays _caches;
        private readonly Mostek48T08 _nvram;

        // The SCSI storage slot shared with the other Sun machines: one unit per ESP target, each a
        // disk or CD-ROM of a chosen drive model, with media through the storage manager.
        private readonly Z8530SCC _sccConsole;
        private readonly Z8530SCC _sccKeyboard;
        // The 89C100 DMA2 and the devices behind it, shared with the SPARCstation 4 and 5.
        private readonly Sun4mDma2 _dma2;
        private readonly SunESPBoard _esp;
        private readonly SunLance _lance;
        private readonly Dma2EthernetChannel _enet;
        private readonly Dma2ParallelPort _parallel;
        private readonly Intel82077AA _fdc;
        // The SBus and the cards the model plugged into it.
        private readonly Sun4mSbus _sbus;
        private readonly byte[]?[] _dramBanks;
        private readonly MicroSparcMemoryDataBus _dataBus;
        private readonly MicroSparcMemorySystem _memory;
        private readonly byte[] _promData;
        // The mappers of the four memory bus spaces, asked only whether their access event is on.
        private readonly SystemBus.MemoryMapper _fetchMapper;
        private readonly SystemBus.MemoryMapper _fetchCachedMapper;
        private readonly SystemBus.MemoryMapper _dataMapper;
        private readonly SystemBus.MemoryMapper _dataCachedMapper;

        // True once a real PROM image is in place: the bytes constructor, or TryLoadRomFromDirectory.
        private bool _promLoaded;

        // For the memory fault registers (LastMemoryRequest): whether the access in progress is an
        // ASI 0x20 load, and the instruction counts of the last DMA memory access and the last
        // MFSR/MFAR write.
        private bool _bypassReadInProgress;
        private long _lastDmaMemoryAccessAt = long.MinValue / 2;
        private long _memoryFaultWrittenAt = long.MinValue / 2;

        // A write of SR to the 89C105 system control register asks for a system reset. It is
        // done once the store that wrote it has finished (see OnSoftwareReset).
        private bool _softwareResetPending;

        // The size of the boot PROM: "One 256 KB boot PROM" (Part One, chapter 4).
        private const int PromImageSize = 256 * 1024;

        /// <summary>
        /// Device type id: a hard disk.
        /// </summary>
        public const string ScsiDeviceDisk = "disk";

        /// <summary>
        /// Device type id: a CD-ROM drive.
        /// </summary>
        public const string ScsiDeviceCdrom = "cdrom";


        private const uint IommuBase = 0x1000_0000u;
        private const uint IommuControlSpaceSize = 0x2004u;   // Table 4.18: control space up to the MID register at 0x10002000
        private const uint PromBase = 0x7000_0000u;
        // The 89C105 devices from 0x71000000 to 0x71F00000 are Sun4mSlavio's.
        // The 89C100 devices from 0x78400000 to 0x7C800000 are Sun4mDma2's.
        // TMS390S10 Table 13 and section 7.0.2.2; Part One section 5 for the slots.
        private const int DramBankCount = 4;              // PA bits 26:25
        private const int DramSlotBankCount = 3;          // the board has slots for three banks
        private const uint DramBankWindow = 0x0200_0000u; // 32 MB per bank
        private const uint DramSmallBank = 0x0080_0000u;  // a pair of 4 MB SIMMs
        private const uint DramUpperMirror = 0x0800_0000u; // upper 128 MB of memory space repeats the lower

        private const uint MemorySpaceEnd = 0x1000_0000u; // PAS 0, 256 MB (TMS390S10 7.0.2.1)

        private const uint PhysicalMask = 0x7FFF_FFFFu;   // 31-bit physical address (Table 4.22)
        private const uint PteCacheable = 1u << 7;        // C bit of a PTE (SPARC V8 Appendix H)

        // CPU clocks one counter/timer register read holds the CPU for. The 89C105 is an SBus
        // slave (in slot 4) and a PIO read waits for its acknowledge (microSPARC guide 8.0.2, the
        // CPU state machine). NCR89C105 Figure 6-37 "Counter/Timer Read" draws 17 SBus clocks
        // from address strobe to the 32-bit acknowledge and 2 more to the data, 19 in all; the
        // SBus clock is half the processor clock (guide 9.0, sbclk = ss_clock / 2), so 38.
        // ASSUMPTION: the drawing is to scale; the data sheet gives no number in its text, and
        // Figure 6-38 (two-word burst) draws 12 wait clocks, not 17.
        // ASSUMPTION: an LDD to the counter goes out as two single-word reads. Slot 4 has no slot
        // configuration register to say the slave takes bursts (guide 4.0.6.7 covers slots 0 to 3),
        // so the SBus controller has nothing that tells it to burst.
        // Not counted: the MMU to SBus controller handshake and the bus arbitration before the
        // strobe (guide 8.0.2 gives no clock count). BUGS.md lists the gap.
        private const int CounterTimerReadWaitClocks = 38;

        // CPU clocks one boot PROM byte cycle holds the CPU for. The PROM is on the 89C105's
        // 8-bit EBus and a word read of it gets an 8-bit acknowledge, so an instruction fetch is
        // four byte cycles (NCR89C105, SBus section). Instruction fetches from it are never
        // cached: "accesses to sources in physical address spaces 1-7" and "accesses while in
        // Boot Mode" are not (microSPARC guide 6.0.8), and data accesses outside main memory are
        // not either (5.0.10). NCR89C105 Figure 6-27 "EPROM Read" holds the address strobe for 11
        // SBus clocks (Table 6-10: a 6-clock read pulse inside it); two CPU clocks to an SBus
        // clock (guide 9.0) make 22.
        // ASSUMPTION: the drawing is to scale. Not counted: the gap between the four byte cycles
        // of one fetch and the PIO handshake before them (BUGS.md).
        private const int EpromByteCycleWaitClocks = 22;

        // Table 11.1 ASIs.
        private const int AsiFlushProbe = 0x03;
        private const int AsiMmuRegisters = 0x04;
        private const int AsiMmuDiagnostics = 0x06;
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstructionFetch = 0x09;
        private const int AsiSupervisorData = 0x0B;
        private const int AsiInstructionCacheTag = 0x0C;
        private const int AsiInstructionCacheData = 0x0D;
        private const int AsiDataCacheTag = 0x0E;
        private const int AsiDataCacheData = 0x0F;
        private const int AsiBypass = 0x20;
        private const int AsiInstructionCacheFlashClear = 0x36;
        private const int AsiDataCacheFlashClear = 0x37;
        private const int AsiDataCacheDiagnostics = 0x39;

        /// <summary>
        /// Builds a model of the board with an empty (all 0xFF) PROM, for a host that loads the PROM afterwards.
        /// </summary>
        /// <remarks>
        /// The host calls <see cref="TryLoadRomFromDirectory"/> next (<see cref="IDeferredRomMachine"/>).
        /// </remarks>
        /// <param name="variant">
        /// The model.
        /// </param>
        /// <param name="plugOnBoardCards">
        /// Plugs the model's on-board SBus cards.
        /// </param>
        private protected Sun4mMicroSparcMachine(Sun4mMachineVariant variant, PlugSbusCards plugOnBoardCards)
            : this(Sun4mMachineConfig.ForVariant(variant), Sun4mBootProm.Blank(PromImageSize), plugOnBoardCards, promLoaded: false)
        {
        }

        /// <summary>
        /// Builds a model of the board from a boot PROM image.
        /// </summary>
        /// <param name="variant">
        /// The model.
        /// </param>
        /// <param name="promImage">
        /// The raw PROM image; it is placed at physical address <c>0x70000000</c>.
        /// </param>
        /// <param name="plugOnBoardCards">
        /// Plugs the model's on-board SBus cards.
        /// </param>
        private protected Sun4mMicroSparcMachine(Sun4mMachineVariant variant, byte[] promImage, PlugSbusCards plugOnBoardCards)
            : this(Sun4mMachineConfig.ForVariant(variant), promImage, plugOnBoardCards, promLoaded: true)
        {
        }

        private Sun4mMicroSparcMachine(Sun4mMachineConfig config, byte[] promImage, PlugSbusCards plugOnBoardCards, bool promLoaded)
            : this(config, BuildBus(config, promImage, plugOnBoardCards), promLoaded)
        {
        }

        private Sun4mMicroSparcMachine(Sun4mMachineConfig config, BoardParts parts, bool promLoaded)
            : base(parts.Bus, parts.Cpu)
        {
            _config = config;
            _promLoaded = promLoaded;
            _bus = parts.Bus;
            _cpu = parts.Cpu;
            _mmu = parts.Mmu;
            _iommu = parts.Iommu;
            _slavio = parts.Slavio;
            // A terminal on shared ttyb drives CTS and DCD: the SPARCstation 10 install manual,
            // Appendix E, joins pins 6 and 8 to the terminal's pin 20 and pin 5 to its pin 4. Taken
            // from the SPARCstation 10; NOT VERIFIED for the SPARCstation 4, 5, 20, LX and
            // SPARCclassic, whose own terminal cable documents were not found (2026-11-22).
            // A modem on ttyb: its carrier reaches CTS and DCD, the lines this machine wires (Nuget/TODO.md
            // item 18). PCLK is 4.9152 MHz: the 89C105's serial ports take PCLK as SERIAL_CLK / 4,
            // and SERIAL_CLK is 19.66 MHz (SPARCclassic Engine OEM Technical Manual Part Three, I/O
            // Chipset, 801-3137-10, April 1993, NCR89C105 chapter 6, "Serial Controller", by Table 6-17).
            _serialPrinters = new Z8530PrinterPorts(CharacterDevices, RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.CtsAndDcd,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect,
                    4_915_200.0, 0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet },
                _slavio.Ttyb);
            _intCtl = _slavio.IntCtl;
            _slavioTimer = _slavio.Timer;
            _eprom = parts.Eprom;
            _slavioMisc = _slavio.Misc;
            _nvram = _slavio.Nvram;
            _sccConsole = _slavio.SccSerial;
            _sccKeyboard = _slavio.SccKeyboard;
            _dma2 = parts.Dma2;
            _printers = new Sun4mPrinterPorts(_serialPrinters, _dma2.ParallelPrinter);
            _esp = _dma2.Esp;
            DebugBuses.Register("SCSI", BusKind.Scsi, _esp.Bus);   // discoverable by the bus-debug UI / tests
            _lance = _dma2.Lance;
            // Register the "le" LANCE with the machine's EthernetManager so its frames go over
            // whatever host network is attached (default: none, transmits dropped), the same as
            // the Sun-3. The adapter turns the chip's transmit event and receive queue into the
            // standard controller shape; the chip itself is untouched.
            Ethernet.Register(new RetroCore.Chips.Amd.Am7990EthernetController("le", _lance.Chip));
            _enet = _dma2.Enet;
            _parallel = _dma2.Parallel;
            _fdc = _slavio.FloppyController;
            _sbus = parts.Sbus;
            _dramBanks = parts.DramBanks;
            _dataBus = parts.DataBus;
            _caches = parts.Caches;
            _memory = parts.Memory;
            // Only asked when a store meets a word with bad parity while PE is set.
            _memory.CpuStoreBytes = CurrentStoreBytes;
            _promData = parts.PromData;

            // The ESP is the block-device controller for the SCSI disks: the host's storage slot
            // "scsi0" mounts an image on a target, the same as on the other Sun machines.
            _dma2.RegisterScsiStorageSlot(this, "Sun4m " + config.ConfigId,
                "NCR 53C90 ESP SCSI controller (" + config.DisplayName + "); unit = target ID 0-6 (7 is the ESP). "
                + "The PROM's disk alias is target 3, cdrom is target 6.");

            // PSR IMPL 4, VER 1: the TMS390S10 (guide 2.0, PSR).
            _cpu.State.PSR = (_cpu.State.PSR & ~(CpuState.PSR_IMPL | CpuState.PSR_VER)) | 0x4100_0000u;

            // The TMS390S10's own FPU (the Meiko design, guide section 3.0): IEEE exceptions and
            // the deferred trap queue. The PROM's extended self-test checks them; with the host-
            // float path it reported "FPU SP Invalid CEXC Test ... No trap taken, expected
            // 00000008" and "Power-On Selftest FAILED" (measured 2026-11-01).
            _cpu.Fpu = SparcFpuModel.MicroSparc;

            // The TMS390S10 integer unit's cycle costs (guide Table 2.0), so emulated time moves
            // as the chip's does. The PROM's extended self-test checks that the user timer steps
            // between two reads four instructions apart; at one clock per instruction it never
            // did ("PROC0 User Timer Test ... Processor User Timer Not Incrementing", measured
            // 2026-11-01).
            _cpu.Timing = SparcTimingModel.MicroSparc;

            // Seven register windows: "120-register register file (7 register windows)", and WIM
            // bits W31-W7 are not implemented (SPARCclassic Engine OEM Technical Manual Part Two,
            // the TMS390S10 reference). CpuLevel.CY7C601 builds eight. The window count decides
            // where save, restore and rett wrap; the PROM's hand-over to a booted program (wrpsr
            // CWP 6, then rett into window 0) needs seven. Reset keeps it; wrwim and wrpsr already
            // check against it.
            _cpu.State.NWindows = 7;

            // ── Interrupts ──
            // The 89C105's own sources (counter/timers, SCCs, floppy, power fail) are wired by
            // Sun4mSlavio, the 89C100's (ESP, Ethernet, parallel port) by Sun4mDma2; the on-board
            // SBus devices are wired here.
            _intCtl.OnIplChanged += OnIplChanged;
            _dma2.Connect(_slavio, _sbus);
            _slavioMisc.OnSoftwareReset += OnSoftwareReset;
            _slavioMisc.OnTerminalCountPulse += OnFloppyTerminalCount;

            // ── MMU and IOMMU table reads go to the flat (physical) bus ──
            _mmu.PhysicalReadUInt32 = ReadPhysicalWord;
            _mmu.PhysicalPeekUInt32 = PeekPhysicalWord;
            _mmu.PhysicalWriteUInt32 = WritePhysicalWord;
            _mmu.ClockRead = ReadCpuClock;
            _iommu.PhysicalReadUInt32 = ReadPhysicalWord;
            _iommu.LastMemoryRequest = LastMemoryRequest;
            _iommu.MemoryFaultWritten = OnMemoryFaultWritten;
            // The ESP and the Ethernet E-cache reach memory through the SBus IOMMU.
            _dma2.ConnectDvma(DvmaReadByte, DvmaWriteByte, DvmaReadByte, DvmaWriteByte, DvmaReadByte);
            // The SBus cards (the DBRI is an SBus master) reach memory through the same IOMMU, and
            // the GX's THC raster counters run from emulated time.
            _sbus.Connect(DvmaReadWord, DvmaWriteWord, ReadEmulatedNanoseconds);

            // The MMU sorts CPU accesses to main memory into the four memory bus spaces, where
            // the memory path does the cache lookups and fills.
            _mmu.SplitMemoryBusSpaces = true;
            _cpu.State.Translator = _mmu;
            _cpu.State.PhysicalBus = _bus;
            // The machine takes the CPU's fetches, loads and stores whole, so that those of main
            // memory reach MicroSparcMemorySystem without the search for a device on the bus.
            _cpu.State.MemoryPath = this;
            _cpu.State.FetchWindow = _mmu.FetchWindow;
            _caches.FetchWindow = _mmu.FetchWindow;
            _fetchMapper = _bus.GetSpaceMapper(MicroSparcMmu.BusSpaceFetch);
            _fetchCachedMapper = _bus.GetSpaceMapper(MicroSparcMmu.BusSpaceFetchCached);
            _dataMapper = _bus.GetSpaceMapper(MicroSparcMmu.BusSpaceData);
            _dataCachedMapper = _bus.GetSpaceMapper(MicroSparcMmu.BusSpaceDataCached);
            _cpu.State.AsiRead = ReadAlternate;
            _cpu.State.AsiWrite = WriteAlternate;
            // FLUSH clears the instruction cache line at VA 11:5, whatever its tag (6.0.7).
            _cpu.State.FlushHandler = _caches.FlushInstructionLine;
            // A CPU access nothing answers is an SBus timeout, and one a device refuses for its
            // width is an SBus error acknowledge; both are reported once per access, with its width.
            _bus.GetSpace(0)!.UnmappedSizedHandler = OnUnmappedAccess;
            _bus.GetSpace(0)!.WrongWidthHandler = OnWrongWidthAccess;
            // The 89C105 decodes its addresses in front of its devices: a reserved address, or a
            // size its range does not take, gets the SBus error acknowledge before any device or
            // the unmapped policy sees the access (NCR89C105 chip-level address map, Table 6-9).
            _slavioDecoder = new Ncr89C105Decoder(() => _cpu.State.IR, IsFetching, IsUserTimerMode);
            _bus.GetSpace(0)!.AdmissionCheck = _slavioDecoder.Admits;
            // ME (bit 30) is driven by the module error and the 89C105's power-fail output together.
            _iommu.OnModuleErrorChanged += _slavio.SetModuleError;

            // ── Scheduler: each chip at its own clock ──
            // The clock its [Chip] attribute declares; the ESP board at the input clock it was
            // built with; the Sun LANCE wrapper declares none, it clocks the Am7990 inside it.
            // The host paces the machine by this clock; the [Machine] line gives one model's only.
            CpuClockHz = config.CpuClockHz;
            EnableDeviceScheduler(config.CpuClockHz);
            _dma2.Schedule(this, SbusClockHz);
            _slavio.Schedule(this);
            // Each SBus card at its own rate.
            _sbus.FitScreenCards(_bus, space: 0);
            _sbus.Schedule(this);

            // The MK48T08 is battery backed: what the PROM keeps in it (its settings, such as
            // boot-device and diag-switch?) is still there at the next power-on. One file per
            // model, as the models share the Sun4m folder.
            _nvram.NvramId = config.ConfigId + "-mk48t08";
            RegisterNonVolatileMemory(_nvram);
            LoadNonVolatileMemory();

            Reset();
        }

        // ── Properties ───────────────────────────────────────────────────

        /// <summary>
        /// The SPARC CPU.
        /// </summary>
        public SPARCCpu Sparc => _cpu;

        /// <summary>
        /// True once a real PROM image is in place.
        /// </summary>
        public bool IsRomLoaded => _promLoaded;

        /// <summary>
        /// The Sun serial mouse on SCC0 channel B.
        /// </summary>
        public SunSerialMouse Mouse => _slavio.Mouse;

        /// <summary>
        /// The keyboard LED status the system last sent with the LED command (0x0E).
        /// </summary>
        /// <remarks>
        /// Bit 0 Num Lock, bit 1 Compose, bit 2 Scroll Lock, bit 3 Caps Lock.
        /// </remarks>
        public byte KeyboardLeds => _slavio.Keyboard.Leds;

        /// <summary>
        /// The microSPARC-I MMU, wired as the CPU's translator.
        /// </summary>
        public MicroSparcMmu Mmu => _mmu;

        /// <summary>
        /// The SBus IOMMU.
        /// </summary>
        public Sun4mIommu Iommu => _iommu;

        /// <summary>
        /// The serial port SCC at <c>0x71100000</c>: channel A is ttya, channel B is ttyb.
        /// </summary>
        public Z8530SCC SccConsole => _sccConsole;

        /// <summary>
        /// The NVRAM and clock at <c>0x71200000</c>.
        /// </summary>
        public Mostek48T08 Nvram => _nvram;

        /// <summary>
        /// The SLAVIO counter/timers.
        /// </summary>
        public SlavioTimer Timer => _slavioTimer;

        /// <summary>
        /// The 89C105 auxiliary and system control registers, with the system control (reset)
        /// register at <c>0x71F00000</c>.
        /// </summary>
        public SlavioMisc SlavioMisc => _slavioMisc;

        /// <summary>
        /// The 82077 floppy controller at <c>0x71400000</c>. No floppy drive is attached yet.
        /// </summary>
        public Intel82077AA FloppyController => _fdc;

        /// <summary>
        /// The ESP SCSI board: the NCR 53C90 at <c>0x78800000</c> and its DMA2 port at <c>0x78400000</c>.
        /// </summary>
        public SunESPBoard EspBoard => _esp;

        /// <summary>
        /// Releases what the machine holds outside the emulation: the TCP port and calls of a modem
        /// on a serial port. Called by the host when the machine is detached; the ports stay as
        /// they are, only the modems' telephone lines close.
        /// </summary>
        public void Dispose()
        {
            _serialPrinters.ClosePhoneLines();
        }

        /// <summary>
        /// The model's configuration.
        /// </summary>
        public Sun4mMachineConfig Config => _config;

        /// <inheritdoc/>
        IMachineConsole IConsoleHost.PrimaryConsole => _slavio.Ttya;

        /// <inheritdoc/>
        System.Collections.Generic.IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _slavio.Consoles;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on the parallel port, then the printer on ttyb while the <c>ttyb</c>
        /// setting is <c>printer</c>.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<IPrinterDevice> Printers => _printers.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// The parallel port on the DMA2, port id <c>parallel</c>, then the printer on ttyb, port id
        /// <c>ttyb</c>, while the <c>ttyb</c> setting is <c>printer</c>.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<PortPrinter> PrinterPorts => _printers.PrinterPorts;

        /// <summary>
        /// The DMA2 parallel port, with the printer on it (<see cref="PrinterPorts"/>, port id
        /// <c>parallel</c>).
        /// </summary>
        public Dma2ParallelPort ParallelPort => _parallel;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printers.PrintersChanged += value;
            remove => _printers.PrintersChanged -= value;
        }

        /// <summary>
        /// The SBus, for a model to find its own cards on.
        /// </summary>
        private protected Sun4mSbus Sbus => _sbus;

        /// <summary>
        /// The missing FCode PROM of a screen card, without which the boot PROM uses ttya.
        /// </summary>
        public override string? MissingScreenRom => _sbus.Screens!.MissingProm;

        // ── Public methods ───────────────────────────────────────────────

        /// <summary>
        /// Applies the machine options this machine reads: <c>--net=</c> and <c>--net-device=</c>
        /// attach the "le" LANCE to a host network.
        /// </summary>
        /// <remarks>
        /// They go through the shared
        /// <see cref="RetroCore.Machines.Base.Network.EthernetManager.ApplyHostNetworking"/>,
        /// so an unknown value is refused here exactly as on the Sun-3 and the RISC-V machine; a list
        /// that names neither leaves the network as it is.
        /// </remarks>
        /// <param name="args">
        /// The <c>--name=value</c> tokens.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A <c>--net</c> value that is not known, or a <c>--ttyb</c> value that is not <c>terminal</c> or
        /// <c>printer</c>.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryReadAll(args, out string netMode, out string netDevice))
            {
                Ethernet.ApplyHostNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);
            for (int i = 0; i < args.Length; i++)
            {
                // --ttyb=terminal or --ttyb=printer.
                _serialPrinters.TryConfigure(args[i]);
            }

            // Last, because a refused card ends this method.
            bool cardsChanged = _sbus.Screens!.ApplyOptions(args, out string? refused);
            if (cardsChanged)
            {
                Reset();
            }
            if (refused != null)
            {
                throw new ArgumentException(refused);
            }
        }

        /// <summary>
        /// Power-on reset: the CPU takes the reset trap (PC 0, nPC 4, S set, ET clear) and the MMU enters boot mode.
        /// </summary>
        public override void Reset()
        {
            ResetSystem();
            EnterStopped();
        }

        /// <summary>
        /// Loads the model's boot PROM from the machine's ROMs folder into the PROM.
        /// </summary>
        /// <remarks>
        /// Called by the host after it builds the machine with its parameterless constructor. An
        /// image shorter than the PROM leaves the rest 0xFF; a longer one is clipped. The host
        /// resets the machine afterwards, so the CPU starts in the new image.
        /// </remarks>
        /// <param name="romsRoot">
        /// The machine's media folder, which holds the ROMs folder.
        /// </param>
        /// <returns>
        /// True when a PROM was found and installed.
        /// </returns>
        public bool TryLoadRomFromDirectory(string romsRoot)
        {
            // The file this model's own [MachineRom("prom")] names: lx.bin, classic.bin. The report
            // lets the host say on the screen which file is missing.
            bool loaded = Sun4mBootProm.TryLoad(GetType(), romsRoot, _promData, _config.DisplayName, out IReadOnlyList<RomSlotResult> report);
            SetRomReport(report);
            _sbus.FindCardProms(romsRoot);
            if (!loaded)
            {
                return false;
            }
            _promLoaded = true;
            return true;
        }

        // ── IInputMachine ────────────────────────────────────────────────
        //
        // The host suppresses KeyDown for keys that make a character while text input is passed
        // through, so KeyDown sends the key's make code every time it comes, and TextInput types
        // the keys that give a character (retrocore-keyboard-input skill).

        /// <summary>
        /// Forward a host key press to the Sun keyboard as a make code.
        /// </summary>
        /// <remarks>
        /// A key already down sends nothing: host auto-repeat would otherwise send Shift again
        /// and again (see <see cref="SunKeyboardKeys"/>).
        /// </remarks>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyDown(HostKey key)
        {
            _slavio.KeyDown(key);
        }

        /// <summary>
        /// Forward a host key release: the break code, then IDLE when no key is left down.
        /// </summary>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyUp(HostKey key)
        {
            _slavio.KeyUp(key);
        }

        /// <summary>
        /// Type one host character as the Sun keys that give it, with Shift held only when the
        /// Sun keyboard needs it.
        /// </summary>
        /// <param name="c">
        /// Printable character, already resolved by the host keyboard layout.
        /// </param>
        public void TextInput(char c)
        {
            _slavio.TextInput(c);
        }

        // ── IPointerInputMachine ─────────────────────────────────────────

        /// <summary>
        /// Host mouse movement and buttons into the Sun mouse on SCC0 channel B.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement in host pixels; positive is right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement in host pixels; positive is down (the mouse encoder flips it for
        /// the Sun protocol).
        /// </param>
        /// <param name="button1">
        /// Left button held.
        /// </param>
        /// <param name="button2">
        /// Right button held.
        /// </param>
        /// <param name="button3">
        /// Middle button held.
        /// </param>
        public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            _slavio.MoveThreeButtonPointer(deltaX, deltaY, button1, button2, button3);
        }

        /// <inheritdoc/>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);
        }

        /// <summary>
        /// Runs up to <paramref name="maxInstructions"/> instructions, ticking the device scheduler after each.
        /// </summary>
        /// <param name="maxInstructions">
        /// The most instructions to run.
        /// </param>
        /// <returns>
        /// The number of instructions run.
        /// </returns>
        public override long Run(int maxInstructions)
        {
            // A listener may have been put on the bus since the last run: it must hear every fetch.
            _mmu.FetchWindow.Close();
            long executed = RunScheduled(new BoardStep(this), maxInstructions);
            // Writes the battery memory to its file a while after software changed it.
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        /// <summary>
        /// Runs one instruction and advances the device scheduler by its cycles: one iteration of
        /// the <see cref="Run"/> loop.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Step()
        {
            // Emulated time moves by the instruction's cycles (MicroSparcTiming), plus its waits:
            // PROM byte cycles, counter/timer reads, memory reads.
            int cycles = _cpu.ExecuteOne();
            if (_cpu.StopMode != StopMode.NONE && cycles == 0)
            {
                // Stopped in front of an instruction by the debugger: nothing ran, time stands still. At a data
                // breakpoint the instruction has run, and the chips get its clocks below.
                return;
            }
            int waits = TakeWaitClocks();
            if (waits != 0)
            {
                _cpu.AddWaitClocks(waits);     // a host sizes a frame by the CPU's count
                cycles += waits;
            }
            // A reset would clear the stop of the debugger, so it waits until the CPU goes on.
            if (_softwareResetPending && _cpu.StopMode == StopMode.NONE)
            {
                DoSoftwareReset();
            }
            DeviceScheduler?.ProcessTicks(cycles);
        }

        // ── ISparcMemoryPath ─────────────────────────────────────────────

        /// <inheritdoc/>
        bool ISparcMemoryPath.Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            if (!_mmu.Translate(virtualAddress, kind, asi, out uint pa, out int space, out fault))
            {
                value = 0;
                return false;
            }
            // Most fetches: a word the instruction cache holds, and nobody listening on the bus.
            if (space == MicroSparcMmu.BusSpaceFetchCached
                && GoesStraightToMemory(space, pa, sizeBytes)
                && _memory.TryReadCachedInstruction(pa, sizeBytes, out value))
            {
                _memory.OpenFetchWindow(_mmu, virtualAddress, asi, pa);
                return true;
            }
            value = ReadPhysical(pa, space, sizeBytes);
            return true;
        }

        /// <inheritdoc/>
        bool ISparcMemoryPath.Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            if (!_mmu.Translate(virtualAddress, AccessKind.Write, asi, out uint pa, out int space, out fault))
            {
                return false;
            }
            WritePhysical(pa, space, sizeBytes, value);
            return true;
        }

        /// <inheritdoc/>
        void ISparcMemoryPath.UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value)
        {
            // Only main memory is cached, and the tags do not hold the address bits that say so.
            if (physicalAddress < MemorySpaceEnd)
            {
                _caches.UpdateByte(physicalAddress, value);
            }
        }

        // ── Private methods ──────────────────────────────────────────────

        // True for an aligned access in one of the four memory bus spaces while nobody listens on
        // the bus. Each of those spaces holds one port, which hands the access to
        // MicroSparcMemorySystem, so the machine can do that itself. With a memory streamer or a
        // mapper's access event on, the access goes over the bus, which reports it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool GoesStraightToMemory(int space, uint physicalAddress, int sizeBytes)
        {
            if ((physicalAddress & (uint)(sizeBytes - 1)) != 0 || _bus.MemoryStreamer != null)
            {
                return false;
            }
            return space switch
            {
                MicroSparcMmu.BusSpaceFetch => !_fetchMapper.DebuggingEnabled,
                MicroSparcMmu.BusSpaceFetchCached => !_fetchCachedMapper.DebuggingEnabled,
                MicroSparcMmu.BusSpaceData => !_dataMapper.DebuggingEnabled,
                MicroSparcMmu.BusSpaceDataCached => !_dataCachedMapper.DebuggingEnabled,
                _ => false,
            };
        }

        // CPU clocks the last instruction waited: on the SBus, its boot PROM byte cycles (its own
        // fetch included) and its counter/timer reads; on main memory, the reads the caches did
        // not answer (MicroSparcMemorySystem, "Read time"). Every count is taken, so each is
        // charged once.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int TakeWaitClocks()
        {
            int wait = _memory.PendingReadWaitClocks != 0 ? _memory.TakeReadWaitClocks() : 0;
            if (_eprom.PendingByteCycles != 0)
            {
                wait += _eprom.TakeByteCycles() * EpromByteCycleWaitClocks;
            }
            long reads = _slavioTimer.RegisterReads;
            if (reads != _chargedCounterReads)
            {
                wait += (int)(reads - _chargedCounterReads) * CounterTimerReadWaitClocks;
                _chargedCounterReads = reads;
            }
            return wait;
        }

        // The power-on reset of every chip, shared by Reset and the software reset. RAM keeps its
        // contents and the NVRAM keeps its own (it is battery-backed).
        private void ResetSystem()
        {
            _softwareResetPending = false;
            _cpu.Reset();
            _mmu.Reset();
            _memory.SetParityControl(_mmu.ParityCheckEnabled, _mmu.OddParity);
            _iommu.Reset();
            _slavio.Reset();
            _dataBus.Reset();
            _bypassReadInProgress = false;
            _lastDmaMemoryAccessAt = long.MinValue / 2;
            _memoryFaultWrittenAt = long.MinValue / 2;
            _dma2.Reset();
            _sbus.Reset();
        }

        // AUX1 bit T sends a terminal count pulse to the 82077 (NCR89C105 manual page 6-47). The
        // floppy controller model has no terminal count input yet, so the pulse cannot be
        // delivered; fail loudly instead of dropping it.
        private static void OnFloppyTerminalCount()
        {
            throw new NotSupportedException(
                "SLAVIO AUX1 wrote T = 1 (floppy terminal count pulse); the floppy controller model has no terminal count input");
        }

        // SR written to the 89C105 system control register: "the equivalent of a power-on reset",
        // in which "the system processor as well as all I/O devices and state machines will be
        // reset" (NCR89C105 manual page 6-35). It comes in the middle of the store that wrote it,
        // so the reset is done once that instruction has finished (Run and Step).
        private void OnSoftwareReset()
        {
            _softwareResetPending = true;
        }

        // The software reset itself: every chip as at power-on, then RS set, which the manual says
        // reads 1 after a software reset.
        private void DoSoftwareReset()
        {
            ResetSystem();
            _slavioMisc.MarkSoftwareReset();
        }

        private static BoardParts BuildBus(Sun4mMachineConfig config, byte[] promImage, PlugSbusCards plugOnBoardCards)
        {
            if (promImage == null || promImage.Length == 0)
            {
                throw new ArgumentException(config.DisplayName + " needs a boot PROM image.", nameof(promImage));
            }

            byte[]?[] dramBanks = AllocateDramBanks(config);
            byte[] promData = (byte[])promImage.Clone();

            Sun4mSlavio slavio = new Sun4mSlavio(config.IdpromMachineType);
            Sun4mDma2 dma2 = new Sun4mDma2(Sun4mDma2.LxEspClockHz);
            Sun4mSbus sbus = new Sun4mSbus(slavio);
            plugOnBoardCards(sbus);

            Sun4mIommu iommu = new Sun4mIommu();
            MicroSparcMmu mmu = new MicroSparcMmu();
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparcMemorySystem memory = new MicroSparcMemorySystem(dramBanks, caches, dataBus);
            // The board's processor is the TMS390S10, whose guide gives the read times.
            memory.CountReadWaits = true;

            Sun4mIommuBusAdapter iommuDev = new Sun4mIommuBusAdapter(iommu, IommuBase, IommuControlSpaceSize);
            uint promEnd = PromBase + (uint)promData.Length - 1;

            // The flat surface serves the MMU table walk and SBus DMA; space 0 serves the CPU after
            // translation. Both hold the same device objects.
            // Fast ranges are searched in order, so each bank's own range goes first and the
            // mirrors (which only a sizing probe or a stray address reaches) go after the PROM.
            MemoryBuilder mb = new MachineBuilder()
                .WithCpuType(CpuArchitecture.SPARC)
                .Memory();
            SpaceMemoryBuilder space0 = mb.Space(0, "Physical");
            for (int bank = 0; bank < DramBankCount; bank++)
            {
                byte[]? data = dramBanks[bank];
                if (data != null)
                {
                    uint start = (uint)bank * DramBankWindow;
                    mb.Ram(start, start + (uint)data.Length - 1, data, $"DRAM bank {bank}");
                    space0.Ram(start, start + (uint)data.Length - 1, data, $"DRAM bank {bank}");
                }
            }
            // The PROM is read-only: declared as ROM so ColdReset (which blanks every writable range)
            // leaves it alone. Declared as RAM it was zeroed by a power cycle and the CPU ran zeros.
            mb.ROM(PromBase, promEnd, "Boot PROM").LoadArray(promData);
            // The CPU's view goes through the counting EPROM device, so each byte cycle it runs on
            // the 8-bit EBus is charged (EpromByteCycleWaitClocks). Same array as above.
            BytewideEprom eprom = new BytewideEprom(PromBase, promData);
            space0.Device(eprom, "Boot PROM");
            InstallDramMirrors(mb, space0, dramBanks, dataBus);

            mb.Device(iommuDev, "IOMMU");

            // The 89C105 on both surfaces, the floppy controller on space 0 only; the ESP on both
            // surfaces, the rest of the 89C100 on space 0.
            slavio.Install(space0, mb);
            dma2.Install(space0, mb);

            space0.Device(iommuDev, "IOMMU");
            // The on-board SBus devices, each in its slot's window.
            sbus.Install(space0);

            // The memory bus spaces: one port each, covering main memory (MicroSparcMmu.BusSpaceFetch
            // and the three after it). Space 0 keeps the plain view of memory for the debugger.
            mb.Space(MicroSparcMmu.BusSpaceFetch, "Memory: instruction fetch, not cached")
                .Device(new MicroSparcMemoryPort(memory, MicroSparcMemoryAccess.InstructionFetch), "Memory: fetch");
            mb.Space(MicroSparcMmu.BusSpaceFetchCached, "Memory: instruction fetch, cached")
                .Device(new MicroSparcMemoryPort(memory, MicroSparcMemoryAccess.InstructionFetchCached), "Memory: cached fetch");
            mb.Space(MicroSparcMmu.BusSpaceData, "Memory: data, not cached")
                .Device(new MicroSparcMemoryPort(memory, MicroSparcMemoryAccess.Data), "Memory: data");
            mb.Space(MicroSparcMmu.BusSpaceDataCached, "Memory: data, cached")
                .Device(new MicroSparcMemoryPort(memory, MicroSparcMemoryAccess.DataCached), "Memory: cached data");
            mb.Space(MicroSparcMmu.BusSpaceNoFaultSink, "Supervisor accesses whose fault NF suppressed")
                .Device(new MicroSparcNoFaultSink(), "NF sink");

            SystemBus.SystemBus bus = mb.Build();
            dma2.RegisterForDiscovery(bus);
            bus.RegisterChip(mmu, mmu.Name);
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.CY7C601);

            return new BoardParts(bus, cpu, mmu, iommu, slavio, dma2, sbus, dramBanks, dataBus, caches, memory, promData, eprom);
        }

        /// <summary>
        /// Splits the configured memory size into the three on-card DRAM banks.
        /// </summary>
        /// <param name="config">
        /// The model, with its main memory size.
        /// </param>
        /// <returns>
        /// Four entries, one per bank the processor decodes; null for a bank with no SIMMs.
        /// </returns>
        /// <remarks>
        /// Part One section 5: three banks of two SIMMs, 4 MB or 16 MB SIMMs, so a bank holds 8 MB
        /// or 32 MB, and the fourth bank the processor decodes (TMS390S10 Table 13) has no slots.
        /// The manual does not say which slots a given size uses; this fills banks from bank 0
        /// with 32 MB pairs, then one 8 MB pair for what is left.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// The memory size cannot be built from three such banks.
        /// </exception>
        private static byte[]?[] AllocateDramBanks(Sun4mMachineConfig config)
        {
            uint ramSizeBytes = config.RamSizeBytes;
            byte[]?[] banks = new byte[]?[DramBankCount];
            uint left = ramSizeBytes;
            for (int bank = 0; bank < DramSlotBankCount && left != 0; bank++)
            {
                uint size = left >= DramBankWindow ? DramBankWindow : DramSmallBank;
                if (left < size)
                {
                    break;
                }
                banks[bank] = new byte[size];
                left -= size;
            }
            if (left != 0)
            {
                throw new ArgumentException(
                    $"{config.DisplayName}: {ramSizeBytes} bytes of memory cannot be made from three banks of 8 MB or 32 MB.",
                    nameof(config));
            }
            return banks;
        }

        /// <summary>
        /// Installs the mirrored copies of each bank and the empty-bank windows, on both bus surfaces.
        /// </summary>
        /// <param name="flat">
        /// The flat surface used by the MMU table walk and DMA.
        /// </param>
        /// <param name="space0">
        /// The CPU's physical space.
        /// </param>
        /// <param name="banks">
        /// The banks from <see cref="AllocateDramBanks"/>.
        /// </param>
        /// <param name="dataBus">
        /// The memory data bus the empty banks read back from.
        /// </param>
        /// <remarks>
        /// TMS390S10 section 7.0.2.2 and Table 13:
        ///  - PA bits 26:25 pick the bank; a bank smaller than 32 MB repeats through its 32 MB window.
        ///  - the upper 128 MB of the 256 MB memory space repeats the lower 128 MB.
        ///  - an empty bank completes the access; see <see cref="MicroSparcEmptyDramBank"/>.
        /// </remarks>
        private static void InstallDramMirrors(MemoryBuilder flat, SpaceMemoryBuilder space0, byte[]?[] banks,
                                               MicroSparcMemoryDataBus dataBus)
        {
            for (int copy = 0; copy < 2; copy++)
            {
                uint copyBase = (uint)copy * DramUpperMirror;
                for (int bank = 0; bank < DramBankCount; bank++)
                {
                    uint bankBase = copyBase + (uint)bank * DramBankWindow;
                    byte[]? data = banks[bank];
                    if (data == null)
                    {
                        string name = $"DRAM bank {bank} (empty)" + (copy == 0 ? "" : " upper copy");
                        MicroSparcEmptyDramBank empty = new MicroSparcEmptyDramBank(name, bankBase, DramBankWindow, dataBus);
                        flat.Device(empty, name);
                        space0.Device(empty, name);
                        continue;
                    }
                    uint size = (uint)data.Length;
                    // copy 0, offset 0 is the bank itself, already installed ahead of the PROM.
                    for (uint offset = copy == 0 ? size : 0u; offset < DramBankWindow; offset += size)
                    {
                        string name = $"DRAM bank {bank} mirror at 0x{bankBase + offset:X8}";
                        flat.Ram(bankBase + offset, bankBase + offset + size - 1, data, name);
                        space0.Ram(bankBase + offset, bankBase + offset + size - 1, data, name);
                    }
                }
            }
        }

        private void OnIplChanged(int ipl)
        {
            if (ipl > 0)
            {
                _cpu.RaiseInterrupt(ipl);
            }
            else
            {
                _cpu.ClearInterrupt();
            }
        }

        /// <summary>
        /// A word read by the MMU or IOMMU table walk; main memory goes through the memory controller.
        /// </summary>
        private uint ReadPhysicalWord(uint physicalAddress)
            => physicalAddress < MemorySpaceEnd
                ? _memory.ReadWordForTableWalk(physicalAddress)
                : _bus.ReadMemory32(physicalAddress);

        /// <summary>
        /// A word written by the MMU table walk's R and M update.
        /// </summary>
        private void WritePhysicalWord(uint physicalAddress, uint value)
        {
            if (physicalAddress < MemorySpaceEnd)
            {
                _memory.WriteWordForTableWalk(physicalAddress, value);
                return;
            }
            _bus.WriteMemory32(physicalAddress, value);
        }

        /// <summary>
        /// Reads a word of populated memory or the PROM for this model's own use: no bus traffic,
        /// no cache change.
        /// </summary>
        private uint PeekPhysicalWord(uint physicalAddress) => _bus.ReadMemory32(physicalAddress);

        // The CPU clocks that drive the MMU's TLB Replacement Counter, which counts every CPU
        // clock (TMS390S10 guide 4.0.2.1, 4.0.5.6): the scheduler's count, which takes in the
        // clocks the CPU waits (boot PROM byte cycles, counter/timer reads, memory reads) that the
        // CPU's own cycle count leaves out.
        private long ReadCpuClock() => DeviceScheduler!.CurrentTick;

        // The emulated time the GX THC counts its raster from; it never goes backwards.
        private long ReadEmulatedNanoseconds()
        {
            DeviceScheduler? scheduler = DeviceScheduler;
            return scheduler == null ? 0 : scheduler.CurrentTime.Nanoseconds;
        }

        /// <summary>
        /// The last memory request before the MFSR or MFAR read now being made (guide 4.0.6.8, 4.0.6.9).
        /// </summary>
        /// <returns>
        /// The request: the fetch at nPC + 4, or the data access of a recent instruction.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The guide does not settle which request was last in this situation, or this model does
        /// not hold what it would need to know.
        /// </exception>
        /// <remarks>
        /// <para><b>The order of requests</b></para>
        /// From the TMS390S10 guide, Revision 02:
        ///  - 2.0.2: five stages F D E W R. A load makes its data access in W; the pipe moves only
        ///    as a whole, and is held while a stage waits (2.0.3.1, 4.0.10).
        ///  - 2.0.3.2: a store takes a help cycle and sends its data in R (W2), which is the cycle
        ///    the next instruction is in E; an LDD or STD sends its last word in the same cycle. So
        ///    every data access lands in the cycle where the instruction two after it is fetched.
        ///  - 4.0.11: TLB references beat IO references, which beat data references, which beat
        ///    instruction references. A table walk goes before the access it serves, and in a cycle
        ///    with both, the data access goes before the fetch.
        ///  - so, counting instructions from this load (0) forward and back, the requests before
        ///    its data access are, latest first: fetch +2, data -1, fetch +1, data -2, fetch 0,
        ///    data -3, and so on. The fetches +1 and +2 are at nPC and nPC + 4: a load is not a
        ///    control transfer, and nPC is already set.
        ///  - a fetch from the PROM goes over the SBus, not to memory, so it makes no memory
        ///    request; neither does a load or store to a device. The MMU keeps a record of each
        ///    recent instruction's fetch and data access (<see cref="MicroSparcMmu.RecentRequest"/>).
        /// <para><b>What the request looks like</b></para>
        ///  - with the cache off for the access, or on a page whose C bit is clear, a read is the
        ///    d.rd.8b operation of Table 7.1, type RD64 in Table 4.20, whatever its size.
        ///  - a store is wr.8b (STD), wr.4b (ST), rmw.2b (STH) or rmw.b (STB) in Table 7.1: WR64,
        ///    WR32, WR16 or WR8. The size comes from the stored instruction word.
        ///  - S is the supervisor bit of the access's ASI, BM the PCR boot mode bit, CP set, and
        ///    C the C bit of the PTE (4.0.6.8). The MFAR holds the access's physical address.
        ///  - refresh is a request of the refresh block, not of the MMU (7.0.3.1), and Table 4.20
        ///    has no type for it, so it is not one of the requests that load the registers.
        /// <para><b>When it fails instead</b></para>
        ///  - the read is not an ASI 0x20 load: a translated load can walk the tables after the fetch.
        ///  - a parity error cannot be latched: the memory controller throws at any access that
        ///    would check a word with bad parity (<see cref="MicroSparcMemorySystem"/>), so a run that
        ///    gets here has had none.
        ///  - MV is set: the CPU cannot get to memory (4.0.5.1).
        ///  - an MFSR or MFAR write, or a DMA memory access, came within the stretch being walked:
        ///    whether a written value is held is not said, and IO references are not placed against
        ///    the CPU's own requests.
        ///  - a fetch other than +2 reached memory: help cycles move a fetch against the data
        ///    accesses near it, so the walk answers only when every fetch near the chosen access
        ///    went to the PROM.
        ///  - a table walk came later than the chosen request, or a future fetch is not in the TLB.
        ///  - the chosen access has no PTE (MMU off or ASI 0x20), is an atomic load-store, or is on a
        ///    cacheable page with its cache on (a hit makes no request and a miss makes a line fill;
        ///    the request record does not keep which).
        ///  - the record runs out before a memory request is found.
        /// </remarks>
        private Sun4mIommu.MemoryRequest LastMemoryRequest()
        {
            uint pc = _cpu.State.PC;
            if (!_bypassReadInProgress)
            {
                throw LastRequestUnknown(pc, "the memory fault register is read by a load other than ASI 0x20, and a table walk for it could follow the fetch");
            }
            if (_mmu.MemoryDataView)
            {
                throw LastRequestUnknown(pc, "MV is set, so the CPU cannot get to memory (4.0.5.1)");
            }

            bool supervisor = (_cpu.State.PSR & CpuState.PSR_S) != 0;
            int fetchAsi = supervisor ? AsiSupervisorInstructionFetch : AsiUserInstruction;

            // Fetch +2, the latest request of all.
            if (FutureFetchReachesMemory(_cpu.State.NPC + 4, fetchAsi, pc, out uint fetchPa, out bool fetchCacheable))
            {
                CheckQuietStretch(pc, 0);
                return new Sun4mIommu.MemoryRequest(Sun4mIommu.MemoryRequestType.Read64, supervisor, fromCpu: true,
                    _mmu.BootMode, fetchCacheable, fetchPa);
            }

            // Data -j, once fetches +2 down to 1 - j are known to have stayed off memory.
            for (int j = 1; j < 8; j++)
            {
                CheckFetchOffMemory(2 - j, fetchAsi, pc);
                CheckFetchOffMemory(1 - j, fetchAsi, pc);
                if (!_mmu.RecentRequest(j, out MicroSparcMmu.RequestRecord record))
                {
                    break;
                }
                MicroSparcMmu.RequestFlags data = record.DataFlags;
                if ((data & MicroSparcMmu.RequestFlags.Memory) == 0)
                {
                    if ((data & MicroSparcMmu.RequestFlags.Walked) != 0)
                    {
                        throw LastRequestUnknown(pc, $"the data access {j} instructions back made a table walk, and walks are not placed against the requests near them");
                    }
                    continue;
                }
                CheckQuietStretch(pc, j);
                return DataRequest(record, j, pc);
            }
            throw LastRequestUnknown(pc, "no memory request is found in the last eight instructions, which is as far back as the MMU record reaches");
        }

        /// <summary>
        /// Whether a fetch that has not been made yet will go to memory.
        /// </summary>
        /// <remarks>
        /// A fetch that misses the TLB makes a table walk, a memory request of its own, so that throws.
        /// </remarks>
        private bool FutureFetchReachesMemory(uint fetchVa, int asi, uint pc, out uint pa, out bool cacheable)
        {
            cacheable = false;
            if (!_mmu.TestAddress(fetchVa, AccessKind.InstructionFetch, asi, out pa, out _, out _))
            {
                throw LastRequestUnknown(pc, $"the fetch at 0x{fetchVa:X8} would fault, and its table walk is not placed");
            }
            bool hasPte = _mmu.TestPte(fetchVa, asi, out uint pte, out bool inTlb);
            if (hasPte && !inTlb)
            {
                throw LastRequestUnknown(pc, $"the fetch at 0x{fetchVa:X8} misses the TLB, so a table walk comes before it");
            }
            if (pa >= MemorySpaceEnd)
            {
                return false;
            }
            if (!hasPte)
            {
                throw LastRequestUnknown(pc, "the MMU is off, so no PTE gives the C bit");
            }
            cacheable = (pte & PteCacheable) != 0;
            if (cacheable && _mmu.InstructionCacheEnabled)
            {
                throw LastRequestUnknown(pc, "IE is set and the page is cacheable; a hit makes no request and a miss makes a line fill, and this check does not look in the instruction cache");
            }
            return true;
        }

        /// <summary>
        /// Throws unless the fetch at a position (0 is this load, 1 and 2 the fetches after it) stayed off memory and made no walk.
        /// </summary>
        private void CheckFetchOffMemory(int position, int asi, uint pc)
        {
            if (position == 2)
            {
                // Checked first, by LastMemoryRequest itself.
                return;
            }
            if (position == 1)
            {
                if (FutureFetchReachesMemory(_cpu.State.NPC, asi, pc, out _, out _))
                {
                    throw LastRequestUnknown(pc, $"the fetch at nPC 0x{_cpu.State.NPC:X8} goes to memory, and help cycles move it against the data accesses near it");
                }
                return;
            }
            if (!_mmu.RecentRequest(-position, out MicroSparcMmu.RequestRecord record))
            {
                throw LastRequestUnknown(pc, $"the MMU record does not reach the fetch {-position} instructions back");
            }
            MicroSparcMmu.RequestFlags fetch = record.FetchFlags;
            if ((fetch & MicroSparcMmu.RequestFlags.Memory) != 0)
            {
                throw LastRequestUnknown(pc, $"the fetch {-position} instructions back, at PA 0x{record.FetchAddress:X8}, went to memory, and help cycles move it against the data accesses near it");
            }
            if ((fetch & MicroSparcMmu.RequestFlags.Walked) != 0)
            {
                throw LastRequestUnknown(pc, $"the fetch {-position} instructions back made a table walk, and walks are not placed against the requests near them");
            }
        }

        /// <summary>
        /// Throws if an MFSR or MFAR write, or a DMA memory access, came within the last <paramref name="instructionsBack"/> instructions and the pipe beyond them.
        /// </summary>
        private void CheckQuietStretch(uint pc, int instructionsBack)
        {
            long now = _cpu.TotalInstructionsExecuted;
            if (now - _memoryFaultWrittenAt <= 3 + instructionsBack)
            {
                throw LastRequestUnknown(pc, "an MFSR or MFAR write was made after the chosen request; the guide does not say how long a written value is held");
            }
            if (now - _lastDmaMemoryAccessAt <= 2 + instructionsBack)
            {
                throw LastRequestUnknown(pc, "a DMA access reached memory after the chosen request, and its order against the CPU's requests is not modelled");
            }
        }

        /// <summary>
        /// The request a recorded data access made: its type, S, BM, C and physical address.
        /// </summary>
        private Sun4mIommu.MemoryRequest DataRequest(in MicroSparcMmu.RequestRecord record, int instructionsBack, uint pc)
        {
            MicroSparcMmu.RequestFlags data = record.DataFlags;
            if (record.DataKindsMixed)
            {
                throw LastRequestUnknown(pc, $"the access {instructionsBack} instructions back is an atomic load-store, and the guide does not give its request type");
            }
            if ((data & MicroSparcMmu.RequestFlags.PteKnown) == 0)
            {
                throw LastRequestUnknown(pc, $"the access {instructionsBack} instructions back was not translated (ASI 0x20 or MMU off), so no PTE gives the C bit");
            }
            bool cacheable = (data & MicroSparcMmu.RequestFlags.Cacheable) != 0;
            if (cacheable && (data & MicroSparcMmu.RequestFlags.CacheOn) != 0)
            {
                throw LastRequestUnknown(pc, $"the access {instructionsBack} instructions back is on a cacheable page with DE set; whether it was a hit (no request) or a line fill (RD128) is not kept in the request record");
            }
            Sun4mIommu.MemoryRequestType type = record.DataKind == AccessKind.Write
                ? StoreRequestType(PeekPhysicalWord(record.FetchAddress), pc)
                : Sun4mIommu.MemoryRequestType.Read64;
            return new Sun4mIommu.MemoryRequest(type,
                (data & MicroSparcMmu.RequestFlags.Supervisor) != 0, fromCpu: true,
                (data & MicroSparcMmu.RequestFlags.BootMode) != 0, cacheable, record.DataAddress);
        }

        /// <summary>
        /// The Table 4.20 type of the store an instruction word makes (Table 7.1 operations).
        /// </summary>
        /// <param name="instruction">
        /// The instruction word: format 3 (op = 3), op3 in bits 24:19 (SPARC V8 appendix F).
        /// </param>
        /// <param name="pc">
        /// The PC of the MFSR read, for the message.
        /// </param>
        /// <returns>
        /// WR8 for STB, WR16 for STH, WR32 for ST and STF, WR64 for STD and STDF, and the same for their alternate forms.
        /// </returns>
        private Sun4mIommu.MemoryRequestType StoreRequestType(uint instruction, uint pc)
        {
            int op3 = (int)((instruction >> 19) & 0x3F);
            if ((instruction >> 30) == 3)
            {
                switch (op3)
                {
                    case 0x05: // STB
                    case 0x15: // STBA
                        return Sun4mIommu.MemoryRequestType.Write8;
                    case 0x06: // STH
                    case 0x16: // STHA
                        return Sun4mIommu.MemoryRequestType.Write16;
                    case 0x04: // ST
                    case 0x14: // STA
                    case 0x24: // STF
                    case 0x25: // STFSR
                        return Sun4mIommu.MemoryRequestType.Write32;
                    case 0x07: // STD
                    case 0x17: // STDA
                    case 0x26: // STDFQ
                    case 0x27: // STDF
                        return Sun4mIommu.MemoryRequestType.Write64;
                }
            }
            throw LastRequestUnknown(pc, $"the recorded write was made by instruction word 0x{instruction:X8}, which is not a store this model can size");
        }

        /// <summary>
        /// The size of the store the CPU is executing, from its instruction word, for the parity
        /// check of a store's read half (MicroSparcMemorySystem).
        /// </summary>
        /// <returns>
        /// 1 for STB and LDSTUB, 2 for STH, 4 for ST, STF, STFSR and SWAP, 8 for STD, STDF and STDFQ,
        /// and the same for their alternate forms.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The instruction is not a store this model can size.
        /// </exception>
        private int CurrentStoreBytes()
        {
            uint instruction = _cpu.State.IR;
            if ((instruction >> 30) == 3)
            {
                switch ((instruction >> 19) & 0x3F)
                {
                    case 0x05: // STB
                    case 0x15: // STBA
                    case 0x0D: // LDSTUB
                    case 0x1D: // LDSTUBA
                        return 1;
                    case 0x06: // STH
                    case 0x16: // STHA
                        return 2;
                    case 0x04: // ST
                    case 0x14: // STA
                    case 0x24: // STF
                    case 0x25: // STFSR
                    case 0x0F: // SWAP
                    case 0x1F: // SWAPA
                        return 4;
                    case 0x07: // STD
                    case 0x17: // STDA
                    case 0x26: // STDFQ
                    case 0x27: // STDF
                        return 8;
                }
            }
            throw new NotSupportedException(
                $"{_config.DisplayName}: a memory store at PC 0x{_cpu.State.PC:X8} by instruction word 0x{instruction:X8}, which is not a store this model can size.");
        }

        private NotSupportedException LastRequestUnknown(uint pc, string reason)
        {
            return new NotSupportedException(
                $"{_config.DisplayName}: memory fault register read at PC 0x{pc:X8}, but the last memory request is not known: {reason}.");
        }

        private void OnMemoryFaultWritten(uint offset, uint value) => _memoryFaultWrittenAt = _cpu.TotalInstructionsExecuted;

        // An SBus master (the ESP or the E-cache) reads a byte at a DVMA address.
        private bool DvmaReadByte(uint dvma, out byte value)
        {
            // The IOPTE read and the data transfer are both memory requests (Table 10.1 lists DMA table walks).
            _lastDmaMemoryAccessAt = _cpu.TotalInstructionsExecuted;
            if (_iommu.Translate(dvma, isWrite: false, out uint pa))
            {
                value = pa < MemorySpaceEnd ? _memory.ReadForDma(pa) : _bus.ReadMemory(pa);
                return true;
            }
            value = 0;
            return false;
        }

        private bool DvmaWriteByte(uint dvma, byte value)
        {
            _lastDmaMemoryAccessAt = _cpu.TotalInstructionsExecuted;
            if (!_iommu.Translate(dvma, isWrite: true, out uint pa))
            {
                return false;
            }
            if (pa < MemorySpaceEnd)
            {
                _memory.WriteForDma(pa, value);
            }
            else
            {
                _bus.WriteMemory(pa, value);
            }
            return true;
        }

        // The DBRI, an SBus master, reads a 32-bit word; the host stores commands and descriptors
        // as big endian words (REG1.BO applies only to data buffers).
        private bool DvmaReadWord(uint dvma, out uint value)
        {
            value = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!DvmaReadByte(dvma + (uint)i, out byte b))
                {
                    return false;
                }
                value = (value << 8) | b;
            }
            return true;
        }

        private bool DvmaWriteWord(uint dvma, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                if (!DvmaWriteByte(dvma + (uint)i, (byte)(value >> (24 - (i * 8)))))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Nothing answered a CPU access in physical space: an SBus timeout (Table 10.1).
        /// </summary>
        /// <remarks>
        /// A read sets TO, FT 5 and FAV in the SFSR, the virtual address in the SFAR, and takes
        /// the access error trap: data access error for a load, instruction access error for a
        /// fetch. A write is asynchronous: TO, SIZE, S and FAV in the AFSR, the physical address
        /// in the AFAR, and a level 15 interrupt.
        /// </remarks>
        private void OnUnmappedAccess(uint physicalAddress, int space, int widthBytes, bool isRead)
        {
            SbusSlaveFault(physicalAddress, widthBytes, isRead, timeout: true);
        }

        /// <summary>
        /// A device refused a CPU access for its width, or the 89C105 decoder refused it: an SBus
        /// error acknowledge (Table 10.1).
        /// </summary>
        /// <remarks>
        /// The same as a timeout, with BE in place of TO. A device with width rules has set its own
        /// error bit already (E_SLAVE_ERR for the DMA2 Ethernet registers). Inside the 89C105 map
        /// the refusal is the decoder's (<see cref="OnSlavioRefused"/>).
        /// </remarks>
        private void OnWrongWidthAccess(uint physicalAddress, int space, int widthBytes, bool isRead)
        {
            if (physicalAddress - Ncr89C105AddressMap.SlotFourBase < Ncr89C105AddressMap.MapSize)
            {
                OnSlavioRefused(physicalAddress, widthBytes, isRead);
                return;
            }
            SbusSlaveFault(physicalAddress, widthBytes, isRead, timeout: false);
        }

        /// <summary>
        /// The 89C105 refused a CPU access (<see cref="Ncr89C105Decoder"/>): an SBus error
        /// acknowledge for the whole SBus access.
        /// </summary>
        /// <remarks>
        /// A doubleword load or store is one two-word burst on the SBus, refused once. The bus
        /// asks about each of its words; the refusal is reported with the first word, at the
        /// burst's address and size. A read traps on the first word, so the second is never made.
        /// </remarks>
        private void OnSlavioRefused(uint physicalAddress, int widthBytes, bool isRead)
        {
            int width = _slavioDecoder.AccessWidth(physicalAddress, widthBytes, out uint first);
            if (width == 8 && first != physicalAddress)
            {
                return;
            }
            SbusSlaveFault(first, width, isRead, timeout: false);
        }

        private bool IsFetching() => _cpu.State.Fetching != 0;

        private bool IsUserTimerMode() => _slavioTimer.UserTimerMode;

        /// <summary>
        /// A CPU access the SBus failed: a read traps at once, a write is recorded in the AFSR.
        /// </summary>
        private void SbusSlaveFault(uint physicalAddress, int widthBytes, bool isRead, bool timeout)
        {
            if (isRead)
            {
                _mmu.RecordBusError(timeout);
                _cpu.SignalAccessErrorTrap();
                return;
            }
            bool supervisor = (_cpu.State.PSR & CpuState.PSR_S) != 0;
            _iommu.RecordAsyncWriteFault(physicalAddress, timeout, widthBytes, supervisor);
        }

        /// <summary>
        /// A control space error (Table 10.1): record it in the SFSR and take the data access exception trap.
        /// </summary>
        private void ControlSpaceError(uint address)
        {
            _mmu.RecordControlSpaceError(address);
            _cpu.SignalAccessError();
        }

        /// <summary>
        /// A load alternate (LDA family): the ASI map of Table 11.1.
        /// </summary>
        private uint ReadAlternate(uint address, int asi, int sizeBytes)
        {
            int decoded = asi & 0x3F;
            switch (decoded)
            {
                case AsiFlushProbe:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return 0;
                    }
                    return _mmu.Probe(address);

                case AsiMmuRegisters:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return 0;
                    }
                    return _mmu.ReadRegister(address);

                case AsiMmuDiagnostics:
                    if (sizeBytes != 4 || !_mmu.ReadDiagnostic(address, out uint diag))
                    {
                        if (sizeBytes != 4)
                        {
                            _mmu.RecordControlSpaceError(address);
                        }
                        _cpu.SignalAccessError();
                        return 0;
                    }
                    return diag;

                case AsiBypass:
                    {
                        uint pa = address & PhysicalMask;
                        _bypassReadInProgress = true;
                        try
                        {
                            return ReadPhysical(pa, _mmu.BypassBusSpace(pa), sizeBytes);
                        }
                        finally
                        {
                            _bypassReadInProgress = false;
                            // Recorded after the read, so an MFSR read does not see itself as the last request.
                            _mmu.RecordBypassAccess(pa, AccessKind.Read);
                        }
                    }

                case AsiInstructionCacheTag:
                case AsiInstructionCacheData:
                case AsiDataCacheTag:
                    // Word accesses only (6.0.4, 6.0.2, 5.0.4); another size is a control space error (Table 10.1).
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return 0;
                    }
                    return decoded == AsiInstructionCacheTag ? _caches.ReadInstructionTag(address)
                         : decoded == AsiInstructionCacheData ? _caches.ReadInstructionWord(address)
                         : _caches.ReadDataTag(address);

                case AsiDataCacheData:
                    // Any size (5.0.2); the array is big-endian like the rest of the machine.
                    {
                        uint value = 0;
                        for (int i = 0; i < sizeBytes; i++)
                        {
                            value = (value << 8) | _caches.ReadDataByte(address + (uint)i);
                        }
                        return value;
                    }

                default:
                    if (decoded >= AsiUserInstruction && decoded <= AsiSupervisorData)
                    {
                        AccessKind kind = AccessKind.Read;
                        if (!_mmu.Translate(address, kind, decoded, out uint pa, out int space, out TranslationFault fault))
                        {
                            RaiseTranslationFault(fault);
                            return 0;
                        }
                        return ReadPhysical(pa, space, sizeBytes);
                    }
                    if (decoded == AsiDataCacheDiagnostics)
                    {
                        throw new NotSupportedException(
                            $"{_config.DisplayName}: load from data cache diagnostic ASI 0x39 at 0x{address:X8} (PC 0x{_cpu.State.PC:X8}). " +
                            "The data cache internal registers are not modelled.");
                    }
                    ControlSpaceError(address);
                    return 0;
            }
        }

        /// <summary>
        /// A store alternate (STA family): the ASI map of Table 11.1.
        /// </summary>
        private void WriteAlternate(uint address, int asi, int sizeBytes, uint value)
        {
            int decoded = asi & 0x3F;
            switch (decoded)
            {
                case AsiFlushProbe:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return;
                    }
                    _mmu.Flush(address);
                    return;

                case AsiMmuRegisters:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return;
                    }
                    _mmu.WriteRegister(address, value);
                    // PE and PC go to the memory controller, which generates and checks parity.
                    _memory.SetParityControl(_mmu.ParityCheckEnabled, _mmu.OddParity);
                    return;

                case AsiMmuDiagnostics:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return;
                    }
                    if (!_mmu.WriteDiagnostic(address, value))
                    {
                        _cpu.SignalAccessError();
                    }
                    return;

                case AsiBypass:
                    WritePhysical(address & PhysicalMask, _mmu.BypassBusSpace(address & PhysicalMask), sizeBytes, value);
                    _mmu.RecordBypassAccess(address & PhysicalMask, AccessKind.Write);
                    return;

                case AsiInstructionCacheFlashClear:
                    // Any type of alternate store clears every valid bit (Table 11.1).
                    _caches.FlashClearInstruction();
                    return;

                case AsiDataCacheFlashClear:
                    _caches.FlashClearData();
                    return;

                case AsiInstructionCacheTag:
                case AsiInstructionCacheData:
                case AsiDataCacheTag:
                    if (sizeBytes != 4)
                    {
                        ControlSpaceError(address);
                        return;
                    }
                    if (decoded == AsiInstructionCacheTag)
                    {
                        _caches.WriteInstructionTag(address, value);
                    }
                    else if (decoded == AsiInstructionCacheData)
                    {
                        _caches.WriteInstructionWord(address, value);
                    }
                    else
                    {
                        _caches.WriteDataTag(address, value);
                    }
                    return;

                case AsiDataCacheData:
                    for (int i = 0; i < sizeBytes; i++)
                    {
                        _caches.WriteDataByte(address + (uint)i, (byte)(value >> (8 * (sizeBytes - 1 - i))));
                    }
                    return;

                default:
                    if (decoded >= AsiUserInstruction && decoded <= AsiSupervisorData)
                    {
                        if (!_mmu.Translate(address, AccessKind.Write, decoded, out uint pa, out int space, out TranslationFault fault))
                        {
                            RaiseTranslationFault(fault);
                            return;
                        }
                        WritePhysical(pa, space, sizeBytes, value);
                        return;
                    }
                    if (decoded == AsiDataCacheDiagnostics)
                    {
                        throw new NotSupportedException(
                            $"{_config.DisplayName}: store to data cache diagnostic ASI 0x39 at 0x{address:X8} (PC 0x{_cpu.State.PC:X8}). " +
                            "The data cache internal registers are not modelled.");
                    }
                    ControlSpaceError(address);
                    return;
            }
        }

        /// <summary>
        /// The trap for a failed alternate-space translation: access error for FT 4, access exception otherwise (Table 10.1).
        /// </summary>
        private void RaiseTranslationFault(TranslationFault fault)
        {
            if (fault == TranslationFault.AccessError)
            {
                _cpu.SignalAccessErrorTrap();
            }
            else
            {
                _cpu.SignalAccessError();
            }
        }

        // The CPU's read of a translated address: from the memory system itself, or over the bus.
        private uint ReadPhysical(uint pa, int space, int sizeBytes)
        {
            if (GoesStraightToMemory(space, pa, sizeBytes))
            {
                if (space <= MicroSparcMmu.BusSpaceFetchCached)
                {
                    return _memory.ReadInstruction(pa, sizeBytes, cached: space == MicroSparcMmu.BusSpaceFetchCached);
                }
                bool cached = space == MicroSparcMmu.BusSpaceDataCached;
                return sizeBytes == 1 ? _memory.ReadData(pa, cached) : _memory.ReadData(pa, sizeBytes, cached);
            }
            return ReadPhysicalOverTheBus(pa, space, sizeBytes);
        }

        // Out of ReadPhysical, so that its stack room is not cleared for every access.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private uint ReadPhysicalOverTheBus(uint pa, int space, int sizeBytes)
        {
            return sizeBytes switch
            {
                1 => _bus.ReadPhysical(pa, space),
                2 => _bus.ReadPhysical16(pa, space),
                _ => _bus.ReadPhysical32(pa, space),
            };
        }

        // The CPU's store to a translated address: to the memory system itself, or over the bus.
        private void WritePhysical(uint pa, int space, int sizeBytes, uint value)
        {
            // A store is never in a fetch space (MicroSparcMmu.MemoryBusSpace).
            if (GoesStraightToMemory(space, pa, sizeBytes))
            {
                bool cached = space == MicroSparcMmu.BusSpaceDataCached;
                if (sizeBytes == 1)
                {
                    _memory.WriteData(pa, (byte)value, cached);
                }
                else
                {
                    _memory.WriteData(pa, sizeBytes, value, cached);
                }
                return;
            }
            WritePhysicalOverTheBus(pa, space, sizeBytes, value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WritePhysicalOverTheBus(uint pa, int space, int sizeBytes, uint value)
        {
            switch (sizeBytes)
            {
                case 1:
                    _bus.WritePhysical(pa, space, (byte)value);
                    break;
                case 2:
                    _bus.WritePhysical16(pa, space, (ushort)value);
                    break;
                default:
                    _bus.WritePhysical32(pa, space, value);
                    break;
            }
        }

        // ── Nested types ─────────────────────────────────────────────────

        /// <summary>
        /// Everything <see cref="BuildBus"/> makes, handed to the constructor.
        /// </summary>
        private readonly struct BoardParts
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly SPARCCpu Cpu;
            public readonly MicroSparcMmu Mmu;
            public readonly Sun4mIommu Iommu;
            public readonly Sun4mSlavio Slavio;
            public readonly Sun4mDma2 Dma2;
            public readonly Sun4mSbus Sbus;
            public readonly byte[]?[] DramBanks;
            public readonly MicroSparcMemoryDataBus DataBus;
            public readonly MicroSparcCacheArrays Caches;
            public readonly MicroSparcMemorySystem Memory;
            public readonly byte[] PromData;
            public readonly BytewideEprom Eprom;

            public BoardParts(SystemBus.SystemBus bus, SPARCCpu cpu, MicroSparcMmu mmu, Sun4mIommu iommu,
                           Sun4mSlavio slavio, Sun4mDma2 dma2, Sun4mSbus sbus, byte[]?[] dramBanks, MicroSparcMemoryDataBus dataBus, MicroSparcCacheArrays caches,
                           MicroSparcMemorySystem memory, byte[] promData, BytewideEprom eprom)
            {
                Bus = bus;
                Cpu = cpu;
                Mmu = mmu;
                Iommu = iommu;
                Slavio = slavio;
                Dma2 = dma2;
                Sbus = sbus;
                DramBanks = dramBanks;
                DataBus = dataBus;
                Caches = caches;
                Memory = memory;
                PromData = promData;
                Eprom = eprom;
            }
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Sun4mMicroSparcMachine _machine;

            public BoardStep(Sun4mMicroSparcMachine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }
    }
}
