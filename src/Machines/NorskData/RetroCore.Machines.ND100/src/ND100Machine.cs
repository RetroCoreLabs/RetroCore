//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//



// TODO: To enable virtual console displays the GameLoop() in the RetroEmulation() must push KEYS not send ASCII..
// SDL_TEXTINPUT vs SDL_KEYDOWN

#define _LOAD_TEST_PROGRAM_
//#define _USE_THREADING_FOR_CONSOLE_ // When defined uses its own thread for console-io. 

using System;
using System.Collections.Generic;
using System.IO;
// The two names this file uses for a debugger address and its address space are the shared debugger's:
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;


// For more information check out http://www.ndwiki.org/wiki/Telemuseums_storage_in_Fetsund
// ND Hardware Description Catalogue http://sintran.com/sintran/library/libhw/HDC-87-EN.pdf
// ND Hardware documentaion: http://sintran.com/sintran/library/libhw/libhw.html

namespace RetroCore.Machines.ND100
{
    [Machine(
        Id = "nd100",
        DisplayName = "ND-100",
        Description = "Norsk Data ND-100 minicomputer with the cards you put in it. Runs SINTRAN III. The operator's console is a serial port.",
        Vendor = "Norsk Data",
        Family = "ND-100",
        Tags = new[] { "minicomputer", "nd", "norsk-data", "nd100", "sintran", "16-bit" },
        CpuClockHz = DeviceTicksPerSecond, // the host counts what the CPU counts: instructions
        StartsAtFullSpeed = true, // as the old program and nd100x; the clock card follows the PC's clock at any speed
        FolderName = "ND100",
        WindowTitle = "ND-100 Emulator",
        ScreenWidth = 640,
        ScreenHeight = 480,
        XFactor = 2,
        YFactor = 2)]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Program files (.bpun, .prog, .bin)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    public partial class ND100Machine : MachineBase
    {
        CpuND100 NDcpu;

        public ND100Memory mem = null;

        // Cached IO device array for fast Clock iteration (no allocation per cycle)
        private IIODevice16[] _ioDevices;

        /// <summary>
        /// Current aggregated interrupt bits from all IO devices.
        /// Bit positions correspond to interrupt levels 10-13.
        /// Used by debugger/test code to check interrupt state.
        /// </summary>
        public ushort AggregatedInterruptBits => _interruptLines.Bits;

        /// <summary>
        /// National 7-bit ISO 646 charset for the LOCAL console (screen + physical
        /// keyboard) only. Defaults to Norwegian for the ND-100 build. The telnet/
        /// TCP path is unaffected — those bytes always stay raw 7-bit.
        /// </summary>
        public Nd100Charset ConsoleCharset { get; set; } = Nd100Charset.Norwegian;

        // Active CPU configuration
        CpuND100.CpuType cpuType = StartCpuType;
        CpuND100.MMSType mmsType = StartMmsType;
        CpuND100.FPPType fppType = StartFppType;
        uint memSize = StartMemSize; // 2 MB (2048 KB) - According to Tor, 2MB RAM is the most normal ND-100 configuration

        // Pending CPU configuration (set via SetCpuConfigValue, applied via ApplyCpuConfig)
        private CpuND100.CpuType _pendingCpuType;
        private CpuND100.MMSType _pendingMmsType;
        private CpuND100.FPPType _pendingFppType;
        private uint _pendingMemSize;
        private bool _hasPendingConfig;

        /// <summary>
        /// True once <see cref="ConsoleBreakRequested"/> is hooked to the TCP console's break line.
        /// </summary>
        private bool _consoleBreakHooked;

        // Configured CPU identity as reported by the VERSN instruction (opcode 140133).
        //
        // These are NOT part of the pending/rebuild set: they need no CPU or memory rebuild, so they are
        // written straight through to the live CPU (like "charset"). They are however remembered here so
        // that ApplyCpuConfig(), which throws the CpuND100 away and builds a new one, can re-apply them.
        //
        // null / -1 means "never configured" -> the CpuND100 defaults are left untouched, which keeps the
        // historical hardcoded values bit-for-bit.
        private byte[] _versnInstallationNumber;   // 16 bytes, or null when not configured
        private int _versnMicrocodeVersion = -1;   // 0..0x7FFF, or -1 when not configured
        private int _versnPrintVersion = -1;       // 0..0x0FFF, or -1 when not configured
        // Decoded VERSN A-register identity fields. Each is -1 until configured, so an unset field keeps
        // whatever CpuND100's per-CPU-type default put there. "print_version" is the LEGACY composite and
        // simply writes all four of these at once (see SetCpuConfigValue).
        private int _versnPrintNumber = -1;        // 0..7    (A bits 15-13), or -1 when not configured
        private int _versnPrintRelease = -1;       // 0..7    (A bits 6-4),   or -1 when not configured
        private int _versnEcoLevel = -1;           // 0..31   (A bits 12-8),  or -1 when not configured

        // Friendly (decoded-field) view of the same back-wiring PROM. -1 means "never configured", in
        // which case the byte(s) coming from the raw image / the CpuND100 default are left alone.
        //
        // PRECEDENCE (documented contract):
        //   1. "installation_number" writes ALL SIXTEEN bytes verbatim - it is the raw escape hatch and
        //      can deliberately produce an INVALID PROM (wrong signature) to test the fall-through path.
        //   2. Any friendly key then OVERLAYS its own field bytes on top of that image, and additionally
        //      FORCES the 0x55/0xAA signature into bytes 6-7, because a friendly key can only have been
        //      set with the intention that SINTRAN's GCPUNR actually reads the value.
        // Order of the .ini lines does not matter: the whole overlay is recomputed on every change.
        private int _versnCpuNumber = -1;          // 0..0xFFFF (SYSNO), or -1 when not configured
        private int _versnSystemType = -1;         // 0..0xFFFF (HWINFO(2)), or -1 when not configured
        private int _versnLegalUsers = -1;         // 0..0xFF (NLEGU byte), or -1 when not configured

        // ── ND-500 / ND-5000 (SAMSON) CPU identity (Task #9) ────────────────────────────────────
        // Pushed onto every attached octobus ND-5000 station (and, once Task #10 lands, the ND500
        // 3022 servicer) at attach time via ApplyNd500Identity(). Like the VERSN identity above these
        // are NOT part of the pending/rebuild set - they are written straight through and remembered so
        // a re-attach re-applies them. -1 / null means "never configured": the station/servicer
        // CONSTRUCTOR default stands (CpuTypeAndModel 0, MicroVersion 0x2E9A/027232B, CpuParameter
        // 0x0038, the ND-5800 model byte - see OctobusND5000Station ctor + Nd500MicrocodeServicer). Configuring a field
        // only makes sense when you want a value OTHER than that default (e.g. a non-5800 model, or a
        // version sourced from the loaded control store per Task #16).
        private int _nd500CpuTypeAndModel = -1;    // ACCP micro-cmd 3: type (bits 6-4) / model (bits 3-0), e.g. 0x38
        private int _nd500MicroVersion = -1;       // 3RMICV microprogram version halfword, e.g. 0x2E9A (027232B)
        private int _nd500CpuParameter = -1;       // 3RMICV CPUPAR halfword, e.g. 0x0038 (ND-5800 model byte)
        private int[] _nd500SystemParameters;      // up to 3 LOAD-SYSTEM-PARAMETERS words, or null when not configured

        /// <summary>
        /// SINTRAN III version whose CPU-identity conventions the emulated back-wiring PROM should follow.
        /// </summary>
        /// <remarks>
        /// The back-wiring PROM reader GCPUNR is an L-VERSION ADDITION. Version K and earlier do not
        /// auto-detect CPU identity at all - the operator enters CPU number and CPU type into the
        /// NEW-SYSTEM program and they are stored in the disk image. Worse, K actively HALTS when it sees
        /// the GCPUNR signature (see <see cref="CpuND100.VersnPromSignatureNone"/>), so the two
        /// generations need opposite PROM contents from the very same emulated CPU.
        ///
        /// Since 2026-10-29 the DEFAULT PROM has no signature (CpuND100.DefaultInstallationNumber), so a
        /// K pack and an L pack both boot with no configuration at all: K because the signature it
        /// stops on is absent, L because GCPUNR exits on a missing signature and the pack keeps its own
        /// CPU NUMBER / CPU TYPE. The signature is switched on only when the user sets cpu_number,
        /// system_type or legal_users, because those are only read when it is present. "Config sintran K"
        /// then keeps the signature off even with those keys set, for a K pack whose ini carries them.
        /// </remarks>
        public enum SintranVersion
        {
            /// <summary>Not configured. The signature follows the identity keys: off until one is set, on afterwards.</summary>
            Unset = 0,

            /// <summary>Version K and earlier: no back-wiring-PROM auto-detection, and the GCPUNR signature is fatal.</summary>
            K,

            /// <summary>Version L: GCPUNR introduced.</summary>
            L,

            /// <summary>Version M: GCPUNR as in L.</summary>
            M,

            /// <summary>Version N: GCPUNR as in L.</summary>
            N
        }

        // Which SINTRAN generation the PROM should present itself to. Unset keeps the historical default.
        private SintranVersion _sintranVersion = SintranVersion.Unset;

        /// <summary>
        /// True when the configured SINTRAN reads the back-wiring PROM via GCPUNR (version L and later,
        /// and the unconfigured default), false for version K and earlier.
        /// </summary>
        private bool SintranUsesGcpunr => _sintranVersion != SintranVersion.K;

        /// <summary>
        /// Lowest microprogram version SINTRAN accepts during boot: octal 013 = decimal 11.
        /// A smaller value makes SINTRAN reject the CPU, so the config setter refuses it.
        /// </summary>
        private const int MinimumSintranMicrocodeVersion = 0x0B;

        /// <summary>
        /// Makes the ND-100 the way a host program does it: every host makes the machine it finds
        /// in the list with no arguments. The clock card then follows the host's clock.
        /// </summary>
        public ND100Machine() : this(MachineEnvironment.Console)
        {
        }

        public ND100Machine(MachineEnvironment env, string configID = "")
            : this(env, BuildFirstMemory(env))
        {
        }

        // This repository's machine base is given the bus and the CPU when it is made. So the
        // memory (it builds the bus) and the CPU are made first, one constructor step each.
        private ND100Machine(MachineEnvironment env, ND100Memory memory)
            : this(env, memory, new CpuND100(memory.Bus, StartCpuType, StartMmsType, StartFppType))
        {
        }

        private ND100Machine(MachineEnvironment env, ND100Memory memory, CpuND100 ndCpu) : base(memory.Bus, ndCpu)
        {

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal; // Set default numeric to Octal

            Environment = env;

            mem = memory;

            NDcpu = ndCpu;
            // The CPU asks the memory class which addresses hold memory and of which kind,
            // because a card's own memory lies over main memory (see ND100Memory).
            NDcpu.PhysicalMemory = mem;

            // No CPU-level throttling — the ND-100 RTC uses wall-clock 20ms timing
            // for real-time pacing, so CpuBase throttling is unnecessary and harmful.
            // ClockSpeed = 0 disables the per-batch Thread.Sleep in ExecuteOneClockCycle.
            NDcpu.ClockSpeed = 0;

            // Batch size for Avalonia EmulationService.
            // Console debugger uses Run(addr, -1) which runs continuously.
            // Avalonia needs a finite batch so it can yield the lock for debugger access.
            // 500K gives ~10ms batches which balances throughput with debugger responsiveness.
            // The old base class had a field for this batch size (cycles_pr_frame). This
            // repository's machine base has none, so nothing is set here.

            // Cache IO device array for fast Clock iteration (no allocation per cycle)
            CacheIODevices();

            // Register disk controllers with the centralized storage system
            RegisterDiskControllers();

            // Wire up machine-level IDENT handler (new SystemBus path)
            NDcpu.OnIdentIODevice = IdentIODevice;

            RegisterScheduledDevices();
            ConnectionManager.OnActiveConsoleOutput += ConsoleOutput;
            mem.OnActiveTerminalChanged = (idx) => ConnectionManager.SwitchConsole(idx);

            // Register default console terminal (terminal 0) with ConnectionManager for tracking
            var defaultConsole = mem.DefaultConsoleTerminal;
            if (defaultConsole != null)
            {
                ConnectionManager.RegisterConsoleDevice(defaultConsole);
            }

            // Initialize UI interface
            WindowTitle = "Norsk Data - " + cpuType.ToString();
            //base.ScreenWidth = 256;
            //base.ScreenHeight = 256;
            // (The scale of 2 by 2 that was set here on the old base class is in the [Machine] lines above.)


            // Initialize pending config from current defaults
            _pendingCpuType = cpuType;
            _pendingMmsType = mmsType;
            _pendingFppType = fppType;
            _pendingMemSize = memSize;
            _hasPendingConfig = false;

            AddTerminalText(WindowTitle);
            AddTerminalText("\r\n");
        }

        /// <summary>
        /// Cache the IO device array from SystemBus for zero-allocation Clock cycles.
        /// Called once during setup. No hot-plugging support.
        /// </summary>
        private void CacheIODevices()
        {
            var deviceList = systemBus.GetIODevices16();
            _ioDevices = new IIODevice16[deviceList.Count];
            for (int i = 0; i < deviceList.Count; i++)
            {
                _ioDevices[i] = deviceList[i];
            }
        }

        /// <summary>
        /// Register all IO device controllers with the centralized storage/controller system.
        /// Iterates SystemBus devices and registers storage controllers with descriptive IDs.
        /// Safe to call multiple times — skips controllers already registered via HasController().
        /// </summary>
        private void RegisterDiskControllers()
        {
            int smdIndex = 0;
            int floppyIndex = 0;
            int winchesterIndex = 0;
            int scsiIndex = 0;
            int hawkIndex = 0;
            int papertapeReaderIndex = 0;
            int papertapeWriterIndex = 0;
            int terminalIndex = 0;
            int hdlcIndex = 0;
            int ethernetIndex = 0;

            // Get devices from SystemBus (ND100Memory implements ISystemBus)
            var deviceList = systemBus.GetIODevices16();
            for (int i = 0; i < deviceList.Count; i++)
            {
                NDBusDeviceBase device = deviceList[i] as NDBusDeviceBase;
                if (device == null) continue;

                if (device is NDBusDiscControllerSMD)
                {
                    string controllerId = $"smd{smdIndex}";
                    smdIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusFloppyDMA)
                {
                    string controllerId = $"floppy{floppyIndex}";
                    floppyIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);

                    // Wire control-word autoload (IOX+3 bit 2 = "Load floppy monitor"): when the
                    // ND-100 asserts autoload, the controller calls back here to read the BPUN
                    // bootstrap from this floppy and DMA it into ND-100 memory. controllerId is
                    // block-scoped to this loop iteration, so the capture is per-controller.
                    ((NDBusFloppyDMA)device).OnAutoloadRequest =
                        (unit) => LoadFloppyBpunIntoMemory(controllerId, unit);
                    // The card sends the bootstrap itself now, as the real one does; the callback
                    // above is not called any more (NDBusFloppyDMA.Load.cs).
                    ((NDBusFloppyDMA)device).SendsLoadBytes = true;
                }
                else if (device is NDBusDiscControllerWinchester)
                {
                    string controllerId = $"winchester{winchesterIndex}";
                    winchesterIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusDiscControllerSCSI scsiController)
                {
                    string controllerId = $"scsi{scsiIndex}";
                    scsiIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, scsiController);
                    scsiController.WireSCSIDiskCallbacks();
                }
                else if (device is NDBusDiscControllerHawk)
                {
                    string controllerId = $"hawk{hawkIndex}";
                    hawkIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusPapertapeReader)
                {
                    string controllerId = $"papertape{papertapeReaderIndex}";
                    papertapeReaderIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusPapertapeWriter)
                {
                    string controllerId = $"papertapew{papertapeWriterIndex}";
                    papertapeWriterIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusTerminal)
                {
                    string controllerId = $"term{terminalIndex}";
                    terminalIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusHDLC)
                {
                    string controllerId = $"hdlc{hdlcIndex}";
                    hdlcIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                }
                else if (device is NDBusEthernetII || device is NDBusEthernetIIShared)
                {
                    // Both the 68K-firmware card (NDBusEthernetII) and the native HLE card
                    // (NDBusEthernetIIHle : NDBusEthernetIIShared) get an "ethernet{n}" controller id.
                    string controllerId = $"ethernet{ethernetIndex}";
                    ethernetIndex++;
                    if (HasController(controllerId)) continue;
                    AddController(controllerId, device);
                    if (device is NDBusEthernetII parityCard)
                        ConnectBusParity(parityCard);
                    // On the machine's list of network cards, for the net.* commands.
                    Ethernet.Adopt(device is NDBusEthernetII firmwareCard
                        ? firmwareCard.NetworkConnection
                        : ((NDBusEthernetIIShared)device).NetworkConnection, controllerId);
                }
            }

            // The drives of these cards, for machine.slots and machine.mount (ND100Machine.Drives.cs).
            RefreshDriveSlots();
        }

        /// <summary>
        /// Create a new controller instance by type name for dynamic controller creation.
        /// </summary>
        public object CreateController(string controllerType, string controllerId)
        {
            switch (controllerType.ToLower())
            {
                case "smd":
                    return new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, 0);
                case "floppy":
                    return new NDBusFloppyDMA(0);
                default:
                    // The old base class logged this and returned null; it had no controller types of its own.
                    Logger.Log($"CreateController not implemented for {GetType().Name}. Override in derived class to support dynamic controller creation.", Logger.LogLevel.Error);
                    return null;
            }
        }

        /// <summary>
        /// Create and register a device dynamically after machine construction.
        /// Used by the 'device add' console command. Mirrors the switch in ND100Memory constructor.
        /// </summary>
        /// <param name="deviceType">Device type identifier (TERM, SMD, FX, FD, HD, ECC, SCSI, etc.)</param>
        /// <param name="deviceParam">Device parameter (terminal number, controller number, etc.)</param>
        /// <param name="tcpPort">TCP server port for --port= flag (0 = not specified)</param>
        /// <param name="listenPort">HDLC --listen= port (0 = not specified)</param>
        /// <param name="connectEndpoint">HDLC --connect= host:port (null = not specified)</param>
        /// <param name="netSpec">ETH / ETHHLE --net= host network spec, read by the shared host path
        /// (RetroCore.Buses.NDBus.Network.LanceHostLink.SpecHelp): "nat" (built-in NAT), "pcap[:&lt;adapter&gt;]" (host NIC),
        /// "tcp:host:port" / "listen:port" / "hub:port" / "udp" (links to other emulators). null = card not networked.</param>
        /// <param name="serialSpec">HDLC --serial= host serial port: "COM10", "COM10:115200",
        /// "/dev/ttyACM0[:baud]" (null = not specified). The frames go out on the port unchanged,
        /// for a USB HDLC gateway.</param>
        /// <param name="lineBitRate">SYNCMODEM --bitrate= line clock in bits per second for a
        /// --listen= / --connect= line (0 = not specified, the card's default).</param>
        /// <returns>Created device, or null on failure</returns>
        public NDBusDeviceBase CreateAndRegisterDevice(string deviceType, byte deviceParam, int tcpPort = 0, int listenPort = 0, string connectEndpoint = null, string netSpec = null, string serialSpec = null, int lineBitRate = 0)
        {
            NDBusDeviceBase device = null;
            string busDeviceType = "";
            LastAddError = null;

            switch (deviceType.Trim().ToUpper())
            {
                case "TERM":
                {
                    var term = new NDBusTerminal(deviceParam);
                    if (IsIoAddressTaken(term, deviceType, deviceParam)) return null;

                    if (tcpPort > 0)
                    {
                        // --port=PORT — register with ConnectionManager TCP server
                        ConnectionManager.OpenTerminalPort(tcpPort);
                        ConnectionManager.RegisterTcpDevice(term, tcpPort);
                    }
                    else
                    {
                        // Virtual console (default, no flag)
                        mem.AddTerminalToVirtualConsole(term);
                        ConnectionManager.RegisterConsoleDevice(term);
                    }

                    device = term;
                }
                break;

                case "ETH":
                {
                    var eth = new NDBusEthernetII(deviceParam);
                    if (IsIoAddressTaken(eth, deviceType, deviceParam)) return null;

                    // --net=<spec>: bridge the card onto the host network through the shared host
                    // path (NAT, a host NIC, or a link to other emulators), so its frames leave the box.
                    if (!string.IsNullOrEmpty(netSpec))
                    {
                        if (eth.AttachNetwork(netSpec, out string netMessage))
                            Logger.Log($"[ND100] ETH {deviceParam} {netMessage}", Logger.LogLevel.Device);
                        else
                            Logger.Log($"[ND100] ETH {deviceParam} --net={netSpec}: {netMessage}", Logger.LogLevel.Error);
                    }

                    device = eth;
                }
                break;

                case "ETHHLE":
                {
                    // Native high-level-emulation Ethernet II card (no 68K CPU / no ENCOS firmware) -
                    // the nd100x C-port target. Same bus address / IDENT / level as "ETH"; a machine
                    // boots one or the other at a given thumbwheel slot.
                    var ethHle = new NDBusEthernetIIHle(deviceParam);
                    if (IsIoAddressTaken(ethHle, deviceType, deviceParam)) return null;

                    if (!string.IsNullOrEmpty(netSpec))
                    {
                        if (ethHle.AttachNetwork(netSpec, out string netMessage))
                            Logger.Log($"[ND100] ETHHLE {deviceParam} {netMessage}", Logger.LogLevel.Device);
                        else
                            Logger.Log($"[ND100] ETHHLE {deviceParam} --net={netSpec}: {netMessage}", Logger.LogLevel.Error);
                    }

                    device = ethHle;
                }
                break;

                case "HDLC":
                {
                    var hdlc = new NDBusHDLC(deviceParam, "", enableDMA: true);
                    if (IsIoAddressTaken(hdlc, deviceType, deviceParam)) return null;

                    if (!string.IsNullOrEmpty(serialSpec))
                    {
                        // --serial=COMx[:baud] — ConnectionManager creates a SerialModem on the host port
                        if (RetroCore.Buses.NDBus.Serial.SerialModem.TryParseSpec(serialSpec, out string sPort, out int sBaud))
                        {
                            if (!ConnectionManager.RegisterStreamSerial(hdlc, sPort, sBaud))
                            {
                                Logger.Log($"[ND100] HDLC {deviceParam}: could not open serial port {sPort} (see the log line above); the controller is added without a line", Logger.LogLevel.Error);
                            }
                        }
                        else
                        {
                            Logger.Log($"[ND100] Invalid --serial= format: {serialSpec} (expected COMx[:baud] or /dev/ttyX[:baud])", Logger.LogLevel.Error);
                        }
                    }
                    else if (listenPort > 0)
                    {
                        // --listen=PORT — ConnectionManager creates modem in server mode
                        ConnectionManager.RegisterStreamServer(hdlc, listenPort);
                    }
                    else if (!string.IsNullOrEmpty(connectEndpoint))
                    {
                        // --connect=host:port — ConnectionManager creates modem in client mode
                        int colonIndex = connectEndpoint.LastIndexOf(':');
                        if (colonIndex > 0 && int.TryParse(connectEndpoint.Substring(colonIndex + 1), out int cPort))
                        {
                            string cHost = connectEndpoint.Substring(0, colonIndex);
                            ConnectionManager.RegisterStreamClient(hdlc, cHost, cPort);
                        }
                        else
                        {
                            Logger.Log($"[ND100] Invalid --connect= format: {connectEndpoint} (expected host:port)", Logger.LogLevel.Error);
                        }
                    }

                    device = hdlc;
                }
                break;

                case "PT":
                    device = new NDBusPapertapeReader(deviceParam);
                    busDeviceType = "PT";
                    break;

                case "PTW":
                    device = new NDBusPapertapeWriter(deviceParam);
                    busDeviceType = "PW";
                    break;

                case "SYNCMODEM":
                case "1050":
                {
                    // Synchronous modem buffer card (1050): param 0-15 = modems 1-16 (IOX 100-177,
                    // 1100-1177). Without --listen= / --connect= no modem is plugged in, so the
                    // card only runs in its test mode (ICW bit 3). With one, the TCP modem the
                    // HDLC card also uses becomes the line, clocked at --bitrate= (SyncModemStreamLine).
                    var syncModem = new NDBusSyncModem(deviceParam);
                    if (IsIoAddressTaken(syncModem, deviceType, deviceParam)) return null;
                    if (lineBitRate > 0)
                        syncModem.LineBitRate = lineBitRate;

                    if (listenPort > 0)
                    {
                        ConnectionManager.RegisterStreamServer(syncModem, listenPort);
                    }
                    else if (!string.IsNullOrEmpty(connectEndpoint))
                    {
                        int colonIndex = connectEndpoint.LastIndexOf(':');
                        if (colonIndex > 0 && int.TryParse(connectEndpoint.Substring(colonIndex + 1), out int cPort))
                        {
                            ConnectionManager.RegisterStreamClient(syncModem, connectEndpoint.Substring(0, colonIndex), cPort);
                        }
                        else
                        {
                            Logger.Log($"[ND100] Invalid --connect= format: {connectEndpoint} (expected host:port)", Logger.LogLevel.Error);
                        }
                    }

                    device = syncModem;
                }
                break;

                case "FD":
                    device = new NDBusFloppyPIO(deviceParam);
                    busDeviceType = "FD";
                    break;

                case "FX":
                    device = new NDBusFloppyDMA(deviceParam);
                    busDeviceType = "FD";
                    break;

                case "HAWK":
                    device = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, deviceParam);
                    busDeviceType = "BD";
                    break;

                case "HD":
                case "WD":
                case "506":
                    device = new NDBusDiscControllerWinchester(deviceParam);
                    busDeviceType = "HD";
                    break;

                case "ECC":
                    device = new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, deviceParam);
                    busDeviceType = "BD";
                    break;

                case "SMD-10":
                case "SMD":
                    device = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, deviceParam);
                    busDeviceType = "BD";
                    break;

                case "SMD-15":
                    device = new NDBusDiscControllerSMD(ControllerType.SMD_15MHZ_CONTR, deviceParam);
                    busDeviceType = "BD";
                    break;

                case "SCSI":
                    device = new NDBusDiscControllerSCSI(deviceParam);
                    busDeviceType = "SI";
                    break;

                case "3022":
                case "ND500":
                    device = new NDBusND500IF(deviceParam);
                    break;

                case "3096":
                case "3109":
                case "ND5000":
                    device = new NDBusOctobus(deviceParam);
                    break;

                default:
                    LastAddError = "Unknown device type '" + deviceType + "'";
                    return null;
            }

            if (device == null)
                return null;

            // Reject a DUPLICATE on the same thumbwheel (device number): two controllers whose IOX
            // address ranges overlap cannot coexist on the bus - the IOX decode, IDENT and the
            // interrupt all collide, and the device appears to "never answer". Only the FIRST
            // controller is kept; the duplicate is reported LOUDLY and not registered.
            if (IsIoAddressTaken(device, deviceType, deviceParam)) return null;

            mem.RegisterIODevice(device, busDeviceType);
            RefreshDeviceCache();

            return device;
        }

        /// <summary>
        /// Tells whether another card already answers on the I/O addresses of <paramref name="device"/>,
        /// and if so says it in the log and in <see cref="LastAddError"/>. Asked for a card with a line or
        /// a network BEFORE the line is connected: a refused card must not keep a port or a place on a server.
        /// </summary>
        private bool IsIoAddressTaken(NDBusDeviceBase device, string deviceType, byte deviceParam)
        {
            NDBusDeviceBase clash = FindIoAddressClash(device);
            if (clash != null)
            {
                Logger.Log("==================== ND-100 BUS CONFIGURATION ERROR ====================", Logger.LogLevel.Error);
                Logger.Log($"  Cannot add '{deviceType} {deviceParam}': DUPLICATE device number (thumbwheel).", Logger.LogLevel.Error);
                Logger.Log($"  Its IOX address {Numeric.Num2Str((uint)device.NDBusAddressBase)} overlaps the already-registered", Logger.LogLevel.Error);
                Logger.Log($"  controller '{clash.Name}' (IOX {Numeric.Num2Str((uint)clash.NDBusAddressBase)}, IDENT {Numeric.Num2Str(clash.IdentCode)}, level {clash.InterruptLevel}).", Logger.LogLevel.Error);
                Logger.Log($"  Each controller needs a UNIQUE device number. The FIRST controller is kept;", Logger.LogLevel.Error);
                Logger.Log($"  this duplicate is IGNORED. Remove the extra 'device add {deviceType} {deviceParam}' from your config.", Logger.LogLevel.Error);
                Logger.Log("=======================================================================", Logger.LogLevel.Error);
                LastAddError = $"{deviceType} {deviceParam} is not added: its I/O address {Numeric.Num2Str((uint)device.NDBusAddressBase)} is already used by '{clash.Name}'";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Returns the already-registered IO device whose IOX address range overlaps
        /// <paramref name="candidate"/> (same thumbwheel / device number), or null when the
        /// candidate's range is free. Two controllers sharing IOX addresses collide on decode,
        /// IDENT and interrupt, so the second must be rejected.
        /// </summary>
        private NDBusDeviceBase FindIoAddressClash(NDBusDeviceBase candidate)
        {
            var devs = systemBus?.GetIODevices16();
            if (devs == null)
                return null;

            int cLo = candidate.NDBusAddressBase;
            int cHi = candidate.NDBusAddressBase + candidate.NDBusAddressLength - 1;
            for (int i = 0; i < devs.Count; i++)
            {
                if (devs[i] is NDBusDeviceBase d && !ReferenceEquals(d, candidate))
                {
                    int lo = d.NDBusAddressBase;
                    int hi = d.NDBusAddressBase + d.NDBusAddressLength - 1;
                    if (cLo <= hi && lo <= cHi) // ranges overlap
                        return d;
                }
            }
            return null;
        }

        /// <summary>
        /// Rebuild the cached IO device array and re-register disk controllers.
        /// Called after dynamically adding devices via CreateAndRegisterDevice().
        /// </summary>
        public void RefreshDeviceCache()
        {
            CacheIODevices();

            // The new card gets its clock from the scheduler and its interrupt lines into the
            // CPU. (The old machine clocked the whole cached list itself after every
            // instruction, so making the list again was all it took.)
            RegisterClocksOfNewCards();

            // Re-register disk controllers (skips already-registered ones)
            RegisterDiskControllers();
        }

        /// <summary>
        /// Clock all 16-bit IO devices and aggregate interrupt bits.
        /// Uses cached device array for zero allocations.
        /// </summary>
private void ClockIODevice(int i, in SchedulerTick tick)
        {
            {
                var device = _ioDevices[i];

                // EXCEPTION ISOLATION (2026-07-28). Previously this called device.Clock()
                // unguarded, so ONE device throwing aborted the whole loop and every device
                // AFTER it silently stopped being clocked for the rest of the run.
                //
                // That is not a theoretical hazard - it is a silent-failure machine:
                //  * Terminal INPUT is delivered only from NDBusTerminal.Clock() (it dequeues
                //    inputQueue and raises the level-12 interrupt). Terminal OUTPUT is
                //    synchronous with the IOX write during instruction execution and needs no
                //    clock at all. So a device that throws EARLY in the array leaves a machine
                //    that still prints perfectly but accepts no keystrokes - which reads like a
                //    hung OS, not like a device fault.
                //  * Registration order decides who gets silenced. In the ND-5000 octobus
                //    harness the order is FX, SMD, HD, ND5000, TERM5, TERM6, TERM7 - the
                //    octobus card is clocked BEFORE all three terminals.
                //
                // Isolate per device: a faulty device loses its own tick, not everyone else's.
                // A/B GATE: RETROCORE_ND100_CLOCK_ISOLATION=0 restores the ORIGINAL unguarded
                // call. Kept because the isolation was added while chasing a dead ND-100 console
                // and then MEASURED to catch nothing (0 faults) - so it is NOT established that
                // it changed behaviour, only that it is correct. This gate is how that gets
                // settled instead of assumed.
                if (_clockIsolationDisabled)
                {
                    ((NDBusDeviceBase)device).Clock(in tick);
                    return;
                }

                try
                {
                    ((NDBusDeviceBase)device).Clock(in tick);
                }
                catch (Exception ex)
                {
                    // Log ONCE per device. A device that throws every tick would otherwise
                    // bury the log (and the throttle keeps this off the hot path afterwards).
                    if (_clockFaultLogged == null)
                        _clockFaultLogged = new HashSet<int>();
                    if (_clockFaultLogged.Add(i))
                    {
                        string report =
                            $"IO device Clock() threw and was isolated: index {i} " +
                            $"'{device?.GetType().Name}' - {ex.GetType().Name}: {ex.Message}";
                        // Recorded on the machine as well as logged: Logger output does NOT reach
                        // test output, so a harness had no way to tell "isolation saved the run"
                        // apart from "nothing ever threw". Those are completely different findings
                        // and must not be guessed at from a passing run.
                        _clockFaults.Add(report + "\n" + ex.StackTrace);
                        Logger.Log(
                            "[ND100] " + report + ". Devices after it are NO LONGER silenced, " +
                            "but this device is faulty.",
                            Logger.LogLevel.Machine);
                    }
                }

                // Aggregate regardless: a device that failed to tick may still be holding a
                // valid interrupt bit from an earlier tick, and dropping it here would be a
                // second, quieter bug.
                // (The card keeps its interrupt bits itself, and the ND bus's interrupt lines
                // object reads them whenever they change, so nothing is gathered here now.)
            }
        }

        /// <summary>
        /// Device indices whose <c>Clock()</c> has already been reported as throwing, so the
        /// isolation log in <see cref="ClockIODevices"/> fires once per device rather than
        /// every tick. Null until the first fault, to keep the normal path allocation-free.
        /// </summary>
        private HashSet<int>? _clockFaultLogged;

        /// <summary>
        /// True to restore the original unguarded <c>device.Clock()</c> call, so the isolation can
        /// be A/B tested rather than assumed. Set from the <c>nd100_clock_isolation</c>
        /// configuration key (<c>off</c> disables isolation); the RETROCORE_ND100_CLOCK_ISOLATION
        /// environment variable still works as a deprecated fallback, where <c>0</c> means off.
        /// </summary>
        /// <remarks>
        /// WAS <c>static readonly</c>, WHICH MADE IT UNSETTABLE. Initialised from the environment
        /// at type initialisation, it froze for the whole process: in a test run the first test to
        /// touch this type decided the value for every test after it, so setting it per-test
        /// worked or silently did nothing depending on test order. That is the worst shape a knob
        /// can have - the run still completes and prints a report, so a setting that never applied
        /// reads exactly like a measurement.
        ///
        /// Now an instance field, seeded once at construction and settable afterwards. It is still
        /// a plain field read on the per-tick path, so the fix costs nothing where it matters.
        /// Full catalog and root cause:
        /// E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md
        /// </remarks>
        // NOTE: the fallback helper is used rather than a bare read because MachineBase has an
        // instance member named Environment which shadows System.Environment in this class.
        private bool _clockIsolationDisabled =
            (RetroCore.Buses.NDBus.Configuration.LegacyEnvFallback.GetFlag(
                "RETROCORE_ND100_CLOCK_ISOLATION", "nd100_clock_isolation") == false);

        /// <summary>
        /// Whether per-device <c>Clock()</c> fault isolation is active. <c>true</c> (the default)
        /// guards each device; <c>false</c> restores the original unguarded call for A/B testing.
        /// </summary>
        public bool ClockIsolationEnabled
        {
            get => !_clockIsolationDisabled;
            set => _clockIsolationDisabled = !value;
        }

        /// <summary>
        /// Backing store for <see cref="ClockFaults"/>: one entry per distinct IO device whose
        /// <c>Clock()</c> threw, with the exception type, message and stack.
        /// </summary>
        private readonly List<string> _clockFaults = new();

        /// <summary>
        /// IO devices whose <c>Clock()</c> threw and was isolated by <see cref="ClockIODevices"/>,
        /// one entry per device. EMPTY means no device ever threw.
        /// </summary>
        /// <remarks>
        /// Exposed because <c>Logger.Log</c> does not reach test output, so a harness otherwise
        /// cannot distinguish "a device threw and isolation kept the machine alive" from "nothing
        /// ever threw and the run passed for some other reason". Those are different findings and
        /// guessing between them from a green run is exactly the mistake to avoid.
        /// </remarks>
        public IReadOnlyList<string> ClockFaults => _clockFaults;

        /// <summary>
        /// Identify IO device on given interrupt level.
        /// Scans cached devices for active interrupt, returns ident code and clears interrupt.
        /// Used by IDENT instruction.
        /// </summary>
        /// <param name="level">Interrupt level (10-13)</param>
        /// <returns>Ident code if device found, -1 otherwise</returns>
        public int IdentIODevice(ushort level)
        {
            if (_ioDevices == null) return -1;
            if (level < 10 || level > 13) return -1;

            ushort levelBit = (ushort)(1 << level);

            for (int i = 0; i < _ioDevices.Length; i++)
            {
                var device = _ioDevices[i];
                if ((device.InterruptBits & levelBit) != 0)
                {
                    // Device has active interrupt on this level
                    ushort ident = device.Identify(level);


#if DEBUG_DETAIL
                    if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                    {
                        Logger.Log($"[IDENT] Found device [{device.Name}] with active interrupt on Lvl {level}, ident {Numeric.Num2Str(ident)}", Logger.LogLevel.Device);
                    }
#endif

                    return ident;
                }
            }

            Logger.Log($"[IDENT] Unable to find device with active interrupt on Lvl {level}", Logger.LogLevel.Device);
            return -1;
        }

        // DMA event handlers removed - devices now use DMABus (ISystemBus) directly

        /// <summary>
        /// Attach a file to a specific device via StorageManager.
        /// If byte[] data is provided, mounts from memory. Otherwise mounts from file path.
        /// </summary>
        public bool AttachDeviceFile(string deviceType, string fname, byte[]? data, bool loadBootStrap = false)
        {
            LastAttachError = null;

            var (controllerId, unit) = ResolveBootDevice(deviceType);
            if (controllerId == null)
            {
                // Error, not Dbg: this is a hard attach failure the operator must see. The storage
                // layer already reports its own Mount failures at Error level, so both causes of a
                // failed ATTACH now land in the same log.
                LastAttachError = $"no controller matches device '{deviceType}' — check 'controller list' for the devices this machine actually has";
                Logger.Log($"Cannot resolve controller for '{deviceType}' — attach failed", Logger.LogLevel.Error);
                return false;
            }

            // A SCSI unit takes an optional "TYPE:" prefix on the file name, as nd100x
            // --scsiN=[TYPE:]FILE: "attach SCSI1 tape:backup.tap" makes SCSI id 1 the
            // Tandberg TDC 3600 streamer on that SIMH .tap image; no prefix (or "hdd:")
            // is the Micropolis disk. A unit keeps the type it was first given; a
            // different type on the same id is refused, as nd100x refuses it.
            if (GetController(controllerId) is NDBusDiscControllerSCSI scsiController)
            {
                if (!NDBusDiscControllerSCSI.TrySplitUnitTypePrefix(fname, out var unitType, out string unitFile, out string prefixError))
                {
                    LastAttachError = $"{controllerId}:{unit} — {prefixError}";
                    Logger.Log($"SCSI attach '{fname}' refused: {prefixError}", Logger.LogLevel.Error);
                    return false;
                }
                if (!scsiController.SetUnitType(unit, unitType))
                {
                    var current = scsiController.GetUnitType(unit);
                    LastAttachError = current != NDBusDiscControllerSCSI.ScsiUnitType.None && current != unitType
                        ? $"{controllerId}:{unit} — unit {unit} is already attached as '{NDBusDiscControllerSCSI.UnitTypeName(current)}'"
                        : $"{controllerId}:{unit} — type '{NDBusDiscControllerSCSI.UnitTypeName(unitType)}' is not implemented (only 'hdd' and 'tape')";
                    return false;
                }
                fname = unitFile;
            }

            bool res;
            if (data != null)
            {
                res = StorageManager.MountFromData(controllerId, unit, fname, data, readOnly: false);
            }
            else
            {
                res = StorageManager.Mount(controllerId, unit, fname, readOnly: false);
            }

            if (!res)
            {
                // Carry the specific storage reason (not found / access denied / locked by another
                // process) out to the caller, naming the slot it was destined for.
                // This repository's storage manager keeps the reason only when another writer has the
                // image (OpenProblem); "not found" and "access denied" are in its log line only.
                LastAttachError = $"{controllerId}:{unit} — {StorageManager.OpenProblem(fname) ?? "the image could not be opened (the reason is in the log)"}";
                return false;
            }

            if (loadBootStrap)
            {
                int startAddress = LoadBootStrapperFromDevice(deviceType);
                if (startAddress < 0)
                {
                    LastAttachError = $"'{fname}' mounted on {controllerId}:{unit}, but no valid bootstrap could be loaded from it";
                    return false;
                }
            }

            return true;
        }
        /// <summary>
        /// Parse a device string like "SMD0" into device name "SMD" and unit number 0.
        /// Splits at the boundary between letters and trailing digits.
        /// </summary>
        private static void ParseDeviceString(string input, out string deviceName, out byte unitNumber)
        {
            unitNumber = 0;
            input = input.Trim();

            // Find where trailing digits start
            int splitPos = input.Length;
            while (splitPos > 0 && input[splitPos - 1] >= '0' && input[splitPos - 1] <= '9')
            {
                splitPos--;
            }

            if (splitPos == 0 || splitPos == input.Length)
            {
                // All digits or no digits — use whole string as name
                deviceName = input.ToUpper();
                return;
            }

            deviceName = input.Substring(0, splitPos).ToUpper();
            byte.TryParse(input.Substring(splitPos), out unitNumber);
        }

        /// <summary>
        /// Resolve a user-facing controller name to the DeviceType code used during registration.
        /// Maps all supported names and synonyms to their internal codes.
        /// Returns the input unchanged if no mapping exists.
        /// </summary>
        private static string ResolveDeviceTypeCode(string name)
        {
            switch (name)
            {
                case "SMD":
                case "SMD-10":
                case "SMD-15":
                case "ECC":
                case "HAWK":
                case "BD":
                    return "BD";

                case "FD":
                case "FX":
                case "FLOPPY":
                    return "FD";

                case "HD":
                case "WD":
                case "506":
                case "WINCHESTER":
                    return "HD";

                case "SCSI":
                case "SI":
                    return "SI";

                case "PT":
                    return "PT";

                case "PTW":
                case "PW":
                    return "PW";

                case "MT":
                case "MAGTAPE":
                case "TAPE":
                    return "MT";

                default:
                    return name;
            }
        }

        /// <summary>
        /// Resolve a device string (e.g. "SMD0") to a registered controller ID and unit number.
        /// Iterates registered controllers and matches by DeviceType.
        /// </summary>
        /// <summary>
        /// Map a device string like "BD0" or "FD1" to the controller and unit it is mounted on.
        /// </summary>
        /// <remarks>
        /// PUBLIC because ATTACHING a volume is only half of what a caller needs: to read the
        /// volume back as the guest left it - to see what a program actually WROTE - you have to
        /// be able to name the same controller/unit that AttachDeviceFile resolved internally.
        /// Without this the mapping had to be guessed or duplicated.
        /// </remarks>
        public (string controllerId, byte unit) ResolveBootDevice(string deviceString)
        {
            ParseDeviceString(deviceString, out string devName, out byte unitNumber);
            string busType = ResolveDeviceTypeCode(devName);

            IReadOnlyList<string> controllerIds = GetControllerIds();
            if (controllerIds == null) return (null, 0);

            for (int i = 0; i < controllerIds.Count; i++)
            {
                object ctrl = GetController(controllerIds[i]);
                if (ctrl is NDBusDeviceBase dev && dev.DeviceType == busType)
                    return (controllerIds[i], unitNumber);
            }

            return (null, 0);
        }

        /// <summary>
        /// Load bootstrapper from device into memory.
        /// Reads 2048 words (4096 bytes) from position 0 of the mounted storage
        /// and writes them to memory starting at word address 0.
        /// </summary>
        /// <param name="deviceType"></param>
        /// <returns>Start address for bootstrapper. -1 if something failed</returns>
        public int LoadBootStrapperFromDevice(string deviceType)
        {
            try
            {
                var (controllerId, unit) = ResolveBootDevice(deviceType);
                if (controllerId == null)
                {
                    Logger.Dbg($"Boot device not found: {deviceType}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                if (!StorageManager.IsMounted(controllerId, unit))
                {
                    Logger.Dbg($"No media mounted on {controllerId} unit {unit}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                // Check if booting from floppy — floppy boot data is BPUN format
                object ctrl = GetController(controllerId);
                if (ctrl is NDBusFloppyDMA floppyDma)
                {
                    return LoadBootStrapperFromFloppy(controllerId, unit, floppyDma);
                }
                if (ctrl is NDBusFloppyPIO floppyPio)
                {
                    return LoadBootStrapperFromFloppy(controllerId, unit, floppyPio);
                }

                // A SCSI boot reads the disk's first blocks; a streamer unit holds a
                // SIMH .tap image, not a boot block (nd100x: "SCSI boot needs a 'hdd'
                // target").
                if (ctrl is NDBusDiscControllerSCSI scsiBoot &&
                    scsiBoot.GetUnitType(unit) == NDBusDiscControllerSCSI.ScsiUnitType.Tape)
                {
                    Logger.Log($"SCSI boot needs a 'hdd' target on unit {unit} (unit {unit} is 'tape')", Logger.LogLevel.Error);
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                // Non-floppy devices: raw boot block loading (first 2048 words)
                const int BOOT_WORDS = 2048;
                const int BOOT_BYTES = BOOT_WORDS * 2;

                byte[] bootBlock = StorageManager.ReadBlock(controllerId, unit, 0, BOOT_BYTES);
                if (bootBlock == null || bootBlock.Length < BOOT_BYTES)
                {
                    Logger.Dbg($"Failed to read boot block from {controllerId} unit {unit}");
                    NDcpu.regs.runState = Registers.STATE.HALT;
                    return -1;
                }

                Logger.Dbg($"Booting from {controllerId} unit {unit} ({deviceType})");

                for (int i = 0; i < BOOT_WORDS; i++)
                {
                    int offset = i * 2;
                    ushort word = (ushort)((bootBlock[offset] << 8) | bootBlock[offset + 1]);
                    mem.WriteMemoryW((uint)(i << 1), word);
                }

                // Set CPU to RUN state so execution actually starts
                NDcpu.regs.runState = Registers.STATE.RUN;

                return 0;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"BootDevice failed! {ex.Message}");
            }

            NDcpu.regs.runState = Registers.STATE.HALT;
            return -1;
        }

        /// <summary>
        /// Load bootstrapper from floppy device.
        /// Floppy boot sectors contain BPUN-formatted data that must be parsed
        /// to extract the actual bootstrap code, load address, and start address.
        /// Also initializes the floppy controller for use by the bootstrapper.
        /// </summary>
        private int LoadBootStrapperFromFloppy(string controllerId, byte unit, NDBusDeviceBase floppyCtrl)
        {
            // Read the floppy, parse the BPUN bootstrap, and DMA the code into ND-100 memory.
            int bootAddress = LoadFloppyBpunIntoMemory(controllerId, unit);
            if (bootAddress < 0)
            {
                // Boot failed (no media / not a valid BPUN bootstrap). Just as the real 3112
                // firmware does, let the controller DMA its on-card LOAD-ERROR image into the
                // first page and run it, so the operator sees "** LOAD-ERROR: 50 **" on the
                // console instead of a silent halt.
                if (floppyCtrl is NDBusFloppyDMA dmaErr)
                {
                    int entry = dmaErr.LoadNoBootstrapErrorImage();
                    Logger.Dbg($"Floppy boot failed: running on-card LOAD-ERROR image from {Numeric.Num2Str((ushort)entry, 2)}");
                    NDcpu.regs.runState = Registers.STATE.RUN;
                    return entry;
                }

                NDcpu.regs.runState = Registers.STATE.HALT;
                return -1;
            }

            Logger.Dbg($"Booting from {controllerId} unit {unit} (floppy)");

            // Initialize the floppy controller for the boot unit
            if (floppyCtrl is NDBusFloppyDMA dma)
                dma.InitializeForBoot(unit);
            else if (floppyCtrl is NDBusFloppyPIO pio)
                pio.InitializeForBoot(unit);
            Logger.Dbg($"Floppy boot: Controller initialized for unit {unit}");

            // Set CPU to RUN state so execution actually starts
            NDcpu.regs.runState = Registers.STATE.RUN;

            return bootAddress;
        }

        /// <summary>
        /// Read the first track from a floppy unit, parse the BPUN bootstrap, and DMA the code
        /// into ND-100 memory at the BPUN-specified load address. Does NOT touch CPU state.
        ///
        /// Shared by two paths:
        ///  - the ND-100 LOAD path (LoadBootStrapperFromFloppy, driven by the debugger/host), and
        ///  - the floppy controller's own autoload (NDBusFloppyDMA.OnAutoloadRequest, triggered
        ///    when the ND-100 asserts control-word bit 2 = "Load floppy monitor").
        ///
        /// This is the functional equivalent of the 3112 firmware Autoload_BootstrapLoad routine
        /// (ROM @1ae8): locate the BPUN '!' signature, read the load address + word count, and
        /// place the image in ND-100 memory. See
        /// NDInsight\SINTRAN\Devices\FloppyDMA\04-boot-and-autoload.md.
        /// </summary>
        /// <returns>The bootstrap boot/start address, or -1 on failure (no media / bad BPUN).</returns>
        private int LoadFloppyBpunIntoMemory(string controllerId, byte unit)
        {
            if (!StorageManager.IsMounted(controllerId, unit))
            {
                Logger.Dbg($"Autoload: no media mounted on {controllerId} unit {unit}");
                return -1;
            }

            // Read first track — enough for BPUN header + code
            // Format 17b: 8 sectors × 1024 bytes = 8192 bytes per track
            // Format 0b:  8 sectors × 512 bytes  = 4096 bytes per track
            const int FLOPPY_BOOT_READ = 8192;

            byte[] bootData = StorageManager.ReadBlock(controllerId, unit, 0, FLOPPY_BOOT_READ);
            if (bootData == null || bootData.Length == 0)
            {
                Logger.Dbg($"Autoload: failed to read boot data from {controllerId} unit {unit}");
                return -1;
            }

            // Parse as BPUN format
            BPUN bpun = new BPUN();
            if (!bpun.LoadBPUN(bootData))
            {
                Logger.Dbg("Autoload: BPUN parsing failed");
                return -1;
            }

            Logger.Dbg("Autoload: BPUN loaded OK");
            Logger.Dbg($"  Boot: {Numeric.Num2Str(bpun.Boot, 2)}");
            Logger.Dbg($"  Start: {Numeric.Num2Str(bpun.Start, 2)}");
            Logger.Dbg($"  Address: {Numeric.Num2Str(bpun.Address, 2)}");
            Logger.Dbg($"  Count: {Numeric.Num2Str(bpun.Count, 2)} words");
            Logger.Dbg($"  IsFloMon: {bpun.IsFloMon}");

            // Load code into memory at the BPUN-specified address
            uint startByteAddress = (uint)(bpun.Address * 2);
            bpun.Code.Seek(0, System.IO.SeekOrigin.Begin);
            uint counter = 0;
            int b = bpun.Code.ReadByte();
            while (b >= 0)
            {
                mem.WriteMemory(counter + startByteAddress, (byte)b);
                b = bpun.Code.ReadByte();
                counter++;
            }

            if (counter != bpun.Count * 2)
            {
                Logger.Dbg($"Autoload: BPUN code transfer size mismatch (expected {bpun.Count * 2}, got {counter})");
            }

            return (int)bpun.Boot;
        }

        public bool LoadBPUN(string bpunfile)
        {
            // OLD: Hardcoded file operations
            //if (!File.Exists(bpunfile)) return false;
            //byte[] buffer = File.ReadAllBytes(bpunfile);

            // NEW: Use service API for BPUN file loading
            // The old media service looked the name up in the machine's program folder and gave
            // null when the file was not there. The folder is asked from this repository's paths.
            string bpunPath = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(GetType(), MachineMediaType.Programs), bpunfile);
            byte[] buffer = File.Exists(bpunPath) ? File.ReadAllBytes(bpunPath) : null;
            if (buffer == null)
            {
                Logger.Dbg($"BPUN file not found: [{bpunfile}]");
                return false;
            }

            Logger.Dbg($"Loading BPUN from file [{bpunfile}]");
            return LoadBPUN(buffer);
        }

        public bool LoadBPUN(byte[] bytes)
        {
            BPUN bpun = new();
            byte hi = 0;
            byte lo = 0;
            ushort word = 0;
            byte err = 0;

            if (!bpun.LoadBPUN(bytes))
            {
                Logger.Dbg("BPUN load failed", Logger.LogLevel.Error);
                return false;
            }


            Logger.Dbg("BPUN load OK");

            Logger.Dbg("--- Bootstrapper ---");
            Logger.Dbg($"Start: {Numeric.Num2Str(bpun.Start, 2)}");
            Logger.Dbg($"Boot: {Numeric.Num2Str(bpun.Boot, 2)}");

            Logger.Dbg("--- Data ---");
            Logger.Dbg($"Address: {Numeric.Num2Str(bpun.Address, 2)}");
            Logger.Dbg($"Count: {Numeric.Num2Str(bpun.Count, 2)}");

            string CRC = "[OK]";
            if (bpun.Checksum != bpun.CalculatedChecksum)
            {
                CRC = $"[CRC ERROR != {Numeric.Num2Str(bpun.CalculatedChecksum, 2)}]";
                err++;
            }

            Logger.Dbg($"Checksum: {Numeric.Num2Str(bpun.Checksum, 2)} {CRC}");
            Logger.Dbg($"Action: {Numeric.Num2Str(bpun.Action)}");


            hi = 0;
            lo = 0;
            word = 0;

            uint counter = 0;
            uint startByteAddress = (uint)(bpun.Address * 2);

            bpun.Code.Seek(0, System.IO.SeekOrigin.Begin);
            int b = bpun.Code.ReadByte();

            while (b >= 0)
            {
                mem.WriteMemory(counter + startByteAddress, (byte)b);
                b = bpun.Code.ReadByte();
                counter++;
            }

            if (counter != bpun.Count * 2)
            {
                Logger.Dbg("Transfer of BPUN code to memory failed with unexpected length", Logger.LogLevel.Error);
                err++;
            }

            if (err != 0) return false;

            return true;
        }


        public override void Reset()
        {
            mem.Reset();
            NDcpu.RaiseInterrupt(IrqType.RESET);
        }

        #region DAP address-space / PIL aware memory access

        // ═══════════════════════════════════════════════════════════════════
        // The ND-100 is WORD addressed and paged per program level, so the flat byte-addressed
        // MachineBase.ReadMemory() the base DAP handler uses is doubly wrong here: it reads the
        // physical bus at the raw address (no MMU at all) AND it treats a word address as a byte
        // address, landing at half the intended offset.
        //
        // These overrides give ND-100 the same DAP memory model as the C reference emulator nd100x:
        //
        //   * memoryReference is a WORD address. There is no *2 / /2 anywhere -- only the base64
        //     payload is bytes. (nd100x src/debugger/debugger.c:4022)
        //   * Words are serialized BIG ENDIAN, which is what the ND-100 is.
        //   * The address space is selected by prefix: phys: bypasses the MMU; ispace: uses the PT
        //     field of the level's PCR; dspace: uses the APT field. A bare address means I-space --
        //     NOT "whatever STS.PTM currently says" -- because that is what a debugger user means.
        //   * @N selects program level N's page table, so you can inspect PIL 3's view of an address
        //     while the CPU is stopped on PIL 12.
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// ND-100 honours phys:/ispace:/dspace: prefixes and the @PIL suffix.
        /// </summary>
        public bool SupportsDapAddressSpaces => true;

        /// <summary>
        /// Debug-only access to the ND-100 CPU, for tests and SINTRAN carving harnesses that need
        /// MMU-translated reads (<see cref="CpuND100.Dbg_ReadVirtualWord"/>) or safe physical reads
        /// (<see cref="CpuND100.ReadPhysicalWordSafe"/>).
        /// </summary>
        /// <remarks>
        /// The DAP readers above are protected, and reading SINTRAN resident symbols RAW does not
        /// work: symbol-table addresses such as those in SYMBOL-1-LIST/SYMBOL-2-LIST describe the
        /// PIT-mapped resident image, not physical memory, so a physical read of them returns zeros
        /// that look exactly like "this variable is zero". Carving code must translate.
        /// Do NOT use this for emulation logic - it bypasses normal access checks.
        /// </remarks>
        public CpuND100 Dbg_Cpu => NDcpu;

        // REAL-TIME CLOCK TIME BASE - the "rtc" setting ("Config rtc wall|ticks", or
        // "cpu config ... --rtc=wall|ticks" in a machine script).
        //
        //   wall   one clock pulse per 20 ms of host time. SINTRAN keeps real time and every wait it
        //          counts in clock pulses takes that long for the person at the terminal.
        //   ticks  one clock pulse per fixed number of CPU clock ticks, however fast the host is.
        //          Repeatable from run to run; SINTRAN's clock then runs as fast as the emulation.
        //
        // null = never configured. The clock device then keeps what ND100Memory gave it when it
        // was built: wall everywhere except MachineEnvironment.Test, where the headless tests
        // rely on tick pacing to repeat exactly.
        private bool? _rtcWallClock;

        /// <summary>The machine's real-time clock device, or null if the bus has none.</summary>
        private NDBusRTC FindRtc()
        {
            var devs = systemBus?.GetIODevices16();
            if (devs == null) return null;
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC r) return r;
            return null;
        }

        /// <summary>Put the configured "rtc" time base on the live clock device, if one was configured.</summary>
        private void ApplyRtcPacing()
        {
            if (!_rtcWallClock.HasValue) return;
            NDBusRTC rtc = FindRtc();
            if (rtc != null && rtc.WallClockPacing != _rtcWallClock.Value)
                rtc.WallClockPacing = _rtcWallClock.Value;
        }

        // Task #55: opt in to DETERMINISTIC IDLE FAST-FORWARD for this machine (headless/test use
        // only). Finds the RTC on the system bus, wires the CPU's level-0 idle hook to fire the RTC
        // pulse directly, and arms the CPU flag. Everything stays default-off unless this is called,
        // so it changes behaviour ONLY for callers that opt in (the ND-5000 microword boot probe).
        // Returns false if the CPU/RTC are not available. See CpuND100.ExecuteOneClockCycleImpl and
        // NDBusRTC.TryDeterministicIdlePulse.
        public bool TryEnableDeterministicIdleSkip()
        {
            if (NDcpu == null || systemBus == null) return false;
            var devs = systemBus.GetIODevices16();
            if (devs == null) return false;
            NDBusRTC rtc = null;
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC r) { rtc = r; break; }
            if (rtc == null) return false;
            NDcpu.OnIdleFastForward = () => rtc.TryDeterministicIdlePulse();
            NDcpu.IdleSkipEnabled = true;
            // Also enable the MICROWORD idle-skip (task #55) on any attached ND-5000 microword station:
            // a slow ND-500 monitor command otherwise burns ~694M idle microword ticks polling SCAN_ACCP
            // while SINTRAN prepares each octobus frame. Turning it on together with the ND-100 idle-skip
            // keeps a single opt-in switch for the boot-probe harness. No-op if no microword CPU attached.
            if (_nd5000MicrocodeCpus.Count > 0)
            {
                // RETROCORE_ND5000_UIDLESKIP=0 turns the MICROWORD idle-skip off while leaving the
                // ND-100 one alone.
                //
                // WHY (2026-09-07): on the microword round SINTRAN dies at the first `status` with
                // "Error when loading Control Store" + "ND-500(0) timeout", while the counters say
                // the transport is healthy - 256 ACCP commands, ALL answered, microprogram running,
                // microcode executing at Mpc=0o24720. That Mpc is the IDLE ANCHOR (0x29D0, the top
                // of the 0x29B8..0x29D0 range in IsMicrowordIdleAnchor), so the microcode is
                // idle-polling rather than stuck - it is simply not picking the work up in time.
                //
                // The throttle is the obvious suspect and its OWN comment records this exact
                // failure once before: "with only an AFLAG guard, status hung >13min because the
                // 3RMICV watchdog activates via X5ACT - NOT an AFLAG bit - and got answered up to a
                // divisor late". The guard was extended for that, but a watchdog timeout on a
                // throttled idle poll is the same shape, so it must be ruled in or out by
                // measurement rather than by re-reading the guard.
                // NOTE: `Environment` is a MachineEnvironment in this class, so the BCL type must be
                // fully qualified here.
                bool uIdleSkip = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_UIDLESKIP") != "0";
                var uItems = new Nd5000MicrocodeCpuAttachment[_nd5000MicrocodeCpus.Count];
                _nd5000MicrocodeCpus.Values.CopyTo(uItems, 0);
                for (int i = 0; i < uItems.Length; i++)
                    if (uItems[i]?.Station != null)
                        uItems[i].Station.MicrowordIdleSkipEnabled = uIdleSkip;
            }
            return true;
        }

        /// <summary>
        /// Address wrap mask for a DAP memory reference: physical addresses are 24 bits
        /// (bank &lt;&lt; 16 | offset), while the virtual spaces (ispace/dspace/bare) are the
        /// 16-bit logical address a page table translates. Using 0xFFFF for phys: silently
        /// wrapped every bank &gt; 0 read back into bank 0 (e.g. phys:0x3F400 read 0xF400).
        /// </summary>
        /// <param name="reference">Decoded memory reference.</param>
        /// <returns>0xFFFFFF for phys:, 0xFFFF for the virtual spaces.</returns>
        private static uint DapAddressMask(DapMemoryReference reference)
        {
            return reference.Space == DapAddressSpace.Physical ? 0xFFFFFFu : 0xFFFFu;
        }

        /// <summary>
        /// Read one word for DAP, resolving the address space and program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference.</param>
        /// <param name="wordAddress">Word address to read.</param>
        /// <returns>The word, or null if unmapped / unreadable.</returns>
        private ushort? DapReadWord(DapMemoryReference reference, uint wordAddress)
        {
            switch (reference.Space)
            {
                case DapAddressSpace.Physical:
                    return NDcpu.ReadPhysicalWordSafe(wordAddress);

                case DapAddressSpace.DSpace:
                    return NDcpu.Dbg_ReadVirtualWord(wordAddress, useAPT: true, pil: reference.Pil);

                case DapAddressSpace.ISpace:
                case DapAddressSpace.Virtual:
                default:
                    // Default (bare) address resolves to I-space, matching nd100x.
                    return NDcpu.Dbg_ReadVirtualWord(wordAddress, useAPT: false, pil: reference.Pil);
            }
        }

        /// <summary>
        /// Read memory through the requested address space / program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="byteCount">Bytes requested by the client.</param>
        /// <param name="unreadableBytes">Receives the number of bytes that could not be read.</param>
        /// <returns>Big-endian bytes of the words read.</returns>
        protected byte[] DapReadMemorySpace(DapMemoryReference reference, int byteCount, out int unreadableBytes)
        {
            if (byteCount < 0) byteCount = 0;

            byte[] data = new byte[byteCount];
            unreadableBytes = 0;

            int wordCount = byteCount / 2; // two bytes per ND-100 word; an odd trailing byte stays 0

            for (int i = 0; i < wordCount; i++)
            {
                // phys: addresses are 24-bit (bank<<16 | offset); only the virtual spaces are
                // 16-bit. Masking physical reads to 16 bits silently wrapped e.g. phys:0x3F400
                // to 0xF400 and returned the wrong memory - a debugger lying is worse than an error.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));
                ushort? word = DapReadWord(reference, addr);

                if (word == null)
                {
                    // Unmapped page. Leave the bytes zero and report them as unreadable, rather than
                    // failing the whole request -- a partially mapped range is normal under SINTRAN.
                    unreadableBytes += 2;
                    continue;
                }

                data[i * 2] = (byte)(word.Value >> 8);   // ND-100 is BIG ENDIAN
                data[i * 2 + 1] = (byte)(word.Value & 0xFF);
            }

            // An odd byteCount cannot be satisfied from whole words.
            if ((byteCount & 1) != 0) unreadableBytes++;

            return data;
        }

        /// <summary>
        /// Write memory through the requested address space / program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="data">Big-endian bytes to write.</param>
        /// <param name="bytesWritten">Receives the number of bytes actually written.</param>
        /// <returns>True if at least one word was written.</returns>
        protected bool DapWriteMemorySpace(DapMemoryReference reference, byte[] data, out int bytesWritten)
        {
            bytesWritten = 0;
            if (data == null || data.Length == 0) return false;

            int wordCount = data.Length / 2; // a trailing odd byte is dropped: a half word is not writable

            for (int i = 0; i < wordCount; i++)
            {
                ushort word = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]); // BIG ENDIAN
                // Same 24-bit rule as DapReadMemorySpace: phys: must not wrap at 64KW.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));

                bool ok;
                switch (reference.Space)
                {
                    case DapAddressSpace.Physical:
                        ok = NDcpu.Dbg_WritePhysicalWord(addr, word);
                        break;

                    case DapAddressSpace.DSpace:
                        ok = NDcpu.Dbg_WriteVirtualWord(addr, word, useAPT: true, pil: reference.Pil);
                        break;

                    case DapAddressSpace.ISpace:
                    case DapAddressSpace.Virtual:
                    default:
                        ok = NDcpu.Dbg_WriteVirtualWord(addr, word, useAPT: false, pil: reference.Pil);
                        break;
                }

                if (!ok) break; // unmapped page - stop here and report how far we got
                bytesWritten += 2;
            }

            return bytesWritten > 0;
        }

        /// <summary>
        /// Disassemble through the requested address space / program level.
        ///
        /// Instructions are fetched word by word through the selected page table rather than through
        /// the CPU's own fetch path, because the CPU fetch path translates via the CURRENT level and
        /// raises page faults -- neither of which is acceptable while merely inspecting code.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="instructionCount">Number of instructions to decode.</param>
        /// <returns>Word-address-to-text map of decoded instructions.</returns>
        protected Dictionary<uint, string> DapDisassembleSpace(DapMemoryReference reference, int instructionCount)
        {
            var result = new Dictionary<uint, string>();
            if (instructionCount <= 0) return result;

            for (int i = 0; i < instructionCount; i++)
            {
                // Same 24-bit rule as DapReadMemorySpace: phys: must not wrap at 64KW.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));

                ushort? word = DapReadWord(reference, addr);
                if (word == null)
                {
                    result[addr] = "<unmapped>";
                    continue;
                }

                result[addr] = NDcpu.DisassembleWord(addr, word.Value);
            }

            return result;
        }

        // The shared debugger (IMachineDebugMemory) hands every memory read, write and disassembly to
        // this machine, with the address space and the program level it was asked for.

        /// <inheritdoc/>
        public byte[] ReadDebugMemory(DapMemoryReference reference, int byteCount, out int unreadableBytes)
        {
            return DapReadMemorySpace(reference, byteCount, out unreadableBytes);
        }

        /// <inheritdoc/>
        public bool WriteDebugMemory(DapMemoryReference reference, byte[] data, out int bytesWritten)
        {
            return DapWriteMemorySpace(reference, data, out bytesWritten);
        }

        /// <inheritdoc/>
        public Dictionary<uint, string> DisassembleDebugMemory(DapMemoryReference reference, int instructionCount)
        {
            return DapDisassembleSpace(reference, instructionCount);
        }

        #endregion




        #region Generic CPU Configuration

        private static readonly string[] CpuConfigKeys = new[]
        {
            "cpu", "mms", "fpp", "memory", "charset",
            // Which SINTRAN generation the emulated back-wiring PROM should present itself to. This gates
            // everything below it, because K and L want OPPOSITE PROM contents - see SintranVersion.
            "sintran",
            // CPU identity reported by VERSN (opcode 140133), ND-110/ND-120 only.
            // Friendly, decoded back-wiring-PROM fields first - these are what a user normally wants.
            "cpu_number", "system_type", "legal_users",
            // The decoded VERSN A-register identity fields (see CpuND100 "VERSN A-REGISTER IDENTITY
            // BIT-FIELDS"): CPU-board print number, print release and ECO strap level.
            "print_number", "print_release", "eco_level",
            // Then the raw whole-image / version keys. "print_version" is the LEGACY composite of the
            // three keys above plus the CX bit (A bits 15-4) and is kept for configuration compatibility.
            "installation_number", "microcode_version", "print_version",
            // ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9). Applied to attached octobus
            // stations (and the 3022 servicer) via ApplyNd500Identity(); "auto"/"none" = use the
            // station/servicer constructor default.
            "nd500_cpu_type_and_model", "nd500_micro_version", "nd500_cpu_parameter", "nd500_system_parameters",
            // ND-100 machine behaviour.
            "nd100_clock_isolation",
            // Real-time clock time base: "wall" = one pulse per 20 ms of host time, "ticks" = one
            // pulse per fixed number of CPU clock ticks. See ApplyRtcPacing.
            "rtc",
            // Component settings, pushed down into the attached ND-500 / ND-5000 CPU and its
            // octobus station through IDeviceConfigurable (see SetComponentConfigValue). Listed
            // here so "Config" with no arguments shows them - a setting nobody can discover is
            // barely better than no setting at all. Each replaces an environment variable; the old
            // variable still works as a deprecated fallback and warns once when it is used.
            "demand_segments",              // was ND500X_NO_DEMAND_SEGMENTS (inverted)
            "trap_dispatch",                // was ND500X_NO_TRAP_DISPATCH   (inverted)
            "octobus_sniff_require_init",   // was ND5000_SNIFF_REQUIRE_INIT
            "octobus_sniff_repeat"          // was ND5000_SNIFF_REPEAT
        };

        public bool SupportsCpuReconfiguration => true;

        public string[] GetCpuConfigKeys() => CpuConfigKeys;

        public string GetCpuConfigValue(string key)
        {
            switch (key.ToLower())
            {
                case "cpu": return cpuType.ToString();
                case "mms": return mmsType.ToString();
                case "fpp": return fppType.ToString();
                case "memory": return (memSize / 1024).ToString(); // return in KB
                // Local-console national charset — short code (off/no/se/de).
                case "charset":
                    switch (ConsoleCharset)
                    {
                        case Nd100Charset.Norwegian: return "no";
                        case Nd100Charset.Swedish: return "se";
                        case Nd100Charset.German: return "de";
                        default: return "off";
                    }

                // Which SINTRAN generation the PROM is presenting itself to. "auto" is the unconfigured
                // state, which behaves as L and later.
                case "sintran":
                    return _sintranVersion == SintranVersion.Unset ? "auto" : _sintranVersion.ToString();

                // VERSN identity - always read back from the LIVE CPU, so what is reported is exactly
                // what the guest will see.
                case "installation_number":
                    return FormatInstallationNumber(NDcpu.VersnInstallationNumber);

                // Friendly decoded fields, read back from the LIVE PROM image so what is reported is
                // exactly what SINTRAN's GCPUNR will decode.
                case "cpu_number":
                case "sysno":
                {
                    int word = (NDcpu.VersnInstallationNumber[CpuND100.VersnPromSysnoHighByte] << 8)
                             | NDcpu.VersnInstallationNumber[CpuND100.VersnPromSysnoLowByte];
                    // 0xFFFF is the word -1 that tells SINTRAN "keep the image-baked value".
                    return word == 0xFFFF ? "none" : word.ToString();
                }

                case "system_type":
                {
                    int word = (NDcpu.VersnInstallationNumber[CpuND100.VersnPromSystemTypeHighByte] << 8)
                             | NDcpu.VersnInstallationNumber[CpuND100.VersnPromSystemTypeLowByte];
                    return word == 0xFFFF ? "none" : word.ToString();
                }

                case "legal_users":
                {
                    byte b = NDcpu.VersnInstallationNumber[CpuND100.VersnPromLegalUsersByte];
                    // 0377 octal means "GCPUNR must not touch NLEGU".
                    return b == CpuND100.VersnPromLegalUsersSkip ? "none" : b.ToString();
                }

                case "microcode_version":
                    return "0x" + (NDcpu.VersnMicroprogramVersion & 0x7FFF).ToString("X4");

                // Decoded VERSN A-register fields. Reported as plain decimal codes, and the print
                // release additionally as its letter, because that is how the board is labelled.
                case "print_number":
                    return NDcpu.VersnPrintNumber.ToString();
                case "print_release":
                    return NDcpu.VersnPrintRelease >= 1 && NDcpu.VersnPrintRelease <= 26
                        ? ((char)('A' + NDcpu.VersnPrintRelease - 1)).ToString()
                        : NDcpu.VersnPrintRelease.ToString();
                case "eco_level":
                    return NDcpu.VersnEcoLevel.ToString();

                case "print_version":
                    return "0x" + (NDcpu.VersnPrintVersion & 0x0FFF).ToString("X3");

                // ---- ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9) ----------------------
                // Read back the CONFIGURED value (not the live station), so "cpu config" reflects what
                // the operator set even before any ND-5000 CPU is attached. "auto" = unconfigured.
                case "nd500_cpu_type_and_model":
                    return _nd500CpuTypeAndModel < 0 ? "auto" : "0x" + _nd500CpuTypeAndModel.ToString("X2");
                case "nd500_micro_version":
                    return _nd500MicroVersion < 0 ? "auto" : "0x" + _nd500MicroVersion.ToString("X4");
                case "nd500_cpu_parameter":
                    return _nd500CpuParameter < 0 ? "auto" : "0x" + _nd500CpuParameter.ToString("X4");
                case "nd500_system_parameters":
                    return FormatNd500SystemParameters();

                case "nd100_clock_isolation":
                    return ClockIsolationEnabled ? "on" : "off";

                // Read back from the LIVE clock device, so what is shown is what is running.
                case "rtc":
                {
                    NDBusRTC rtc = FindRtc();
                    return rtc == null ? "none" : (rtc.WallClockPacing ? "wall" : "ticks");
                }

                // Anything else may belong to an attached ND-500 / ND-5000 component. Reading it
                // back from the component rather than from a machine-side copy means what is
                // displayed is what the component is actually using - a cached copy would let the
                // two drift and report a setting that is no longer in force.
                default: return GetComponentConfigValue(key);
            }
        }

        /// <summary>
        /// Render the configured ND-500 system parameters as a comma-separated hex list (Task #9),
        /// or "auto" when unconfigured. No LINQ - manual join into a StringBuilder.
        /// </summary>
        private string FormatNd500SystemParameters()
        {
            if (_nd500SystemParameters == null || _nd500SystemParameters.Length == 0) return "auto";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _nd500SystemParameters.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("0x").Append(_nd500SystemParameters[i].ToString("X4"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// "auto" / "none" / "-1" all mean "clear this ND-500 identity field back to the
        /// station/servicer constructor default" (Task #9).
        /// </summary>
        private static bool IsNd500AutoKeyword(string value)
        {
            string v = value == null ? "" : value.Trim();
            return string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "none", StringComparison.OrdinalIgnoreCase)
                || v == "-1";
        }

        /// <summary>
        /// Parse a comma/space-separated list of up to three 16-bit words for
        /// nd500_system_parameters (the ACCP LOAD-SYSTEM-PARAMETERS trio). Task #9.
        /// </summary>
        private bool TryParseNd500SystemParameters(string value, out int[] words)
        {
            words = null;
            if (string.IsNullOrWhiteSpace(value)) return false;
            string[] parts = value.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > 3) return false; // ACCP micro-cmd 1 exposes exactly three words
            int[] result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParseIdentityNumber(parts[i], out int w)) return false;
                if (w < 0 || w > 0xFFFF) return false;
                result[i] = w;
            }
            words = result;
            return true;
        }

        public string[] GetCpuConfigValidValues(string key)
        {
            switch (key.ToLower())
            {
                case "cpu":
                {
                    var values = Enum.GetValues(typeof(CpuND100.CpuType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "mms":
                {
                    var values = Enum.GetValues(typeof(CpuND100.MMSType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "fpp":
                {
                    var values = Enum.GetValues(typeof(CpuND100.FPPType));
                    string[] result = new string[values.Length];
                    for (int i = 0; i < values.Length; i++)
                        result[i] = values.GetValue(i).ToString();
                    return result;
                }
                case "memory":
                    return new[] { "256", "512", "1024", "2048", "4096" };
                case "charset":
                    return new[] { "off", "no", "se", "de" };
                // "auto" == unconfigured == behaves as L. K is the one that changes anything.
                case "sintran":
                    return new[] { "auto", "K", "L", "M", "N" };

                // Free-form numeric / byte-list values: there is no enumerable set, so return empty and
                // let the format documentation (see SetCpuConfigValue) describe what is accepted.
                case "installation_number":
                case "microcode_version":
                case "print_version":
                case "print_number":
                case "print_release":
                case "eco_level":
                case "cpu_number":
                case "sysno":
                case "legal_users":
                    return Array.Empty<string>();

                // The HWINFO(2) system-type list is explicitly OPEN-ENDED in the SINTRAN source
                // ("SYSTEM TYPE (100,102,500,502,5561..)", PH-P2-OPPSTART.NPL line 3440), so these are
                // SUGGESTIONS for the UI/CLI, not a closed validation set - SetCpuConfigValue accepts
                // any 16-bit number.
                case "system_type":
                    return new[] { "100", "102", "500", "502", "5561", "none" };

                // ND-500 identity: free-form 16-bit values; "auto" keeps the constructor default. The
                // listed numbers are the known 5800-B30 values (SUGGESTIONS, not a closed set).
                case "nd500_cpu_type_and_model":
                    return new[] { "auto", "0x38" };
                case "nd500_micro_version":
                    return new[] { "auto", "0x2E9A" };
                case "nd500_cpu_parameter":
                    return new[] { "auto", "0x0038" };
                case "nd500_system_parameters":
                    return new[] { "auto" };

                case "rtc":
                    return new[] { "wall", "ticks" };

                default:
                    return Array.Empty<string>();
            }
        }

        public bool SetCpuConfigValue(string key, string value)
        {
            switch (key.ToLower())
            {
                case "cpu":
                    if (Enum.TryParse<CpuND100.CpuType>(value, true, out var ct))
                    {
                        _pendingCpuType = ct;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "mms":
                    if (Enum.TryParse<CpuND100.MMSType>(value, true, out var mt))
                    {
                        _pendingMmsType = mt;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "fpp":
                    if (Enum.TryParse<CpuND100.FPPType>(value, true, out var ft))
                    {
                        _pendingFppType = ft;
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "memory":
                    if (uint.TryParse(value, out uint memKB) && memKB > 0)
                    {
                        _pendingMemSize = memKB * 1024; // KB to bytes
                        _hasPendingConfig = true;
                        return true;
                    }
                    return false;

                case "charset":
                    // Local-console national charset is a pure presentation setting —
                    // it needs no CPU/memory rebuild, so apply it immediately instead
                    // of deferring to ApplyCpuConfig() (do NOT set _hasPendingConfig).
                    if (Nd100NationalCharset.TryParse(value, out Nd100Charset cs))
                    {
                        ConsoleCharset = cs;
                        return true;
                    }
                    return false;

                case "sintran":
                {
                    // Selects which SINTRAN generation the back-wiring PROM presents itself to. This must
                    // be ORDER-INDEPENDENT relative to the identity keys below, because a .ini normally
                    // lists "cpu config ..." before the "Config ..." lines. ApplyVersnIdentity() recomputes
                    // the WHOLE PROM overlay from the remembered fields on every change, so setting this
                    // after cpu_number still corrects the signature bytes.
                    string v = value.Trim();
                    if (v.Length == 0) return false;

                    // "auto" / "none" clear the setting back to the historical (L and later) default.
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        _sintranVersion = SintranVersion.Unset;
                        ApplyVersnIdentity();
                        return true;
                    }

                    if (!Enum.TryParse<SintranVersion>(v, true, out SintranVersion sv)) return false;
                    // Reject "Unset" spelled out - "auto" is the documented spelling for that.
                    if (sv == SintranVersion.Unset) return false;

                    _sintranVersion = sv;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- CPU identity reported by VERSN (opcode 140133) -------------------------------
                // All three apply IMMEDIATELY to the live CPU (no rebuild needed, so _hasPendingConfig
                // is deliberately NOT set) and are remembered so ApplyCpuConfig can re-apply them to a
                // rebuilt CPU.

                case "installation_number":
                {
                    byte[] parsed = ParseInstallationNumber(value);
                    if (parsed == null) return false;
                    _versnInstallationNumber = parsed;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- Friendly, decoded back-wiring-PROM fields --------------------------------------
                // These are the keys a user actually wants. Each writes only its own bytes and forces
                // the 0x55/0xAA signature, so SINTRAN's GCPUNR accepts the PROM and the boot banner
                // shows the configured values instead of the ones baked into the disk image.

                case "cpu_number":
                case "sysno":
                {
                    // SYSNO -> "CPU NUMBER" in the SINTRAN banner. "none"/"-1" writes the word -1, which
                    // GCPUNR treats as "leave SINTRAN's image-baked CPU number alone".
                    if (IsSkipKeyword(value)) { _versnCpuNumber = 0xFFFF; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(value, out int sysno)) return false;
                    if (sysno < 0 || sysno > 0xFFFF) return false;
                    _versnCpuNumber = sysno;
                    ApplyVersnIdentity();
                    return true;
                }

                case "system_type":
                {
                    // HWINFO(2) -> "CPU TYPE" in the SINTRAN banner.
                    // The documented codes are 100 / 102 / 500 / 502 / 5561, but the SINTRAN source
                    // writes that list with a trailing ".." (PH-P2-OPPSTART.NPL line 3440), i.e. it is
                    // OPEN-ENDED. Any 16-bit value is therefore accepted; unknown values are NOT an
                    // error, they simply print verbatim in the banner.
                    if (IsSkipKeyword(value)) { _versnSystemType = 0xFFFF; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(value, out int sysType)) return false;
                    if (sysType < 0 || sysType > 0xFFFF) return false;
                    _versnSystemType = sysType;
                    ApplyVersnIdentity();
                    return true;
                }

                case "legal_users":
                {
                    // NLEGU, a SINGLE byte (GCPUNR uses INF2 SHZ -10, the high byte of INF2 only).
                    // 0377 octal = 255 is reserved as the "do not set" marker, so the usable range is
                    // 0..254; "none" selects the marker explicitly.
                    if (IsSkipKeyword(value))
                    {
                        _versnLegalUsers = CpuND100.VersnPromLegalUsersSkip;
                        ApplyVersnIdentity();
                        return true;
                    }
                    if (!TryParseIdentityNumber(value, out int users)) return false;
                    if (users < 0 || users > 0xFE) return false;
                    _versnLegalUsers = users;
                    ApplyVersnIdentity();
                    return true;
                }

                case "microcode_version":
                {
                    if (!TryParseMicrocodeVersion(value, out int micro)) return false;
                    // Bit 15 is the CPU-TYPE identity bit and is owned by the CPU type, never by config.
                    if (micro < 0 || micro > 0x7FFF) return false;
                    // SINTRAN refuses to boot on a microprogram version below octal 013.
                    if (micro < MinimumSintranMicrocodeVersion) return false;
                    _versnMicrocodeVersion = micro;
                    ApplyVersnIdentity();
                    return true;
                }

                // ---- ND-500 / ND-5000 (SAMSON) coprocessor identity (Task #9) -----------------------
                // Apply IMMEDIATELY to every attached octobus station via ApplyNd500Identity() (no CPU
                // rebuild needed, so _hasPendingConfig is deliberately NOT set) and remember the value so
                // a later attach re-applies it. "auto"/"none"/"-1" clears back to the constructor default.
                // All take the same radix forms as the VERSN identity keys (0x.. hex, trailing-B / leading-0
                // octal, otherwise decimal) via TryParseIdentityNumber.

                case "nd500_cpu_type_and_model":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500CpuTypeAndModel = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int tm)) return false;
                    if (tm < 0 || tm > 0xFF) return false; // one byte: type (bits 6-4) + model (bits 3-0)
                    _nd500CpuTypeAndModel = tm;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_micro_version":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500MicroVersion = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int mv)) return false;
                    if (mv < 0 || mv > 0xFFFF) return false;
                    _nd500MicroVersion = mv;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_cpu_parameter":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500CpuParameter = -1; ApplyNd500Identity(); return true; }
                    if (!TryParseIdentityNumber(value, out int cp)) return false;
                    if (cp < 0 || cp > 0xFFFF) return false;
                    _nd500CpuParameter = cp;
                    ApplyNd500Identity();
                    return true;
                }

                case "nd500_system_parameters":
                {
                    if (IsNd500AutoKeyword(value)) { _nd500SystemParameters = null; ApplyNd500Identity(); return true; }
                    if (!TryParseNd500SystemParameters(value, out int[] words)) return false;
                    _nd500SystemParameters = words;
                    ApplyNd500Identity();
                    return true;
                }

                // ---- Decoded VERSN A-register identity fields ---------------------------------------
                // See the "VERSN A-REGISTER IDENTITY BIT-FIELDS" block in CpuND100 for the sourcing of
                // every field. All three take the same radix forms as the other identity keys
                // (0x.. hex, 0o../trailing-B/leading-0 octal, otherwise decimal).

                case "print_number":
                {
                    // A bits 15-13. The only code with a documented meaning is 5 (101 binary) => board
                    // print 3202, so "3202" is accepted as a friendly alias for it. Everything else is a
                    // raw 3-bit code; TPE prints "????" for a code it does not recognise.
                    // NOTE (root-caused & fixed 2026-07-20, see CpuND100.DefaultPrintNumber): code 5 on an
                    // ND-120 USED to abort the SINTRAN boot with "Mismatch  CPU / micro-code-segm". That was
                    // an emulator gap - the CPU control-store version (TRA CS) did not carry the ND-120
                    // bit-15 identity the microcode segment declares. Fixed in Registers.ReadControlStore,
                    // so code 5 now BOOTS on the ND-120 and is the ND-120 default.
                    string pn = value == null ? "" : value.Trim();
                    if (pn == "3202") { _versnPrintNumber = 5; ApplyVersnIdentity(); return true; }
                    if (!TryParseIdentityNumber(pn, out int printNo)) return false;
                    if (printNo < 0 || printNo > 7) return false;
                    _versnPrintNumber = printNo;
                    ApplyVersnIdentity();
                    return true;
                }

                case "print_release":
                {
                    // A bits 6-4. Accepts the RELEASE LETTER the board is actually labelled with
                    // ("D" = 4, the 3202D value) as well as the raw 3-bit code, exactly like
                    // "microcode_version" accepts a revision letter. A=1 ... G=7; the alphabet is not
                    // compressed, and only A-G fit in three bits.
                    string pr = value == null ? "" : value.Trim();
                    if (pr.Length == 1 && ((pr[0] >= 'A' && pr[0] <= 'Z') || (pr[0] >= 'a' && pr[0] <= 'z')))
                    {
                        int letter = (pr[0] >= 'a') ? (pr[0] - 'a' + 1) : (pr[0] - 'A' + 1);
                        if (letter < 0 || letter > 7) return false;
                        _versnPrintRelease = letter;
                        ApplyVersnIdentity();
                        return true;
                    }
                    if (!TryParseIdentityNumber(pr, out int rel)) return false;
                    if (rel < 0 || rel > 7) return false;
                    _versnPrintRelease = rel;
                    ApplyVersnIdentity();
                    return true;
                }

                case "eco_level":
                {
                    // A bits 12-8 = the five CPU-board ECO straps 5..9 (bit 8 = strap 9 ... bit 12 =
                    // strap 5); a FITTED strap reads 0. This is the raw strap field, NOT the letter TPE
                    // prints. TPE's letter decode was MEASURED, not sourced (see CpuND100.VersnEcoLevel):
                    // bit 12 clear always prints "B"; bit 12 set makes bits 11-8 index the descending,
                    // I/O-skipping list T S R Q P N M L K J H G F E D C. Because that list is inferred
                    // from three probe points rather than read out of TPE, no letter form is offered here.
                    if (!TryParseIdentityNumber(value, out int eco)) return false;
                    if (eco < 0 || eco > 31) return false;
                    _versnEcoLevel = eco;
                    ApplyVersnIdentity();
                    return true;
                }

                case "print_version":
                {
                    if (!TryParseIdentityNumber(value, out int print)) return false;
                    // LEGACY COMPOSITE KEY, kept for configuration compatibility. It is A bits 15-4 as a
                    // single 12-bit number - which is exactly what the old flat model
                    // ((print_version << 4) | (ALD & 0x0F)) meant - so it still selects the same bits.
                    // CpuND100.VersnPrintVersion splits it back into the four real fields.
                    if (print < 0 || print > 0x0FFF) return false;
                    _versnPrintVersion = print;
                    // A composite write supersedes any individual field set earlier, otherwise the
                    // individual fields (applied after it in ApplyVersnIdentity) would silently win.
                    _versnPrintNumber = -1;
                    _versnPrintRelease = -1;
                    _versnEcoLevel = -1;
                    ApplyVersnIdentity();
                    return true;
                }

                case "rtc":
                    // Applied immediately to the live clock device and remembered, so that
                    // ApplyCpuConfig(), which builds a new ND100Memory and with it a new clock
                    // device, can apply it again. Not part of the rebuild set: do NOT set
                    // _hasPendingConfig.
                    if (string.Equals(value, "wall", StringComparison.OrdinalIgnoreCase))
                        _rtcWallClock = true;
                    else if (string.Equals(value, "ticks", StringComparison.OrdinalIgnoreCase))
                        _rtcWallClock = false;
                    else
                        return false;
                    ApplyRtcPacing();
                    return true;

                case "nd100_clock_isolation":
                    // Applied immediately - it is a pure runtime guard, not part of the CPU/memory
                    // rebuild, so do NOT set _hasPendingConfig.
                    if (RetroCore.Buses.NDBus.Configuration.LegacyEnvFallback.TryParseFlag(value, out bool isolate))
                    {
                        ClockIsolationEnabled = isolate;
                        return true;
                    }
                    return false;

                default:
                    // COMPONENT KEYS. Anything not handled above is offered to the attached ND-500 /
                    // ND-5000 components, each of which states its own settings through
                    // IDeviceConfigurable. This is the bottom half of the environment-variable
                    // migration: the machine PUSHES a value down into the component, the component
                    // never reaches up for it. Same shape as ApplyNd500Identity() already uses for
                    // the nd500_* identity keys.
                    //
                    // Applied to EVERY attached CPU, not just the first, and the result is the OR of
                    // the attempts - a two-CPU machine would otherwise silently configure one of
                    // them. Full analysis:
                    // E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md
                    return SetComponentConfigValue(key, value);
            }
        }

        /// <summary>
        /// Offer a configuration key to every attached ND-500 / ND-5000 component.
        /// </summary>
        /// <returns>
        /// True if at least one component recognised the key AND parsed the value. False means
        /// "nobody owns this key", which the caller reports - so a typo is visible rather than
        /// silently swallowed.
        /// </returns>
        /// <remarks>
        /// Indexed by CPU number (1-4) rather than enumerated, so this allocates no enumerator and
        /// keeps to the project's no-foreach convention even though config is not a hot path.
        /// </remarks>
        private bool SetComponentConfigValue(string key, string value)
        {
            bool handled = false;

            // THE ND500 3022 LANE FIRST, and it is easy to forget: that CPU is NOT in the
            // Nd5000Cpus dictionary. It is held on its own in _nd500Cpu, because the two
            // lanes attach through different cards (NDBusND500IF vs the octobus station). Missing
            // it here would mean "Config demand_segments off" quietly did nothing on the 3022 lane
            // while reporting success - precisely the silently-ignored-setting failure this whole
            // migration exists to remove.
            if (Nd500Cpu?.Cpu != null && Nd500Cpu.Cpu.SetConfigValue(key, value))
                handled = true;

            for (int cpuNo = 1; cpuNo <= 4; cpuNo++)
            {
                if (!Nd5000Cpus.TryGetValue(cpuNo, out Nd5000CpuAttachment attachment) || attachment == null)
                    continue;

                if (attachment.Cpu != null && attachment.Cpu.SetConfigValue(key, value))
                    handled = true;

                if (attachment.Station != null && attachment.Station.SetConfigValue(key, value))
                    handled = true;
            }

            return handled;
        }

        /// <summary>
        /// Read a configuration key back from the first attached ND-500 / ND-5000 component that
        /// owns it.
        /// </summary>
        /// <returns>
        /// The value, or an empty string when no attached component owns the key.
        /// </returns>
        private string GetComponentConfigValue(string key)
        {
            // The ND500 3022 lane's CPU is held separately from the octobus dictionary - see the
            // note in SetComponentConfigValue.
            if (Nd500Cpu?.Cpu != null)
            {
                string classic = Nd500Cpu.Cpu.GetConfigValue(key);
                if (!string.IsNullOrEmpty(classic)) return classic;
            }

            for (int cpuNo = 1; cpuNo <= 4; cpuNo++)
            {
                if (!Nd5000Cpus.TryGetValue(cpuNo, out Nd5000CpuAttachment attachment) || attachment == null)
                    continue;

                if (attachment.Cpu != null)
                {
                    string v = attachment.Cpu.GetConfigValue(key);
                    if (!string.IsNullOrEmpty(v)) return v;
                }

                if (attachment.Station != null)
                {
                    string v = attachment.Station.GetConfigValue(key);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Push the configured VERSN identity values onto the live CPU.
        /// </summary>
        /// <remarks>
        /// Values that were never configured are left alone so the CpuND100 defaults (the historical
        /// hardcoded values) survive untouched. Called both when a value is set and after
        /// <see cref="ApplyCpuConfig"/> has replaced the CpuND100 instance.
        /// </remarks>
        private void ApplyVersnIdentity()
        {
            if (NDcpu == null) return;

            byte[] prom = NDcpu.VersnInstallationNumber;

            if (_versnInstallationNumber != null)
            {
                // Copy into the CPU's own array - the CPU owns the storage, config only supplies content.
                // This is the RAW escape hatch and writes all sixteen bytes verbatim, signature included,
                // so it CAN deliberately produce a PROM that GCPUNR rejects.
                for (int i = 0; i < 16; i++)
                    prom[i] = _versnInstallationNumber[i];
            }

            // Friendly fields overlay the raw image (see the precedence comment on the fields).
            bool anyFriendly = _versnCpuNumber >= 0 || _versnSystemType >= 0 || _versnLegalUsers >= 0;

            if (_versnCpuNumber >= 0)
            {
                prom[CpuND100.VersnPromSysnoHighByte] = (byte)(_versnCpuNumber >> 8);
                prom[CpuND100.VersnPromSysnoLowByte] = (byte)_versnCpuNumber;
            }

            if (_versnSystemType >= 0)
            {
                prom[CpuND100.VersnPromSystemTypeHighByte] = (byte)(_versnSystemType >> 8);
                prom[CpuND100.VersnPromSystemTypeLowByte] = (byte)_versnSystemType;
            }

            if (_versnLegalUsers >= 0)
                prom[CpuND100.VersnPromLegalUsersByte] = (byte)_versnLegalUsers;

            if (anyFriendly && SintranUsesGcpunr)
            {
                // A friendly key can only have been set because the user wants SINTRAN to READ the value,
                // and GCPUNR exits immediately unless INF3 (bytes 6-7) is exactly 52652 octal. Forcing the
                // signature here is what makes "set cpu_number 7" actually change the boot banner. It is
                // also the ONLY place the signature is switched on: the CPU's default PROM has none, so a
                // pack booted without identity keys keeps its own banner values (L) or boots at all (K).
                prom[CpuND100.VersnPromSignatureHighByte] = (byte)(CpuND100.VersnPromSignature >> 8);
                prom[CpuND100.VersnPromSignatureLowByte] = (byte)(CpuND100.VersnPromSignature & 0xFF);
            }
            else if (!SintranUsesGcpunr && _versnInstallationNumber == null)
            {
                // SINTRAN K and earlier HALT on the GCPUNR signature, so it must not be presented. The
                // default PROM already has none; this write matters after a friendly key had armed it and
                // "sintran K" is set afterwards (the ini order must not matter). Only
                // do this when the raw "installation_number" escape hatch was NOT used - that key writes
                // all sixteen bytes verbatim and stays authoritative, which is what makes it possible to
                // sweep candidate byte 6-7 values while still in K mode.
                prom[CpuND100.VersnPromSignatureHighByte] = (byte)(CpuND100.VersnPromSignatureNone >> 8);
                prom[CpuND100.VersnPromSignatureLowByte] = (byte)(CpuND100.VersnPromSignatureNone & 0xFF);
            }

            if (anyFriendly && !SintranUsesGcpunr)
            {
                // Warn rather than fail: the keys are harmless here, just INERT. Verified by CPU trace -
                // the K start-up code sets PIE = 0300 octal (levels 6 and 7 only) and so reads ONLY PROM
                // bytes 6-7. Bytes 0-5 (SYSNO / HWINFO(2) / NLEGU) are never fetched on K.
                Logger.Log(
                    "[ND100] 'sintran K' is set: cpu_number / system_type / legal_users are IGNORED. " +
                    "SINTRAN K does not read the back-wiring PROM (no GCPUNR) - it reads only the bytes 6-7 " +
                    "signature. On K, set CPU number and CPU type with the NEW-SYSTEM program inside SINTRAN; " +
                    "they are stored in the disk image.",
                    Logger.LogLevel.Error);
            }

            if (_versnMicrocodeVersion >= 0)
                NDcpu.VersnMicroprogramVersion = (ushort)_versnMicrocodeVersion;

            // Legacy composite first: it writes ALL FOUR A-register fields at once. The individual
            // decoded keys are applied afterwards so a field the user named explicitly always wins.
            if (_versnPrintVersion >= 0)
                NDcpu.VersnPrintVersion = (ushort)_versnPrintVersion;

            if (_versnPrintNumber >= 0)
                NDcpu.VersnPrintNumber = (byte)_versnPrintNumber;

            if (_versnPrintRelease >= 0)
                NDcpu.VersnPrintRelease = (byte)_versnPrintRelease;

            if (_versnEcoLevel >= 0)
                NDcpu.VersnEcoLevel = (byte)_versnEcoLevel;
        }

        /// <summary>
        /// Render a 16-byte installation number as the canonical space-separated 2-digit hex form.
        /// </summary>
        /// <param name="bytes">The 16-byte installation number.</param>
        /// <returns>A string such as "01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01".</returns>
        private static string FormatInstallationNumber(byte[] bytes)
        {
            if (bytes == null) return "";

            // 16 bytes * 2 hex digits + 15 separators = 47 chars.
            var sb = new System.Text.StringBuilder(47);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Parse the 16-byte EPROM installation number reported by VERSN.
        /// </summary>
        /// <remarks>
        /// Accepted formats (all case-insensitive, all meaning the same 16 bytes):
        ///  - space separated hex bytes: "01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01"
        ///  - comma separated hex bytes: "01,04,00,01,..."
        ///  - one contiguous 32-digit hex string: "01040001070101010101010101010101"
        /// Separators (space, tab, comma, colon, dash, underscore) and a leading "0x" on the whole
        /// string are ignored. Exactly 32 hex digits (16 bytes) must remain, otherwise the value is
        /// rejected. Anything shorter would reintroduce the out-of-range defect this replaced.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <returns>A new 16-byte array, or null when the text is not a valid 16-byte hex value.</returns>
        private static byte[] ParseInstallationNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            // Strip separators into a stack buffer - no allocation until the result array itself.
            Span<char> digits = stackalloc char[32];
            int count = 0;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == ' ' || c == '\t' || c == ',' || c == ':' || c == '-' || c == '_') continue;

                // Allow a single "0x"/"0X" prefix per token (and on the whole string).
                if ((c == 'x' || c == 'X') && count == 1 && digits[0] == '0')
                {
                    count = 0;
                    continue;
                }

                int nibble = HexDigitValue(c);
                if (nibble < 0) return null;      // not hex -> reject
                if (count >= 32) return null;     // too many digits -> reject
                digits[count++] = c;
            }

            if (count != 32) return null;         // must be EXACTLY 16 bytes

            byte[] result = new byte[16];
            for (int i = 0; i < 16; i++)
                result[i] = (byte)((HexDigitValue(digits[i * 2]) << 4) | HexDigitValue(digits[i * 2 + 1]));

            return result;
        }

        /// <summary>
        /// Value of a single hexadecimal digit.
        /// </summary>
        /// <param name="c">Character to convert.</param>
        /// <returns>0-15, or -1 when the character is not a hex digit.</returns>
        private static int HexDigitValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>
        /// Parse a single VERSN identity number.
        /// </summary>
        /// <remarks>
        /// Accepted radix forms:
        ///  - "0x708" / "0X708" - hexadecimal
        ///  - "3410B" / "0o3410" / "03410" - octal (trailing B is the Norsk Data convention; a bare
        ///    leading zero is also octal, so "014" is 12, matching how ND documentation writes octal)
        ///  - "1800" - decimal (no prefix, no suffix, no leading zero)
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <param name="result">Parsed value on success, 0 on failure.</param>
        /// <returns>True when the text parsed cleanly.</returns>
        private static bool TryParseIdentityNumber(string value, out int result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();
            int radix = 10;

            if (s.Length > 2 && (s[0] == '0') && (s[1] == 'x' || s[1] == 'X'))
            {
                radix = 16;
                s = s.Substring(2);
            }
            else if (s.Length > 2 && (s[0] == '0') && (s[1] == 'o' || s[1] == 'O'))
            {
                radix = 8;
                s = s.Substring(2);
            }
            else if (s.Length > 1 && (s[s.Length - 1] == 'b' || s[s.Length - 1] == 'B'))
            {
                radix = 8;
                s = s.Substring(0, s.Length - 1);
            }
            else if (s.Length > 1 && s[0] == '0')
            {
                // Bare leading zero = octal, the way ND manuals and the SINTRAN listings write it
                // ("014" = revision L, "0377" = the NLEGU skip marker). "0" alone stays decimal zero.
                radix = 8;
                s = s.Substring(1);
            }

            if (s.Length == 0) return false;

            int acc = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int d = HexDigitValue(s[i]);
                if (d < 0 || d >= radix) return false;
                acc = acc * radix + d;
                if (acc > 0xFFFF) return false; // identity values are at most 16 bits
            }

            result = acc;
            return true;
        }

        /// <summary>
        /// True when a friendly identity value means "do not let SINTRAN overwrite this field".
        /// </summary>
        /// <remarks>
        /// GCPUNR skips SYSNO and HWINFO(2) when their PROM word is -1, and skips NLEGU when its byte
        /// is 0377 octal. All three spellings below select that skip marker.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <returns>True when the text is the "leave this field alone" keyword.</returns>
        private static bool IsSkipKeyword(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();
            return string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "keep", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "image", StringComparison.OrdinalIgnoreCase)
                || s == "-1";
        }

        /// <summary>
        /// Parse the microprogram (microcode) version reported by VERSN in T.
        /// </summary>
        /// <remarks>
        /// Everything <see cref="TryParseIdentityNumber"/> accepts is accepted here, plus the form a
        /// user actually has in hand - the REVISION LETTER printed on the microcode EPROM label.
        ///
        /// A single letter A-Z (case-insensitive) is the plain alphabet position, and the alphabet is
        /// NOT compressed - "I" is NOT skipped. So A=1, ... I=9, ... K=11 (octal 013), L=12 (octal 014).
        /// The letter only supplies the LOW 8 BITS; the high byte is left at whatever the CPU-type
        /// default already put there. Since the defaults now come straight from the VERSN microcode ARG
        /// literals (octal 13 / 100014), that high byte is ZERO on every CPU type.
        ///
        /// All of these therefore mean exactly the same thing, revision L:
        ///  - "L" or "l"   - revision letter
        ///  - "014"        - ND octal, bare leading zero
        ///  - "0o14"       - explicit octal prefix
        ///  - "14B"        - ND octal, trailing-B convention
        ///  - "0x0C"       - hexadecimal
        ///  - "12"         - decimal
        /// Note "B" alone is the revision letter B (= 2); the trailing-B octal form needs at least one
        /// digit in front of it ("14B"), so the two never collide.
        ///
        /// The result keeps the current high byte, so setting a bare letter never destroys it.
        /// </remarks>
        /// <param name="value">The raw configuration text.</param>
        /// <param name="result">Parsed version word on success, 0 on failure.</param>
        /// <returns>True when the text parsed cleanly.</returns>
        private bool TryParseMicrocodeVersion(string value, out int result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;

            string s = value.Trim();

            if (s.Length == 1)
            {
                char c = s[0];
                int letter = -1;
                if (c >= 'A' && c <= 'Z') letter = c - 'A' + 1;
                else if (c >= 'a' && c <= 'z') letter = c - 'a' + 1;

                if (letter > 0)
                {
                    // Keep the existing high byte - only the revision (low 8 bits) is being set.
                    // The microcode ARG literals have a ZERO high byte, so the fallback is 0 too.
                    int high = NDcpu != null ? (NDcpu.VersnMicroprogramVersion & 0x7F00) : 0x0000;
                    result = high | letter;
                    return true;
                }

                // A single character that is not a letter still has to be a valid number ("7").
            }

            return TryParseIdentityNumber(s, out result);
        }

        public bool ApplyCpuConfig()
        {
            if (!_hasPendingConfig) return true; // nothing to do

            // Copy pending → active
            cpuType = _pendingCpuType;
            mmsType = _pendingMmsType;
            fppType = _pendingFppType;
            memSize = _pendingMemSize;

            // Unhook old event handlers
            // (The CPU's clock event of the old code is not here: the device scheduler gives the
            // cards their time, and it is started again below.)
            if (mem != null)
                mem.OnActiveTerminalChanged = null;

            // Clear all controllers
            IReadOnlyList<string> controllerIds = GetControllerIds();
            for (int i = 0; i < controllerIds.Count; i++)
            {
                RemoveController(controllerIds[i]);
            }

            // Create new Memory and CPU
            mem = new ND100Memory(memSize, cpuType, Environment);

            NDcpu = new CpuND100(mem.Bus, cpuType, mmsType, fppType);
            // The CPU asks the memory class which addresses hold memory and of which kind,
            // because a card's own memory lies over main memory (see ND100Memory).
            NDcpu.PhysicalMemory = mem;
            // The machine base hands out the new bus and the new CPU from here on, and moves an
            // attached debugger over to them.
            ReplaceBusAndCpu(mem.Bus, NDcpu);

            // The rebuilt CpuND100 starts from its own default VERSN identity, so re-apply anything the
            // user configured before the rebuild (otherwise "cpu config" would silently reset it).
            ApplyVersnIdentity();

            // Same for the real-time clock: the new ND100Memory carries a new clock device.
            ApplyRtcPacing();

            // Re-wire event handlers
            NDcpu.OnIdentIODevice = IdentIODevice;
            mem.OnActiveTerminalChanged = (idx) => ConnectionManager.SwitchConsole(idx);

            // Rebuild caches
            CacheIODevices();
            // The cards are new objects: a fresh device scheduler, and every card's clock and
            // interrupt lines registered again (where the old code hooked the CPU's clock event).
            RegisterScheduledDevices();
            RegisterDiskControllers();

            // Re-register default console terminal with ConnectionManager
            // (ConnectionManager persists across reconfiguration but devices are new)
            var newConsole = mem.DefaultConsoleTerminal;
            if (newConsole != null)
            {
                ConnectionManager.RegisterConsoleDevice(newConsole);
            }
            ConnectionManager.ForgetAddedCards();
            AddTerminalsOfSettings();

            // Update window title
            WindowTitle = "Norsk Data - " + cpuType.ToString();

            _hasPendingConfig = false;

            Logger.Log($"CPU reconfigured: {cpuType}, {mmsType}, {fppType}, {memSize / 1024} KB", Logger.LogLevel.Device);
            return true;
        }

        #endregion

        #region Generic Hardware Device Listing

        public MachineHardwareDevice[] GetHardwareDevices()
        {
            var deviceList = systemBus.GetIODevices16();
            int count = deviceList.Count;
            var result = new MachineHardwareDevice[count];

            for (int i = 0; i < count; i++)
            {
                var device = deviceList[i];
                // All ND-100 IO devices are NDBusDeviceBase
                NDBusDeviceBase dev = device as NDBusDeviceBase;
                if (dev != null)
                {
                    result[i] = new MachineHardwareDevice
                    {
                        Index = i,
                        Name = dev.Name ?? "(unknown)",
                        Address = Numeric.Num2Str((uint)dev.NDBusAddressBase),
                        IrqLevel = dev.InterruptLevel,
                        IdentCode = Numeric.Num2Str((uint)dev.IdentCode),
                        TypeName = dev.GetType().Name
                    };
                }
                else
                {
                    result[i] = new MachineHardwareDevice
                    {
                        Index = i,
                        Name = device.Name ?? "(unknown)",
                        Address = Numeric.Num2Str((uint)device.IOBase),
                        IrqLevel = 0,
                        IdentCode = "0",
                        TypeName = device.GetType().Name
                    };
                }
            }

            return result;
        }

        #endregion

        #region Handle Keyboard input and screen output

        /// <summary>
        /// Received data to be sent to host (When in GUI)
        /// </summary>
        /// <param name="out_char"></param>
        public void SerialDataOutput(char out_char)
        {
            // The operator console is a 7-bit terminal with even parity. SINTRAN puts that
            // parity bit in bit 7 and programs the line as 8 data bits, so a typed key has
            // to carry the bit or SINTRAN rejects it. TCP input does not come through here.
            mem.PushTerminalKey(WithEvenParity(out_char), true);
        }

        /// <summary>
        /// The low 7 bits of a typed character with even parity in bit 7.
        /// </summary>
        /// <param name="c">
        /// The character from the local keyboard.
        /// </param>
        /// <returns>
        /// The 7-bit character, with bit 7 set when those bits have an odd number of 1-bits.
        /// </returns>
        private static char WithEvenParity(char c)
        {
            int value = c & 0x7F;
            if (NDBusTerminal.oddParity[value] == 1)
                value |= 0x80;
            return (char)value;
        }

        /// <summary>
        /// Received data to be sent to host (When in ConsoleMode)
        /// </summary>
        /// <param name="k"></param>
        public void ConsoleKeyPressed(ConsoleKeyInfo k)
        {
            // Ctrl+Space = NUL (0x00), the XMSG connect-to exit character.
            // Console.ReadKey reports Ctrl+Space as KeyChar 0x20 (Windows) or
            // 0x00 (some Unix terminals) with the Control modifier set; check
            // the key+modifier explicitly so a plain space is never sent.
            if (k.Key == ConsoleKey.Spacebar && (k.Modifiers & ConsoleModifiers.Control) != 0)
            {
                SerialDataOutput('\0');
                return;
            }

            // LOCAL console keyboard only: map a national Unicode letter (e.g. a
            // Norwegian 'æ' = U+00E6) back to its 7-bit ISO 646 position ('{' =
            // 0x7B) before it enters the ND. Host-keyboard-layout independent.
            // Telnet/TCP input never reaches here — it stays raw 7-bit.
            char c = Nd100NationalCharset.DisplayToSevenBit(k.KeyChar, ConsoleCharset);
            SerialDataOutput(c);

        }
        private void ConsoleOutput(int deviceId, char out_char)
        {
            // Device-level trace: log every console character together with the CPU
            // P register and PIL that produced it. The IOX write to the terminal's
            // data register is synchronous with instruction execution, so P here is
            // the word AFTER the IOX that emitted the character. Enable with
            // DEBUGTRACE 2 <dest>. Used to trace garbled console text back to the
            // emitting routine (see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md).
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
            {
                var ndregs = (RetroCore.CPU.ND100.Registers)NDcpu.CpuRegisters;
                string printable = (out_char >= 0x20 && out_char < 0x7F) ? out_char.ToString() : ".";
                Logger.Log($"CONOUT '{printable}' (0x{(int)out_char:X2}) P={Numeric.Num2Str(ndregs.currentRegisters.P)} PIL={ndregs.PIL} " +
                    $"A={Numeric.Num2Str(ndregs.currentRegisters.A)} T={Numeric.Num2Str(ndregs.currentRegisters.T)} X={Numeric.Num2Str(ndregs.currentRegisters.X)} " +
                    $"B={Numeric.Num2Str(ndregs.currentRegisters.B)} L={Numeric.Num2Str(ndregs.currentRegisters.L)} D={Numeric.Num2Str(ndregs.currentRegisters.D)}", Logger.LogLevel.Device);
            }

            // SINTRAN puts even parity in bit 7 and programs the console line as 8 data bits,
            // so the card delivers that bit (2026-12-11). This screen is a 7-bit terminal and
            // drops it before the national-character translation. A key typed here is given
            // the same even parity on the way in. The card's own output to any other terminal
            // still carries the bit.
            char c = Nd100NationalCharset.SevenBitToDisplay((char)(out_char & 0x7F), ConsoleCharset);
            if (!AddConsoleChar(c))
                Logger.DbgC(c.ToString());
        }

        /// <summary>
        /// Expose the machine's CONSOLE terminal (IOX 0300, ident 1) on an already
        /// started TCP server port, so it can be driven with telnet exactly like the
        /// terminals added with "device add TERM n --port=P".
        /// </summary>
        /// <remarks>
        /// The console terminal is created by ND100Memory itself, not by "device add",
        /// so it was the ONE terminal with no way to reach it other than the local
        /// keyboard. That makes a headless run (script-driven CLI, output redirected to
        /// a file) impossible to log in to, because SINTRAN answers "SYSTEM UNAVAILABLE"
        /// on every other terminal until an operator runs @SET-AVAILABLE from the
        /// console. Start the server first with "tcp start &lt;port&gt;".
        /// </remarks>
        /// <param name="tcpPort">Port of a TCP server already started on this machine.</param>
        /// <returns>True if the console terminal was registered on that port.</returns>
        public bool AttachConsoleToTcp(int tcpPort)
        {
            var console = mem.DefaultConsoleTerminal;
            if (console == null) return false;
            if (!ConnectionManager.RegisterTcpDevice(console, tcpPort)) return false;

            // Ctrl-E (byte 05) on this connection stops the CPU and opens the RetroCore command console
            // on the same connection, as Ctrl-E does in the RetroCore window. Always on.
            ConsoleBreakLine? breakLine = ConnectionManager.EnableConsoleBreak(console);
            if (breakLine != null && !_consoleBreakHooked)
            {
                breakLine.OnBreakRequested += ConsoleBreakRequested;
                _consoleBreakHooked = true;
            }
            return true;
        }

        /// <summary>
        /// Ctrl-E arrived on the operator console's TCP connection: stop like Ctrl-E in the window.
        /// </summary>
        private void ConsoleBreakRequested()
        {
            RequestUserBreak("Ctrl-E on the TCP console");
            OpenCommandLine();
        }

        #endregion Handle Keyboard input and screen output
    }

}
