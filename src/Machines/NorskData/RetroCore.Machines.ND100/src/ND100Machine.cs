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
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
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

        // DMA event handlers removed - devices now use DMABus (ISystemBus) directly


        public override void Reset()
        {
            mem.Reset();
            NDcpu.RaiseInterrupt(IrqType.RESET);
        }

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

    }

}
