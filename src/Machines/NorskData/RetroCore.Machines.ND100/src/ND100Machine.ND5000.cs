//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100Machine.ND5000.cs  (partial class - PURELY ADDITIVE)
// PURPOSE: Production wiring that couples a real ND-5000 (SAMSON) CPU onto the
//          octobus of a running ND-100 machine. Until now this coupling existed
//          ONLY in unit tests (OctobusND5000Station.AttachRealCpu). This file
//          turns that test-only recipe into a machine-level operation so a real
//          ND100Machine (with real SINTRAN on the ND-100 side) can bring up an
//          ND-5000 CPU that executes ND-500 MACRO code and answers octobus
//          mailbox messages / MON calls.
//
// DESIGN NOTES (verified against the HW layer, 2026-07-18):
//  * The coupling is OPT-IN. `device add ND5000 0` only creates the bare octobus
//    card (loopback + OMD-0 test-protocol responder) - the exact thing the TPE
//    boot-harness tests rely on. Attaching a real CPU flips the card out of
//    loopback and reroutes frames through the fabric, so it MUST NOT happen
//    automatically on device-add or it would break those tests. Hence this is a
//    separate explicit call, and this file is additive (no edits to the machine
//    body beyond the one `partial` keyword).
//  * ONE backing store, aliased three ways (the 5MPM / MF-bus multiport memory):
//      - ND-100 side  : the octobus card's DeviceRAM window (Port A)
//      - Station side : OctobusND5000Station.AttachSharedMemory (Port A mirror)
//      - ND-5000 side : CpuND500 Port B via SetMpmMemory (bit-31 / addr 0)
//    The card owns the RAM (InitializeSharedMemory); everyone else aliases it.
//  * MPM window default = 0x00420000, identical to the ND500 3022 path
//    (NDBusND500IF.DEFAULT_SHARED_MEMORY_START) - it is the same physical
//    multiport memory region on the ND-100 bus.
//  * The ND-5000 CPU runs on its OWN host thread (AttachRealCpu startRunThread),
//    parked on the microcode IDLE state (StopMode.WAIT) until a kick/3START
//    wakes it. The ND-100 machine's clock loop does NOT tick it - it is an
//    independent processor, exactly like the real hardware.
//
// UP TO FOUR CPUs (stations 70B-73B): NDBusOctobus keeps a list of ND-5000
// stations (ND5000Stations), one per attached CPU, each with its own CPU on its
// own host thread and all on one shared memory. 'Nd5000 attach --cpu=N'.
// ============================================================================

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;      // SystemBusAdapter
using RetroCore.Abstractions.Memory;      // GenericMachineMemory
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;            // RAM
using RetroCore.Buses.NDBus;      // NDBusOctobus, OctobusND5000Station
using RetroCore.CPU.ND500;      // CpuND500, Registers
using RetroCore.CPU.ND500.Servicer; // Nd500CpuProcessBridge
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                  // Logger
using RetroCore.Machines.Accp;     // AccpMachine, AccpMachineConfig
// Aliased rather than a whole-namespace import: RetroCore.CPU.Microcode.ND5000UC also
// has a Registers type, which would collide with the ND500 Registers used above.
using ControlStore = RetroCore.CPU.Microcode.ND5000UC.ControlStore;
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;             // the microword CPU
using ArrayMicroMemory = RetroCore.CPU.Microcode.ND5000UC.ArrayMicroMemory; // local (non-MPM) backing

namespace RetroCore.Machines.ND100
{
    public partial class ND100Machine
    {
        // ── ND-5000 multiport-memory (5MPM) window defaults ──────────────────
        // Same physical window as the ND500 3022 path so ND-100 memory maps it
        // identically. Size is generous enough for hand-assembled bring-up
        // programs and the mailbox; a real MF-bus memory can be larger and is a
        // caller-overridable parameter.
        public const uint ND5000_DEFAULT_MPM_START = 0x00420000; // == NDBusND500IF.DEFAULT_SHARED_MEMORY_START
        public const uint ND5000_DEFAULT_MPM_SIZE = 0x800000;    // 8 MB - matches the 3022/octobus 5MPM window the card creates at construction

        // Attached ND-5000 CPUs, keyed by CPU number (1-4 -> stations 70B-73B).
        private readonly Dictionary<int, Nd5000CpuAttachment> _nd5000Cpus = new Dictionary<int, Nd5000CpuAttachment>();

        // Attached MICROWORD ND-5000 CPUs (the real CpuND5000UC executing the B30 control store),
        // keyed by CPU number. Separate from _nd5000Cpus because the attachment holds a different
        // CPU type and bridge; the two paths are mutually exclusive per CPU number in practice.
        private readonly Dictionary<int, Nd5000MicrocodeCpuAttachment> _nd5000MicrocodeCpus = new Dictionary<int, Nd5000MicrocodeCpuAttachment>();

        /// <summary>
        /// Read-only view of the ND-5000 CPUs currently attached to the octobus.
        /// </summary>
        public IReadOnlyDictionary<int, Nd5000CpuAttachment> Nd5000Cpus => _nd5000Cpus;

        /// <summary>
        /// Read-only view of the MICROWORD ND-5000 CPUs currently attached to the octobus.
        /// </summary>
        public IReadOnlyDictionary<int, Nd5000MicrocodeCpuAttachment> Nd5000MicrocodeCpus => _nd5000MicrocodeCpus;

        /// <summary>
        /// Re-apply the operator-configured ND-500/ND-5000 CPU identity (set through the "cpu config"
        /// keys nd500_cpu_type_and_model / nd500_micro_version / nd500_cpu_parameter /
        /// nd500_system_parameters) to EVERY currently-attached octobus ND-5000 station. Called by
        /// SetCpuConfigValue so a config change takes effect on already-attached CPUs, and by
        /// AttachNd5000Cpu (via ApplyNd500IdentityTo) so a freshly-attached CPU inherits it. Safe to
        /// call with no CPUs attached (no-op). Task #9. No LINQ / foreach - index the 1..4 CPU slots.
        /// </summary>
        public void ApplyNd500Identity()
        {
            // Octobus (ND-5000) stations, CPU slots 1..4.
            for (int cpuNumber = 1; cpuNumber <= 4; cpuNumber++)
            {
                if (_nd5000Cpus.TryGetValue(cpuNumber, out Nd5000CpuAttachment attachment) && attachment != null)
                    ApplyNd500IdentityTo(attachment.Station);
            }

            // ND500 3022 (ND-500) attachment, if one is present (Task #10).
            if (_nd500Cpu != null)
                ApplyNd500IdentityToServicer(_nd500Cpu.Servicer);
        }

        /// <summary>
        /// Apply the configured ND-500 identity to a single octobus station. Each field is written ONLY
        /// when the operator configured it (backing field >= 0 / non-null); an unconfigured field leaves
        /// the station/servicer constructor default untouched. Task #9.
        /// </summary>
        private void ApplyNd500IdentityTo(OctobusND5000Station station)
        {
            if (station == null) return;

            if (_nd500CpuTypeAndModel >= 0)
                station.CpuTypeAndModel = (ushort)_nd500CpuTypeAndModel;

            if (_nd500SystemParameters != null)
            {
                ushort[] dst = station.SystemParameters; // fixed length 3 (ACCP micro-cmd 1)
                for (int i = 0; i < _nd500SystemParameters.Length && i < dst.Length; i++)
                    dst[i] = (ushort)_nd500SystemParameters[i];
            }

            // MicroVersion / CpuParameter (3RMICV) live on the shared microcode servicer behind the
            // station; the same servicer type backs the ND500 3022 path, so both paths funnel through
            // ApplyNd500IdentityToServicer (see ND100Machine.ND500Classic.cs, Task #10).
            ApplyNd500IdentityToServicer(station.Servicer);
        }

        /// <summary>
        /// Apply the configured 3RMICV identity (MicroVersion / CpuParameter) to a microcode servicer,
        /// writing each field ONLY when the operator configured it. Shared by the octobus station path
        /// (Task #9) and the ND500 3022 path (Task #10) because both use the same servicer type.
        /// </summary>
        private void ApplyNd500IdentityToServicer(Nd500MicrocodeServicer servicer)
        {
            if (servicer == null) return;
            // Setting a value ALSO marks it explicit, so the control-store derivation (Task #16) will
            // not overwrite an operator choice. Clearing config (value < 0) drops the explicit flag so
            // CS-derivation / the constructor default takes over again.
            if (_nd500MicroVersion >= 0)
            {
                servicer.MicroVersion = (ushort)_nd500MicroVersion;
                servicer.MicroVersionExplicit = true;
            }
            else
            {
                servicer.MicroVersionExplicit = false;
            }
            if (_nd500CpuParameter >= 0)
            {
                servicer.CpuParameter = (ushort)_nd500CpuParameter;
                servicer.CpuParameterExplicit = true;
            }
            else
            {
                servicer.CpuParameterExplicit = false;
            }
        }

        /// <summary>
        /// Couple a real ND-5000 (SAMSON) CPU onto the given octobus card. The CPU
        /// executes ND-500 macro code, shares the card's 5MPM window, and answers
        /// mailbox messages / MON calls / traps via the microcode servicer + bridge.
        ///
        /// This is the production equivalent of the unit tests' AttachRealCpu recipe.
        /// It is OPT-IN by design (see file header) - creating the ND5000 device does
        /// NOT attach a CPU.
        /// </summary>
        /// <param name="octobus">The octobus card (from CreateAndRegisterDevice("ND5000", ...)).</param>
        /// <param name="cpuNumber">1-based CPU number; station defaults to 70B + (cpuNumber-1).</param>
        /// <param name="stationNumber">Explicit octobus station, or null to derive from cpuNumber.</param>
        /// <param name="mpmStart">5MPM window physical start (ND-100 byte address).</param>
        /// <param name="mpmSize">5MPM window size in bytes.</param>
        /// <param name="mailboxHeaderByteAddress">Mailbox global-header byte address in MPM. For a
        ///   headless (no-SINTRAN) bring-up the caller lays out the mailbox and passes its header
        ///   here (default = mpmStart). Under real SINTRAN the header location comes from #CPUDF.</param>
        /// <param name="startRunThread">Start the CPU's own run thread parked (true) or leave it for
        ///   deterministic single-thread test driving (false).</param>
        /// <param name="cpu">An already-constructed ND-5000 CPU to attach (lets the caller size the
        ///   CPU's local bus / segment space - e.g. a full SINTRAN bring-up needs MB, not the small
        ///   default scratch bus). Null builds a default 64 KB-scratch-bus CPU (fine for tiny programs;
        ///   the real code + mailbox live in the shared MPM anyway).</param>
        /// <returns>The attachment handle (CPU + station + bridge), also stored in Nd5000Cpus.</returns>
        public Nd5000CpuAttachment AttachNd5000Cpu(
            NDBusOctobus octobus,
            int cpuNumber = 1,
            byte? stationNumber = null,
            uint mpmStart = ND5000_DEFAULT_MPM_START,
            uint mpmSize = ND5000_DEFAULT_MPM_SIZE,
            uint? mailboxHeaderByteAddress = null,
            bool startRunThread = true,
            CpuND500? cpu = null)
        {
            if (octobus == null)
                throw new ArgumentNullException(nameof(octobus));
            if (cpuNumber < 1 || cpuNumber > 4)
                throw new ArgumentOutOfRangeException(nameof(cpuNumber), "ND-5000 CPU number must be 1-4 (stations 70B-73B).");
            if (_nd5000Cpus.ContainsKey(cpuNumber))
                throw new InvalidOperationException($"ND-5000 CPU {cpuNumber} is already attached to this machine.");

            // 1. Ensure the octobus card owns the shared 5MPM RAM (Port A + the
            //    ND-100 memory window). This is created ONCE and reused for every
            //    CPU - multiport memory is shared across all ND-5000 CPUs.
            if (octobus.DeviceRAM == null)
                octobus.InitializeSharedMemory(mpmStart, mpmSize);
            RAM mpmRam = octobus.DeviceRAM;
            if (mpmRam == null)
                throw new InvalidOperationException("Octobus shared memory (DeviceRAM) is not available after InitializeSharedMemory.");

            // 2. The ND-5000 CPU. If the caller did not supply one, build a default
            //    with a small LOCAL scratch bus; the real program and mailbox live in
            //    the shared MPM (reached via Port B / bit-31 addressing once
            //    SetMpmMemory is forwarded below). A full SINTRAN bring-up passes its
            //    own CPU with a larger bus.
            if (cpu == null)
            {
                // (old: a bus adapter around the old plain memory class with 64 KB of RAM. Here the
                // bus builder makes the same: one bus with 64 KB of RAM and nothing else on it.)
                var localBus = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build();
                cpu = new CpuND500(new Registers(), localBus);
            }

            // 3. Station number: 70B, 71B, 72B, 73B for CPU 1..4 (SINTRAN convention
            //    FN5DEST=70B + cpu-index; we pre-assign to match the guest OS rather
            //    than emulate the MFB-controller's dynamic assignment).
            byte station = stationNumber
                ?? (byte)(OctobusND5000Station.DefaultStationNumber + (cpuNumber - 1));

            // 4. Card attach: builds the station, registers it on the fabric, flips
            //    the card OUT of loopback so ND-5000 -> ND-100 talk-back (GIVEINT)
            //    routes through the fabric. (One CPU per card via this path - see the
            //    Phase-2 limitation note in the file header.)
            octobus.AttachCpu(cpu, station);
            OctobusND5000Station stationObj = octobus.ND5000Station
                ?? throw new InvalidOperationException("Octobus card did not expose an ND5000Station after AttachCpu.");

            // 5. Alias the ONE MPM RAM to the station (Port A) and forward it to the
            //    CPU (Port B, via the station's SetMpmMemory forward), then locate the
            //    per-CPU mailbox (ext block = header + cpuNumber*256).
            stationObj.AttachSharedMemory(mpmRam, mpmStart, mpmSize);
            stationObj.ConfigureMailbox(mailboxHeaderByteAddress ?? mpmStart, cpuNumber);
            stationObj.EnableKicks();

            // NO DIT BASE IS DECLARED HERE, AND THAT IS DELIBERATE - it is not knowable yet.
            // The Domain Information Table's base cannot be fixed at attach time because
            // PHYSRD/PHYSWR (30B/31B) are SEGMENT-RELATIVE: place-domain's twelve `struct pcb`
            // trap-config writes carry OFFSETS INSIDE a physical segment (0x96..0xC7), not
            // physical addresses, with the segment in MSWMC. Only once
            // Nd500MicrocodeServicer.TryResolvePhysicalSegmentAddress has walked the PST for a
            // live message is there a physical address to round down to a PCB boundary.
            // So the base is LEARNED, not declared: the servicer records ObservedDitBase /
            // ObservedDitWrites, and Nd500CpuProcessBridge calls cpu.DeclareDitBase(...) with it
            // just before the process starts. Read the comment there - it also explains why the
            // guard is on the write COUNT (on this lane the learned base legitimately comes out
            // 0, so "no base learned" and "base is 0" are the same value) and why it must never
            // be SetupDIT, which would zero the table SINTRAN just wrote.
            // Standoff sections 115 (the layout, which stands) and 125 (the base correction).

            // When the CPU run thread is NOT started (diagnostic harness parks it to dodge the Task #12
            // runaway), nothing runs the microcode IDLE poll - so let the octobus Clock() tick drive it
            // (DrainDoorbells). With a live run thread the CPU does the poll and this stays false. [reg §2.1e]
            stationObj.ServiceMailboxOnClock = !startRunThread;

            // 5b. Push any operator-configured ND-500 identity (CpuTypeAndModel, SystemParameters,
            //     3RMICV MicroVersion/CpuParameter) onto this station BEFORE the run thread starts, so
            //     the microcode servicer answers with the configured values from its very first reply.
            //     Unconfigured fields leave the station/servicer constructor default in place. (Task #9)
            ApplyNd500IdentityTo(stationObj);

            // 6. Doorbell + run thread + MON/trap bridge (the one-call wiring). Starts
            //    the CPU parked on IDLE (WAIT); a kick/3START wakes it.
            Nd500CpuProcessBridge bridge = stationObj.AttachRealCpu(cpu, startRunThread);
            RegisterNd500PageWaitClock(Nd500CpuProcessBridge.PageWaitTrialIsOn);

            var attachment = new Nd5000CpuAttachment(cpu, stationObj, bridge, station, cpuNumber);
            _nd5000Cpus[cpuNumber] = attachment;

            Logger.Log(
                $"[ND100] ND-5000 CPU {cpuNumber} attached on octobus station {station} (0x{station:X2}), " +
                $"MPM 0x{mpmStart:X8}+0x{mpmSize:X}, runThread={startRunThread}",
                Logger.LogLevel.Machine);

            return attachment;
        }

        /// <summary>
        /// Convenience overload: find the (single) registered NDBusOctobus card and
        /// attach an ND-5000 CPU to it. Throws if no octobus card is present.
        /// </summary>
        public Nd5000CpuAttachment AttachNd5000Cpu(
            int cpuNumber = 1,
            byte? stationNumber = null,
            bool startRunThread = true)
        {
            NDBusOctobus octobus = FindOctobusCard()
                ?? throw new InvalidOperationException("No octobus (ND5000) card is registered on this machine - add one with device add ND5000 <n> first.");
            return AttachNd5000Cpu(octobus, cpuNumber, stationNumber, startRunThread: startRunThread);
        }

        /// <summary>
        /// Locate the SMD disc controller among the registered IO devices, or null if none.
        /// Same walk as <see cref="FindOctobusCard"/>; exists so diagnostics can read the
        /// controller's transfer log without reaching into the device list themselves.
        /// </summary>
        public RetroCore.Buses.NDBus.NDBusDiscControllerSMD? FindDiscControllerSmd()
        {
            var deviceList = systemBus.GetIODevices16();
            if (deviceList != null)
            {
                for (int i = 0; i < deviceList.Count; i++)
                {
                    if (deviceList[i] is RetroCore.Buses.NDBus.NDBusDiscControllerSMD smd)
                        return smd;
                }
            }
            return null;
        }

        /// <summary>
        /// Locate the DMA floppy controller among the registered IO devices, or null if none.
        /// </summary>
        public RetroCore.Buses.NDBus.NDBusFloppyDMA? FindFloppyController()
        {
            var deviceList = systemBus.GetIODevices16();
            if (deviceList != null)
            {
                for (int i = 0; i < deviceList.Count; i++)
                {
                    if (deviceList[i] is RetroCore.Buses.NDBus.NDBusFloppyDMA fd)
                        return fd;
                }
            }
            return null;
        }

        /// <summary>
        /// Locate the octobus card among the registered IO devices, or null if none.
        /// </summary>
        public NDBusOctobus? FindOctobusCard()
        {
            // Walk the 16-bit IO device list the same way the machine's other device
            // helpers do (systemBus.GetIODevices16). No LINQ - explicit loop.
            var deviceList = systemBus.GetIODevices16();
            if (deviceList != null)
            {
                for (int i = 0; i < deviceList.Count; i++)
                {
                    if (deviceList[i] is NDBusOctobus oct)
                        return oct;
                }
            }
            return null;
        }

        /// <summary>
        /// Cooperatively stop and detach all attached ND-5000 CPUs (run threads
        /// joined, bridges detached). Safe to call in machine teardown/reset.
        /// </summary>
        public void DetachAllNd5000Cpus()
        {
            // Snapshot values into a plain array first (no LINQ) so we can clear the
            // dictionary while iterating.
            if (_nd5000Cpus.Count > 0)
            {
                var items = new Nd5000CpuAttachment[_nd5000Cpus.Count];
                _nd5000Cpus.Values.CopyTo(items, 0); // snapshot without LINQ/foreach
                _nd5000Cpus.Clear();

                for (int i = 0; i < items.Length; i++)
                    items[i].Stop();
            }

            // Same for the microword CPUs (separate dictionary, separate attachment type).
            if (_nd5000MicrocodeCpus.Count > 0)
            {
                var uItems = new Nd5000MicrocodeCpuAttachment[_nd5000MicrocodeCpus.Count];
                _nd5000MicrocodeCpus.Values.CopyTo(uItems, 0);
                _nd5000MicrocodeCpus.Clear();

                for (int i = 0; i < uItems.Length; i++)
                    uItems[i].Stop();
            }
        }

        /// <summary>
        /// Couple a REAL ACCP - an MC68000 running the dumped ND-324716 firmware - to an
        /// ND-5000 station, so control-store loads come from ND's own code instead of ours.
        /// </summary>
        /// <param name="station">
        /// The station whose control store the ACCP should load.
        /// </param>
        /// <param name="romPath">
        /// Override dump to boot instead of the built-in firmware. Leave null for the normal
        /// case: the real ND-324716 image ships in the repository as <c>Rom.AccpRom.Octo</c>
        /// and is what the machine boots by default, so nothing needs to exist on disk.
        /// </param>
        /// <param name="accpStationNumber">
        /// The ACCP's own octobus station number.
        /// </param>
        /// <returns>
        /// A handle holding the machine, the shared control store and the sink.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="station"/> is null.
        /// </exception>
        /// <remarks>
        /// <para><b>What this actually joins</b></para>
        /// One <see cref="ControlStore"/>, reachable three ways: the ACCP firmware writes it
        /// through <see cref="Nd5000ControlStoreSink"/>, the station reads it for START_MESS,
        /// the MMS pointers and the CPU identity, and a CpuND5000UC would execute from it.
        /// Before this existed the firmware's loads went into a store nothing else could see.
        /// <para><b>Opt-in, like the CPU attach above</b></para>
        /// The emulated ACCP command layer in the station keeps working untouched; this adds
        /// a real card beside it rather than replacing it, so nothing that relies on the
        /// emulated path changes behaviour.
        /// </remarks>
        public Nd5000AccpAttachment AttachAccpFirmware(
            OctobusND5000Station station,
            string? romPath = null,
            byte accpStationNumber = 0x10)
        {
            return AttachAccpFirmware(station, null, 0, romPath, accpStationNumber);
        }

        /// <summary>
        /// Couple a real ACCP to a station AND put it on the octobus, so it answers frames.
        /// </summary>
        /// <param name="station">
        /// The station whose control store the ACCP should load.
        /// </param>
        /// <param name="octobus">
        /// The octobus card to register the ACCP on, or null to attach the control-store side
        /// only (the card then answers nothing - it is not on any bus).
        /// </param>
        /// <param name="instructionsPerClock">
        /// MC68000 instructions to advance the card on each octobus tick. Ignored when
        /// <paramref name="octobus"/> is null.
        /// </param>
        /// <param name="romPath">
        /// Override dump, or null for the built-in real ND-324716 firmware.
        /// </param>
        /// <param name="accpStationNumber">
        /// The ACCP's own octobus station number.
        /// </param>
        /// <returns>
        /// A handle holding the machine, the shared control store and the sink.
        /// </returns>
        /// <remarks>
        /// <para><b>Opt-in, and it does not displace anything</b></para>
        /// The emulated ACCP command layer in <see cref="OctobusND5000Station"/> stays the
        /// default and stays registered on its own station number. This adds a real card
        /// beside it. Making the real card the default is a separate decision, deliberately
        /// not taken here.
        /// <para><b>A card nobody runs looks exactly like a broken one</b></para>
        /// Pass a non-zero <paramref name="instructionsPerClock"/> or the firmware never runs,
        /// frames pile up in its 16-deep receive FIFO, and the symptom is a card that accepts
        /// commands and answers none.
        /// </remarks>
        public Nd5000AccpAttachment AttachAccpFirmware(
            OctobusND5000Station station,
            NDBusOctobus? octobus,
            int instructionsPerClock,
            string? romPath = null,
            byte accpStationNumber = 0x10)
        {
            Nd5000AccpAttachment attachment = Nd5000AccpAttachment.Create(station, romPath, accpStationNumber);

            if (octobus != null)
            {
                octobus.AttachAccpCard(attachment.Machine, accpStationNumber, instructionsPerClock);

                Logger.Log(
                    $"[ND100] Real ACCP card registered on the octobus at station 0x{accpStationNumber:X2}, " +
                    $"{instructionsPerClock} cycles/tick; the emulated station remains the default",
                    Logger.LogLevel.Machine);
            }

            Logger.Log(
                $"[ND100] Real ACCP firmware attached (station 0x{accpStationNumber:X2}, " +
                $"rom={romPath ?? "built-in AccpRom.Octo"}); control store shared with the ND-5000 station",
                Logger.LogLevel.Machine);

            return attachment;
        }

        /// <summary>
        /// Couple a MICROWORD <see cref="CpuND5000UC"/> (the CPU that executes the real
        /// MICRO-5800-B30 control store) onto the given octobus card, in place of the functional
        /// <c>CpuND500</c> that <see cref="AttachNd5000Cpu(NDBusOctobus,int,byte?,uint,uint,uint?,bool,CpuND500?)"/>
        /// attaches. This is the machine-level entry the HLE ACCP == microcode convergence (P5.1)
        /// needs; until now the microword-CPU-on-station recipe
        /// (<see cref="OctobusND5000Station.AttachMicrocodeCpu"/>) had no machine-level caller.
        /// </summary>
        /// <param name="octobus">The octobus card (from <c>device add ND5000</c>).</param>
        /// <param name="cpu">
        /// An already-constructed microword CPU with its control store LOADED
        /// (<c>cpu.Cs.LoadImage(...)</c>). The CPU is required (not built here): loading the B30
        /// image and sizing the CPU is the caller's concern, exactly as a full bring-up owns its
        /// SINTRAN pack. Its <c>Memory</c> is (re)wired here to share the 5MPM window.
        /// </param>
        /// <param name="cpuNumber">1-based CPU number; station defaults to 70B + (cpuNumber-1).</param>
        /// <param name="stationNumber">Explicit octobus station, or null to derive from cpuNumber.</param>
        /// <param name="mpmStart">5MPM window physical start (ND-100 byte address).</param>
        /// <param name="mpmSize">5MPM window size in bytes.</param>
        /// <param name="mailboxHeaderByteAddress">Mailbox global-header byte address in MPM
        ///   (default = mpmStart, for a headless bring-up that lays the mailbox out itself).</param>
        /// <param name="localMemorySize">Size of the local (non-MPM) backing for process code/data
        ///   that lives OUTSIDE the shared window. For a mailbox/MPM-resident bring-up this can be
        ///   small; a full run passes a CPU whose real segments live in MPM anyway.</param>
        /// <param name="startRunThread">Start the CPU adapter's run thread parked (true) or leave
        ///   it for deterministic single-thread test driving (false).</param>
        /// <param name="portBZeroBasedMpm">True when the CPU sees the 5MPM window from address 0, as SINTRAN's mailbox pointers count; false when it sees
        ///   the window at its ND-100 address.</param>
        /// <returns>The attachment handle, also stored in <c>Nd5000MicrocodeCpus</c>.</returns>
        public Nd5000MicrocodeCpuAttachment AttachNd5000MicrocodeCpu(
            NDBusOctobus octobus,
            CpuND5000UC cpu,
            int cpuNumber = 1,
            byte? stationNumber = null,
            uint mpmStart = ND5000_DEFAULT_MPM_START,
            uint mpmSize = ND5000_DEFAULT_MPM_SIZE,
            uint? mailboxHeaderByteAddress = null,
            uint localMemorySize = 64 * 1024,
            bool startRunThread = true,
            bool portBZeroBasedMpm = false)
        {
            if (octobus == null)
                throw new ArgumentNullException(nameof(octobus));
            if (cpu == null)
                throw new ArgumentNullException(nameof(cpu));
            if (cpuNumber < 1 || cpuNumber > 4)
                throw new ArgumentOutOfRangeException(nameof(cpuNumber), "ND-5000 CPU number must be 1-4 (stations 70B-73B).");
            if (_nd5000MicrocodeCpus.ContainsKey(cpuNumber))
                throw new InvalidOperationException($"ND-5000 microword CPU {cpuNumber} is already attached to this machine.");

            // 1. Ensure the octobus card owns the shared 5MPM RAM (Port A + the ND-100 window).
            if (octobus.DeviceRAM == null)
                octobus.InitializeSharedMemory(mpmStart, mpmSize);
            RAM mpmRam = octobus.DeviceRAM;
            if (mpmRam == null)
                throw new InvalidOperationException("Octobus shared memory (DeviceRAM) is not available after InitializeSharedMemory.");

            // 2. Wire the CPU's memory to SHARE the 5MPM window with the station / ND-100 Port A:
            //    accesses inside [mpmStart, mpmStart+mpmSize) hit the same backing RAM the station
            //    touches; everything else (process code/data outside the window) uses a local
            //    backing. This is the "sharing is the caller's job" contract of AttachMicrocodeCpu.
            // portBZeroBasedMpm: on the booted-SINTRAN path SINTRAN stores 0-based mailbox pointers
            // (the ND-500 "sees MPM from 0"), so the microcode must see MPM from 0 too. The bring-up
            // tests keep the default absolute view (they build the mailbox at MPM_BASE+offset).
            MpmBackedMicroMemory mem = new MpmBackedMicroMemory(
                mpmRam, mpmStart, mpmSize, new ArrayMicroMemory((int)localMemorySize), portBZeroBasedMpm);
            cpu.Memory = mem;

            // 3. Station number: 70B..73B for CPU 1..4 (SINTRAN FN5DEST convention).
            byte station = stationNumber
                ?? (byte)(OctobusND5000Station.DefaultStationNumber + (cpuNumber - 1));

            // 4. Create + fabric-register the station WITHOUT an IND500Cpu (the microword CPU is
            //    not one). This flips the card out of loopback and routes ND-5000 -> ND-100
            //    talk-back through the fabric, honouring the _microcodeCpuAttached flag.
            OctobusND5000Station stationObj = octobus.AttachMicrocodeStation(station);

            // 5. Alias the ONE MPM RAM to the station (Port A) and locate the per-CPU mailbox.
            stationObj.AttachSharedMemory(mpmRam, mpmStart, mpmSize);
            stationObj.ConfigureMailbox(mailboxHeaderByteAddress ?? mpmStart, cpuNumber);
            stationObj.EnableKicks();
            // CLOCK-DRIVEN microword CPU (Ronny's architecture mandate 2026-08-11): the microword CPU is
            // NOT a free-running thread - it is a clocked component ticked from NDBusOctobus.Clock() on the
            // machine's single thread, deterministic, exactly like every other CPU here. The `startRunThread`
            // parameter now means "run the CPU": true = clock-drive it (the microcode itself walks + answers
            // the mailbox, so the C# stand-in servicer is OFF); false = leave it parked and let the C# servicer
            // stand in on the clock (milestones 1-2 / no-microcode setups). NO run thread is ever started.
            if (startRunThread)
            {
                // The real microcode services the mailbox - do NOT also run the C# servicer (would double-
                // service / race, see OctobusND5000Station.ServiceMailboxOnClock).
                stationObj.ServiceMailboxOnClock = false;
                // Bounded microwords per ND-100 clock (see MicrowordInstructionsPerClock). Tunable; this is
                // the first knob to raise if the microcode cannot service the mailbox before a SINTRAN timeout.
                // NOTE (task #55, 2026-08-21): raising this 64->2048 did NOT speed up a slow mon command
                // (status still ~19min), so microword THROUGHPUT is NOT the boot-probe bottleneck - the ND-100
                // SINTRAN spins ~600M instrs in its own nd-500-mon poll loop regardless. Left at 64.
                stationObj.MicrowordInstructionsPerClock = 64;
            }
            else
            {
                stationObj.ServiceMailboxOnClock = true;   // C# servicer stands in for the parked microcode
                stationObj.MicrowordInstructionsPerClock = 0;
            }

            // 5b. Push any operator-configured ND-500 identity onto the station before the run
            //     thread starts (3RMICV MicroVersion / CpuParameter, etc.). (Task #9)
            ApplyNd500IdentityTo(stationObj);

            // 6. Control-store LOAD sink over this CPU's control store (Phase 4.1 output). The HLE
            //    servicer path answers mailbox START itself, so CS-start (IControlStoreSink.
            //    StartMicroprogram) is NOT needed here - only CS load, which this sink provides.
            Nd5000ControlStoreSink csSink = new Nd5000ControlStoreSink(cpu.Cs);

            // 6b. Make cpu.Cs the station's real control store, so the OCTOBUS CS-load (LCS0 ->
            //     ServiceControlStoreWrite -> PushLoadedMicrowordsToRealStore) actually writes the
            //     loaded+PATCHED microwords into the store the microcode executes from. The sink above
            //     is the 68000/AccpMachine path; the octobus HLE path needs this. Without it the CPU
            //     kept its raw pre-loaded B30 image, so INIT read the BAKED START_MESS (0x2000) instead
            //     of SINTRAN's patched value (0x8800) and the idle poll targeted the wrong mailbox.
            //     ReadCsHalfword then also sources START_MESS from cpu.Cs, matching what INIT sees.
            stationObj.AttachControlStore(cpu.Cs);

            // 7. Bridge + adapter + access-module takeover. ALWAYS startRunThread:false - the microword CPU
            //    is clock-driven now (step 5's ServiceMicrocodeOnClock), never a free-running thread. The
            //    adapter is still created (it holds the CPU for the clock tick) but its thread is never started.
            (Nd5000CpuProcessBridge bridge, CpuND5000Adapter adapter) =
                stationObj.AttachMicrocodeCpu(cpu, mem, startRunThread: false);

            var attachment = new Nd5000MicrocodeCpuAttachment(
                cpu, stationObj, bridge, adapter, csSink, station, cpuNumber);
            _nd5000MicrocodeCpus[cpuNumber] = attachment;

            Logger.Log(
                $"[ND100] ND-5000 MICROWORD CPU {cpuNumber} attached on octobus station {station} (0x{station:X2}), " +
                $"MPM 0x{mpmStart:X8}+0x{mpmSize:X}, runThread={startRunThread}",
                Logger.LogLevel.Machine);

            return attachment;
        }

        /// <summary>
        /// Attach an ND-5000 CPU of the chosen KIND onto the octobus and return a CPU-agnostic
        /// handle. This is the "make swapping the CPU easy" seam (Ronny 2026-08-10): a harness that
        /// drives the boot ladder can hold an <see cref="INd5000CpuAttachment"/> and switch between
        /// the functional <c>CpuND500</c> (the CPU we want in the end) and the microword
        /// <c>CpuND5000UC</c> (the one that actually executes real microcode, used first to make
        /// cpu-stat run) by flipping ONE argument, instead of duplicating the whole wiring.
        /// </summary>
        /// <param name="kind">Which ND-5000 CPU to attach.</param>
        /// <param name="octobus">The octobus card (from <c>device add ND5000</c>).</param>
        /// <param name="cpuNumber">1-based CPU number; station defaults to 70B + (cpuNumber-1).</param>
        /// <param name="stationNumber">Explicit octobus station, or null to derive from cpuNumber.</param>
        /// <param name="mpmStart">5MPM window physical start (ND-100 byte address).</param>
        /// <param name="mpmSize">5MPM window size in bytes.</param>
        /// <param name="mailboxHeaderByteAddress">Mailbox global-header byte address in MPM
        ///   (default = mpmStart).</param>
        /// <param name="startRunThread">Start the CPU's run thread parked (true) or leave it for
        ///   deterministic single-thread test driving (false).</param>
        /// <param name="functionalCpu">For <see cref="Nd5000CpuKind.Functional"/>: an already-built
        ///   <c>CpuND500</c> (null builds a default 64 KB-scratch-bus CPU). Ignored for Microword.</param>
        /// <param name="microwordCpu">For <see cref="Nd5000CpuKind.Microword"/>: a REQUIRED
        ///   already-built <c>CpuND5000UC</c> with its control store loaded. Ignored for Functional.</param>
        /// <param name="portBZeroBasedMpm">For <see cref="Nd5000CpuKind.Microword"/>: true when the CPU sees the 5MPM window from address 0, as SINTRAN's mailbox pointers count; false when it sees
        ///   the window at its ND-100 address. Ignored for Functional.</param>
        /// <returns>A CPU-agnostic attachment handle (down-cast to the concrete type for CPU-specific
        ///   diagnostics).</returns>
        public INd5000CpuAttachment AttachNd5000CpuOfKind(
            Nd5000CpuKind kind,
            NDBusOctobus octobus,
            int cpuNumber = 1,
            byte? stationNumber = null,
            uint mpmStart = ND5000_DEFAULT_MPM_START,
            uint mpmSize = ND5000_DEFAULT_MPM_SIZE,
            uint? mailboxHeaderByteAddress = null,
            bool startRunThread = true,
            CpuND500? functionalCpu = null,
            CpuND5000UC? microwordCpu = null,
            bool portBZeroBasedMpm = false)
        {
            switch (kind)
            {
                case Nd5000CpuKind.Functional:
                    return AttachNd5000Cpu(
                        octobus, cpuNumber, stationNumber, mpmStart, mpmSize,
                        mailboxHeaderByteAddress, startRunThread, functionalCpu);

                case Nd5000CpuKind.Microword:
                    if (microwordCpu == null)
                        throw new ArgumentNullException(nameof(microwordCpu),
                            "Nd5000CpuKind.Microword requires a pre-built CpuND5000UC with its control store loaded (cpu.Cs.LoadImage).");
                    return AttachNd5000MicrocodeCpu(
                        octobus, microwordCpu, cpuNumber, stationNumber, mpmStart, mpmSize,
                        mailboxHeaderByteAddress, startRunThread: startRunThread,
                        portBZeroBasedMpm: portBZeroBasedMpm);

                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown ND-5000 CPU kind.");
            }
        }
    }

    /// <summary>
    /// Which ND-5000 CPU a harness wants on the octobus. <see cref="Functional"/> = the interpreter
    /// <c>CpuND500</c> (the target CPU); <see cref="Microword"/> = the real <c>CpuND5000UC</c> that
    /// executes the B30 control store (used first to get a program running end-to-end).
    /// </summary>
    public enum Nd5000CpuKind
    {
        /// <summary>The functional interpreter CpuND500.</summary>
        Functional,

        /// <summary>The microword CpuND5000UC that runs the real MICRO-5800-B30 control store.</summary>
        Microword,
    }

    /// <summary>
    /// CPU-agnostic view of an ND-5000 attachment on the octobus, so boot/drive harnesses can hold
    /// ONE handle and swap the CPU kind without duplicating the ladder. The CPU itself is NOT on this
    /// interface because the two kinds are different types (<c>CpuND500</c> vs <c>CpuND5000UC</c>) with
    /// different register models; down-cast to <see cref="Nd5000CpuAttachment"/> /
    /// <see cref="Nd5000MicrocodeCpuAttachment"/> for CPU-specific diagnostics.
    /// </summary>
    public interface INd5000CpuAttachment
    {
        /// <summary>The octobus station (ACCP/SAMSON side) servicing this CPU.</summary>
        OctobusND5000Station Station { get; }

        /// <summary>Assigned octobus station number (70B-73B).</summary>
        byte StationNumber { get; }

        /// <summary>1-based CPU number (1-4).</summary>
        int CpuNumber { get; }

        /// <summary>Cooperatively stop this CPU's run thread and detach it.</summary>
        void Stop();
    }

    /// <summary>
    /// Handle for one ND-5000 CPU coupled onto the octobus: the CPU, its station,
    /// the process bridge, and the assigned octobus station / CPU number.
    /// </summary>
    public sealed class Nd5000CpuAttachment : INd5000CpuAttachment
    {
        /// <summary>The ND-5000 (SAMSON) macrocode CPU.</summary>
        public CpuND500 Cpu { get; }

        /// <summary>The octobus station (ACCP/SAMSON side) servicing this CPU.</summary>
        public OctobusND5000Station Station { get; }

        /// <summary>The CPU&lt;-&gt;servicer bridge (MON exit / restart / trap sinks).</summary>
        public Nd500CpuProcessBridge Bridge { get; }

        /// <summary>Assigned octobus station number (70B-73B).</summary>
        public byte StationNumber { get; }

        /// <summary>1-based CPU number (1-4).</summary>
        public int CpuNumber { get; }

        internal Nd5000CpuAttachment(CpuND500 cpu, OctobusND5000Station station,
            Nd500CpuProcessBridge bridge, byte stationNumber, int cpuNumber)
        {
            Cpu = cpu;
            Station = station;
            Bridge = bridge;
            StationNumber = stationNumber;
            CpuNumber = cpuNumber;
        }

        /// <summary>
        /// Cooperatively stop this CPU's run thread and detach its bridge (mirrors
        /// the unit tests' TearDown: bridge.Detach + clear park hook + StopRunThread).
        /// </summary>
        public void Stop()
        {
            Bridge?.Detach();
            Cpu.OnRunThreadPark = null;
            Cpu.StopRunThread(); // cooperative flag+wake+join, per the run-thread contract
        }
    }

    /// <summary>
    /// Handle for one MICROWORD ND-5000 CPU coupled onto the octobus: the real
    /// <see cref="CpuND5000UC"/>, its station, the microword process bridge and run-thread adapter,
    /// the control-store LOAD sink, and the assigned octobus station / CPU number. The microword
    /// counterpart of <see cref="Nd5000CpuAttachment"/>.
    /// </summary>
    public sealed class Nd5000MicrocodeCpuAttachment : INd5000CpuAttachment
    {
        /// <summary>The ND-5000 (SAMSON) microword CPU executing the real B30 control store.</summary>
        public CpuND5000UC Cpu { get; }

        /// <summary>The octobus station (ACCP/SAMSON side) servicing this CPU.</summary>
        public OctobusND5000Station Station { get; }

        /// <summary>The CPU&lt;-&gt;servicer bridge (MON exit / restart / start sinks).</summary>
        public Nd5000CpuProcessBridge Bridge { get; }

        /// <summary>The run-thread / park adapter around the microword CPU.</summary>
        public CpuND5000Adapter Adapter { get; }

        /// <summary>The control-store LOAD sink over this CPU's control store (Phase 4.1).</summary>
        public Nd5000ControlStoreSink ControlStoreSink { get; }

        /// <summary>Assigned octobus station number (70B-73B).</summary>
        public byte StationNumber { get; }

        /// <summary>1-based CPU number (1-4).</summary>
        public int CpuNumber { get; }

        internal Nd5000MicrocodeCpuAttachment(CpuND5000UC cpu, OctobusND5000Station station,
            Nd5000CpuProcessBridge bridge, CpuND5000Adapter adapter, Nd5000ControlStoreSink controlStoreSink,
            byte stationNumber, int cpuNumber)
        {
            Cpu = cpu;
            Station = station;
            Bridge = bridge;
            Adapter = adapter;
            ControlStoreSink = controlStoreSink;
            StationNumber = stationNumber;
            CpuNumber = cpuNumber;
        }

        /// <summary>
        /// Cooperatively stop this CPU's run-thread adapter (mirrors the functional
        /// <see cref="Nd5000CpuAttachment.Stop"/>: clear the park hook, then stop the thread). The
        /// microword bridge has no detach step. Safe to call when the thread was never started.
        /// </summary>
        public void Stop()
        {
            Adapter.OnRunThreadPark = null;
            Adapter.StopRunThread(); // cooperative flag+wake+join, per the run-thread contract
        }
    }
}