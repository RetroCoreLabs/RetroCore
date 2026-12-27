//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _EASY_DEBUG_


using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


/*
    On the ND-100 BUS there can be multiple device types, including:
    ----------------------------------------------------------------
    - CPU Module
        * RTC
        * TTY/Console terminal)
        * Operator panel and optional display (shared with MMS module)

    - MMS Module
        * Cache

    - 10 MB Disk DMA Controller
        * Up to 4x 10 MB disk units

    - Device Interface Module
        * 4 Visual Display Units (VDU)
        * Floppy Disk

    - Memory Modules
        * 2 Memory modules (with 128 KW, or 256 KB)



    Most computer peripherals can be connected to ND-100. The range of standard peripherals includes:
    -------------------------------------------------------------------------------------------------

    Sequential Devices
    — Terminals.
    — Card readers.
    — Line printers/plotters.

    Mass Storage Devices
    — Magnetic tapes.
    — Disks from 10M bytes to 288M bytes per disk. Up to 4 disks may be connected to each input/output card.
    — Floppy disks.

    Computer networks
    — Asynchronous modem controllers.
    — Synchronous modem controllers including selectable frame format, HDLC or bisync.

    In addition, ND-100 can be equipped with a NORD-10/S bus adapter which gives access to all NORD-10/S peripherals.


*/
namespace RetroCore.Machines.ND100
{
    public class ND100Memory : MachineMemory, ISystemBus
    {

        // IO port mapper for 16-bit word-oriented devices (replaces SystemBusAdapter and NDBusMaster)
        private readonly IOPortMapper16 _ioPortMapper16 = new IOPortMapper16();

        RAM _ram;
        int activeTerminal = 0;

        static readonly int MAX_CONSOLE_TERMINALS = 100;
        NDBusTerminal[] _consoleTerminals = new NDBusTerminal[MAX_CONSOLE_TERMINALS];

        /// <summary>
        /// The default console terminal (terminal 0), always present.
        /// Used by ND100Machine to register with ConnectionManager.
        /// </summary>
        public NDBusTerminal DefaultConsoleTerminal => _consoleTerminals[0];

        // Devices with memory-mapped RAM — tracked for FindMemoryBank()
        //
        // MULTI-CARD: an ND-100 can drive up to FOUR Ethernet II controllers, selected by thumbwheel
        // 12J - "ND-100 based systems can drive a maximum of four Ethernet II controllers"
        // (ND-12.055.1 EN Ethernet II Controller). Each has its own IOX range and ident code, its own
        // COSMOS network server ENNS<thumbwheel> (ND-210580-02-EN), and - critically for THIS class -
        // its own 512 KB ND-100 memory bank selected by the 7J/9J straps.
        //
        // These were single fields, unconditionally overwritten on each registration. With two cards
        // registered, FindMemoryBank only ever saw the LAST one, so the first card's DeviceRAM was
        // unreachable from the ND-100: the driver wrote firmware, comm block and MAC into card 1
        // while card 0 came out of reset with empty DRAM and died. Measured 2026-07-29 - neither card
        // got a MAC and neither 68K ran.
        //
        // Keyed by IDENT CODE, which is already set per instance from the thumbwheel and is unique
        // across the four slots (140034/140035/140036/140037 octal for thumbwheel 0/1/2/3). Using it
        // avoids adding a thumbwheel property to the device classes, and a duplicate key then means
        // a genuine configuration error - two cards strapped to the same slot - rather than one card
        // silently replacing the other.
        readonly Dictionary<ushort, NDBusEthernetII> _ethernetCards = new Dictionary<ushort, NDBusEthernetII>();
        readonly Dictionary<ushort, NDBusEthernetIIShared> _ethernetHleCards = new Dictionary<ushort, NDBusEthernetIIShared>(); // native HLE Ethernet II card (NDBusEthernetIIHle) - separate type hierarchy from the 68K NDBusEthernetII

        // Flat lists kept in step with the dictionaries above. FindMemoryBank runs on every single
        // ND-100 memory access, so it walks an indexable list rather than a hash structure.
        readonly List<NDBusEthernetII> _ethernetList = new List<NDBusEthernetII>();
        readonly List<NDBusEthernetIIShared> _ethernetHleList = new List<NDBusEthernetIIShared>();

        /// <summary>
        /// The Ethernet II controllers present, in registration order. Empty when the machine has
        /// none. Callers that need a specific card should use <see cref="GetEthernetCard"/>.
        /// </summary>
        public IReadOnlyList<NDBusEthernetII> EthernetCards => _ethernetList;

        /// <summary>
        /// Look up an Ethernet II controller by its ident code (140034-140037 octal for thumbwheel
        /// 0-3). Returns null when no card is strapped to that slot.
        /// </summary>
        public NDBusEthernetII? GetEthernetCard(ushort identCode) =>
            _ethernetCards.TryGetValue(identCode, out var card) ? card : null;

        /// <summary>
        /// True when the given memory bank belongs to an Ethernet II card whose 68K is running and
        /// whose memory probe has finished - the gate for the ND-100-side access log. Checks EVERY
        /// card, so a machine with more than one controller logs accesses to all of them rather than
        /// only to whichever registered last.
        /// </summary>
        private bool IsLiveEthernetRam(MemoryBase mem)
        {
            for (int i = 0; i < _ethernetList.Count; i++)
            {
                NDBusEthernetII card = _ethernetList[i];
                if (mem == card.DeviceRAM && card.Is68KRunning && card.IsMemoryProbed) return true;
            }
            return false;
        }
        NDBusND500IF _nd500;
        NDBusOctobus _octobus; // octobus/MPM-5 card (3096/3109) - its DeviceRAM is the ND-5000 5MPM window

        // Memory streaming for debugger visualization
        private MemoryStreamer _memoryStreamer;

        // Device scheduler integration
        private readonly List<ScheduledChipInfo> _scheduledChipInfo = new List<ScheduledChipInfo>();


        public ND100Memory(uint memsize, CpuND100.CpuType cpuType, MachineEnvironment env)
        {
            _ram = new RAM(0, memsize, "RAM");
            _ram.MemoryType = 0x08; // KMECCR - Local RAM

            // Default devices always present on the ND10
            if (cpuType == CpuND100.CpuType.ND10)
            {
                RegisterIODevice(new NDBusNord50(0));
                RegisterIODevice(new NDBusNord50Regs(0));
                RegisterIODevice(new NDBusNord50Regs(1));
                RegisterIODevice(new NDBusMemoryParity(0));

                ////IOX 1-3 - RackController
                RegisterIODevice(new NDBusRackController(0));
            }

            // All machines have RTC. In the Test environment the RTC uses
            // DETERMINISTIC tick pacing (no host wall-clock gate) so headless
            // boot/integration tests reproduce bit-for-bit and run fast;
            // production (GUI/console) keeps wall-clock real time.
            var rtc = new NDBusRTC(0);
            rtc.WallClockPacing = (env != MachineEnvironment.Test);
            RegisterIODevice(rtc);

            // All machines have CONSOLE terminal
            var console = new NDBusTerminal(0);
            AddTerminalToVirtualConsole(console);
            RegisterIODevice(console);

            activeTerminal = 0;

            // Machine starts bare — all devices added via .ini scripts or console commands
        }

        /// <summary>
        /// Register IO device with IOPortMapper16 for SystemBus IO operations.
        /// Sets DMABus on device for direct memory access.
        /// </summary>
        /// <param name="device">The device to register</param>
        /// <param name="deviceType">Optional device type identifier for lookup (e.g., "FD", "BD")</param>
        public void RegisterIODevice(NDBusDeviceBase device, string deviceType = "")
        {
            // Store device type for later identification (disk image attachment, etc.)
            device.DeviceType = deviceType;

            // Register with IOPortMapper16 for IO port dispatch
            _ioPortMapper16.InstallDevice(device, device.Name, deviceType);

            // Set DMABus for direct memory access — device DMA goes through this ISystemBus
            device.DMABus = this;

            // Track devices with memory-mapped RAM for FindMemoryBank()
            if (device is NDBusEthernetII eth)
            {
                // Two cards on the same thumbwheel slot would share an IOX range and ident code on
                // level 12 - unresolvable on real hardware too, so refuse it loudly instead of
                // letting the second one silently displace the first (the old behaviour).
                if (_ethernetCards.ContainsKey(eth.IdentCode))
                    throw new InvalidOperationException(
                        $"Two Ethernet II controllers share ident code {Numeric.Num2Str(eth.IdentCode)} - " +
                        "they are strapped to the same thumbwheel slot. Give each card a distinct thumbwheel (0-3).");
                _ethernetCards[eth.IdentCode] = eth;
                _ethernetList.Add(eth);
            }
            else if (device is NDBusEthernetIIShared ethHle)
            {
                // HLE card: map its DeviceRAM into ND-100 physical space too (config-driven base)
                if (_ethernetHleCards.ContainsKey(ethHle.IdentCode))
                    throw new InvalidOperationException(
                        $"Two HLE Ethernet II controllers share ident code {Numeric.Num2Str(ethHle.IdentCode)} - " +
                        "they are strapped to the same thumbwheel slot. Give each card a distinct thumbwheel (0-3).");
                _ethernetHleCards[ethHle.IdentCode] = ethHle;
                _ethernetHleList.Add(ethHle);
            }
            else if (device is NDBusND500IF nd500if)
            {
                // SAME LATENT BUG as the Ethernet cards had: this is a single field, and both
                // NDBusND500IF and NDBusOctobus are constructed from a device parameter
                // (ND100Machine.cs "ND500"/"OCTOBUS" cases), so a config CAN register two. The
                // second would silently displace the first and the first card's DeviceRAM would
                // become unreachable from the ND-100 - exactly the failure that cost a day on the
                // Ethernet side, and completely silent.
                //
                // No shipped config registers two (ND100-configs.ini has one ND500 and one ND5000),
                // so this guard cannot break a working machine; it can only surface a configuration
                // that was already broken. Multi-instance support here is NOT implemented - the
                // window/bank would have to be per-instance first, as for the Ethernet cards.
                if (_nd500 != null)
                    throw new InvalidOperationException(
                        "A second NDBusND500IF was registered. Only one is supported: the MPM window " +
                        "is tracked in a single field, so the first card's DeviceRAM would become " +
                        "unreachable from the ND-100.");
                _nd500 = nd500if;
            }
            else if (device is NDBusOctobus octo)
            {
                if (_octobus != null)
                    throw new InvalidOperationException(
                        "A second NDBusOctobus was registered. Only one is supported: the 5MPM window " +
                        "is tracked in a single field, so the first card's DeviceRAM would become " +
                        "unreachable from the ND-100.");
                _octobus = octo;
            }
        }

        /// <summary>
        /// Hook up terminals to input/output.
        /// For simulating multiple terminals in the console (F1=Term0, F2=Term1, F3=Term2)
        /// </summary>
        /// <param name="term"></param>
        /// <summary>
        /// Fires when the active console terminal slot changes (F1-F5).
        /// ND100Machine subscribes to keep ConnectionManager in sync.
        /// </summary>
        public Action<int> OnActiveTerminalChanged;

        public bool AddTerminalToVirtualConsole(NDBusTerminal term)
        {
            for (int i = 0; i < MAX_CONSOLE_TERMINALS; i++)
            {
                if (_consoleTerminals[i] == null)
                {
                    _consoleTerminals[i] = term;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Clock tick from CPU.
        /// Network I/O is now handled by ConnectionManager.Clock() in ND100Machine.
        /// </summary>
        /// <param name="ii"></param>
        public override void Clock(InterruptInfo ii)
        {
        }

        public override void Reset()
        {
            _ram.Reset();

            // Reset all IO devices (MasterClear)
            var devices = _ioPortMapper16.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                var device = devices[i] as NDBusDeviceBase;
                device?.Reset();
            }
        }

        public override string GetMemoryName(uint address)
        {
            MemoryBase? mem = FindMemoryBank(address);
            if (mem != null)
            {
                return mem.MemoryName;
            }
            return "(null)";
        }

        /// <summary>
        /// Get ND-100 memory type code for ECCR interrupt handling.
        /// Returns the MemoryType property from the memory bank at the given address.
        /// </summary>
        /// <param name="address">Physical byte address</param>
        /// <returns>Memory type code (e.g., 0x08 = KMECCR for local RAM), 0 = unknown</returns>
        public override ushort GetMemoryTypeCode(uint address)
        {
            MemoryBase? mem = FindMemoryBank(address);
            if (mem != null)
            {
                return mem.MemoryType;
            }
            return 0; // Unknown/unmapped
        }

        /// <summary>
        /// Reports whether a byte address is backed by RAM/ROM or a memory-mapped device, without
        /// reading it and without throwing. See <see cref="ISystemBus.IsAddressMapped"/>.
        /// </summary>
        /// <remarks>
        /// This is the non-throwing form of the presence test that <see cref="ReadMemory32W"/> and
        /// <see cref="WriteMemory32W"/> perform implicitly (they throw "Unmapped memory" when
        /// <see cref="FindMemoryBank"/> returns null). The ND-100 MMU calls this during translation
        /// instead of issuing a throwaway read.
        /// </remarks>
        /// <param name="address">Byte address to test.</param>
        /// <returns>true if some bank/device claims the address; otherwise false.</returns>
        public bool IsAddressMapped(uint address) => FindMemoryBank(address) != null;

        private MemoryBase? FindMemoryBank(uint address)
        {
            // Check Ethernet II shared memory (3244). EVERY registered card is consulted, not just
            // the most recently registered one - each has its own 512 KB bank on real hardware
            // (7J/9J straps), so exactly one should claim any given address.
            //
            // CAVEAT while NDBusEthernetII hardcodes its window: all cards currently allocate the
            // SAME physical window (physicalPageStart = 0x400 * 2048, memoryBank = 16), so with more
            // than one card the first match here wins and the others stay unreachable. Iterating is
            // necessary but NOT sufficient - the window must also be derived from the thumbwheel
            // before multi-card actually works.
            for (int i = 0; i < _ethernetList.Count; i++)
            {
                RAM ethRam = _ethernetList[i].DeviceRAM;
                if (ethRam != null && ethRam.IsMappedAddress(address)) return ethRam;
            }

            // Check native HLE Ethernet II shared memory. Same window/placement as the 68K card
            // (keyed on the RAM's StartAddress, which is derived from the card config), just a
            // different device type - without this the driver's PIOC accesses fall through to local
            // RAM and never reach the HLE card's DeviceRAM (ENNS0-POSU "No answer from interface").
            for (int i = 0; i < _ethernetHleList.Count; i++)
            {
                RAM hleRam = _ethernetHleList[i].DeviceRAM;
                if (hleRam != null && hleRam.IsMappedAddress(address)) return hleRam;
            }

            // Check ND-500 MPM shared memory (3022)
            if (_nd500 != null)
            {
                RAM mpmRam = _nd500.DeviceRAM;
                if (mpmRam != null)
                {
                    if (mpmRam.IsMappedAddress(address)) return mpmRam;
                }
            }

            // Check octobus / MPM-5 shared memory (3096/3109 - the ND-5000 5MPM window).
            // Without this, an ND-100 (SINTRAN) access to the MPM window falls through to
            // local RAM and never reaches the octobus card's DeviceRAM that the ND-5000
            // station shares - so SINTRAN and the ND-5000 would not actually share memory
            // (VPARP test word, mailbox, context blocks all land in the wrong RAM).
            if (_octobus != null)
            {
                RAM mpm5 = _octobus.DeviceRAM;
                if (mpm5 != null && mpm5.IsMappedAddress(address)) return mpm5;
            }

            if (_ram.IsMappedAddress(address)) return _ram;

            //Logger.Log($"Unmapped address {address:X4}", Logger.LogLevel.Machine);
            return null;
        }

        /// <summary>
        /// Enable/disable ND-100 Ethernet RAM access logging
        /// </summary>
        public bool LogND100EthernetAccess { get; set; } = true;

        /// <summary>
        /// Log ND-100 access to Ethernet RAM for debugging
        /// Caller must check shouldLogEthernet before calling this method
        /// </summary>
        private void LogND100Access(uint address, byte value, bool isWrite)
        {
            // Get the local RAM address (strip off the physical page offset)
            uint localAddr = address & 0x7FFFF; // 512KB mask

            // Check for communication/control block addresses
            string name = GetND100BlockName(localAddr);
            if (name != null)
            {
                bool isHighByte = (localAddr & 1) == 0;
                Logger.Log($"ND100 {name}: {(isWrite ? "W" : "R")} 0x{localAddr:X4} ({(isHighByte ? "hi" : "lo")}) = 0x{value:X2}", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log($"ND100 RAM: {(isWrite ? "W" : "R")} 0x{localAddr:X6} = 0x{value:X2}", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Get descriptive name for Ethernet communication/control block addresses
        /// </summary>
        private string GetND100BlockName(uint address)
        {
            uint wordAddr = address & 0xFFFE; // Align to word boundary
            switch (wordAddr)
            {
                case 0x0440: return "COMM_STATUS";
                case 0x0442: return "COMM_COMMAND";
                case 0x0444: return "COMM_ERROR_CODE";
                case 0x0446: return "COMM_PARAM";
                case 0x0448: return "COMM_RETRY_COUNT";
                case 0x044A: return "COMM_SEQUENCE";
                case 0x0980: return "CTRL_BLOCK";
                case 0x0982: return "CTRL_STATE";
                case 0x0988: return "CTRL_EXPECTED_RETRIES";
                case 0x098A: return "CTRL_EXPECTED_SEQ";
                default: return null;
            }
        }

        public override bool IsROM(uint address)
        {
            MemoryBase? mem = FindMemoryBank(address);
            if (mem is ROM) return true;
            return false;
        }

        public override MemoryBase LoadRom(MemoryType type, byte[] bytes)
        {
            switch (type)
            {

                case MemoryType.RAM:
                    for (uint a = 0; a < bytes.Length; a++)
                    {
                        _ram.Write(a, bytes[a]);
                    }
                    break;

                case MemoryType.Kernal: // Boot disks


                    break;
            }

            return null;
        }

        public override byte ReadMemory(uint address)
        {
            return (byte)ReadMemory32W(address, true);
        }

        public override ushort ReadMemory32W(uint address, bool isByte = false)
        {
            var mem = FindMemoryBank(address);

            if (mem == null)
            {
                Logger.Log($"Unmapped memory, trying to READ address 0x{address >> 1:X8}", Logger.LogLevel.Device);
                throw new Exception("Unmapped memory");
            }

            // Single check: log if it's Ethernet RAM, logging is enabled, 68K CPU is running, and memory probe complete
            bool shouldLogEthernet = LogND100EthernetAccess &&
                                     IsLiveEthernetRam(mem);

            if (isByte)
            {
                byte value = mem.Read(address);
                if (shouldLogEthernet)
                    LogND100Access(address, value, isWrite: false);
                // FUNCTIONAL (ungated): CS-load read-back interception. During a DUCS/CMRWC the
                // ND-5000 station supplies what JRWCS (030-S3SM5:045771) reads back out of the ACCP
                // parameter field - the control-store microwords followed by their checksum addend -
                // modelling the ACCP's DMA into that field. ABSRE's block-move takes the byte path
                // (MOVEW -> ReadPhysicalMemory -> ReadMemory16 -> ReadMemoryW -> here), so the
                // interception must live at this level. See OctobusND5000Station._ducs* for layout.
                if (_octobus != null && mem == _octobus.DeviceRAM)
                {
                    ushort ov = value;
                    if (_octobus.TryOverrideMpmRead(address, true, ref ov))
                        value = (byte)ov;
                }
                // Byte read of the octobus shared window - trace it too (SINTRAN reads
                // X5ACT and the ORCON flags as halfwords, but be complete).
                if (_octobus != null && _octobus.TraceMpmWrites && mem == _octobus.DeviceRAM)
                    _octobus.RecordMpmRead(address, value);
                if (_octobus != null && mem == _octobus.DeviceRAM)
                    _octobus.RecordCellProbe(address, value, false, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mem));
                return value;
            }
            else
            {
                byte lo = mem.Read(address);
                byte hi = mem.Read(address + 1);

                if (shouldLogEthernet)
                {
                    LogND100Access(address, lo, isWrite: false);
                    LogND100Access(address + 1, hi, isWrite: false);
                }

                ushort value = base.ConvertToEndianWord(lo, hi);

                // FUNCTIONAL (ungated): CS-load read-back interception (halfword path). See the
                // byte-path note above; the station overrides the whole 16-bit microword/addend.
                if (_octobus != null && mem == _octobus.DeviceRAM)
                {
                    ushort ov = value;
                    if (_octobus.TryOverrideMpmRead(address, false, ref ov))
                        value = ov;
                }

                // DIAGNOSTIC: trace ND-100 READS from the octobus MPM window in issue order,
                // interleaved with the writes, so the boot harness sees the whole mailbox
                // handshake - notably SINTRAN reading back N5STA / version(HW7) / CPUPAR(HW10)
                // after it writes X5ACT:=0. Symmetric to the write path's RecordMpmWrite.
                if (_octobus != null && _octobus.TraceMpmWrites && mem == _octobus.DeviceRAM)
                    _octobus.RecordMpmRead(address, value);
                if (_octobus != null && mem == _octobus.DeviceRAM)
                    _octobus.RecordCellProbe(address, value, false, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mem));

                return value;
            }
        }

        public override void WriteMemory(uint address, byte value)
        {
            WriteMemory32W(address, value, true);
        }

        public override void WriteMemory32W(uint address, ushort word, bool isByte = false)
        {
            var mem = FindMemoryBank(address);

            if (mem == null)
            {
                Logger.Log($"Unmapped memory, trying to WRITE address 0x{address:X8}", Logger.LogLevel.Device);
                throw new Exception("Unmapped memory");
            }

            // Writing to ROM not allowed
            if (mem is ROM)
                return;

            // DIAGNOSTIC: capture ND-100 writes near the candidate 5MPM parameter-area
            // addresses so the octobus boot harness can find where SINTRAN writes the
            // VPARP test word - both the low ND-500-address region (Bug-B: addresses can
            // resolve below the window) and the low MPM window itself.
            // Gate on the actual shared-window bank (mem == octobus DeviceRAM), NOT an
            // address range - the configured ADRZERO can put the window anywhere, and a
            // range gate drowns the trace in ordinary low-RAM (disk/program) writes while
            // hiding the real window traffic. This is symmetric with the read path so the
            // harness sees EXACTLY what SINTRAN reads/writes in the ND-5000 shared memory.
            if (_octobus != null && _octobus.TraceMpmWrites && mem == _octobus.DeviceRAM)
            {
                _octobus.RecordMpmWrite(address, word);
            }

            // DIAGNOSTIC: targeted write-only Port-A capture (independent of TraceMpmWrites,
            // so it does NOT pay the read-trace cost). Lets a probe watch exactly what
            // SINTRAN / ND-500-MON writes into a narrow shared-5MPM region (the swapper page
            // tables + code) during a full boot without the TraceMpmWrites slowdown. Default
            // OFF. [diag 2026-08-18 swapper leaf-table-vs-code 0x96-page skew hunt]
            // CELL PROBE: both directions, with the identity of the RAM that served the access.
            // The swapper stall reduces to one cell whose store is not visible to a later
            // load; the existing writes log cannot decide why, because it records reads too
            // and labels every one W. [standoff 222]
            if (_octobus != null && mem == _octobus.DeviceRAM)
                _octobus.RecordCellProbe(address, word, true, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mem));
            if (_octobus != null && _octobus.PortAWriteCaptureEnabled && mem == _octobus.DeviceRAM)
            {
                _octobus.RecordPortAWrite(address, word);
            }

            // ND-5000 mailbox ACTIVATION hook. SINTRAN activates a parked ND-5000 by
            // writing the per-CPU X5ACT halfword (ORCON 0x0A, init -1 = 0xFFFF) to 0 -
            // this is the ACT51/XACTRDY path, NOT an octobus kick, so it never shows up
            // as a doorbell frame [V CARVE-ANSWER-OCTOBUS-MAILBOX-ACTIVATION-2026-07-19].
            // The mailbox offset inside the 0x420000 MPM window is dynamically allocated
            // (5FPMAILBOX via 5GBUFF at INZ500) and NOT operator-configurable, so we
            // cannot precompute it - we SELF-DISCOVER it from this very write. We capture
            // the pre-write value here (whether both bytes were 0xFF) and notify the card
            // AFTER the store so its X5ACT poll sees the new 0.
            //
            // Watch BOTH byte and halfword stores into the octobus MPM window. SINTRAN clears
            // X5ACT one BYTE at a time (0xFFFF -> 0x00FF -> 0x0000), so a halfword-only gate
            // NEVER sees the activation (candidates stay 0) and the mailbox base is never
            // self-discovered [agent audit 2026-07-19; this was the load-bearing miss].
            bool octMpmWindow = _octobus != null && mem == _octobus.DeviceRAM;
            // Halfword store: were BOTH bytes 0xFF before (X5ACT init -1)?
            bool x5actWasMinusOne = octMpmWindow && !isByte &&
                                    mem.Read(address) == 0xFF && mem.Read(address + 1) == 0xFF;
            // Byte store: was THIS byte 0xFF before (the completing byte of a 0xFFFF->0 clear)?
            bool thisByteWasFF = octMpmWindow && isByte && mem.Read(address) == 0xFF;

            // Single check: log if it's Ethernet RAM, logging is enabled, 68K CPU is running, and memory probe complete
            bool shouldLogEthernet = LogND100EthernetAccess &&
                                     IsLiveEthernetRam(mem);

            if (isByte)
            {
                if (shouldLogEthernet)
                    LogND100Access(address, (byte)word, isWrite: true);
                mem.Write(address, (byte)word);
                // READ-BACK: did the byte actually land? [standoff 223]
                if (octMpmWindow)
                    _octobus.RecordCellReadback(address, mem.Read(address), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mem));

                // Byte-store X5ACT activation: when THIS byte store makes the CONTAINING
                // halfword read 0x0000, notify the card with the HALFWORD-ALIGNED address (the
                // card's self-discovery computes extBlock = addr - 0x0A, so it must receive the
                // halfword base, never the odd low-byte address). This is what catches SINTRAN's
                // byte-at-a-time X5ACT clear that the old halfword-only gate missed.
                if (octMpmWindow && (byte)word == 0)
                {
                    uint hw = address & ~1u;
                    if (mem.Read(hw) == 0 && mem.Read(hw + 1) == 0)
                        _octobus.NotifyMpmZeroWrite(hw, thisByteWasFF);
                }
            }
            else
            {
                byte lo = base.GetEndianLO(word);
                byte hi = base.GetEndianHI(word);
                if (shouldLogEthernet)
                {
                    LogND100Access(address, lo, isWrite: true);
                    LogND100Access(address + 1, hi, isWrite: true);
                }
                mem.Write(address, lo);  // LO
                mem.Write(address + 1, hi); //HI
                // READ-BACK: did the halfword actually land? [standoff 223]
                if (octMpmWindow)
                    _octobus.RecordCellReadback(address, mem.Read(address), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mem));

                // Post-store (halfword): a HW in the octobus MPM window that just became 0 is a
                // candidate X5ACT activation. Hand it to the card, which decides (via the
                // 0xFFFF->0 transition + its per-CPU ext-block geometry) whether this is the
                // real X5ACT and, if so, self-discovers the mailbox base and wakes the servicer.
                if (octMpmWindow && word == 0)
                    _octobus.NotifyMpmZeroWrite(address, x5actWasMinusOne);
            }
        }

        // ============================================================================
        // ISystemBus Implementation — Memory Operations
        // ============================================================================

        // ReadMemory(uint) and WriteMemory(uint, byte) already implemented above via MachineMemory override

        ushort ISystemBus.ReadMemory16(uint address)
        {
            ushort value = ReadMemoryW(address);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        void ISystemBus.WriteMemory16(uint address, ushort value)
        {
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);
            WriteMemoryW(address, value);
        }

        uint ISystemBus.ReadMemory32(uint address)
        {
            uint value = ReadMemoryL(address);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        void ISystemBus.WriteMemory32(uint address, uint value)
        {
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);
            WriteMemoryL(address, value);
        }

        // Enhanced memory operations with access type flags
        byte ISystemBus.ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
        void ISystemBus.WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
        ushort ISystemBus.ReadMemory16(uint address, MemoryAccessType accessType) => ((ISystemBus)this).ReadMemory16(address);
        void ISystemBus.WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => ((ISystemBus)this).WriteMemory16(address, value);
        uint ISystemBus.ReadMemory32(uint address, MemoryAccessType accessType) => ((ISystemBus)this).ReadMemory32(address);
        void ISystemBus.WriteMemory32(uint address, uint value, MemoryAccessType accessType) => ((ISystemBus)this).WriteMemory32(address, value);

        // Legacy ReadFlags support
        byte ISystemBus.ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
        ushort ISystemBus.ReadMemory16(uint address, ReadFlags flags) => ((ISystemBus)this).ReadMemory16(address);
        uint ISystemBus.ReadMemory32(uint address, ReadFlags flags) => ((ISystemBus)this).ReadMemory32(address);

        // ============================================================================
        // ISystemBus Implementation — 8-bit IO (not used by ND-100)
        // ============================================================================

        byte ISystemBus.ReadIO(ushort port) => throw new NotSupportedException("ND-100 uses 16-bit word IO (IOX), not 8-bit IO");
        void ISystemBus.WriteIO(ushort port, byte value) => throw new NotSupportedException("ND-100 uses 16-bit word IO (IOX), not 8-bit IO");
        ushort ISystemBus.ReadIO16(ushort port) => throw new NotSupportedException("ND-100 uses 16-bit word IO (IOX), not 8-bit IO");
        void ISystemBus.WriteIO16(ushort port, ushort value) => throw new NotSupportedException("ND-100 uses 16-bit word IO (IOX), not 8-bit IO");

        // ============================================================================
        // ISystemBus Implementation — 16-bit Word IO (ND-100 IOX)
        // ============================================================================

        public bool ReadIOWord(uint port, out ushort value)
        {
            value = 0xFFFF;
            var device = _ioPortMapper16.FindDevice(port);
            if (device == null)
                return false;

            value = device.ReadPort16(port);
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IORead);
            return true;
        }

        public bool WriteIOWord(uint port, ushort value)
        {
            var device = _ioPortMapper16.FindDevice(port);
            if (device == null)
                return false;

            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IOWrite);
            device.WritePort16(port, value);
            return true;
        }

        public void AttachIODevice16(IIODevice16 device, string? deviceType = null)
        {
            _ioPortMapper16.InstallDevice(device, device.Name, deviceType);
        }

        public IIODevice16? FindIODeviceByType(string deviceType)
        {
            return _ioPortMapper16.FindDeviceByType(deviceType);
        }

        public IReadOnlyList<IIODevice16> GetIODevices16()
        {
            return _ioPortMapper16.GetDevices();
        }

        // ============================================================================
        // ISystemBus Implementation — Metadata and Debugging
        // ============================================================================

        string ISystemBus.GetDeviceName(uint address) => GetMemoryName(address);
        string ISystemBus.GetIODeviceName(ushort port) => "IOPort";
        bool ISystemBus.IsMemoryMapped => true;
        ushort ISystemBus.GetMemoryType(uint address) => GetMemoryTypeCode(address);

        // ============================================================================
        // ISystemBus Implementation — Device Management (not applicable)
        // ============================================================================

        void ISystemBus.AttachMemoryDevice(IMemoryDevice device) => throw new NotSupportedException("Use RegisterIODevice for ND-100 devices");
        void ISystemBus.AttachIODevice(IIODevice device) => throw new NotSupportedException("Use RegisterIODevice for ND-100 devices");
        void ISystemBus.DetachDevice(string deviceName) => throw new NotSupportedException("Device removal not supported");

        // ============================================================================
        // ISystemBus Implementation — Events
        // ============================================================================

        public event EventHandler<MemoryAccessEventArgs>? MemoryAccessed;
        public event EventHandler<IOAccessEventArgs>? IOAccessed;
        public event EventHandler<EventArgs>? CartridgeInserted;
        public event EventHandler<EventArgs>? CartridgeRemoved;

        // ============================================================================
        // ISystemBus Implementation — IO Port Logging
        // ============================================================================

        void ISystemBus.EnableIOPortLogging(bool enabled) { /* no-op */ }

        event Action<uint, byte, bool>? ISystemBus.IOPortAccessed
        {
            add { }
            remove { }
        }

        // ============================================================================
        // ISystemBus Implementation — Memory Streaming
        // ============================================================================

        public MemoryStreamer? MemoryStreamer
        {
            get => _memoryStreamer;
            set => _memoryStreamer = value;
        }

        // ============================================================================
        // ISystemBus Implementation — Advanced Features (not applicable)
        // ============================================================================

        void ISystemBus.InsertCartridge(ICartridge cartridge) => throw new NotSupportedException("Cartridge not supported on ND-100");
        void ISystemBus.RemoveCartridge() => throw new NotSupportedException("Cartridge not supported on ND-100");
        ICartridge? ISystemBus.CurrentCartridge => null;
        void ISystemBus.SetMemoryBank(string bankName, int bankNumber) => throw new NotSupportedException("Banking not applicable to ND-100");
        IMemoryView ISystemBus.CreateMemoryView(string name, uint start, uint end) => throw new NotSupportedException("Memory views not supported");

        // ============================================================================
        // ISystemBus Implementation — System Control
        // ============================================================================

        // Reset() already implemented above
        // SetAddressBusMask() inherited from MachineMemory
        // SetEndian()/GetEndian() inherited from MachineMemory
        // WriteMemory32W()/ReadMemory32W() already implemented above

        // ============================================================================
        // ISystemBus Implementation — Device Scheduler
        // ============================================================================

        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet)
        {
            _scheduledChipInfo.Add(new ScheduledChipInfo
            {
                Chip = chip,
                Frequency = frequency,
                Name = name,
                FrequencyExplicitlySet = frequencyExplicitlySet
            });
        }

        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips()
        {
            return _scheduledChipInfo;
        }


        #region Keyboard/Console


        void SwitchActiveTerminal(int term)
        {
            if (activeTerminal != term)
            {
                if ((term >= 0) && (term < _consoleTerminals.Length))
                {
                    if (_consoleTerminals[term] != null)
                    {
                        activeTerminal = term;
                        Logger.Dbg($"Switching to [{_consoleTerminals[term].MemoryName}]", Logger.LogLevel.Information);
                        OnActiveTerminalChanged?.Invoke(term);
                    }
                }
            }
        }

        public void PushKeyboardKey(ConsoleKeyInfo k, bool keyDown)
        {
            switch (k.Key)
            {
                case ConsoleKey.F1:
                    SwitchActiveTerminal(0);
                    return;
                case ConsoleKey.F2:
                    SwitchActiveTerminal(1);

                    return;
                case ConsoleKey.F3:
                    SwitchActiveTerminal(2);
                    return;
                case ConsoleKey.F4:
                    SwitchActiveTerminal(3);
                    return;
                case ConsoleKey.F5:
                    SwitchActiveTerminal(4);
                    return;

            }

            PushTerminalKey(k.KeyChar, keyDown);
        }

        internal void PushTerminalKey(char out_char, bool keyDown)
        {
            var term = _consoleTerminals[activeTerminal];
            if (term != null)
            {
                term.key_pressed(out_char, keyDown);
            }
        }
    }

    #endregion Keyboard/Console
}
