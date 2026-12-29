//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100
{
    // The cards in the machine: making them, putting them on the bus and finding them.
    public partial class ND100Machine
    {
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
        public NDBusDeviceBase CreateAndRegisterDevice(string deviceType, byte deviceParam, int tcpPort = 0, int listenPort = 0, string? connectEndpoint = null, string? netSpec = null, string? serialSpec = null, int lineBitRate = 0)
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
        /// isolation log in <c>ClockIODevices</c> fires once per device rather than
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
            (RetroCore.CPU.ND500.Configuration.LegacyEnvFallback.GetFlag(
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
        /// IO devices whose <c>Clock()</c> threw and was isolated by <c>ClockIODevices</c>,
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
    }
}
