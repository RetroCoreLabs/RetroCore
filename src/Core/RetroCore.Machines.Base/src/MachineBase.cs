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
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Persistence;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base.Activity;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Base
{
    /// <summary>Lean abstract base for every emulated machine in the RetroCoreLabs ecosystem.</summary>
    /// <remarks>
    /// <para><b>Design goals</b>:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description><b>Composition over inheritance.</b> The base holds exactly one <see cref="Bus"/> and one <see cref="Cpu"/>; concrete machines wire peripherals, clocks, keyboards etc. on top without the base pretending to be a universal framework.</description>
    ///   </item>
    ///   <item>
    ///     <description><b>Zero hot-path virtual dispatch.</b> <see cref="Run"/> is abstract — concrete machines implement their own inner loop that calls the concrete CPU's non-virtual <c>ExecuteOne</c> (see PACKAGE-STANDARD.md §6.9). Stopping mid-run is a <c>volatile</c> flag the loop checks at a coarse interval, not a per-instruction virtual call.</description>
    ///   </item>
    ///   <item>
    ///     <description><b>Nothing UI-specific.</b> No display buffers, keyboards, sound mixers, media services, connection managers, or DAP plumbing. Those lived in <c>Emulated.HW\Common\Machine\MachineBase.cs</c> (2500+ lines) and drag in the entire monorepo. In the NuGet ecosystem they belong in separate domain packages (<c>Machines.*</c>, <c>Debugger.*</c>, <c>Storage.*</c>) added when a concrete machine actually needs them.</description>
    ///   </item>
    /// </list>
    /// <para><b>Standard pattern</b> for concrete machines:</para>
    /// <code>
    /// [Machine(FolderName = "Generic8080", WindowTitle = "Generic 8080")]
    /// public sealed class Generic8080Machine : MachineBase
    /// {
    ///     private readonly Intel8080Cpu _cpu;
    ///
    ///     public Generic8080Machine(ISystemBus bus, Intel8080Cpu cpu)
    ///         : base(bus, cpu) { _cpu = cpu; }
    ///
    ///     public override void Reset()
    ///     {
    ///         _cpu.Reset();
    ///         RunState = MachineRunState.Stopped;
    ///     }
    ///
    ///     public override long Run(int maxInstructions)
    ///     {
    ///         EnterRunning();
    ///         long executed = 0;
    ///         while (executed is below maxInstructions and not StopRequested)
    ///         {
    ///             int batch = Math.Min(1024, maxInstructions - (int)executed);
    ///             for (int i = 0; i is below batch; i++) _cpu.ExecuteOne();   // non-virtual
    ///             executed += batch;
    ///         }
    ///         EnterStopped();
    ///         return executed;
    ///     }
    /// }
    /// </code>
    /// </remarks>
    // Declared here, once, so every machine carries it (the option reader looks at base classes
    // too) and it shows in every machine's Configure dialog. It used to be on the two Macintosh
    // models only; every other machine had to take the global Preferences setting.
    [MachineOption(Name = DisplayScalingOption.OptionName, Default = DisplayScalingOption.HostDefault,
        Values = "default|integer|fill|stretch", RequiresReset = false,
        Description = "How the picture fills the window. 'default' follows the Display setting in Preferences, which every machine shares. 'integer' draws whole pixel multiples: perfectly sharp, but it can leave part of the window empty when the next step will not fit. 'fill' uses as much of the window as fits at the right shape, at the cost of uneven or soft pixels. 'stretch' uses the whole window and does not keep the shape.")]
    public abstract partial class MachineBase : IStorageMountable, IStorageChangeNotifier, IControllerPortMachine, IMachineKeyHints
    {
        /// <summary>
        /// System bus the machine wires its CPU and peripherals onto. Never null
        /// after construction.
        /// </summary>
        public ISystemBus Bus { get; private set; }

        /// <summary>
        /// CPU the machine is built around. Typed as the CPU-domain base so that
        /// cross-CPU tooling (debugger, profiler, UI) can target it polymorphically;
        /// concrete machines keep a strongly-typed field pointing at the concrete
        /// CPU so their <see cref="Run"/> loops call non-virtually.
        /// </summary>
        public CpuBase Cpu { get; private set; }

        /// <summary>Current lifecycle state — set by the machine on Reset / Run start / Run end / Halt.</summary>
        public MachineRunState RunState { get; protected set; } = MachineRunState.Stopped;

        /// <summary>
        /// Raised when <see cref="RunState"/> transitions to a different
        /// value. Fires on every meaningful state change including the
        /// per-frame Stopped ↔ Running flip (subscribers that only care
        /// about halts filter on <c>current == MachineRunState.Halted</c>).
        /// Optional reason string supplied by concrete machines when they
        /// halt for a known cause (BDOS terminate, HLT, bus fault…).
        /// </summary>
        public event MachineRunStateChanged? OnRunStateChanged;

        /// <summary>
        /// Storage slot registry for uniform mount/unmount operations. Concrete
        /// machines call <see cref="StorageSlotRegistry.RegisterSlot"/> in their
        /// constructor to declare what storage controllers they expose. The base
        /// class delegates <see cref="IStorageMountable"/> methods to this registry.
        /// </summary>
        public StorageSlotRegistry Storage { get; } = new StorageSlotRegistry();

        /// <summary>
        /// Central storage manager — the legacy <c>Emulated.HW</c> storage model
        /// ported verbatim. Owns all mounted media keyed by
        /// <c>(controllerId, deviceNum)</c> and hands controllers their block /
        /// character I/O via callbacks wired in <see cref="AddController"/>.
        /// </summary>
        /// <remarks>
        /// <para>Defaults to a <see cref="FileSystemStorageBackend"/> so hosts can
        /// mount real disk-image paths. Tests / WebAssembly hosts that need an
        /// in-memory backend mount via <see cref="MachineStorageManager.MountFromData"/>
        /// (which bypasses the backend) or replace the manager before first use.</para>
        /// <para>This is the forward-going storage surface that supersedes the
        /// per-machine <see cref="StorageSlotRegistry"/> slot model: a controller is
        /// registered with <see cref="AddController"/>, its units are addressed by
        /// <c>(controllerId, deviceNum)</c>, and per-unit media type lives on the
        /// controller's device object exactly as the legacy SCSI bus did.</para>
        /// </remarks>
        public MachineStorageManager StorageManager { get; } = new MachineStorageManager(new FileSystemStorageBackend());

        /// <summary>
        /// Central CHARACTER-device manager — the byte-stream counterpart to
        /// <see cref="StorageManager"/>. Owns the machine's character devices (serial
        /// ports, printers, a Hayes "WiFi" modem, a cassette's tape-byte stream) and the
        /// host transports (TCP client / server / modem / file / serial) bridged to each.
        /// </summary>
        /// <remarks>
        /// Serial ports of an <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost"/>
        /// machine are auto-registered on attach (see <c>WireConsoleActivity</c>); dynamic
        /// devices (e.g. a mounted cassette) are added via
        /// <see cref="Console.CharacterDeviceManager.RegisterDevice"/>. The manager deals
        /// only in the <see cref="RetroCore.Abstractions.Machines.Console.IConsoleTransport"/>
        /// interface; the host builds concrete transports from a spec and attaches them.
        /// </remarks>
        public Console.CharacterDeviceManager CharacterDevices { get; } = new Console.CharacterDeviceManager();

        // The console auto-replies, made on first use (a machine nobody gives a rule costs nothing).
        private Console.ConsoleAutoReply? _autoReplies;

        /// <summary>
        /// Gets the machine's console auto-replies: rules that wait for a text on one of the
        /// machine's consoles and then type a reply into it, as an operator would. The host's
        /// <c>console.auto-reply</c> command fills it; it is empty until then.
        /// </summary>
        /// <remarks>
        /// The same for every machine: the machine supplies only its consoles
        /// (<see cref="CharacterDevices"/>). Replies are typed on the machine thread by
        /// <see cref="DrainConsoleInput"/>. A delayed reply counts machine time on
        /// <see cref="DeviceScheduler"/>; a machine without one takes only rules without a delay.
        /// See <see cref="Console.ConsoleAutoReply"/>.
        /// </remarks>
        public Console.ConsoleAutoReply AutoReplies
        {
            get
            {
                Console.ConsoleAutoReply? replies = System.Threading.Volatile.Read(ref _autoReplies);
                if (replies != null) return replies;
                System.Threading.Interlocked.CompareExchange(ref _autoReplies, new Console.ConsoleAutoReply(ReadAutoReplyClock), null);
                return _autoReplies!;
            }
        }

        /// <summary>
        /// Delivers the bytes that transports (COM ports, sockets, SSH sessions, each on its own
        /// thread) and UI paste have queued for this machine's console ports. The machine is one
        /// thread: hosts call this on that thread at the top of every run slice, next to the
        /// keyboard drain, and a machine's own <see cref="Run"/> may call it too so the ports work
        /// without a host.
        /// </summary>
        /// <remarks>
        /// Walks <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost.Consoles"/>
        /// and calls <see cref="RetroCore.Abstractions.Machines.Console.IQueuedInputConsole.DeliverQueuedInput"/>
        /// on every port that queues. A machine that is not an
        /// <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost"/>, or whose
        /// ports write their chip on the machine thread already, delivers nothing. First it carries
        /// out the attach and detach requests other threads made through
        /// <see cref="Console.CharacterDeviceManager.PostAttach"/> and
        /// <see cref="Console.CharacterDeviceManager.PostDetach"/> (the shared serial server).
        /// </remarks>
        /// <returns>
        /// The number of bytes delivered.
        /// </returns>
        public int DrainConsoleInput()
        {
            // Ports the shared serial server's clients picked or left (asked from their own
            // threads) are attached and detached here, on the machine thread, before their bytes.
            CharacterDevices.ApplyPosted();

            // Console auto-replies whose text was printed: typed now, on the machine thread and
            // before the delivery below, so a port that queues its input hands them to its chip
            // in this same call.
            System.Threading.Volatile.Read(ref _autoReplies)?.Deliver();

            if (this is not RetroCore.Abstractions.Machines.Console.IConsoleHost host) return 0;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.Console.IMachineConsole> ports = host.Consoles;
            int delivered = 0;
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i] is RetroCore.Abstractions.Machines.Console.IQueuedInputConsole queued)
                {
                    delivered += queued.DeliverQueuedInput();
                }
            }
            return delivered;
        }

        /// <summary>
        /// Ends the print job of every printer port that has had no byte for its idle time. The
        /// machine is one thread: hosts call this on that thread at the top of every run slice, next
        /// to the console drain.
        /// </summary>
        /// <remarks>
        /// Walks <see cref="RetroCore.Abstractions.Printing.IPrinterPortMachine.PrinterPorts"/>
        /// and calls <see cref="RetroCore.Abstractions.Printing.PortPrinter.CheckIdle"/>
        /// on each. A machine without printer ports does nothing.
        /// </remarks>
        /// <returns>
        /// The number of print jobs ended.
        /// </returns>
        public int PollPrinters()
        {
            if (this is not RetroCore.Abstractions.Printing.IPrinterPortMachine printers) return 0;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Printing.PortPrinter> ports = printers.PrinterPorts;
            int ended = 0;
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].CheckIdle())
                {
                    ended++;
                }
            }
            return ended;
        }

        /// <summary>
        /// Central ETHERNET manager — the frame-stream counterpart to
        /// <see cref="StorageManager"/> / <see cref="CharacterDevices"/>. A machine's
        /// emulated NIC controller(s) register here; the manager routes every transmit to
        /// the configured host <see cref="RetroIO.Network.Ethernet.IEthernetBackend"/>
        /// and delivers received frames back to the controllers.
        /// </summary>
        /// <remarks>
        /// Always present (empty until a controller registers). The default backend is
        /// "none" — transmits are dropped and nothing is received — so a machine with a NIC
        /// runs cleanly with no host networking. The host attaches a real backend (loopback
        /// for tests, pcap for a real adapter) once via
        /// <see cref="Network.EthernetManager.SetBackend"/>; no machine or chip change is needed.
        /// </remarks>
        public Network.EthernetManager Ethernet { get; } = new Network.EthernetManager();

        // Cached static [SerialPort] declarations read from this machine class's attributes.
        private RetroCore.Abstractions.Machines.SerialPortAttribute[]? _declaredSerialPorts;

        /// <summary>
        /// The machine's static <see cref="RetroCore.Abstractions.Machines.SerialPortAttribute"/>
        /// declarations (read from the class attributes), or an empty list when none. Lets a host preview a
        /// FIXED-count machine's serial-port layout without instantiating it; the authoritative live list is
        /// always <see cref="CharacterDevices"/>.<c>Devices</c>. Declared port names are expected to match the
        /// runtime <see cref="RetroCore.Abstractions.Machines.Console.IMachineConsole.Name"/>.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.SerialPortAttribute> DeclaredSerialPorts
        {
            get
            {
                if (_declaredSerialPorts == null)
                {
                    // Reflection, no LINQ: GetCustomAttributes returns object[]; copy-cast into a typed array.
                    object[] attrs = System.Attribute.GetCustomAttributes(GetType(), typeof(RetroCore.Abstractions.Machines.SerialPortAttribute), inherit: false);
                    RetroCore.Abstractions.Machines.SerialPortAttribute[] result = new RetroCore.Abstractions.Machines.SerialPortAttribute[attrs.Length];
                    for (int i = 0; i < attrs.Length; i++)
                    {
                        result[i] = (RetroCore.Abstractions.Machines.SerialPortAttribute)attrs[i];
                    }
                    _declaredSerialPorts = result;
                }
                return _declaredSerialPorts;
            }
        }

        /// <summary>
        /// Per-machine aggregator of device-activity indicators (drive lamps, serial TX/RX), fed by the
        /// <see cref="StorageManager"/> block manager and the machine's
        /// <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost"/> serial ports,
        /// read by the host to draw activity LEDs. Populated by <see cref="InitializeActivity"/> (called
        /// by the host at attach). Event-driven — nothing polls device state.
        /// </summary>
        public Activity.DeviceActivityHub DeviceActivity { get; } = new Activity.DeviceActivityHub();

        /// <summary>
        /// Registry of debuggable buses on this machine — the single, uniform entry point the Avalonia
        /// bus-debug UI, unit tests and other tools use to discover what can be traced. The memory
        /// <see cref="Bus"/> is auto-registered by the base constructor; a machine registers its IEC
        /// bus and each SCSI controller's bus as it builds them (via <see cref="BusDebugRegistry.Register(string, BusKind, object?)"/>).
        /// Discovery only — the actual low-level activity events and high-level sniffers live on each
        /// bus and are attached by the consumer when a debug window opens, so an unused registry is free.
        /// </summary>
        public BusDebugRegistry DebugBuses { get; } = new BusDebugRegistry();

        /// <summary>Guards <see cref="InitializeActivity"/> so its port event subscriptions run exactly once.</summary>
        private bool _activityInitialized;

        /// <summary>
        /// The drive lamps the last served block lit, so the next block of the same drive pulses
        /// them without building their ids, looking them up or taking the hub's lock. Swapped as a
        /// whole, so a reader always sees one consistent set.
        /// </summary>
        private BlockLamps? _blockLamps;

        /// <summary>Backing store for <see cref="ConsolePorts"/>. Empty until <see cref="InitializeActivity"/> runs.</summary>
        private RetroCore.Abstractions.Machines.Console.IMachineConsole[] _consolePorts
            = System.Array.Empty<RetroCore.Abstractions.Machines.Console.IMachineConsole>();

        /// <summary>Backing store for <see cref="PrimaryConsolePort"/>.</summary>
        private RetroCore.Abstractions.Machines.Console.IMachineConsole? _primaryConsolePort;

        /// <summary>
        /// The framework's canonical, history-buffered view of this machine's console ports —
        /// the list every host should attach renderers and transports to.
        /// </summary>
        /// <remarks>
        /// <para>A machine's own
        /// <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost.Consoles"/>
        /// returns RAW chip-side ports: correct for the machine, but they retain nothing, so a
        /// <c>console.show</c> issued after the guest has already printed opens on a blank screen.
        /// <see cref="InitializeActivity"/> wraps each raw port in a
        /// <see cref="Console.HistoryBufferedConsole"/> once, centrally, and publishes the result here.
        /// History retention is a HOST concern — machines stay pure and must not wrap their own ports.</para>
        /// <para>Empty until <see cref="InitializeActivity"/> has run, and always empty for a machine
        /// that is not an <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost"/>.
        /// Order matches the machine's own <c>Consoles</c> list.</para>
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.Console.IMachineConsole> ConsolePorts
            => _consolePorts;

        /// <summary>
        /// The history-buffered counterpart of the machine's
        /// <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost.PrimaryConsole"/>,
        /// or <see langword="null"/> when the machine has no console ports or
        /// <see cref="InitializeActivity"/> has not run yet.
        /// </summary>
        public RetroCore.Abstractions.Machines.Console.IMachineConsole? PrimaryConsolePort
            => _primaryConsolePort;

        /// <summary>
        /// Controller registry — mirrors the legacy <c>Emulated.HW</c>
        /// <c>MachineBase.AddController(id, chip)</c> surface so ND-100 / Sun /
        /// Mac / DEC ports can land their dynamic-controller wiring 1:1.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a separate dict on top of <see cref="Storage"/>?</b>
        /// The storage-slot registry's <see cref="StorageSlotDescriptor.Controller"/>
        /// back-ref already lets you reach the chip behind a *storage* slot.
        /// But the legacy <c>AddController</c> registry is broader: any chip
        /// the machine wants discoverable by id goes in (storage controllers,
        /// future network controllers, paper-tape readers — anything the
        /// legacy ND-100 <c>RegisterDiskControllers</c> calls add). Sticking
        /// to a single string→chip dictionary mirrors legacy line for line and
        /// keeps the surface tiny.</para>
        /// <para><b>Auto-mirroring:</b> when
        /// <see cref="StorageSlotRegistry.RegisterSlot"/> is called with a
        /// non-null <see cref="StorageSlotDescriptor.Controller"/>, the slot id
        /// + chip pair are also added to this dict — so machines can use either
        /// surface (slot-first or controller-first) without manual sync. The
        /// chip's lookup key is the descriptor's <c>SlotId</c>.</para>
        /// </remarks>
        private readonly System.Collections.Generic.Dictionary<string, object> _controllers = new System.Collections.Generic.Dictionary<string, object>(System.StringComparer.Ordinal);

        /// <summary>
        /// Battery-backed non-volatile memories (Mac PRAM, Sun/Mostek NVRAM, PC CMOS, ...) the machine
        /// has registered for transparent persistence. The framework restores these from disk on
        /// <see cref="LoadNonVolatileMemory"/> and writes them back on <see cref="SaveNonVolatileMemory"/>.
        /// </summary>
        private readonly List<IBatteryBackedMemory> _nonVolatileMemories = new List<IBatteryBackedMemory>();

        /// <summary>
        /// Ticks accumulated since the last autosave check, used by <see cref="ServiceNonVolatileMemory"/>
        /// to poll only once per <see cref="NvramAutoSaveTickInterval"/> — so the flash image is never
        /// written per-byte, only at the poll boundary, and only when something is actually dirty.
        /// </summary>
        private long _nvramTicksSinceAutoSave;

        /// <summary>The scheduler's time, in nanoseconds, at the last autosave check.</summary>
        private long _nvramCheckedAt;

        /// <summary>The longest time between two autosave checks: one second of the machine's time, in nanoseconds.</summary>
        private const long NvramAutoSaveNanoseconds = 1_000_000_000;

        /// <summary>
        /// Cooperative stop signal. Set by <see cref="Stop"/> (from any thread) and
        /// read by the derived <see cref="Run"/> loop at a coarse interval (typically
        /// once per N instructions, not every instruction). Declared <c>volatile</c> —
        /// we need cross-thread visibility, not atomicity, and the stop signal only
        /// transitions false → true within a single Run call.
        /// </summary>
        protected volatile bool StopRequested;

        /// <summary>
        /// Backs <see cref="WaitForRunStarted"/>. Set when <see cref="RunState"/>
        /// becomes <see cref="MachineRunState.Running"/>, reset on every other
        /// transition. <see cref="System.Threading.ManualResetEventSlim"/> chosen
        /// over <c>ManualResetEvent</c> so machines that never coordinate
        /// cross-thread pay no OS-handle cost -- the kernel handle is allocated
        /// lazily by <c>.Wait()</c> only when contention is high enough to need
        /// it, and never if no one waits.
        /// </summary>
        private readonly System.Threading.ManualResetEventSlim _runStarted = new(initialState: false);

        /// <summary>
        /// Optional clock-based device scheduler for peripheral timing (e.g., 50 Hz VSYNC,
        /// audio samples, timer ticks). Null until <see cref="EnableDeviceScheduler"/> is
        /// called — machines with no rhythmic peripherals never allocate it. Concrete
        /// machines that need it call <see cref="EnableDeviceScheduler"/> in their
        /// constructor, <see cref="RegisterDeviceByFrequency"/> or
        /// <see cref="RegisterDeviceByInterval"/> to attach chips, then invoke
        /// <see cref="DeviceScheduler.ProcessTick"/> from their own <see cref="Run"/> loop
        /// once per CPU cycle.
        /// <para>The NuGet ecosystem deliberately does not auto-wire ProcessTick through
        /// a CPU <c>OnClockOut</c> event — machines own their hot Run loop (per PACKAGE-STANDARD.md §6.9),
        /// which is where peripheral timing belongs too.</para>
        /// </summary>
        public DeviceScheduler? DeviceScheduler { get; protected set; }

        /// <summary>
        /// The machine's CPU clock in Hz — the single live value every part of the system reads.
        /// Zero means the machine has not declared one.
        /// </summary>
        /// <remarks>
        /// One name, one property, one truth. It replaces the five different ways machines used
        /// to state their clock: an inline literal, a private const under three competing names
        /// (CpuClockHz, CpuSpeedHz, CpuHz), a model-config field, per-variant constants, and a
        /// constructor parameter. None of those could be read from outside the machine.
        ///
        /// It is a runtime property, not just the <c>CpuClockHz</c> on the Machine attribute,
        /// because the clock is not always a property of the TYPE. A C64 is PAL or NTSC by
        /// instance, the CoCo takes its rate from a model config, and the C128 switches between
        /// 1 and 2 MHz while running. The attribute advertises the nominal value to catalogues
        /// that have not built the machine; this property is what is actually true right now.
        ///
        /// <c>EnableDeviceScheduler</c> sets this automatically, since the scheduler's base rate
        /// IS the CPU clock. A machine that does not use the scheduler sets it in its constructor.
        ///
        /// Note this is the HARDWARE rate, which is a different question from how the machine is
        /// paced in wall-clock time. <c>Cpu.ClockSpeed</c> is the throttle, and is deliberately
        /// zero on machines paced by something else — MacClassic, MacIIci and Sun2 run free and
        /// are paced by VSYNC injection — so it cannot answer "what clock is this machine?".
        /// </remarks>
        public double CpuClockHz { get; protected set; }

        /// <summary>
        /// Gets the speed the host last asked this machine to run at, as a multiple of its rated clock.
        /// </summary>
        /// <value>
        /// 1.0 is the rated clock (100 %). Set by <see cref="ApplyRunSpeed"/>.
        /// </value>
        public double RunSpeedFactor { get; private set; } = 1.0;

        /// <summary>The lowest speed setting a host offers, in percent of the rated clock.</summary>
        public const int MinSpeedPercent = 10;

        /// <summary>The highest speed setting short of full speed, in percent of the rated clock.</summary>
        public const int MaxSpeedPercent = 1000;

        /// <summary>The speed setting a host starts with: the real machine's speed.</summary>
        public const int DefaultSpeedPercent = 100;

        /// <summary>
        /// Gets a value indicating whether the host last asked this machine to run with no limit at all.
        /// </summary>
        /// <value>
        /// <see langword="true"/> at full speed. Set by <see cref="ApplyRunSpeed"/>.
        /// </value>
        public bool RunFullSpeed { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the program that runs this machine holds its speed, so the
        /// machine's own CPU throttles are off.
        /// </summary>
        /// <value>
        /// <see langword="false"/> in a new machine. Set by <see cref="SetHostPaces"/>.
        /// </value>
        public bool HostPaces { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the host runs this machine with its full-speed loop
        /// (slice after slice, no wait to the rated clock) whatever the host's speed setting is.
        /// </summary>
        /// <value>
        /// False unless the machine keeps its own time: it counts real time rather than cycles, and
        /// sleeps itself when its CPU has nothing to do.
        /// </value>
        public virtual bool RunsAtHostSpeed => false;

        /// <summary>
        /// Gets how fast the CPU executes while it executes, and how much of the time that is. A
        /// machine that runs at host speed counts its slices on it; it has no reading otherwise.
        /// </summary>
        public HostSpeedMeter HostSpeedMeter { get; } = new HostSpeedMeter();

        /// <summary>
        /// How this machine's picture should fill its window.
        /// </summary>
        /// <value>
        /// <see cref="DisplayScalingOption.Integer"/>, <see cref="DisplayScalingOption.Fill"/> or
        /// <see cref="DisplayScalingOption.HostDefault"/>. Defaults to HostDefault, which is what a
        /// machine that says nothing gets: the host's own global display setting decides.
        /// </value>
        /// <remarks>
        /// Set from the machine's <c>display-scaling</c> option so the host can read the answer
        /// without knowing which machine it has. A machine that does not offer the option leaves
        /// this at HostDefault. It used to be Integer, from before the host had a global setting;
        /// with Integer as the fallback the global setting could never reach any machine.
        /// </remarks>
        public string DisplayScalingModeName { get; protected set; } = DisplayScalingOption.HostDefault;

        /// <summary>
        /// How a machine with more than one screen shows them.
        /// </summary>
        /// <value>
        /// <see cref="ScreenLayoutOption.Tabs"/> (the default) or <see cref="ScreenLayoutOption.Windows"/>.
        /// </value>
        /// <remarks>
        /// Set from the <c>screens</c> option, which <see cref="IMultiDisplayMachine"/> declares.
        /// A single-screen machine has no such option and keeps the default, which the host never
        /// reads for it.
        /// </remarks>
        public string ScreenLayoutName { get; protected set; } = ScreenLayoutOption.Tabs;

        /// <summary>
        /// What the window app's toolbar shows of this machine's operator panel.
        /// </summary>
        /// <value>
        /// A value of <see cref="RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption"/>; auto by default.
        /// </value>
        /// <remarks>
        /// Set from the <c>toolbar-panel</c> option, which IOperatorPanelMachine declares. A machine
        /// without a panel keeps the default, which the host never reads for it.
        /// </remarks>
        public string ToolbarPanelName { get; protected set; } = RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption.Auto;

        /// <summary>
        /// Reads the options that tell the host how to show this machine:
        /// <c>display-scaling</c>, <c>screens</c> and <c>toolbar-panel</c>.
        /// </summary>
        /// <param name="args">
        /// The <c>--name=value</c> arguments, as handed to a machine's other options.
        /// </param>
        /// <remarks>
        /// The host calls this for every machine, whether or not the machine takes options of its
        /// own: display-scaling is declared on this class, and screens on
        /// <see cref="IMultiDisplayMachine"/>, so neither belongs to one machine's own option code.
        /// An argument list without an option puts that option back to its default.
        /// </remarks>
        public void ApplyHostDisplayOptions(string[] args)
        {
            DisplayScalingModeName = DisplayScalingOption.Parse(args, DisplayScalingOption.HostDefault);
            ScreenLayoutName = ScreenLayoutOption.Parse(args);
            ToolbarPanelName = RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption.Parse(args);
        }

        /// <summary>
        /// Takes the options of <see cref="ApplyHostDisplayOptions"/> that are in the list and leaves
        /// the others as they are (<c>machine.start --args</c>, given on top of the saved options).
        /// </summary>
        /// <param name="args">The <c>--name=value</c> arguments.</param>
        public void ApplyGivenHostDisplayOptions(string[] args)
        {
            DisplayScalingModeName = DisplayScalingOption.Parse(args, DisplayScalingModeName);
            ScreenLayoutName = ScreenLayoutOption.Parse(args, ScreenLayoutName);
            ToolbarPanelName = RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption.Parse(args, ToolbarPanelName);
        }


        /// <summary>
        /// Clock cycles this machine's CPU spends on an average instruction.
        /// </summary>
        /// <value>
        /// Cycles per instruction; 1.0 when a CPU reports real cycle counts and no conversion is
        /// needed. Never zero or negative.
        /// </value>
        /// <remarks>
        /// <para><b>What this is for</b></para>
        /// Some CPU cores report one tick per INSTRUCTION rather than a cycle count. A host that
        /// wants to show how fast a machine is running then has instructions per second and a
        /// clock in hertz, which are not the same unit. This is the conversion between them, and
        /// the machine is the only thing that knows it.
        ///
        /// <para>Multiply retired instructions per real second by this to get an effective clock
        /// in hertz, comparable with <see cref="CpuClockHz"/>. Without it a machine whose CPU counts
        /// no cycles can only report a clock of zero.</para>
        ///
        /// <para>It is an AVERAGE over ordinary code, not a per-opcode measurement. A machine that
        /// already paces itself on an instruction count knows this figure implicitly and should
        /// state it here rather than leaving it buried in a constant.</para>
        /// </remarks>
        public virtual double CpuCyclesPerInstruction
        {
            get { return 1.0; }
        }

        /// <summary>
        /// Construct a machine composed of <paramref name="bus"/> and <paramref name="cpu"/>.
        /// Both are required — a machine without a CPU or a bus is not meaningful.
        /// </summary>
        protected MachineBase(ISystemBus bus, CpuBase cpu)
        {
            Bus = bus ?? throw new ArgumentNullException(nameof(bus));
            Cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

            // The storage folder rule reads this machine's own [MediaDirectory] declarations: a file in
            // its floppy folder never goes into a hard-disk drive, and the other way round.
            Storage.MachineType = GetType();

            // Seed the declared clock from the machine's own [Machine(CpuClockHz = ...)] so a
            // machine that advertises a clock does not ALSO have to assign the property. A
            // constructor that knows better (a PAL/NTSC variant, a model config, a ctor
            // parameter) simply overwrites it afterwards, and EnableDeviceScheduler sets it too.
            //
            // This is not cosmetic. The host paces a machine from this value, and anything
            // reporting zero fell back to a fixed ~1.0M instructions/second guess regardless of
            // its real speed — which is why Sun4c, a 20 MHz machine, crawled: it declared the
            // attribute but nothing ever copied it into the property.
            MachineAttribute? declared = GetDescription();
            if (declared != null && declared.CpuClockHz > 0.0)
            {
                CpuClockHz = declared.CpuClockHz;
            }

            // Every machine has the memory bus — register it for debug discovery up front. Machines
            // add their IEC / SCSI buses to DebugBuses as they build them.
            // Bus traces are stamped with machine time. Set before the first bus is registered,
            // since a trace takes the clock that was set when its bus was registered.
            DebugBuses.Clock = ReadTraceClock;
            // The CPU trace numbers its ring entries from the same counter as the bus traces, so
            // bus.dump all can interleave instructions and bus records (design section 3.7).
            Cpu.TraceOrder = DebugBuses.Order;
            Cpu.TraceClock = ReadTraceClock;
            DebugBuses.Register("Memory", BusKind.Memory, Bus);

            // Hook the block manager's activity into the central hub (event-driven, no polling).
            // The hub ignores ids that have not been registered yet, so subscribing here (before
            // InitializeActivity registers the entries) is safe. Serial TX/RX activity comes from the
            // console ports (IConsoleHost), wired in InitializeActivity.
            StorageManager.BlockActivity += OnBlockActivity;
            StorageManager.DriveActiveChanged += OnDriveActiveChanged;

            // Forward the slot registry's change signal out through our own
            // IStorageChangeNotifier surface so hosts (StorageWindow, CLI) can
            // auto-refresh on any slot register/unregister or mount/unmount —
            // including dynamic IEC device hot-attach.
            Storage.StorageChanged += OnStorageRegistryChanged;
        }

        /// <summary>
        /// Delegate for <see cref="BusAndCpuReplaced"/>.
        /// </summary>
        /// <param name="oldBus">The bus the machine had before; no longer used by the machine.</param>
        /// <param name="oldCpu">The CPU the machine had before; no longer used by the machine.</param>
        public delegate void BusAndCpuReplacedHandler(ISystemBus oldBus, CpuBase oldCpu);

        /// <summary>
        /// Raised after <see cref="ReplaceBusAndCpu"/> has put a new bus and a new CPU in place.
        /// <see cref="Bus"/> and <see cref="Cpu"/> already return the new ones. Anything outside the
        /// machine that kept the old objects, or hooked their events, moves over here.
        /// </summary>
        public event BusAndCpuReplacedHandler? BusAndCpuReplaced;

        /// <summary>
        /// Puts a new bus and a new CPU in the place of the ones the machine was made with.
        /// </summary>
        /// <remarks>
        /// <para>For a machine whose CPU type or memory size can be changed after it is made, and
        /// that makes everything fresh when that happens (the Norsk Data ND-100: "be an ND-110 with
        /// 4 MB"). Most machines never call this.</para>
        /// <para>What the base moves over: an attached debugger (taken off the old CPU and bus and
        /// attached to the new ones), the memory bus in <see cref="DebugBuses"/> (same name and
        /// place), the numbering of trace records, and the run speed. What the calling machine
        /// does itself: its own fields that point at the old bus or CPU, its cards and chips, and
        /// the device scheduler's list (the chips are new objects, so the machine registers them
        /// again).</para>
        /// <para>Not allowed while the machine is running: stop it first.</para>
        /// </remarks>
        /// <param name="bus">The new bus.</param>
        /// <param name="cpu">The new CPU, already built on <paramref name="bus"/>.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="bus"/> or <paramref name="cpu"/> is null.
        /// </exception>
        /// <exception cref="InvalidOperationException">The machine is running.</exception>
        protected void ReplaceBusAndCpu(ISystemBus bus, CpuBase cpu)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (cpu == null) throw new ArgumentNullException(nameof(cpu));
            if (RunState == MachineRunState.Running)
            {
                throw new InvalidOperationException(
                    "The bus and the CPU cannot be replaced while the machine is running. Stop it first.");
            }

            ISystemBus oldBus = Bus;
            CpuBase oldCpu = Cpu;

            // The debugger's hooks sit on the old CPU and the old bus: take them off there and put
            // them on the new ones, through the same two methods an attach and a detach use.
            IDebuggerHost? host = Debugger;
            if (host != null)
            {
                DetachDebugger();
            }

            Bus = bus;
            Cpu = cpu;
            oldBus.ClockedDevices = null;
            Bus.ClockedDevices = ClockedDevices;

            Cpu.TraceOrder = DebugBuses.Order;
            Cpu.TraceClock = ReadTraceClock;
            if (!DebugBuses.Replace(oldBus, bus))
            {
                DebugBuses.Register("Memory", BusKind.Memory, Bus);
            }
            ApplyRunSpeedTo(Cpu);

            if (host != null)
            {
                AttachDebugger(host);
            }

            BusAndCpuReplaced?.Invoke(oldBus, oldCpu);
        }

        /// <summary>
        /// The time stamp of a trace record: the scheduler's time, in cycles of <see cref="CpuClockHz"/>,
        /// so that dividing by that clock gives seconds of machine time. The CPU's own count does not:
        /// a C128 makes two cycles in one in FAST mode, and its 8502 stands still while the Z80 runs.
        /// </summary>
        /// <returns>The time; the CPU's cycle count on a machine without a scheduler.</returns>
        private ulong ReadTraceClock()
        {
            DeviceScheduler? scheduler = DeviceScheduler;
            return scheduler == null || CpuClockHz <= 0
                ? (ulong)Cpu.TotalCycles
                : (ulong)Math.Round(scheduler.CurrentTime.Nanoseconds * CpuClockHz / 1e9);
        }

        // Machine time for delayed console auto-replies: the device scheduler's clock, or none.
        private long ReadAutoReplyClock()
        {
            DeviceScheduler? scheduler = DeviceScheduler;
            return scheduler == null ? Console.ConsoleAutoReply.NoClock : scheduler.CurrentTime.Nanoseconds;
        }

        /// <summary>Re-raise the storage registry's change signal as this machine's <see cref="StorageChanged"/> event.</summary>
        private void OnStorageRegistryChanged()
        {
            StorageChanged?.Invoke();
        }

        /// <summary>
        /// Puts the current speed setting on one CPU's throttle.
        /// </summary>
        /// <param name="cpu">
        /// The CPU; nothing happens when it is null.
        /// </param>
        protected void ApplyRunSpeedTo(CpuBase? cpu)
        {
            if (cpu == null)
            {
                return;
            }

            cpu.SpeedFactor = RunSpeedFactor;
            cpu.TurboMode = RunFullSpeed;
            cpu.HostPaces = HostPaces;
        }

        /// <summary>
        /// Raise <see cref="StorageChanged"/> from a derived machine. Machines that
        /// hand-roll <c>IStorageMountable</c> instead of routing through
        /// <see cref="Storage"/> (the C64 / C128 drive slot) call this after a mount,
        /// unmount, or dynamic IEC device attach so hosts still auto-refresh.
        /// </summary>
        protected void RaiseStorageChanged()
        {
            StorageChanged?.Invoke();
        }

        /// <summary>
        /// Pulses the hub entry for a block access (read/write). Maps the manager's controller id to a
        /// declared slot id by exact match then digit-stripped match (so <c>floppy0</c> lights <c>floppy</c>).
        /// </summary>
        /// <param name="controllerId">Controller that performed the access.</param>
        /// <param name="deviceNum">Unit within the controller.</param>
        /// <param name="isWrite">Whether the access was a write (unused for the pulse; colour is by category).</param>
        private void OnBlockActivity(string controllerId, int deviceNum, bool isWrite)
        {
            // The same drive as the last block, with the hub's indicators unchanged since: pulse
            // the lamps found then. Otherwise find them again (a lamp registered later is found).
            int version = DeviceActivity.Version;
            BlockLamps? lamps = _blockLamps;
            if (lamps == null || lamps.DeviceNum != deviceNum || lamps.Version != version
                || !string.Equals(lamps.ControllerId, controllerId, StringComparison.Ordinal))
            {
                string stripped = StripTrailingDigits(controllerId);
                DeviceActivityPulse? exact = DeviceActivity.FindPulse(controllerId + ":" + deviceNum);
                DeviceActivityPulse? slot = stripped.Length != controllerId.Length
                    ? DeviceActivity.FindPulse(stripped + ":" + deviceNum)
                    : null;
                lamps = new BlockLamps(controllerId, deviceNum, version, exact, slot);
                _blockLamps = lamps;
            }
            lamps.Exact?.Pulse();
            lamps.Slot?.Pulse();
        }

        /// <summary>
        /// Holds/releases the hub entry for a drive's motor level (a steady "in use" lamp).
        /// </summary>
        /// <param name="controllerId">Controller whose motor changed.</param>
        /// <param name="deviceNum">Unit within the controller.</param>
        /// <param name="active">Whether the motor is on.</param>
        private void OnDriveActiveChanged(string controllerId, int deviceNum, bool active)
        {
            DeviceActivity.SetActive(controllerId + ":" + deviceNum, active);
            string stripped = StripTrailingDigits(controllerId);
            if (stripped.Length != controllerId.Length)
            {
                DeviceActivity.SetActive(stripped + ":" + deviceNum, active);
            }
        }

        /// <summary>
        /// Registers one hub indicator per declared storage bay and per serial console port, so the
        /// host shows the machine's full drive + port complement immediately (before any I/O), and
        /// wires the console ports' byte events to the serial activity LEDs.
        /// </summary>
        /// <remarks>
        /// Called by the host at attach (when <see cref="IStorageMountable.GetStorageSlots"/> and the
        /// <see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost"/> ports are
        /// ready — the same point the UI enumerates slots). Guarded so it runs exactly once per machine
        /// (re-attach is a no-op): the port event subscriptions must not be added twice. Storage bays are
        /// <see cref="Activity.DeviceActivityMode.Pulse"/>; a device with a real motor (Apple II Disk II)
        /// drives its entry via <see cref="MachineStorageManager.SetDriveActive"/>, which pins the level
        /// on while the motor spins.
        /// </remarks>
        public void InitializeActivity()
        {
            if (_activityInitialized)
            {
                return;
            }

            _activityInitialized = true;

            // Storage bays — one indicator per (slot, unit), skipping cartridge slots (no I/O activity).
            if (this is IStorageMountable mountable)
            {
                System.Collections.Generic.IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
                for (int s = 0; s < slots.Count; s++)
                {
                    StorageSlotDescriptor slot = slots[s];
                    if (slot.MediaCategory == RetroCore.Abstractions.Machines.MachineMediaType.Cartridges)
                    {
                        continue;
                    }

                    Activity.DeviceActivityCategory category = MapMediaCategory(slot.MediaCategory);
                    for (int unit = 0; unit < slot.MaxUnits; unit++)
                    {
                        DeviceActivity.Register(slot.SlotId + ":" + unit, slot.LabelForUnit(unit), slot.SlotId, category, Activity.DeviceActivityMode.Pulse);
                    }
                }
            }

            // Serial console ports — a TX and an RX indicator per port (grouped per port), driven by the
            // console port's own byte events. The port IS the central character-device choke point, so
            // there is no separate character manager: TX = the chip-side OnByteOutput, RX = the
            // host-side OnByteInput (via the optional IConsoleInputActivity surface).
            if (this is RetroCore.Abstractions.Machines.Console.IConsoleHost consoleHost)
            {
                WireConsoleActivity(consoleHost);
            }
        }

        /// <summary>
        /// Reads the machine's console ports again after the machine changed WHICH ports it has
        /// (a PC/AT whose number of serial ports was set from 2 to 4).
        /// </summary>
        /// <remarks>
        /// <para>A port that is still there keeps its history buffer, its activity lights and the
        /// transports attached to it. A new port is wrapped, registered as a character device and
        /// given lights; a port that went away is unregistered, which detaches its transports.</para>
        /// <para>No-op before <see cref="InitializeActivity"/> has run: that call reads the ports
        /// the first time. A host that shows the ports (terminal tabs) reads
        /// <see cref="ConsolePorts"/> again after applying machine options.</para>
        /// </remarks>
        protected void RefreshConsolePorts()
        {
            if (!_activityInitialized) return;
            if (this is RetroCore.Abstractions.Machines.Console.IConsoleHost consoleHost)
            {
                WireConsoleActivity(consoleHost);
            }
        }

        /// <summary>
        /// Registers serial TX/RX indicators for each console port and subscribes the port's byte
        /// events to pulse them. One section ("group") per port keeps a port's TX+RX adjacent.
        /// </summary>
        /// <remarks>
        /// Runs again from <see cref="RefreshConsolePorts"/>: a port already wrapped (matched by
        /// name) is kept as it is, so its history, lights and transports survive.
        /// </remarks>
        /// <param name="consoleHost">The machine's console-host surface.</param>
        private void WireConsoleActivity(RetroCore.Abstractions.Machines.Console.IConsoleHost consoleHost)
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.Console.IMachineConsole> rawPorts = consoleHost.Consoles;
            RetroCore.Abstractions.Machines.Console.IMachineConsole[] previous = _consolePorts;

            // THE single place TX history is installed. Machines expose raw chip-side
            // ports and stay pure; retention is a host concern, so it is applied here
            // once for every IConsoleHost machine rather than hand-wired per machine.
            // A late `console.show` replays this ring into its brand-new renderer,
            // which is what makes scrollback survive a mid-session attach.
            _consolePorts = new RetroCore.Abstractions.Machines.Console.IMachineConsole[rawPorts.Count];
            _primaryConsolePort = null;

            for (int p = 0; p < rawPorts.Count; p++)
            {
                RetroCore.Abstractions.Machines.Console.IMachineConsole rawPort = rawPorts[p];

                // A port wired on an earlier pass keeps its wrapper (and so its history and the
                // event subscriptions below, which must not be made twice).
                RetroCore.Abstractions.Machines.Console.IMachineConsole? kept = FindConsolePort(previous, rawPort.Name);

                // The machine built a new port under the old name (the S/370 builds its device
                // list again from --args or its settings): the kept wrapper is pointed at the new
                // port, so what the guest prints still reaches the renderer and transports on it.
                if (kept is Console.HistoryBufferedConsole keptWrapper && !object.ReferenceEquals(keptWrapper.Inner, rawPort))
                {
                    keptWrapper.Retarget(rawPort);
                }

                if (kept != null)
                {
                    _consolePorts[p] = kept;
                    if (object.ReferenceEquals(rawPort, consoleHost.PrimaryConsole)) _primaryConsolePort = kept;
                    continue;
                }

                // Don't double-wrap: a port that already retains history (a machine
                // that legitimately supplies its own IConsoleHistory implementation)
                // is published as-is rather than given a second, redundant ring.
                RetroCore.Abstractions.Machines.Console.IMachineConsole port =
                    rawPort is RetroCore.Abstractions.Machines.Console.IConsoleHistory
                        ? rawPort
                        : new Console.HistoryBufferedConsole(rawPort);

                _consolePorts[p] = port;

                // The primary port keeps its identity through the wrapping.
                if (object.ReferenceEquals(rawPort, consoleHost.PrimaryConsole)) _primaryConsolePort = port;

                // Expose the port as a character device so the host's console.* / Storage-window
                // equivalent can attach transports (TCP / modem / file / serial) to it uniformly.
                // The BUFFERED port is registered — transports and renderers must see the same
                // object the rest of the framework hands out.
                CharacterDevices.RegisterDevice(port);

                string portId = port.Name;
                string txId = portId + ":tx";
                string rxId = portId + ":rx";

                DeviceActivity.Register(txId, portId + " TX", portId, Activity.DeviceActivityCategory.SerialTransmit, Activity.DeviceActivityMode.Pulse);
                DeviceActivity.Register(rxId, portId + " RX", portId, Activity.DeviceActivityCategory.SerialReceive, Activity.DeviceActivityMode.Pulse);

                // TX: the chip emitted a byte on this port.
                port.OnByteOutput += _ => DeviceActivity.Pulse(txId);

                // RX: the host delivered a byte into this port (optional surface — only serial ports
                // that opt in raise it). Feature-detect so non-serial / legacy ports are unaffected.
                if (port is RetroCore.Abstractions.Machines.Console.IConsoleInputActivity inputActivity)
                {
                    inputActivity.OnByteInput += _ => DeviceActivity.Pulse(rxId);
                }
            }

            // A port of the previous pass that the machine no longer lists is gone: unregistering
            // it detaches its transports, and its lights go with it.
            for (int p = 0; p < previous.Length; p++)
            {
                string name = previous[p].Name;
                if (FindConsolePort(_consolePorts, name) != null) continue;
                CharacterDevices.UnregisterDevice(name);
                DeviceActivity.Unregister(name + ":tx");
                DeviceActivity.Unregister(name + ":rx");
            }

            // Fallback: a machine whose PrimaryConsole is not one of the objects in
            // its own Consoles list (shouldn't happen, but the interface permits it).
            if (_primaryConsolePort == null && _consolePorts.Length > 0) _primaryConsolePort = _consolePorts[0];
        }

        /// <summary>
        /// Finds a port by name (case-insensitive) in a list of wired ports.
        /// </summary>
        /// <param name="ports">The wired ports.</param>
        /// <param name="name">The port name.</param>
        /// <returns>The port, or <see langword="null"/> when none has that name.</returns>
        private static RetroCore.Abstractions.Machines.Console.IMachineConsole? FindConsolePort(
            RetroCore.Abstractions.Machines.Console.IMachineConsole[] ports, string name)
        {
            for (int i = 0; i < ports.Length; i++)
            {
                if (ports[i] != null && string.Equals(ports[i].Name, name, System.StringComparison.OrdinalIgnoreCase)) return ports[i];
            }
            return null;
        }

        /// <summary>
        /// Maps a media category to the activity-LED category (colour + grouping).
        /// </summary>
        /// <param name="media">The slot's media category.</param>
        /// <returns>The matching <see cref="Activity.DeviceActivityCategory"/>.</returns>
        private static Activity.DeviceActivityCategory MapMediaCategory(RetroCore.Abstractions.Machines.MachineMediaType media)
        {
            switch (media)
            {
                case RetroCore.Abstractions.Machines.MachineMediaType.HardDisks:
                case RetroCore.Abstractions.Machines.MachineMediaType.OpticalDisks:
                    return Activity.DeviceActivityCategory.HardDisk;
                case RetroCore.Abstractions.Machines.MachineMediaType.Tapes:
                    return Activity.DeviceActivityCategory.Tape;
                case RetroCore.Abstractions.Machines.MachineMediaType.Disks:
                    return Activity.DeviceActivityCategory.Floppy;
                default:
                    return Activity.DeviceActivityCategory.Other;
            }
        }

        /// <summary>
        /// Returns the input with any trailing decimal digits removed (e.g. <c>"floppy0"</c> → <c>"floppy"</c>),
        /// used to map a controller id to its declared storage slot id.
        /// </summary>
        /// <param name="value">The controller id.</param>
        /// <returns>The id without trailing digits.</returns>
        private static string StripTrailingDigits(string value)
        {
            int end = value.Length;
            while (end > 0 && value[end - 1] >= '0' && value[end - 1] <= '9')
            {
                end--;
            }

            return end == value.Length ? value : value.Substring(0, end);
        }

        /// <summary>
        /// Clamps a speed setting to the range every host offers.
        /// </summary>
        /// <param name="percent">
        /// The wanted speed, in percent of the rated clock.
        /// </param>
        /// <returns>
        /// <paramref name="percent"/> held between <see cref="MinSpeedPercent"/> and <see cref="MaxSpeedPercent"/>.
        /// </returns>
        public static int ClampSpeedPercent(int percent)
        {
            if (percent < MinSpeedPercent) return MinSpeedPercent;
            if (percent > MaxSpeedPercent) return MaxSpeedPercent;
            return percent;
        }

        /// <summary>
        /// Sets how fast the machine's own CPU throttle lets it run.
        /// </summary>
        /// <param name="factor">
        /// Multiple of the rated clock: 1.0 for 100 %, 2.0 for 200 %. Zero or below is taken as 1.0.
        /// </param>
        /// <param name="fullSpeed">
        /// <see langword="true"/> to switch the throttle off, so nothing holds the CPU back.
        /// </param>
        /// <remarks>
        /// <para>
        /// Many machines hold their own clock: their run loop calls <c>DelayClockSpeedTicks</c>,
        /// which sleeps so the CPU does not get ahead of <c>ClockSpeed</c>. The host's run loop
        /// can hold the speed instead (<see cref="SetHostPaces"/>). The throttle has to follow the
        /// speed setting, or a 200 % setting or full speed changes nothing when it is on. The host
        /// calls this whenever the setting changes and when a machine is attached.
        /// </para>
        /// <para>
        /// The base applies it to <see cref="Cpu"/>. A machine with a second CPU that has its own
        /// throttle (the C128's Z80) overrides this and applies it to that one too.
        /// </para>
        /// </remarks>
        public virtual void ApplyRunSpeed(double factor, bool fullSpeed)
        {
            RunSpeedFactor = factor > 0.0 ? factor : 1.0;
            RunFullSpeed = fullSpeed;
            ApplyRunSpeedTo(Cpu);

            // The chips make samples for the machine's time; the mixer makes them fit the device's.
            // At full speed the speed is not known, and the mixer drops what is too much.
            if (this is IAudioMachine audio)
            {
                audio.Mixer?.SetRunSpeed(RunSpeedFactor);
            }
        }

        /// <summary>
        /// Says who holds the machine's speed: the program that runs it, or the machine itself.
        /// </summary>
        /// <param name="hostPaces">
        /// <see langword="true"/> when the caller waits between its calls of <see cref="Run"/> so the
        /// machine keeps its rated clock; <see langword="false"/> to let the machine wait by itself.
        /// </param>
        /// <remarks>
        /// The engine sets it while a machine is attached. A program that calls <see cref="Run"/> in a
        /// plain loop leaves it off, and the machine's own throttle keeps the speed. It goes through
        /// <see cref="ApplyRunSpeed"/>, so a machine with a second CPU covers that one too.
        /// </remarks>
        public void SetHostPaces(bool hostPaces)
        {
            HostPaces = hostPaces;
            ApplyRunSpeed(RunSpeedFactor, RunFullSpeed);
        }

        /// <summary>
        /// Soft (warm) reset: pulse the CPU reset line and reseat peripherals, but PRESERVE RAM —
        /// the equivalent of the machine's RESET button.
        /// </summary>
        /// <remarks>
        /// Because RAM is kept, firmware that distinguishes a warm restart from a cold power-on (via a
        /// warm-start flag in RAM) takes its warm path — which on some machines skips cartridge/DOS
        /// detection. Use <see cref="ColdReset"/> when the firmware must do a full power-on init (for
        /// example after inserting a cartridge).
        /// </remarks>
        public abstract void Reset();

        /// <summary>
        /// Hard (cold) reset: a full power-cycle. Clears volatile RAM so firmware runs its complete
        /// power-on initialisation, then performs the same reset as <see cref="Reset"/>.
        /// </summary>
        /// <remarks>
        /// The default implementation simply calls <see cref="Reset"/> — adequate for machines whose
        /// warm and cold boot are identical. Machines whose firmware behaves differently on a cold
        /// start (cartridge autostart / DOS probe that only runs at power-on) override this to clear
        /// RAM first.
        /// </remarks>
        public virtual void ColdReset()
        {
            // A real power-cycle starts with blank RAM. Zero every writable region on the bus
            // FIRST so the firmware runs its full power-on path against clean memory and a
            // RAM-resident program (and any RESET/NMI hook it left behind) cannot resume.
            // ROM is left untouched. Soft Reset() deliberately does NOT do this — RAM persists.
            Bus.ClearVolatileMemory();
            Reset();
        }

        /// <summary>
        /// Gets or sets the scheduler tick at which <see cref="Run"/> ends, also in the middle of an
        /// instruction that can stand still between two repetitions. <see cref="NoRunEnd"/> for none.
        /// </summary>
        /// <remarks>
        /// <see cref="Run"/> counts instructions. That says little about time on a processor with
        /// repeated string instructions: on the PC/AT 286 one of them takes up to 44 ms (measured in
        /// its BIOS memory test), against 17 ms for a whole picture. The host sets this before a run
        /// and takes it away after it. A machine whose instructions are all short need not look at it.
        /// </remarks>
        public long RunEndTick { get; set; } = NoRunEnd;

        /// <summary>
        /// The value of <see cref="RunEndTick"/> that ends no run.
        /// </summary>
        public const long NoRunEnd = long.MaxValue;

        /// <summary>
        /// Run the CPU for up to <paramref name="maxInstructions"/> instructions, or
        /// until something sets <see cref="StopRequested"/> (e.g., <see cref="Stop"/>
        /// called from another thread, or the CPU halts). Returns the number of
        /// instructions actually executed.
        ///
        /// Concrete machines MUST implement this themselves — the base does not
        /// provide a default loop, because a default loop would have to call a
        /// virtual <c>ExecuteOne</c> on every iteration and that is explicitly
        /// forbidden by PACKAGE-STANDARD.md §6.9.
        /// </summary>
        public abstract long Run(int maxInstructions);

        /// <summary>
        /// Ring the machine's wake bell (<see cref="Scheduler.DeviceScheduler.Bell"/>): a machine
        /// thread asleep in an idle wait inside <see cref="Run"/> wakes at once and the slice ends.
        /// Any thread. A host calls it when it needs the machine thread, before it waits for the
        /// slice to end (a command for the machine, a pause); <see cref="Stop"/> calls it. Does
        /// nothing for a machine without a scheduler, or one that never sleeps inside Run.
        /// </summary>
        public void WakeMachineThread()
        {
            DeviceScheduler?.Bell.Ring();
        }

        /// <summary>
        /// Cooperatively request the current or next <see cref="Run"/> call to stop.
        /// Safe to call from any thread. No-op if the machine is not running.
        /// </summary>
        public virtual void Stop()
        {
            StopRequested = true;

            // A machine thread asleep in an idle wait wakes at once to see the request.
            WakeMachineThread();

            // Persist battery-backed memory (PRAM / NVRAM / CMOS) on an orderly stop, like the coin
            // cell keeping it alive when a real machine powers off. No-op (and no file write) when the
            // machine registered none or none changed. Hosts that exit without calling Stop() should
            // call SaveNonVolatileMemory() directly on their shutdown path.
            SaveNonVolatileMemory();
        }

        /// <summary>
        /// Takes every medium out of the machine's drives and closes the image files it holds, as
        /// when a real machine is switched off and its disks are taken out. Called by the host when
        /// it lets the machine go; the machine must not be running.
        /// </summary>
        /// <returns>The number of drives that were emptied.</returns>
        /// <remarks>
        /// <para>Every registered slot's units are ejected through the machine's own eject
        /// handler (so a drive that keeps its own file, or buffers writes, closes and writes it the
        /// way an eject does), then anything still held by <see cref="StorageManager"/> is
        /// closed. Before 2026-11-18 nothing did this: <c>machine.stop</c> left the image file open
        /// until the program ended, so it could not be deleted or replaced.</para>
        /// <para>A machine that holds files some other way overrides this and calls the base.</para>
        /// </remarks>
        public virtual int ReleaseMedia()
        {
            int emptied = 0;
            IReadOnlyList<StorageSlotDescriptor> slots = Storage.GetSlots();
            for (int s = 0; s < slots.Count; s++)
            {
                StorageSlotDescriptor slot = slots[s];
                for (int unit = 0; unit < slot.MaxUnits; unit++)
                {
                    if (Storage.IsMounted(slot.SlotId, unit) && Storage.Unmount(slot.SlotId, unit))
                    {
                        emptied++;
                    }
                }
            }
            emptied += StorageManager.UnmountEverything();
            return emptied;
        }

        /// <summary>
        /// Gives back what the machine has taken from the host computer: its network lines, as when
        /// the cables are pulled out, and threads of its own. Called by the host when it lets the
        /// machine go; the machine must not be running. Without it a port stays taken until the
        /// program ends, and the next machine cannot have it.
        /// </summary>
        /// <remarks>
        /// The base closes the network cards' connections (<see cref="Ethernet"/>). A machine with
        /// other lines to the host, or with threads, overrides this and calls the base.
        /// </remarks>
        public virtual void ReleaseHostResources()
        {
            Ethernet.CloseAll();
        }

        /// <summary>
        /// Attempt to load <paramref name="path"/> in a machine-specific way.
        /// Called by runners when the user drops a file onto the window, runs
        /// <c>machine.load PATH</c>, or similar. The base implementation
        /// returns <see langword="false"/> — concrete machines override to
        /// handle formats they know about (cart/tape/floppy/ROM/binary),
        /// inspecting <paramref name="path"/>'s extension internally.
        ///
        /// <para>When this returns <see langword="false"/>, <c>machine.load</c>
        /// reports that the machine does not load that kind of file. A dropped
        /// file instead falls back to reading the file as text and typing each character through
        /// the machine's keyboard path (matrix queue for scanned keyboards;
        /// latch drip-feed for ASCII-latch machines). The runner is expected
        /// to reject obviously-binary files in that fallback so a machine
        /// that doesn't override this method still behaves reasonably when
        /// a user drops a ROM on it.</para>
        /// </summary>
        /// <param name="path">Absolute path to the file.</param>
        /// <returns><see langword="true"/> when the machine consumed the file; <see langword="false"/> to fall through to text-paste.</returns>
        public virtual bool TryLoadFile(string path)
        {
            return false;
        }

        /// <summary>
        /// Loads a file as <see cref="TryLoadFile(string)"/> does, and hands on what the machine has to say to the
        /// user about a file it took.
        /// </summary>
        /// <remarks>
        /// <c>machine.load</c> and a file dropped on the command line program call this one and show the note. A
        /// machine with nothing to say needs to do nothing: this calls <see cref="TryLoadFile(string)"/> and gives an
        /// empty note. A machine that can take a file and still must warn about it (a saved game that is loaded
        /// without an add-on it was saved with) overrides this, and has <see cref="TryLoadFile(string)"/> call it.
        /// </remarks>
        /// <param name="path">
        /// Absolute path to the file.
        /// </param>
        /// <param name="note">
        /// One or more whole sentences for the user about the file that was taken; empty when there is nothing to
        /// say, and always empty when the file was not taken.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the machine took the file.
        /// </returns>
        public virtual bool TryLoadFile(string path, out string note)
        {
            note = string.Empty;
            return TryLoadFile(path);
        }

        // ── Protected helpers for concrete machines ────────────────────────

        /// <summary>
        /// Call at the top of a concrete <see cref="Run"/> to clear the stop flag and
        /// mark the machine <see cref="MachineRunState.Running"/>. Fires
        /// <see cref="OnRunStateChanged"/> when this is a real state change.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The CPU was asked for accurate timing and has no clock (<see cref="CpuBase.PrepareToRun"/>).
        /// </exception>
        protected void EnterRunning()
        {
            Cpu.PrepareToRun();
            StopRequested = false;
            TransitionTo(MachineRunState.Running, null);
        }

        /// <summary>
        /// Call when <see cref="Run"/> exits normally to mark the machine
        /// <see cref="MachineRunState.Stopped"/>. Fires
        /// <see cref="OnRunStateChanged"/> when this is a real state change.
        /// </summary>
        protected void EnterStopped()
        {
            TransitionTo(MachineRunState.Stopped, null);
        }

        /// <summary>
        /// Call when the CPU reached a halt condition (HLT instruction, unrecoverable
        /// fault, BDOS terminate). Distinct from Stopped — a halted machine needs
        /// <see cref="Reset"/> to resume. Fires <see cref="OnRunStateChanged"/>
        /// with the supplied <paramref name="reason"/> so hosts can surface a
        /// meaningful explanation in the Cli.
        /// </summary>
        /// <param name="reason">Human-readable cause (e.g. <c>"BDOS function 0 (P_TERMCPM)"</c>, <c>"HLT"</c>, <c>"Bus error during boot"</c>). Optional; pass <c>null</c> when no specific reason is available.</param>
        protected void EnterHalted(string? reason = null)
        {
            TransitionTo(MachineRunState.Halted, reason);
        }

        /// <summary>
        /// Gets a value indicating whether the CPU has stopped in a way a debugger should treat as a
        /// break (the host then parks the run loop, as for a breakpoint).
        /// </summary>
        /// <remarks>
        /// By default any of the PAUSED, STOP, HALT or CRASHED stop modes. A machine whose CPU has a
        /// stopped state that is part of normal operation overrides this: the System/370's stopped
        /// state (power-on, CPU reset, the LOAD key's reset) is an operator state in which the
        /// channels and devices go on and the operator keys work (GA22-7000-4 "Stopped State").
        /// Parking the run loop there stopped every IPL in the window app (TK5, 2026-12-02).
        /// </remarks>
        public virtual bool IsCpuAtDebugStop =>
            (Cpu.StopMode & (CPU.Base.StopMode.PAUSED | CPU.Base.StopMode.STOP | CPU.Base.StopMode.HALT | CPU.Base.StopMode.CRASHED)) != 0;

        /// <summary>
        /// Call when <see cref="Run"/> ends because the CPU's stop mode is set. A stop that is only
        /// the debugger's pause (a breakpoint, a register watch or the pause button) marks the
        /// machine <see cref="MachineRunState.Paused"/>; any other stop (a halt, a crash, a wait
        /// for an interrupt) marks it <see cref="MachineRunState.Halted"/>.
        /// </summary>
        /// <remarks>
        /// The host does not run a Halted machine again until it is reset. Until 2026-11-10 every
        /// machine marked a breakpoint stop Halted too, so the debugger's continue cleared the
        /// CPU's stop mode but the host never ran the machine again: the CPU stood still at the
        /// breakpoint while the debugger said it was running.
        /// </remarks>
        /// <param name="mode">
        /// The CPU's stop mode when the run ended.
        /// </param>
        /// <param name="reason">
        /// Why the CPU stopped, or null.
        /// </param>
        protected void EnterStoppedByCpu(CPU.Base.StopMode mode, string? reason = null)
        {
            if (mode == CPU.Base.StopMode.PAUSED)
            {
                EnterPaused(reason);
            }
            else
            {
                EnterHalted(reason);
            }
        }

        /// <summary>
        /// Asked at the start of <see cref="Run"/>: true while a debugger holds a processor of this machine. Then not one
        /// instruction may run, whoever asks for it, until the debugger lets the processor go.
        /// </summary>
        /// <param name="cpu">
        /// The processor.
        /// </param>
        /// <returns>
        /// True when the run has to end before it begins. The machine is <see cref="MachineRunState.Paused"/> then.
        /// </returns>
        protected bool IsHeldByDebugger(CPU.Base.CpuBase cpu)
        {
            if (cpu.StopMode != CPU.Base.StopMode.PAUSED) return false;
            EnterPaused(cpu.LastStopReason);
            return true;
        }

        /// <summary>
        /// Call when execution was paused by a debugger or similar external actor.
        /// Distinct from Stopped (user pause) / Halted (CPU fault). Fires
        /// <see cref="OnRunStateChanged"/> when this is a real state change.
        /// </summary>
        /// <param name="reason">Optional reason (e.g. <c>"Breakpoint at 0x1234"</c>).</param>
        protected void EnterPaused(string? reason = null)
        {
            TransitionTo(MachineRunState.Paused, reason);
        }

        private void TransitionTo(MachineRunState next, string? reason)
        {
            MachineRunState prev = RunState;
            if (prev == next) return;
            RunState = next;
            // _runStarted tracks RunState == Running. Updated here (the single
            // state-mutation point) so Stopped/Halted/Paused all reset uniformly.
            // Order: RunState before the signal so a thread woken by the signal
            // sees the new RunState; signal before OnRunStateChanged so event
            // handlers cannot observe a stale signal state.
            if (next == MachineRunState.Running) _runStarted.Set();
            else _runStarted.Reset();
            OnRunStateChanged?.Invoke(prev, next, reason);
        }

        /// <summary>
        /// Block until this machine enters <see cref="MachineRunState.Running"/>,
        /// or <paramref name="timeout"/> elapses.
        /// </summary>
        /// <remarks>
        /// Deterministic alternative to polling <see cref="RunState"/>.
        /// Reset whenever the machine leaves Running, so the same machine can be
        /// waited on across many run/stop cycles without re-arming. Typical use:
        /// a stopper thread that wants to call <see cref="Stop"/> only AFTER
        /// <see cref="Run"/> is provably iterating its loop.
        /// </remarks>
        /// <param name="timeout">Maximum time to wait.</param>
        /// <returns><see langword="true"/> when the signal fired; <see langword="false"/> on timeout.</returns>
        public bool WaitForRunStarted(System.TimeSpan timeout) => _runStarted.Wait(timeout);

        /// <summary>
        /// Resolve the <see cref="MachineAttribute"/> attached to the concrete
        /// machine type, or null when none is present. Convenience wrapper over
        /// <see cref="Attribute.GetCustomAttribute(System.Reflection.MemberInfo, Type)"/>.
        /// </summary>
        public MachineAttribute? GetDescription()
        {
            return (MachineAttribute?)Attribute.GetCustomAttribute(
                GetType(), typeof(MachineAttribute));
        }

        // The key hints this machine set for itself in its set-up code; null = it set none, so
        // the list written in its [Machine] metadata holds.
        private string[]? _keyHints;

        /// <summary>
        /// The keys on the PC keyboard that do something special on this machine as it was built:
        /// the list its set-up code set (<see cref="SetKeyHints"/>), otherwise the list written in
        /// its metadata (<see cref="MachineAttribute.KeyHints"/>). A host shows these in its
        /// window title and message area.
        /// </summary>
        public IReadOnlyList<string> KeyHints
        {
            get
            {
                if (_keyHints != null) return _keyHints;
                return GetDescription()?.KeyHints ?? Array.Empty<string>();
            }
        }

        /// <summary>
        /// Replaces this machine's key hints, for a machine built in a way where the list in its
        /// metadata is not true (a Sun with only a serial console has no Sun keyboard, so its
        /// abort key does nothing). Call it from the machine's set-up code.
        /// </summary>
        /// <param name="hints">
        /// The hints that hold for this machine, most important first; none to show no hints.
        /// </param>
        protected void SetKeyHints(params string[] hints)
        {
            _keyHints = hints ?? Array.Empty<string>();
        }

        /// <summary>
        /// Resolve every <see cref="MediaDirectoryAttribute"/> attached to the
        /// concrete machine type as runtime <see cref="MachineMediaInfo"/> records.
        /// Host front-ends use this to know which subdirectories the machine expects
        /// (Disks, HardDisks, Cartridges, Programs, …) without having to instantiate
        /// the machine.  Duplicate media types are de-duplicated — the first
        /// declaration for each <see cref="MachineMediaType"/> wins.
        /// </summary>
        public IReadOnlyList<MachineMediaInfo> GetMediaDirectories()
        {
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(GetType());
            List<MachineMediaInfo> result = new List<MachineMediaInfo>(attrs.Length);
            HashSet<MachineMediaType> seen = new HashSet<MachineMediaType>();
            for (int i = 0; i < attrs.Length; i++)
            {
                MediaDirectoryAttribute md = attrs[i];
                if (!seen.Add(md.MediaType)) continue;
                result.Add(new MachineMediaInfo(md.MediaType, md.SubPath, md.Description));
            }
            return result;
        }

        #region ROM resolution report

        // Per-slot ROM resolution result, populated by the concrete machine in
        // its constructor via SetRomReport(RomManager.Resolve(...)). The host
        // reads this AFTER construction to tell the user which ROMs are present,
        // missing, or wrong — and to refuse to start when a Required slot is
        // unsatisfied. Empty until the machine resolves its ROMs (machines with
        // embedded / no external ROMs simply never call SetRomReport).
        private IReadOnlyList<RomSlotResult> _romReport = Array.Empty<RomSlotResult>();

        /// <summary>
        /// The result of resolving this machine's declared <c>[MachineRom]</c>
        /// slots. Empty for machines that do not use the generic ROM resolver.
        /// Populated by the concrete machine during construction.
        /// </summary>
        public IReadOnlyList<RomSlotResult> RomReport => _romReport;

        /// <summary>
        /// True when at least one <c>Required</c> ROM slot could not be satisfied
        /// (missing file, size / checksum mismatch, or read error). The host uses
        /// this as the gate: a machine with a missing required ROM cannot boot and
        /// the user must supply the file (or an override) before starting.
        /// </summary>
        public bool HasMissingRequiredRoms
        {
            get
            {
                for (int i = 0; i < _romReport.Count; i++)
                {
                    if (_romReport[i].IsCritical) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Store the ROM resolution report produced by
        /// <see cref="RomManager.Resolve(System.Type,System.Collections.Generic.IReadOnlyDictionary{string,string},string)"/>.
        /// Logs a clear error for every unsatisfied required slot so the cause is
        /// visible in the trace even before the host renders the report. Does NOT
        /// halt — surfacing the critical condition is the host's job (see
        /// <see cref="HasMissingRequiredRoms"/>), which keeps the construct-then-
        /// load-ROM and override paths working.
        /// </summary>
        /// <param name="report">Per-slot results, typically from <see cref="RomManager.Resolve(System.Type,System.Collections.Generic.IReadOnlyDictionary{string,string},string)"/>.</param>
        protected void SetRomReport(IReadOnlyList<RomSlotResult> report)
        {
            _romReport = report ?? Array.Empty<RomSlotResult>();
            for (int i = 0; i < _romReport.Count; i++)
            {
                RomSlotResult r = _romReport[i];
                if (r.IsCritical)
                {
                    Logger.Log(
                        $"[{GetType().Name}] CRITICAL: required ROM slot '{r.Slot}' unavailable — {r.Message}",
                        Logger.LogLevel.Error);
                }
            }
        }

        #endregion

        #region Battery-backed memory persistence (PRAM / NVRAM / CMOS)

        /// <summary>
        /// Subfolder of the machine home where battery-backed memory images are stored, alongside the
        /// machine's <c>ROMs</c> and <c>Media</c> folders.
        /// </summary>
        private const string NvramSubfolder = "Nvram";

        /// <summary>
        /// Optional override for the directory holding this machine's battery-backed memory files.
        /// When null (the default) the framework resolves
        /// <c>&lt;machine-home&gt;/Nvram</c> from the machine's <see cref="MachineAttribute.FolderName"/>.
        /// Tests and embedded hosts set this to redirect persistence to a scratch directory.
        /// </summary>
        public string? NvramDirectoryOverride { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether machines in this process run with no coin cell:
        /// a machine without its own <see cref="NvramDirectoryOverride"/> neither restores nor saves
        /// its battery-backed memory. False (the default) keeps it in the machine home.
        /// </summary>
        /// <remarks>
        /// For test projects. A machine restores its saved memory in its constructor, before a test
        /// can set <see cref="NvramDirectoryOverride"/> on it, so a test assembly that builds
        /// machines sets this once for the whole run. Without it a test boot reads the user's saved
        /// settings (and so behaves differently on every computer) and writes over them; and with
        /// one shared folder instead, each test would start from whatever the test before it saved.
        /// A test of the saving sets the machine's own folder and calls
        /// <see cref="LoadNonVolatileMemory"/> again. The app never sets it.
        /// </remarks>
        public static bool NoBatteryInThisProcess { get; set; }

        /// <summary>
        /// Says which folder a machine's battery-backed memory files live in, when the program
        /// keeps them somewhere other than the machine home's <c>Nvram</c> folder.
        /// </summary>
        /// <param name="machine">
        /// The machine asking, still being built when it asks from its constructor; its
        /// <c>[Machine]</c> attribute (<see cref="GetDescription"/>) names its folder and model.
        /// </param>
        /// <returns>
        /// The folder, or null for the normal place (the machine home's <c>Nvram</c> folder).
        /// </returns>
        public delegate string? NvramDirectoryResolver(MachineBase machine);

        /// <summary>
        /// Gets or sets the program's answer to where battery-backed memory files live, or null
        /// (the default) for the machine home's <c>Nvram</c> folder.
        /// </summary>
        /// <remarks>
        /// <para>Set by a program that keeps machine setups (2026-11-18, see
        /// <c>src/docs/architecture/machine-setups-design.md</c>): every setup has its
        /// own BIOS settings and network card address, so the files of the setup in use are read
        /// from and written to that setup's folder. It is asked by the same code that otherwise
        /// uses the machine home, so a machine restores its settings in its constructor from the
        /// right folder and no machine or chip changes. A machine's own
        /// <see cref="NvramDirectoryOverride"/> still wins, and
        /// <see cref="NoBatteryInThisProcess"/> still means no files at all.</para>
        /// </remarks>
        public static NvramDirectoryResolver? NvramDirectoryForProgram { get; set; }

        /// <summary>
        /// Debounce window for periodic autosave, in whatever tick unit the machine feeds to
        /// <see cref="ServiceNonVolatileMemory"/> (typically executed CPU instructions). While a
        /// region stays dirty the framework waits this many ticks, then writes the image ONCE —
        /// coalescing a burst of writes (e.g. a control-panel change touching many bytes) into a
        /// single flash write rather than saving on every byte. A value of 0 disables periodic
        /// autosave (the image is then only written on <see cref="Stop"/> or an explicit
        /// <see cref="SaveNonVolatileMemory"/>). Default is ~25 million ≈ one second of emulated time
        /// for a 25 MHz machine feeding instruction counts; a machine with a scheduler never waits
        /// longer than one second of its own time, however slow its CPU is.
        /// </summary>
        public long NvramAutoSaveTickInterval { get; set; } = 25_000_000;

        /// <summary>
        /// Drive the periodic autosave. A concrete machine calls this from its <see cref="Run"/> loop
        /// ONCE per executed batch (not per instruction — this is off the CPU hot path), passing the
        /// number of ticks (typically instructions) that elapsed.
        /// </summary>
        /// <remarks>
        /// The elapsed ticks accumulate; only once per <see cref="NvramAutoSaveTickInterval"/>, or once
        /// per second of the scheduler's time when that comes first, does the
        /// framework actually check the regions. On that check it autosaves <b>only the dirty regions</b>
        /// and clears their dirty flag (via <see cref="SaveNonVolatileMemory"/>), so a burst of writes
        /// between two checks collapses into a single flash write and the image is never written
        /// per-byte. No-op when periodic autosave is disabled or nothing has changed.
        /// </remarks>
        /// <param name="ticksElapsed">Ticks (e.g. CPU instructions) executed since the last call.</param>
        /// <returns>The number of dirty regions written to disk on this call (0 when not due / none dirty).</returns>
        public int ServiceNonVolatileMemory(long ticksElapsed)
        {
            if (NvramAutoSaveTickInterval <= 0) return 0;          // periodic autosave disabled

            if (ticksElapsed > 0) _nvramTicksSinceAutoSave += ticksElapsed;
            // A slow machine needs far longer than a second for the default interval: a 1 MHz board
            // over 25 seconds. A program killed in that time would lose the change, so the machine's
            // own time counts too. It starts at zero again at power-on, which is earlier, not later.
            long now = DeviceScheduler?.CurrentTime.Nanoseconds ?? 0;
            if (now < _nvramCheckedAt) _nvramCheckedAt = now;
            if (_nvramTicksSinceAutoSave < NvramAutoSaveTickInterval
                && now - _nvramCheckedAt < NvramAutoSaveNanoseconds) return 0; // not time to check yet

            _nvramTicksSinceAutoSave = 0;
            _nvramCheckedAt = now;

            // Autosave ONLY dirty regions, then clear their dirty flag — SaveNonVolatileMemory(force:false)
            // skips clean regions (no I/O) and calls ClearNvramDirty() on each one it writes.
            return SaveNonVolatileMemory();
        }

        /// <summary>
        /// Register a battery-backed memory region (Mac PRAM, Sun/Mostek NVRAM, PC CMOS, ...) for
        /// transparent persistence. Concrete machines call this in their constructor for each chip
        /// that holds non-volatile state, then call <see cref="LoadNonVolatileMemory"/> once after all
        /// chips are wired so the saved contents are restored before the first boot.
        /// </summary>
        /// <param name="memory">The non-volatile region to persist.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="memory"/> is null.</exception>
        protected void RegisterNonVolatileMemory(IBatteryBackedMemory memory)
        {
            if (memory is null) throw new ArgumentNullException(nameof(memory));
            _nonVolatileMemories.Add(memory);
        }

        /// <summary>
        /// Every battery-backed memory region registered with <see cref="RegisterNonVolatileMemory"/>,
        /// in registration order.
        /// </summary>
        public IReadOnlyList<IBatteryBackedMemory> GetNonVolatileMemories() => _nonVolatileMemories;

        /// <summary>
        /// Clears the clock bits (<see cref="IBatteryBackedMemory.ClearClockBits"/>) in a saved image
        /// of the region whose file is <paramref name="fileName"/>, so a host can compare saved
        /// battery-backed settings with the running ones without the clock's own changes counting.
        /// </summary>
        /// <param name="fileName">The file name the region is saved under (no folder).</param>
        /// <param name="image">The image read from that file.</param>
        public void ClearNvramClockBits(string fileName, Span<byte> image)
        {
            for (int i = 0; i < _nonVolatileMemories.Count; i++)
            {
                IBatteryBackedMemory mem = _nonVolatileMemories[i];
                if (string.Equals(NvramFileName(mem.NvramId), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    mem.ClearClockBits(image);
                    return;
                }
            }
        }
        /// <summary>
        /// Restore every registered battery-backed memory from its file in the NVRAM directory. Safe
        /// to call when the directory or files do not yet exist (a first-ever boot just starts from the
        /// region's power-on contents). Loading does NOT mark a region dirty.
        /// </summary>
        /// <returns>The number of regions whose contents were restored from disk.</returns>
        /// <remarks>
        /// Concrete machines call this once in their constructor (after registering) for transparent
        /// auto-load from the machine home. It is public so a host or test can call it again after
        /// setting <see cref="NvramDirectoryOverride"/> to restore from a different directory.
        /// </remarks>
        public int LoadNonVolatileMemory()
        {
            if (_nonVolatileMemories.Count == 0) return 0;
            if (NoBatteryInThisProcess && string.IsNullOrEmpty(NvramDirectoryOverride)) return 0;

            string dir = ResolveNvramDirectory();
            int loaded = 0;
            for (int i = 0; i < _nonVolatileMemories.Count; i++)
            {
                IBatteryBackedMemory mem = _nonVolatileMemories[i];
                string path = Path.Combine(dir, NvramFileName(mem.NvramId));
                if (!File.Exists(path)) continue;
                try
                {
                    byte[] data = File.ReadAllBytes(path);
                    mem.LoadNvramSnapshot(data);
                    mem.ClearNvramDirty();
                    loaded++;
                    Logger.Log($"[MachineBase] Restored NVRAM '{mem.NvramId}' ({data.Length} bytes) from {path}", Logger.LogLevel.Device);
                }
                catch (IOException ex)
                {
                    // Surface, don't swallow: a corrupt/locked NVRAM file must not abort the boot, but
                    // the user needs to know their saved settings were not restored.
                    Logger.Log($"[MachineBase] Failed to restore NVRAM '{mem.NvramId}' from {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Logger.Log($"[MachineBase] No permission to read NVRAM '{mem.NvramId}' at {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            if (loaded > 0)
            {
                OnNonVolatileMemoryRestored();
            }
            return loaded;
        }

        /// <summary>
        /// Called by <see cref="LoadNonVolatileMemory"/> after it restored at least one region from
        /// its file, so a machine can act on contents that came from the coin cell rather than from
        /// its own defaults. Does nothing by default.
        /// </summary>
        protected virtual void OnNonVolatileMemoryRestored()
        {
        }

        /// <summary>
        /// Persist every registered battery-backed memory whose contents changed (or all of them when
        /// <paramref name="force"/> is true) to its file in the NVRAM directory. Called automatically on
        /// <see cref="Stop"/>; hosts that exit without stopping should call it on their shutdown path.
        /// </summary>
        /// <param name="force">When true, write every region regardless of its dirty flag.</param>
        /// <returns>The number of regions written to disk.</returns>
        public virtual int SaveNonVolatileMemory(bool force = false)
        {
            if (_nonVolatileMemories.Count == 0) return 0;
            if (NoBatteryInThisProcess && string.IsNullOrEmpty(NvramDirectoryOverride)) return 0;

            string dir = ResolveNvramDirectory();
            int saved = 0;
            for (int i = 0; i < _nonVolatileMemories.Count; i++)
            {
                IBatteryBackedMemory mem = _nonVolatileMemories[i];
                if (!force && !mem.NvramDirty) continue;
                string path = Path.Combine(dir, NvramFileName(mem.NvramId));
                try
                {
                    Directory.CreateDirectory(dir);
                    // A program killed while it writes must not leave half a file: the machine
                    // would start with it the next time.
                    WholeFile.Write(path, mem.GetNvramSnapshot());
                    mem.ClearNvramDirty();
                    saved++;
                    Logger.Log($"[MachineBase] Saved NVRAM '{mem.NvramId}' ({mem.NvramSize} bytes) to {path}", Logger.LogLevel.Device);
                }
                catch (IOException ex)
                {
                    Logger.Log($"[MachineBase] Failed to save NVRAM '{mem.NvramId}' to {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Logger.Log($"[MachineBase] No permission to write NVRAM '{mem.NvramId}' at {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            return saved;
        }

        /// <summary>
        /// Resolve the directory that holds this machine's battery-backed memory files —
        /// <see cref="NvramDirectoryOverride"/> when set, otherwise
        /// <c>&lt;machine-home&gt;/Nvram</c> derived from the machine's
        /// <see cref="MachineAttribute.FolderName"/>.
        /// </summary>
        public string NvramDirectory => ResolveNvramDirectory();

        private string ResolveNvramDirectory()
        {
            if (!string.IsNullOrEmpty(NvramDirectoryOverride)) return NvramDirectoryOverride!;

            NvramDirectoryResolver? program = NvramDirectoryForProgram;
            if (program != null)
            {
                string? chosen = program(this);
                if (!string.IsNullOrEmpty(chosen)) return chosen!;
            }

            string folder = GetDescription()?.FolderName ?? string.Empty;
            if (string.IsNullOrEmpty(folder)) folder = RetroCorePaths.GetMachineFolderName(GetType());
            return Path.Combine(RetroCorePaths.GetMachineHome(folder), NvramSubfolder);
        }

        /// <summary>
        /// Build the on-disk filename for an NVRAM region from its identifier, stripping any characters
        /// that are not safe in a filename.
        /// </summary>
        /// <param name="nvramId">The region's <see cref="IBatteryBackedMemory.NvramId"/>.</param>
        /// <returns>A safe <c>&lt;id&gt;.bin</c> filename.</returns>
        private static string NvramFileName(string nvramId)
        {
            string id = string.IsNullOrEmpty(nvramId) ? "nvram" : nvramId;
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++) id = id.Replace(invalid[i], '_');
            return id + ".bin";
        }

        /// <summary>
        /// Delete every registered battery-backed memory's on-disk file. Used when a saved image is found
        /// to be stale/foreign and must be discarded so the next boot starts clean instead of retrying it.
        /// </summary>
        /// <returns>The number of files deleted.</returns>
        public int DeleteNonVolatileMemory()
        {
            if (_nonVolatileMemories.Count == 0) return 0;

            string dir = ResolveNvramDirectory();
            int deleted = 0;
            for (int i = 0; i < _nonVolatileMemories.Count; i++)
            {
                string path = Path.Combine(dir, NvramFileName(_nonVolatileMemories[i].NvramId));
                try
                {
                    if (File.Exists(path)) { File.Delete(path); deleted++; }
                }
                catch (IOException ex)
                {
                    Logger.Log($"[MachineBase] Failed to delete NVRAM file {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Logger.Log($"[MachineBase] No permission to delete NVRAM file {path}: {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            return deleted;
        }

        #endregion Battery-backed memory persistence (PRAM / NVRAM / CMOS)

        /// <summary>
        /// Resolve the <see cref="CartridgeSupportAttribute"/> attached to the
        /// concrete machine type, or null when the machine doesn't declare cartridge
        /// support.  Host UIs use this to decide whether to show a "swap cartridge"
        /// button, whether to warn the user that a reset is needed, and which file
        /// extensions to accept in the cartridge picker.
        /// </summary>
        public CartridgeSupportAttribute? GetCartridgeSupport()
        {
            return (CartridgeSupportAttribute?)Attribute.GetCustomAttribute(
                GetType(), typeof(CartridgeSupportAttribute));
        }

        // ── Persistent machine state (host-bridged, Option C) ────────────────

        /// <summary>Named delegate raised when a machine's persisted settings change and should be re-saved.</summary>
        public delegate void MachineStateDirtyHandler();

        /// <summary>
        /// Raised when the machine's persisted state changes (e.g. an IEC device
        /// was attached / detached). The host bridges this to its config store:
        /// it calls <see cref="SavePersistentState"/> and writes the result to
        /// disk. May be <c>null</c> when no host is listening (headless tests).
        /// </summary>
        public event MachineStateDirtyHandler? PersistentStateDirty;

        /// <summary>
        /// Write the machine's persisted settings into <paramref name="writer"/>.
        /// Override to persist machine-specific state (the IEC device map, option
        /// toggles, …). The base implementation writes nothing.
        /// </summary>
        /// <param name="writer">Sink the machine writes its dotted key/value pairs into.</param>
        protected virtual void WritePersistentState(IMachineStateWriter writer)
        {
        }

        /// <summary>
        /// Read the machine's persisted settings back from <paramref name="reader"/>.
        /// Override to restore machine-specific state at construction / attach time.
        /// The base implementation reads nothing.
        /// </summary>
        /// <param name="reader">Source of the previously persisted key/value pairs.</param>
        protected virtual void ReadPersistentState(IMachineStateReader reader)
        {
        }

        /// <summary>
        /// Host entry point — pull the machine's persisted state out through the
        /// protected <see cref="WritePersistentState"/> hook. The host calls this
        /// on <see cref="PersistentStateDirty"/> (and at shutdown) and copies the
        /// result into its per-machine config file.
        /// </summary>
        /// <param name="writer">Sink the host will persist after this returns.</param>
        public void SavePersistentState(IMachineStateWriter writer)
        {
            if (writer == null) throw new ArgumentNullException(nameof(writer));
            WritePersistentState(writer);
        }

        /// <summary>
        /// Host entry point — push the previously persisted state into the machine
        /// through the protected <see cref="ReadPersistentState"/> hook. The host
        /// calls this after construction, <b>before</b> restoring disk mounts, so a
        /// device the map declares (e.g. a 1571 at device 8) exists before media
        /// is mounted into it.
        /// </summary>
        /// <param name="reader">Source built from the host's saved config blob.</param>
        public void LoadPersistentState(IMachineStateReader reader)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            ReadPersistentState(reader);
        }

        /// <summary>
        /// Signal that persisted state changed and should be re-saved. Machines
        /// call this after mutating any persisted setting.
        /// </summary>
        protected void MarkPersistentStateDirty()
        {
            PersistentStateDirty?.Invoke();
        }

        // ── IStorageMountable / IStorageChangeNotifier ───────────────────────

        /// <inheritdoc/>
        public event StorageChangedHandler? StorageChanged;

        /// <inheritdoc/>
        public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => Storage.GetSlots();

        /// <inheritdoc/>
        public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            => Storage.Mount(slotId, unit, image, name, readOnly);

        /// <inheritdoc/>
        public bool MountFile(string slotId, int unit, string path, bool readOnly)
            => Storage.MountFile(slotId, unit, path, readOnly);

        /// <inheritdoc/>
        public bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType)
            => Storage.MountFile(slotId, unit, path, readOnly, deviceType);

        /// <inheritdoc/>
        public bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType, string? driveModel)
            => Storage.MountFile(slotId, unit, path, readOnly, deviceType, driveModel);

        /// <inheritdoc/>
        public IReadOnlyList<KeyValuePair<string, string>>? DescribeUnit(string slotId, int unit)
            => Storage.DescribeUnit(slotId, unit);

        /// <inheritdoc/>
        public string? SuggestDeviceType(string slotId, string path)
            => Storage.SuggestDeviceType(slotId, path);

        /// <inheritdoc/>
        /// <remarks>
        /// After the slot's own reasons comes the storage manager's: an image whose last mount was refused
        /// because another writer has it (the one-writer rule, DiskImageFile).
        /// </remarks>
        public string? MediaProblem(string slotId, int unit, string path)
            => MediaProblem(slotId, unit, path, null);

        /// <inheritdoc/>
        public string? MediaProblem(string slotId, int unit, string path, string? deviceType)
            => Storage.MediaProblem(slotId, unit, path, deviceType) ?? StorageManager.OpenProblem(path);

        /// <inheritdoc/>
        public string? MountNote(string slotId, int unit)
            => Storage.MountNote(slotId, unit);

        /// <inheritdoc/>
        public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit)
            => Storage.GetImageSizes(slotId, unit);

        /// <inheritdoc/>
        public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
            => Storage.CreateImage(slotId, unit, sizeId, path, vhd, out problem);

        /// <inheritdoc/>
        public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, IStorageImageMaker? maker, out string? problem)
            => Storage.CreateImage(slotId, unit, sizeId, path, vhd, maker, out problem);

        /// <inheritdoc/>
        public bool Unmount(string slotId, int unit)
            => Storage.Unmount(slotId, unit);

        /// <inheritdoc/>
        public bool IsMounted(string slotId, int unit)
            => Storage.IsMounted(slotId, unit);

        /// <inheritdoc/>
        public MountedMediaInfo? GetMountInfo(string slotId, int unit)
            => Storage.GetMountInfo(slotId, unit);

        /// <inheritdoc/>
        public object? GetController(string slotId)
        {
            // Storage-slot Controller back-ref wins (descriptor-declared).
            // Fall through to the controller dictionary for ids registered
            // via AddController without a paired storage slot.
            object? fromSlot = Storage.GetController(slotId);
            if (fromSlot != null) return fromSlot;
            return _controllers.TryGetValue(slotId, out object? c) ? c : null;
        }

        // ── Controller registry (legacy AddController parity) ───────────────

        /// <summary>
        /// Register <paramref name="controller"/> under <paramref name="controllerId"/>
        /// in the machine's controller dictionary — mirroring
        /// <c>Emulated.HW.MachineBase.AddController(id, chip)</c>. Ids are
        /// case-sensitive (Ordinal). Re-using an existing id returns
        /// <c>false</c> and leaves the existing entry intact, matching legacy
        /// behaviour. Storage-bus wiring is independent: if the controller
        /// also exposes mountable media, the machine still calls
        /// <see cref="StorageSlotRegistry.RegisterSlot"/> separately
        /// (or registers a slot whose <see cref="StorageSlotDescriptor.Controller"/>
        /// back-ref is the same chip — see auto-mirror note on
        /// <c>_controllers</c>).
        /// </summary>
        /// <param name="controllerId">Stable id (e.g. <c>"scsi0"</c>, <c>"smd0"</c>, <c>"floppy1"</c>). Case-sensitive.</param>
        /// <param name="controller">The controller chip / object.</param>
        /// <returns><c>true</c> when added; <c>false</c> when an entry with that id already exists.</returns>
        public bool AddController(string controllerId, object controller)
        {
            if (string.IsNullOrEmpty(controllerId)) throw new System.ArgumentNullException(nameof(controllerId));
            if (controller == null) throw new System.ArgumentNullException(nameof(controller));
            if (_controllers.ContainsKey(controllerId)) return false;
            _controllers[controllerId] = controller;

            // Wire StorageManager I/O callbacks into the controller — ported
            // from Emulated.HW MachineBase.AddController (lines 164-190). A
            // controller addresses its units by (controllerId, deviceNum); the
            // manager owns the mounted media. Two shapes are supported, matching
            // legacy: the DeviceControllerBase class hierarchy, and the
            // IStorageCallbackReceiver escape hatch for controllers that cannot
            // derive DeviceControllerBase (e.g. memory-mapped SCSI host adapters).
            if (controller is DeviceControllerBase deviceController)
            {
                deviceController.ControllerId = controllerId;
                deviceController.BlockReadCallback = StorageManager.ReadBlock;
                deviceController.BlockWriteCallback = StorageManager.WriteBlock;
                deviceController.CharacterReadCallback = StorageManager.ReadByte;
                deviceController.CharacterWriteCallback = StorageManager.WriteByte;
                deviceController.DeviceInfoCallback = StorageManager.GetDeviceInfo;
                deviceController.IsMountedCallback = StorageManager.IsMounted;
            }
            else if (controller is IStorageCallbackReceiver receiver)
            {
                receiver.WireStorageCallbacks(
                    controllerId,
                    StorageManager.ReadBlock,
                    StorageManager.WriteBlock,
                    StorageManager.IsMounted,
                    StorageManager.GetDeviceInfo);
            }

            return true;
        }

        /// <summary>Whether a controller is registered under <paramref name="controllerId"/>.</summary>
        public bool HasController(string controllerId)
            => _controllers.ContainsKey(controllerId) || Storage.GetController(controllerId) != null;

        /// <summary>
        /// Return every controller id known to the machine — the union of
        /// the explicit <see cref="AddController"/> registry plus any storage
        /// slot whose <see cref="StorageSlotDescriptor.Controller"/> back-ref
        /// is non-null. Order: storage-slot ids first (in registration order),
        /// then AddController-only ids. Duplicates collapsed.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<string> GetControllerIds()
        {
            System.Collections.Generic.List<string> ids = new System.Collections.Generic.List<string>();
            System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            System.Collections.Generic.IReadOnlyList<StorageSlotDescriptor> slots = Storage.GetSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Controller != null && seen.Add(slots[i].SlotId))
                    ids.Add(slots[i].SlotId);
            }
            foreach (var kv in _controllers)
            {
                if (seen.Add(kv.Key)) ids.Add(kv.Key);
            }
            return ids;
        }

        /// <summary>
        /// Remove a controller from the explicit <see cref="AddController"/>
        /// registry. Storage-slot Controller back-refs are NOT touched — a
        /// chip surfaced via a registered slot stays reachable until the
        /// slot itself is unregistered. Returns <c>false</c> when no explicit
        /// AddController entry exists.
        /// </summary>
        public bool RemoveController(string controllerId)
            => _controllers.Remove(controllerId);

        /// <inheritdoc/>
        public virtual int AutoMount(string mediaDirectory)
            => Storage.AutoMount(mediaDirectory, GetType());

        // ── Device scheduler integration ────────────────────────────────────

        /// <summary>
        /// Construct the <see cref="DeviceScheduler"/> at <paramref name="cpuFrequencyHz"/>
        /// and store it on <see cref="DeviceScheduler"/>. Safe to call once at machine
        /// startup; idempotent only in the sense that a second call replaces the existing
        /// scheduler (any previously-registered devices are dropped — callers re-register).
        ///
        /// <para>Ported from <c>Emulated.HW/Common/Machine/MachineBase.cs</c>. Concrete
        /// machines typically call this from their constructor after the CPU is wired,
        /// passing <c>_cpu.ClockSpeed</c> or the machine's nominal hardware clock (e.g.,
        /// 2_000_000 for Tiki-100, 890_000 for Dragon 32).</para>
        /// </summary>
        /// <param name="cpuFrequencyHz">CPU frequency in Hz. Must be positive.</param>
        protected void EnableDeviceScheduler(double cpuFrequencyHz)
        {
            if (cpuFrequencyHz <= 0)
                throw new ArgumentException("CPU frequency must be positive", nameof(cpuFrequencyHz));

            DeviceScheduler = new DeviceScheduler(cpuFrequencyHz);
            Bus.ClockedDevices = ClockedDevices;
            Ethernet.ConnectScheduler(DeviceScheduler);

            // Record the scheduler's base as the CPU clock ONLY when the machine has not already
            // declared one. For most machines the two are the same number and this saves them
            // setting both.
            //
            // They are NOT always the same. A CPU that reports one tick per instruction rather
            // than per cycle is given a scheduler base of clock/CpuCyclesPerInstruction, which is
            // deliberately lower than its hardware clock. Overwriting the declared clock with
            // that made the Mac IIci report itself as a 6.25 MHz machine — it had set 25 MHz on
            // the line above, and this quietly replaced it, so the host displayed the emulator's
            // internal timebase as if it were the hardware.
            if (CpuClockHz <= 0.0)
            {
                CpuClockHz = cpuFrequencyHz;
            }

            Logger.Log($"[MACHINE] Enabled device scheduler at {cpuFrequencyHz:F0}Hz", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Setting name, shared by every machine that offers it: how far, in microseconds of
        /// machine time, a device with a processor of its own may run behind the machine
        /// (<see cref="DeviceScheduler.RunBehindNanoseconds"/>).
        /// </summary>
        public const string CoprocessorRunBehindOption = "coprocessor-run-behind";

        /// <summary>
        /// The general part of the help text of <see cref="CoprocessorRunBehindOption"/>; a machine
        /// adds which of its devices it reaches, their own limits, and the .ini line.
        /// </summary>
        public const string CoprocessorRunBehindHelp =
            "How far, in microseconds of machine time, a device with a processor of its own may run behind the machine before it must be brought up to date. "
            + "0 (the default) = exact: the device is brought up to date on every instruction it has work. A number = it may be brought up to date that much "
            + "less often, never more than the device itself allows; the machine runs faster. The device's own timing stays exact (it runs every one of its "
            + "cycles in machine time when it catches up), and anything the CPU or a channel does to it brings it up to date first. What can be seen "
            + "differently: what the device starts by itself (a request, an interruption, the moment a data transfer or a line event shows) may come up to "
            + "this much later than the machine time it happened at.";

        /// <summary>
        /// Apply the <see cref="CoprocessorRunBehindOption"/> setting: a whole number of
        /// microseconds, 0 to 1000000, to <see cref="DeviceScheduler.RunBehindNanoseconds"/>.
        /// </summary>
        /// <param name="text">The setting's value.</param>
        /// <exception cref="ArgumentException">Not a whole number from 0 to 1000000.</exception>
        /// <exception cref="InvalidOperationException">The machine has no device scheduler.</exception>
        protected void ApplyCoprocessorRunBehind(string text)
        {
            if (!long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long microseconds)
                || microseconds > 1_000_000)
            {
                throw new ArgumentException(CoprocessorRunBehindOption + " must be a whole number of microseconds from 0 to 1000000, not '" + text + "'.", nameof(text));
            }

            if (DeviceScheduler == null) throw new InvalidOperationException(CoprocessorRunBehindOption + " needs the device scheduler.");
            DeviceScheduler.RunBehindNanoseconds = microseconds * 1000;
        }

        /// <summary>
        /// Convenience forwarder to <see cref="DeviceScheduler.RegisterDeviceByFrequency"/>.
        /// No-op (with warning log) if the scheduler is not yet enabled.
        /// </summary>
        /// <param name="device">Device implementing <see cref="ISchedulableDevice"/>.</param>
        /// <param name="frequencyHz">Target frequency in Hz (e.g., 50.0 for PAL VSYNC).</param>
        /// <param name="deviceName">Optional diagnostic name (defaults to device type name).</param>
        public void RegisterDeviceByFrequency(ISchedulableDevice device, double frequencyHz, string? deviceName = null)
        {
            if (DeviceScheduler == null)
            {
                Logger.Log("[MACHINE] RegisterDeviceByFrequency called before EnableDeviceScheduler", Logger.LogLevel.Warning);
                return;
            }
            DeviceScheduler.RegisterDeviceByFrequency(device, frequencyHz, deviceName);
        }

        /// <summary>
        /// Convenience forwarder to <see cref="DeviceScheduler.RegisterDeviceByInterval"/>.
        /// No-op (with warning log) if the scheduler is not yet enabled.
        /// </summary>
        /// <param name="device">Device implementing <see cref="ISchedulableDevice"/>.</param>
        /// <param name="tickInterval">Number of CPU clock ticks between device calls (must be positive).</param>
        /// <param name="deviceName">Optional diagnostic name.</param>
        /// <param name="sourceFrequency">Optional original frequency (for debug display; calculated if not provided).</param>
        /// <remarks>
        /// PREFER <see cref="RegisterDeviceByFrequency"/>. A rate should be stated as a rate;
        /// this overload states it as a divider of the CPU clock, which is the same fact in a
        /// second spelling and made the ecosystem harder to read for no gain. Every machine that
        /// used it passed <c>1</c> — that is, "the CPU clock" — and now says exactly that.
        ///
        /// It stays because <c>DeviceScheduler.RegisterDeviceByFrequency</c> converts to an
        /// interval and calls through to it, and because an interval is genuinely the clearer
        /// form when a device is defined as a divider rather than a frequency.
        /// </remarks>
        public void RegisterDeviceByInterval(ISchedulableDevice device, int tickInterval, string? deviceName = null, double? sourceFrequency = null)
        {
            if (DeviceScheduler == null)
            {
                Logger.Log("[MACHINE] RegisterDeviceByInterval called before EnableDeviceScheduler", Logger.LogLevel.Warning);
                return;
            }
            DeviceScheduler.RegisterDeviceByInterval(device, tickInterval, deviceName, sourceFrequency);
        }

        // The devices on the clock, for the tools that list the chips of a bus.
        private IReadOnlyList<object> ClockedDevices()
            => DeviceScheduler != null ? DeviceScheduler.GetDevices() : Array.Empty<object>();

        /// <summary>
        /// Reset the scheduler's tick counters. Concrete machines should call this from
        /// their <see cref="Reset"/> after resetting the CPU — the tick counter advances
        /// in emulated time, not wall-clock time, so a reset must zero it too.
        /// No-op when the scheduler is not enabled.
        /// </summary>
        protected void ResetDeviceScheduler()
        {
            DeviceScheduler?.ResetScheduling();
        }

        /// <summary>
        /// Get scheduler debugging information for the UI / diagnostic overlays.
        /// Returns a single-entry list when the scheduler is not enabled.
        /// </summary>
        public virtual List<string> GetSchedulerInfo()
        {
            if (DeviceScheduler == null)
            {
                return new List<string> { "Device scheduler not enabled" };
            }
            return DeviceScheduler.GetScheduledDeviceInfo();
        }

        // ── Debugger integration ────────────────────────────────────────────

        /// <summary>
        /// Debugger host currently attached to the machine, or null when none is
        /// attached. Set exclusively via <see cref="AttachDebugger"/> and cleared by
        /// <see cref="DetachDebugger"/> so cleanup of subscribed event handlers stays
        /// symmetric.
        /// </summary>
        public IDebuggerHost? Debugger { get; private set; }

        private MemoryAccessedHandler? _attachedPhysicalWatchpointHandler;

        /// <summary>
        /// Wire <paramref name="host"/> as the canonical debugger for this machine.
        /// This is the single point in the ecosystem where the layered debugger hooks
        /// (code breakpoints at the CPU, physical watchpoints at the bus, tracer at
        /// the CPU, MMU-based virtual watchpoints when present) get connected. Call
        /// once at machine startup, or after <see cref="DetachDebugger"/>.
        ///
        /// <para>Default wiring:</para>
        /// <list type="number">
        ///   <item><description>
        ///     <c>Cpu.Debugger = host</c> — enables per-instruction <c>ShouldBreak(pc)</c>
        ///     checks in the CPU's execute loop (see <c>CPU.Base.IDebuggerHost</c>).
        ///   </description></item>
        ///   <item><description>
        ///     <c>Cpu.Tracer = host as ICpuTracer</c> if the host also implements the
        ///     tracer interface — the same host object then receives pre/post-execute
        ///     trace calls and can route them to DAP or similar transports. The
        ///     <see cref="CpuBase.TracingEnabled"/> flag stays untouched so the host
        ///     can turn tracing on/off without re-attaching.
        ///   </description></item>
        ///   <item><description>
        ///     <c>Bus.MemoryAccessed += host.OnPhysicalMemoryAccessed</c> if the host
        ///     implements <see cref="IWatchpointManager"/>. Kept as a typed field so
        ///     <see cref="DetachDebugger"/> can remove the exact same delegate
        ///     instance.
        ///   </description></item>
        /// </list>
        ///
        /// <para>MMU-equipped machines (68020+, PowerPC, SPARC, ND-100/500) override
        /// this method to additionally subscribe <c>host.OnVirtualMemoryAccessed</c>
        /// to the MMU's pre-translation event. Pure-physical machines rely on the
        /// default implementation unchanged.</para>
        ///
        /// <para>Throws <see cref="InvalidOperationException"/> if a debugger is
        /// already attached — detach first to avoid double-wiring event handlers.</para>
        /// </summary>
        /// <param name="host">
        /// The debugger host. At minimum implements <see cref="IDebuggerHost"/>; may
        /// additionally implement <see cref="ICpuTracer"/> and
        /// <see cref="IWatchpointManager"/> to receive tracer events and physical
        /// watchpoint events respectively.
        /// </param>
        public virtual void AttachDebugger(IDebuggerHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (Debugger != null)
                throw new InvalidOperationException(
                    "A debugger is already attached. Call DetachDebugger first.");

            Cpu.Debugger = host;

            if (host is ICpuTracer tracer)
            {
                Cpu.Tracer = tracer;
            }

            // Wire the CPU's optional call-stack tracker so concrete CPUs'
            // CALL/RET handlers feed the DAP server's stack-trace surface
            // through a single null-checked field on CpuBase. The CPU pre-
            // wires nothing when the host doesn't implement the interface,
            // keeping the hot-path cost at one branch per CALL/RET.
            if (host is ICallStackTracker callStack)
            {
                Cpu.CallStack = callStack;
            }

            // A manager that watches the bus itself subscribes only while it holds a physical
            // watchpoint (see IWatchpointManager.WatchesTheBusItself), so the bus keeps its fast
            // paths while there is nothing to watch.
            if (host is IWatchpointManager wm && !wm.WatchesTheBusItself)
            {
                MemoryAccessedHandler handler = wm.OnPhysicalMemoryAccessed;
                Bus.MemoryAccessed += handler;
                _attachedPhysicalWatchpointHandler = handler;
            }

            Debugger = host;
        }

        /// <summary>
        /// The debugger has run one instruction for a step, and the machine now waits for the next
        /// request. A CPU that was stepped is not in a stop mode, so this is how a machine with a
        /// part that follows the clock of this computer learns that it stands still. The base
        /// does nothing.
        /// </summary>
        public virtual void OnDebuggerStepDone()
        {
        }

        /// <summary>
        /// Reverse <see cref="AttachDebugger"/>: unsubscribe the bus watchpoint
        /// handler (if any), clear the CPU's tracer and debugger fields, and null
        /// out <see cref="Debugger"/>. Safe to call when no debugger is attached.
        /// Subclasses that override <see cref="AttachDebugger"/> to wire additional
        /// events MUST override this to unsubscribe them; the base implementation
        /// handles only what the base wired.
        /// </summary>
        public virtual void DetachDebugger()
        {
            if (Debugger == null) return;

            if (_attachedPhysicalWatchpointHandler != null)
            {
                Bus.MemoryAccessed -= _attachedPhysicalWatchpointHandler;
                _attachedPhysicalWatchpointHandler = null;
            }

            if (Cpu.Tracer == Debugger)
            {
                Cpu.Tracer = null;
            }
            if (ReferenceEquals(Cpu.CallStack, Debugger))
            {
                Cpu.CallStack = null;
            }
            Cpu.Debugger = null;

            Debugger = null;
        }

        // ── Firmware / ROM file-load helpers ────────────────────────────────
        //
        // Unified firmware / ROM file-load helpers shared across every NuGet
        // machine. Replaces the two separate legacy strategies that lived in
        //   Emulated.Machines\Apple\Machintosh\ROMChips\MacRomLoader.cs
        //     (checksum scan)
        //   Emulated.HW\Common\Machine\Services\MachineRomService.cs
        //     (filename / MD5 lookup)
        // by exposing both behaviours as MachineBase static helpers driven by
        // the concrete machine's [MediaDirectory] declarations.
        //
        // Legacy convention (Documents\RetroCore\Machines\<Folder>\ROMs\
        // hardcoded inside MachineMacIIci / MachineMachintosh) is retained
        // in spirit: callers supply a romsRoot (the host-chosen media root
        // for the machine), and the helpers walk every MediaDirectoryAttribute
        // matching mediaType declared on the concrete machine type, combining
        // each attribute's SubPath with romsRoot to produce the candidate
        // directories scanned.
        //
        // Filename matching walks the supplied candidate list in order and
        // returns the first hit (matches the Sun-4c legacy
        // config.PromFileNames chain). Checksum matching scans *.ROM then
        // *.rom then *.bin (matches the Apple Mac convention from
        // MacRomLoader.TryLoadRomByChecksum) and compares the first four
        // bytes as a big-endian uint.

        /// <summary>
        /// Try to locate one of <paramref name="candidateFilenames"/> in any of
        /// the directories declared by <paramref name="machineType"/>'s
        /// <see cref="MediaDirectoryAttribute"/> entries matching
        /// <paramref name="mediaType"/>, rooted at <paramref name="romsRoot"/>.
        /// Returns the first file that exists on disk.
        /// </summary>
        /// <param name="machineType">Concrete machine <see cref="Type"/> whose <see cref="MediaDirectoryAttribute"/>s drive the directory list. Must be a <see cref="MachineBase"/> subclass.</param>
        /// <param name="romsRoot">Filesystem root the host has chosen for this machine (e.g. <c>%MyDocuments%\RetroCore\Machines\FOLDER</c>).</param>
        /// <param name="candidateFilenames">Ordered list of filenames to probe in each candidate directory. The first hit wins.</param>
        /// <param name="data">On success: the file's bytes. On failure: <see cref="Array.Empty{T}"/>.</param>
        /// <param name="foundFilename">On success: the absolute path of the file that matched. On failure: <see cref="string.Empty"/>.</param>
        /// <param name="mediaType">Media-type filter. Defaults to <see cref="MachineMediaType.Firmware"/>.</param>
        /// <returns><c>true</c> when a candidate filename was located and read.</returns>
        /// <remarks>
        /// <para>
        /// Static helper rather than an instance method because callers need to
        /// load the firmware <i>before</i> they construct the machine — the bytes
        /// are wired into the bus during <c>MachineBuilder</c> composition, so a
        /// two-stage <c>new Machine(); machine.LoadFirmware(...);</c> pattern
        /// would force the bus to be patched after the fact. The <see cref="Type"/>
        /// parameter exists only to drive the <see cref="MediaDirectoryAttribute"/>
        /// reflection — call sites typically pass <c>typeof(MyMachine)</c>.
        /// </para>
        /// <para>Resolution order:</para>
        /// <list type="number">
        ///   <item><description>Collect every <see cref="MediaDirectoryAttribute"/> on <paramref name="machineType"/> whose <see cref="MediaDirectoryAttribute.MediaType"/> equals <paramref name="mediaType"/>.</description></item>
        ///   <item><description>For each, form <c>Path.Combine(romsRoot, attr.SubPath)</c>. An empty <c>SubPath</c> resolves to <paramref name="romsRoot"/> itself.</description></item>
        ///   <item><description>Skip directories that don't exist on disk.</description></item>
        ///   <item><description>For each existing directory, walk <paramref name="candidateFilenames"/> in order; return the first existing file's bytes.</description></item>
        /// </list>
        /// </remarks>
        public static bool TryLoadFirmwareByFilename(
            Type machineType,
            string romsRoot,
            IReadOnlyList<string> candidateFilenames,
            out byte[] data,
            out string foundFilename,
            MachineMediaType mediaType = MachineMediaType.Firmware)
        {
            data = Array.Empty<byte>();
            foundFilename = string.Empty;

            if (machineType == null) return false;
            if (!typeof(MachineBase).IsAssignableFrom(machineType))
                throw new ArgumentException(
                    $"Type '{machineType.FullName}' is not a MachineBase subclass.",
                    nameof(machineType));
            if (string.IsNullOrEmpty(romsRoot)) return false;
            if (candidateFilenames == null || candidateFilenames.Count == 0) return false;

            List<string> directories = ResolveFirmwareMediaDirectories(machineType, romsRoot, mediaType);
            if (directories.Count == 0)
            {
                Logger.Log(
                    $"[FirmwareLoader] {machineType.Name}: no [MediaDirectory({mediaType})] declared",
                    Logger.LogLevel.Warning);
                return false;
            }

            for (int d = 0; d < directories.Count; d++)
            {
                string dir = directories[d];
                if (!Directory.Exists(dir))
                {
                    Logger.Log(
                        $"[FirmwareLoader] {machineType.Name}: directory not found: {dir}",
                        Logger.LogLevel.Device);
                    continue;
                }

                for (int i = 0; i < candidateFilenames.Count; i++)
                {
                    string candidate = Path.Combine(dir, candidateFilenames[i]);
                    if (!File.Exists(candidate)) continue;

                    try
                    {
                        data = File.ReadAllBytes(candidate);
                        foundFilename = candidate;
                        Logger.Log(
                            $"[FirmwareLoader] {machineType.Name}: loaded {Path.GetFileName(candidate)} ({data.Length} bytes) from {dir}",
                            Logger.LogLevel.Device);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(
                            $"[FirmwareLoader] {machineType.Name}: error reading {candidate}: {ex.Message}",
                            Logger.LogLevel.Warning);
                    }
                }
            }

            Logger.Log(
                $"[FirmwareLoader] {machineType.Name}: none of {candidateFilenames.Count} candidate filename(s) found under {romsRoot}",
                Logger.LogLevel.Warning);
            return false;
        }

        /// <summary>
        /// Scan the directories declared by <paramref name="machineType"/>'s
        /// <see cref="MediaDirectoryAttribute"/> entries matching
        /// <paramref name="mediaType"/>, rooted at <paramref name="romsRoot"/>,
        /// for a file whose first four bytes (big-endian <see cref="uint"/>)
        /// match <paramref name="expectedChecksum"/>. Mirrors the Apple Mac
        /// convention from the legacy
        /// <c>MacRomLoader.TryLoadRomByChecksum</c>.
        /// </summary>
        /// <param name="machineType">Concrete machine <see cref="Type"/> whose <see cref="MediaDirectoryAttribute"/>s drive the directory list. Must be a <see cref="MachineBase"/> subclass.</param>
        /// <param name="romsRoot">Filesystem root the host has chosen for this machine.</param>
        /// <param name="expectedChecksum">Big-endian <see cref="uint"/> at offset 0 of the wanted ROM image.</param>
        /// <param name="data">On success: the file's bytes. On failure: <see cref="Array.Empty{T}"/>.</param>
        /// <param name="foundFilename">On success: the absolute path of the matching file. On failure: <see cref="string.Empty"/>.</param>
        /// <param name="mediaType">Media-type filter. Defaults to <see cref="MachineMediaType.Firmware"/>.</param>
        /// <returns><c>true</c> when a matching file was located and read.</returns>
        /// <remarks>
        /// Static-with-Type rather than generic because every call site looked
        /// the same after the generic was erased (<c>typeof(TMachine)</c>); the
        /// generic added ceremony for no behaviour. Pass <c>typeof(MyMachine)</c>.
        /// Per legacy convention each directory is scanned in this glob order:
        /// <c>*.ROM</c>, then <c>*.rom</c>, then <c>*.bin</c>. The filename is
        /// otherwise ignored — only the first four bytes (big-endian
        /// <see cref="uint"/>) matter. Files shorter than four bytes are
        /// skipped. The first match wins.
        /// </remarks>
        public static bool TryLoadFirmwareByChecksum(
            Type machineType,
            string romsRoot,
            uint expectedChecksum,
            out byte[] data,
            out string foundFilename,
            MachineMediaType mediaType = MachineMediaType.Firmware)
        {
            data = Array.Empty<byte>();
            foundFilename = string.Empty;

            if (machineType == null) return false;
            if (!typeof(MachineBase).IsAssignableFrom(machineType))
                throw new ArgumentException(
                    $"Type '{machineType.FullName}' is not a MachineBase subclass.",
                    nameof(machineType));
            if (string.IsNullOrEmpty(romsRoot)) return false;

            List<string> directories = ResolveFirmwareMediaDirectories(machineType, romsRoot, mediaType);
            if (directories.Count == 0)
            {
                Logger.Log(
                    $"[FirmwareLoader] {machineType.Name}: no [MediaDirectory({mediaType})] declared",
                    Logger.LogLevel.Warning);
                return false;
            }

            for (int d = 0; d < directories.Count; d++)
            {
                string dir = directories[d];
                if (!Directory.Exists(dir))
                {
                    Logger.Log(
                        $"[FirmwareLoader] {machineType.Name}: directory not found: {dir}",
                        Logger.LogLevel.Device);
                    continue;
                }

                // Legacy glob order: *.ROM (uppercase) → *.rom → *.bin.
                // On case-sensitive filesystems the first two are distinct;
                // on Windows they collapse, which is fine — duplicates skip
                // themselves via the seen-set below.
                string[][] globs = new[]
                {
                    SafeGetFiles(dir, "*.ROM"),
                    SafeGetFiles(dir, "*.rom"),
                    SafeGetFiles(dir, "*.bin")
                };

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int g = 0; g < globs.Length; g++)
                {
                    string[] files = globs[g];
                    for (int i = 0; i < files.Length; i++)
                    {
                        string file = files[i];
                        if (!seen.Add(file)) continue;

                        try
                        {
                            byte[] bytes = File.ReadAllBytes(file);
                            if (bytes.Length < 4) continue;

                            uint checksum = ((uint)bytes[0] << 24)
                                          | ((uint)bytes[1] << 16)
                                          | ((uint)bytes[2] << 8)
                                          | bytes[3];

                            if (checksum == expectedChecksum)
                            {
                                data = bytes;
                                foundFilename = file;
                                Logger.Log(
                                    $"[FirmwareLoader] {machineType.Name}: matched {Path.GetFileName(file)} checksum=0x{checksum:X8} ({bytes.Length} bytes) in {dir}",
                                    Logger.LogLevel.Device);
                                return true;
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Log(
                                $"[FirmwareLoader] {machineType.Name}: error reading {file}: {ex.Message}",
                                Logger.LogLevel.Warning);
                        }
                    }
                }
            }

            Logger.Log(
                $"[FirmwareLoader] {machineType.Name}: no firmware with checksum 0x{expectedChecksum:X8} found under {romsRoot}",
                Logger.LogLevel.Warning);
            return false;
        }

        /// <summary>
        /// Resolve every <see cref="MediaDirectoryAttribute"/> on
        /// <paramref name="machineType"/> matching <paramref name="mediaType"/>
        /// into absolute candidate directories rooted at <paramref name="romsRoot"/>.
        /// Order matches attribute-declaration order. Duplicates removed.
        /// </summary>
        private static List<string> ResolveFirmwareMediaDirectories(Type machineType, string romsRoot, MachineMediaType mediaType)
        {
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(machineType);
            List<string> result = new List<string>(attrs.Length);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < attrs.Length; i++)
            {
                MediaDirectoryAttribute md = attrs[i];
                if (md.MediaType != mediaType) continue;
                string dir = string.IsNullOrEmpty(md.SubPath)
                    ? romsRoot
                    : Path.Combine(romsRoot, md.SubPath);
                if (seen.Add(dir)) result.Add(dir);
            }
            return result;
        }

        private static string[] SafeGetFiles(string dir, string pattern)
        {
            try { return Directory.GetFiles(dir, pattern); }
            catch (Exception) { return Array.Empty<string>(); }
        }

        // Firmware-loader known limitations:
        //
        //  * Recursion is intentionally NOT performed — only files directly
        //    inside each candidate directory are considered. The legacy
        //    MacRomLoader did the same (TopDirectoryOnly is implicit in
        //    Directory.GetFiles without a SearchOption). Sub-folder layouts
        //    (e.g. "ROMs/v3/foo.bin") require an extra MediaDirectory
        //    attribute with that SubPath.
        //
        //  * The checksum strategy only handles the Apple-Mac convention
        //    (big-endian uint32 at offset 0). MD5-based identification
        //    (the Emulated.HW MachineRomService.ReadByMD5 path) is not yet
        //    ported here — no concrete NuGet machine consumes it today. If
        //    one does, add a third helper alongside these two; do not
        //    retrofit one of the existing ones.
        //
        //  * Files shorter than 4 bytes are silently skipped in the checksum
        //    path (matches legacy behaviour). The filename path has no size
        //    minimum.

        /// <summary>
        /// The drive lamps one controller unit lights on a served block, as found in the hub at
        /// one <see cref="DeviceActivityHub.Version"/>.
        /// </summary>
        private sealed class BlockLamps
        {
            /// <summary>The controller id the lamps were found for.</summary>
            public readonly string ControllerId;

            /// <summary>The unit within the controller.</summary>
            public readonly int DeviceNum;

            /// <summary>The hub's indicator-list version when the lamps were found.</summary>
            public readonly int Version;

            /// <summary>The lamp named by the exact id (<c>controller:unit</c>), or null.</summary>
            public readonly DeviceActivityPulse? Exact;

            /// <summary>The lamp named by the id without the controller's trailing digits, or null.</summary>
            public readonly DeviceActivityPulse? Slot;

            /// <summary>
            /// Initializes a new <see cref="BlockLamps"/>.
            /// </summary>
            /// <param name="controllerId">The controller id.</param>
            /// <param name="deviceNum">The unit.</param>
            /// <param name="version">The hub version the lamps were found at.</param>
            /// <param name="exact">The exact-id lamp, or null.</param>
            /// <param name="slot">The digit-stripped-id lamp, or null.</param>
            public BlockLamps(string controllerId, int deviceNum, int version, DeviceActivityPulse? exact, DeviceActivityPulse? slot)
            {
                ControllerId = controllerId;
                DeviceNum = deviceNum;
                Version = version;
                Exact = exact;
                Slot = slot;
            }
        }
    }
}
