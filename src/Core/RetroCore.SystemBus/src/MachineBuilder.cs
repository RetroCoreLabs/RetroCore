//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Common;
using RetroCore.SystemBus.Banking;
using RetroCore.SystemBus.Paging;

namespace RetroCore.SystemBus
{
    /// <summary>Named delegate used by <see cref="MachineBuilder.WithPathResolver"/> for translating a ROM-filename into an absolute path the host can open.</summary>
    /// <param name="filename">Filename supplied to <c>ROMBuilder.LoadFile</c> — typically relative.</param>
    /// <returns>Absolute path the host should read the ROM from.</returns>
    public delegate string MachinePathResolver(string filename);

    /// <summary>
    /// Fluent <see cref="SystemBus"/> builder. Every NuGet-ecosystem machine
    /// composes its bus through this class.
    /// </summary>
    /// <remarks>
    /// Declare CPU type, install memory, attach I/O devices, register chips,
    /// then call <see cref="Build"/> to materialise the bus.
    ///
    /// Usage pattern:
    /// <code>
    /// SystemBus bus = new MachineBuilder()
    ///     .WithCpuType(CpuArchitecture.Z80)
    ///     .Memory()
    ///         .Ram(0x0000, 0xFFFF, "RAM")
    ///         .ROM(0x0000, 0x07FF, "Monitor").LoadArray(monitorRom)
    ///         .IO()
    ///         .LambdaHandler(0x00, 0x01, (p, _) => {}, (p, v) => {}, "rom-switch")
    ///         .Device(serialPort, "serial")
    ///         .Device(diskController, "disk")
    ///     .Build();
    /// </code>
    ///
    /// **Per-space unmapped-access policy**
    ///
    /// Machines with multiple memory spaces (Sun-3 OBMEM/OBIO/VME/Control,
    /// Mac IIci, etc.) can attach per-space bus-error semantics to the
    /// constructed <see cref="SystemBus"/>. Each space chooses one of two
    /// policies:
    ///
    /// - **ReturnDefault** (default — no opt-in needed): silently returns a
    ///   configurable default byte (typically <c>0xFF</c> bus-float) on
    ///   reads, discards writes. Matches the historical behaviour for
    ///   simple machines that never need bus-error signalling.
    /// - **RaiseBusError**: install a per-space
    ///   <see cref="UnmappedAccessCallback"/> via
    ///   <see cref="SystemBus.SetSpaceUnmappedAccessHandler"/>. The
    ///   callback fires when a read or write lands on no installed device,
    ///   can latch a machine-specific cause register, and may throw a
    ///   CPU-specific <c>BusErrorException</c> to deliver a real bus-error
    ///   vector.
    ///
    /// The handler is installed on the constructed bus AFTER
    /// <see cref="Build"/> returns, because the callback typically
    /// captures chip references (cause registers, interrupt aggregators)
    /// that are constructed by the machine alongside the bus.
    ///
    /// Example wiring a Sun-3 OBMEM space to raise <c>BUSERR_TIMEOUT</c>:
    /// <code>
    /// SystemBus bus = builder.Memory().Space((int)Sun3MemorySpace.OBMEM, "OBMEM")...Build();
    ///
    /// // After Build — chip references now exist:
    /// bus.SetSpaceUnmappedAccessHandler(
    ///     (int)Sun3MemorySpace.OBMEM,
    ///     (uint pa, int space, bool isRead) =>
    ///     {
    ///         _busErrReg.RaiseBusError(BUSERR_TIMEOUT);
    ///         throw new BusErrorException(pa, isRead, ...);
    ///     },
    ///     defaultByte: 0xFF);
    /// </code>
    ///
    /// This pattern is what unblocks PROM POST tests that probe expected
    /// bus-error behaviour (Sun-3 POST 0xF7, Mac IIci early init, etc.)
    /// without coupling <see cref="SystemBus"/> to any specific CPU's
    /// exception model. See <see cref="UnmappedAccessCallback"/> for the
    /// callback contract.
    ///
    /// **Scope of this minimal port:** core builder + basic memory / ROM /
    /// I/O verbs + per-space unmapped-access policy. ROM banking, MMU
    /// memory spaces, and display/sound-chip validation live in a later
    /// extension pass so this package stays independent of banking
    /// subsystems and chip taxonomies.
    /// </remarks>
    public class MachineBuilder
    {
        private readonly MemoryMapper _memoryMapper = new();
        private readonly IOPortMapper _ioPortMapper = new();
        private readonly List<ScheduledChipInfo> _scheduledChips = new();
        private readonly List<ScheduledChipInfo> _registeredChips = new();
        private readonly List<FastMemoryDef> _fastMemoryRanges = new();
        private readonly List<OverlayDef> _overlays = new();
        private readonly List<BankableDeviceInfo> _bankableROMs = new();
        private readonly List<BankedRegionDef> _bankedRegions = new();
        private readonly List<RelocatableRegionDef> _relocatableRegions = new();
        private readonly List<GatedIoDef> _gatedIoDevices = new();
        private readonly List<WindowedIoDef> _windowedIoDevices = new();
        private readonly List<IChip> _lifecycleDevices = new();

        // The most recently installed memory-mapped device + its name, so a fluent
        // `.Mirror(mask)` chained immediately after `.Device(...)` / `.Chip(...)` can
        // re-install it wrapped in a MirrorDecoder (MAME's `map(...).mirror(mask)`).
        private IMemoryDevice? _lastMirrorableDevice;
        private string? _lastMirrorableName;

        // Per-space tracking for MMU-based architectures
        private readonly Dictionary<int, string> _memorySpaces = new();
        private readonly Dictionary<int, List<FastMemoryDef>> _spaceFastMemory = new();
        private readonly Dictionary<int, MemoryMapper> _spaceMemoryMappers = new();

        private MachinePathResolver? _pathResolver;
        private CpuArchitecture _cpuArch = CpuArchitecture.Unknown;

        // Address at or above which a memory-mapped device auto-promotes to I/O priority on the
        // paging path (see BuildWithPaging step 3). The default is the C64/C128 map, where the
        // only devices that must outrank a banked ROM overlay live in the top page ($FF00-$FFFF);
        // a machine with a different map overrides it with WithMmioPromotionThreshold.
        //
        // This value is ALSO handed to the PagedMemoryMapper constructor, which gates its own I/O
        // tier on the same address. Both must agree, so there is exactly one knob.
        private const uint DefaultMmioPromotionThreshold = 0xFF00;
        private uint _mmioPromotionThreshold = DefaultMmioPromotionThreshold;

        // The PagedMemoryMapper built by BuildWithPaging, exposed so a machine can
        // reach it for video / DMA reads that bypass banking (C128 VIC fetch).
        private PagedMemoryMapper? _pagedMemory;

        /// <summary>
        /// The <see cref="PagedMemoryMapper"/> materialised by the banking build path,
        /// or <c>null</c> when the machine declared no banked / relocatable regions.
        /// Exposed so the owning machine can issue video / DMA reads that bypass
        /// banking (e.g. the C128 VIC-IIe DRAM fetch).
        /// </summary>
        public PagedMemoryMapper? PagedMemory => _pagedMemory;

        // ── Configuration ──────────────────────────────────────────────────

        /// <summary>Set the CPU architecture so the builder auto-configures the I/O port mask (8-bit for Z80/8080, 16-bit default for x86).</summary>
        public MachineBuilder WithCpuType(CpuArchitecture cpuType)
        {
            _cpuArch = cpuType;
            return this;
        }

        /// <summary>Supply a path-resolution delegate that <c>ROMBuilder.LoadFile</c> uses to translate filenames to absolute paths.</summary>
        public MachineBuilder WithPathResolver(MachinePathResolver pathResolver)
        {
            _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
            return this;
        }

        /// <summary>
        /// Set the address at or above which a memory-mapped device auto-promotes to I/O priority
        /// on the paging build path, so it answers ahead of a banked ROM overlay covering the same
        /// address. Only meaningful for a machine that declares banking.
        /// </summary>
        /// <param name="threshold">
        /// Lowest address that should auto-promote. Defaults to <c>0xFF00</c>, which is the
        /// C64 / C128 map (their processor port and vectors sit in the top page); a machine whose
        /// I/O lives elsewhere must say so rather than inherit a Commodore-shaped constant.
        /// </param>
        /// <returns>This builder, for chaining.</returns>
        public MachineBuilder WithMmioPromotionThreshold(uint threshold)
        {
            _mmioPromotionThreshold = threshold;
            return this;
        }

        // ── Fluent entry points ────────────────────────────────────────────

        /// <summary>Start declaring memory regions (RAM / ROM / devices).</summary>
        public MemoryBuilder Memory() => new MemoryBuilder(this);

        /// <summary>Start declaring I/O ports.</summary>
        public IOBuilder IO() => new IOBuilder(this);

        /// <summary>Starts the list of parts that run on a clock.</summary>
        /// <param name="clockHz">The clock of the board in Hz: the clock the processor's cycles are counted in.</param>
        /// <returns>The clock builder.</returns>
        public ClockBuilder Clocks(double clockHz)
        {
            Wiring.SetClock(clockHz);
            return new ClockBuilder(this);
        }

        /// <summary>Starts the interrupt lines.</summary>
        /// <returns>The interrupt builder.</returns>
        public InterruptBuilder Interrupts() => new InterruptBuilder(this);

        /// <summary>The clocks and interrupt lines given so far; handed to the bus by <see cref="Build"/>.</summary>
        internal BoardWiring Wiring { get; } = new BoardWiring();

        // ── Internal tracking (called by fluent sub-builders) ─────────────

        /// <summary>Track a fast-memory range for deferred install at <see cref="Build"/>.</summary>
        internal void TrackFastMemory(uint start, uint end, byte[] data, bool isReadOnly, string name, ushort memoryType = 0)
        {
            _fastMemoryRanges.Add(new FastMemoryDef
            {
                StartAddress = start,
                EndAddress = end,
                Data = data,
                IsReadOnly = isReadOnly,
                Name = name,
                MemoryType = memoryType
            });
        }

        /// <summary>
        /// Remember the just-installed memory-mapped device so a chained
        /// <c>.Mirror(mask)</c> can re-install it wrapped in a <see cref="MirrorDecoder"/>.
        /// Called by the fluent sub-builders right after they install a device.
        /// </summary>
        /// <param name="device">
        /// The memory-mapped device just installed.
        /// </param>
        /// <param name="name">
        /// Name the device was registered under.
        /// </param>
        internal void RecordMirrorable(IMemoryDevice device, string name)
        {
            _lastMirrorableDevice = device;
            _lastMirrorableName = name;
        }

        /// <summary>
        /// Re-install the most recently declared memory-mapped device wrapped in a
        /// <see cref="MirrorDecoder"/> with <paramref name="mirrorMask"/> — the fluent
        /// equivalent of <see cref="SystemBus.AttachMirroredMemoryDevice"/> / MAME's
        /// <c>map(...).mirror(mask)</c>. The bare device is removed and the decorated one
        /// installed under the same name; non-mask address bits still select the region,
        /// while bits set in <paramref name="mirrorMask"/> become don't-care aliases.
        /// </summary>
        /// <param name="mirrorMask">
        /// Address bits to treat as don't-care during decode (the MAME mirror mask).
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>.Mirror()</c> does not immediately follow a <c>.Device()</c> or a
        /// memory-mapped <c>.Chip()</c> declaration. (RAM mirroring is expressed by declaring
        /// the region larger than its backing array — the fast path wrap-mirrors via its
        /// address mask — not via <c>.Mirror()</c>.)
        /// </exception>
        internal void ApplyMirrorToLast(uint mirrorMask)
        {
            if (_lastMirrorableDevice == null || _lastMirrorableName == null)
            {
                throw new InvalidOperationException(
                    "Mirror(mask) must immediately follow a Device(...) or a memory-mapped Chip(...) declaration. " +
                    "For RAM, declare the region larger than its backing array to wrap-mirror via the fast-path address mask.");
            }

            _memoryMapper.RemoveDevice(_lastMirrorableName);
            _memoryMapper.InstallDevice(new MirrorDecoder(_lastMirrorableDevice, mirrorMask), _lastMirrorableName);

            // One mirror per declaration — clear so a stray second .Mirror() errors clearly.
            _lastMirrorableDevice = null;
            _lastMirrorableName = null;
        }

        /// <summary>Track a memory overlay for deferred install at <see cref="Build"/>. Overlays are toggled at runtime via <see cref="SystemBus.SetOverlayEnabled"/>.</summary>
        internal void TrackOverlay(uint start, uint end, byte[] data, bool readOnly, string name, bool enabled, bool dropsWrites)
        {
            _overlays.Add(new OverlayDef
            {
                StartAddress = start,
                EndAddress = end,
                Data = data,
                ReadOnly = readOnly,
                Name = name,
                Enabled = enabled,
                DropsWrites = dropsWrites
            });
        }

        /// <summary>Register a chip for discovery. Called from fluent sub-builders that accept IChip.</summary>
        internal void RegisterChipForDiscovery(IChip chip, string name)
        {
            _registeredChips.Add(new ScheduledChipInfo
            {
                Chip = chip,
                Frequency = 0,
                Name = name,
                FrequencyExplicitlySet = false
            });
        }

        /// <summary>Register a chip for frequency-based scheduling. <paramref name="explicitlySet"/> = true when the caller supplied the frequency explicitly via <c>.WithFrequency()</c>; false when the frequency was auto-detected from <see cref="ChipAttribute"/>.</summary>
        internal void RegisterScheduledChip(IChip chip, double frequency, string name, bool explicitlySet = true)
        {
            _scheduledChips.Add(new ScheduledChipInfo
            {
                Chip = chip,
                Frequency = frequency,
                Name = name,
                FrequencyExplicitlySet = explicitlySet
            });
        }

        /// <summary>Track a chip for lifecycle registration at <see cref="Build"/> time. The chip will be registered via <see cref="SystemBus.RegisterDevice"/> so <see cref="SystemBus.Reset"/> resets it without the machine needing to call it explicitly. Used for chips behind lambda handlers.</summary>
        internal void TrackLifecycleDevice(IChip device)
        {
            _lifecycleDevices.Add(device);
        }

        /// <summary>
        /// Lists a chip with the parts of the board, unless the chain has it already. A chip in the memory
        /// map or in the list is reset by the bus; a second entry would reset it twice.
        /// </summary>
        internal void TrackLifecycleDeviceOnce(IChip device)
        {
            for (int i = 0; i < _registeredChips.Count; i++)
            {
                if (ReferenceEquals(_registeredChips[i].Chip, device))
                {
                    return;
                }
            }
            for (int i = 0; i < _lifecycleDevices.Count; i++)
            {
                if (ReferenceEquals(_lifecycleDevices[i], device))
                {
                    return;
                }
            }
            _lifecycleDevices.Add(device);
        }

        /// <summary>Access the underlying <see cref="MemoryMapper"/> for advanced scenarios (directly install an <see cref="IMemoryDevice"/> that needs slow-path dispatch).</summary>
        public MemoryMapper GetMemoryMapper() => _memoryMapper;

        /// <summary>Access the underlying <see cref="IOPortMapper"/> for advanced scenarios.</summary>
        public IOPortMapper GetIOPortMapper() => _ioPortMapper;

        /// <summary>Resolve a path via the configured resolver, or return the filename unchanged if no resolver was set.</summary>
        public string ResolvePath(string filename) => _pathResolver?.Invoke(filename) ?? filename;

        /// <summary>Register a bankable ROM for deferred paging setup at <see cref="Build"/>.</summary>
        internal void RegisterBankableROM(BankableDeviceInfo deviceInfo) => _bankableROMs.Add(deviceInfo);

        /// <summary>Register a ROM-or-RAM toggling region for deferred paging setup.</summary>
        internal void RegisterBankedRegion(BankedRegionDef region) => _bankedRegions.Add(region);

        /// <summary>Register a page-relocation region for deferred paging setup.</summary>
        internal void RegisterRelocatableRegion(RelocatableRegionDef region) => _relocatableRegions.Add(region);

        /// <summary>Register a controller-gated I/O device for deferred paging setup.</summary>
        internal void RegisterGatedIoDevice(GatedIoDef gated) => _gatedIoDevices.Add(gated);

        /// <summary>Register an always-visible windowed I/O device for deferred paging setup.</summary>
        internal void RegisterWindowedIoDevice(WindowedIoDef windowed) => _windowedIoDevices.Add(windowed);

        /// <summary>True when any banking / paging feature has been declared (legacy bankable ROMs, ROM-or-RAM regions, relocation windows, or gated / windowed I/O).</summary>
        internal bool HasBankableROMs() => _bankableROMs.Count > 0 || _bankedRegions.Count > 0
            || _relocatableRegions.Count > 0 || _gatedIoDevices.Count > 0 || _windowedIoDevices.Count > 0;

        // ── Memory-space tracking (MMU-based architectures) ───────────────

        /// <summary>Register a memory space by ID and name.</summary>
        internal void RegisterMemorySpace(int spaceId, string spaceName)
        {
            _memorySpaces[spaceId] = spaceName;
            if (!_spaceFastMemory.ContainsKey(spaceId)) _spaceFastMemory[spaceId] = new List<FastMemoryDef>();
            if (!_spaceMemoryMappers.ContainsKey(spaceId)) _spaceMemoryMappers[spaceId] = new MemoryMapper();
        }

        /// <summary>Track a fast-memory region for a specific memory space.</summary>
        internal void TrackSpaceFastMemory(int spaceId, uint start, uint end, byte[] data, bool isReadOnly, string name)
        {
            if (!_spaceFastMemory.ContainsKey(spaceId)) _spaceFastMemory[spaceId] = new List<FastMemoryDef>();
            _spaceFastMemory[spaceId].Add(new FastMemoryDef
            {
                StartAddress = start,
                EndAddress = end,
                Data = data,
                IsReadOnly = isReadOnly,
                Name = name
            });
        }

        /// <summary>Return the slow-path <see cref="MemoryMapper"/> for a specific memory space (creates one on first access).</summary>
        internal MemoryMapper GetSpaceMemoryMapper(int spaceId)
        {
            if (!_spaceMemoryMappers.ContainsKey(spaceId)) _spaceMemoryMappers[spaceId] = new MemoryMapper();
            return _spaceMemoryMappers[spaceId];
        }

        /// <summary>True when any memory spaces have been registered.</summary>
        internal bool HasMemorySpaces => _memorySpaces.Count > 0 || _spaceFastMemory.Count > 0 || _spaceMemoryMappers.Count > 0;

        // ── Build ───────────────────────────────────────────────────────────

        /// <summary>
        /// Materialise the configured bus. Logs the memory map + I/O map + scheduled
        /// chips for diagnostics, then installs every tracked fast-memory range on
        /// the bus in registration order. Returns the ready-to-run <see cref="SystemBus"/>.
        /// </summary>
        public SystemBus Build()
        {
            Logger.Log("=== MachineBuilder Memory Map ===", Logger.LogLevel.Device);

            IReadOnlyList<IMemoryDevice> memoryDevices = _memoryMapper.GetDevices();
            Logger.Log($"Memory Devices: {memoryDevices.Count}", Logger.LogLevel.Device);
            for (int i = 0; i < memoryDevices.Count; i++)
            {
                IMemoryDevice device = memoryDevices[i];
                uint size = device.EndAddress - device.StartAddress + 1;
                Logger.Log($"  [{i}] {device.Name} ({device.ChipType}) at ${device.StartAddress:X4}-${device.EndAddress:X4} ({size} bytes)", Logger.LogLevel.Device);
            }

            IReadOnlyList<IIODevice> ioDevices = _ioPortMapper.GetDevices();
            Logger.Log($"I/O Devices: {ioDevices.Count}", Logger.LogLevel.Device);
            for (int i = 0; i < ioDevices.Count; i++)
            {
                IIODevice device = ioDevices[i];
                Logger.Log($"  [{i}] {device.Name} ({device.ChipType}) at ports ${device.StartPort:X2}-${device.EndPort:X2}", Logger.LogLevel.Device);
            }

            if (_scheduledChips.Count > 0)
            {
                Logger.Log($"Scheduled Chips: {_scheduledChips.Count}", Logger.LogLevel.Device);
                for (int i = 0; i < _scheduledChips.Count; i++)
                {
                    ScheduledChipInfo sc = _scheduledChips[i];
                    string source = sc.FrequencyExplicitlySet ? "WithFrequency()" : "[Chip]";
                    Logger.Log($"  [{i}] {sc.Name} — {sc.Frequency:F2} Hz (from {source})", Logger.LogLevel.Device);
                }
            }

            SystemBus systemBus;
            bool pagingActive = HasBankableROMs();
            if (pagingActive)
            {
                Logger.Log($"[MachineBuilder] Detected {_bankableROMs.Count} bankable ROM(s) — building with paging", Logger.LogLevel.Device);

                // Banking mode: any fast-path RAM/ROM declarations become slow-path devices so the PagedMemoryMapper can see them with its priority system. Otherwise the fast-path on the bus wins every lookup and banks become invisible.
                for (int i = 0; i < _fastMemoryRanges.Count; i++)
                {
                    FastMemoryDef range = _fastMemoryRanges[i];
                    if (range.IsReadOnly)
                    {
                        Memory.ROM rom = new Memory.ROM(range.StartAddress, range.EndAddress - range.StartAddress + 1, range.Data, range.Name);
                        _memoryMapper.InstallDevice(rom, range.Name);
                    }
                    else
                    {
                        Memory.RAM ram = new Memory.RAM(range.StartAddress, range.EndAddress - range.StartAddress + 1, range.Name);
                        for (int j = 0; j < range.Data.Length && j < ram.RawData.Length; j++) ram.RawData[j] = range.Data[j];
                        _memoryMapper.InstallDevice(ram, range.Name);
                    }
                }
                _fastMemoryRanges.Clear();

                systemBus = BuildWithPaging();
            }
            else
            {
                systemBus = new SystemBus(_memoryMapper, _ioPortMapper, _scheduledChips, _registeredChips);
            }

            for (int i = 0; i < _fastMemoryRanges.Count; i++)
            {
                FastMemoryDef range = _fastMemoryRanges[i];
                systemBus.InstallFastMemory(range.StartAddress, range.EndAddress, range.Data, range.IsReadOnly, range.Name, range.MemoryType);
            }

            for (int i = 0; i < _overlays.Count; i++)
            {
                OverlayDef overlay = _overlays[i];
                systemBus.InstallOverlay(overlay.StartAddress, overlay.EndAddress, overlay.Data, overlay.ReadOnly, overlay.Name, overlay.Enabled, disableOnWrite: false, overlay.DropsWrites);
            }

            if (HasMemorySpaces)
            {
                InstallMemorySpaces(systemBus);
            }

            if (_cpuArch == CpuArchitecture.Z80 || _cpuArch == CpuArchitecture.I8080)
            {
                systemBus.SetIOPortMask(8);
                Logger.Log($"[MachineBuilder] Auto-set 8-bit I/O port mask for {_cpuArch}", Logger.LogLevel.Device);
            }

            for (int i = 0; i < _lifecycleDevices.Count; i++)
            {
                systemBus.RegisterDevice(_lifecycleDevices[i]);
            }

            systemBus.Wiring = Wiring;

            ValidateBuild(systemBus);

            Logger.Log("=================================", Logger.LogLevel.Device);
            return systemBus;
        }

        /// <summary>
        /// Build path for machines that register bankable ROMs. Constructs a
        /// <see cref="PagedMemoryMapper"/> with priority-based dispatch
        /// (I/O over ROM overlays over base RAM), wires every registered ROM
        /// into it as a <see cref="BankableROM"/> + <see cref="PageRegion"/>,
        /// and wraps the whole paged mapper as a single <see cref="Abstractions.Chips.IMemoryDevice"/>
        /// that covers the full address space.
        /// </summary>
        private SystemBus BuildWithPaging()
        {
            // Pass the threshold through: PagedMemoryMapper gates its own priority-3a I/O tier on
            // the same address, so leaving it at the constructor default while the builder promoted
            // devices at a lower address would promote them and then never consult them.
            PagedMemoryMapper pagedMemory = new PagedMemoryMapper(_mmioPromotionThreshold);
            _pagedMemory = pagedMemory;

            // Step 1: Base RAM (priority 1).
            //
            // PagedMemoryMapper holds exactly ONE base-RAM device (its read / write paths and the
            // fast-memory installation all test that single reference). A machine that declares a
            // second RAM region therefore cannot be served by this path: the extra regions would
            // simply never answer, and every access into them would read as unmapped. That used to
            // happen silently -- the loop took the first RAM and dropped the rest without a word,
            // producing a machine with a quietly wrong memory map. Say so instead.
            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            IMemoryDevice? baseRam = null;
            int ramCount = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                IMemoryDevice dev = devices[i];
                if (dev is Memory.RAM || dev is Memory.RAM32)
                {
                    ramCount++;
                    if (baseRam == null) baseRam = dev;
                    else
                    {
                        Logger.Log(
                            $"[BuildWithPaging] ERROR: RAM region '{dev.Name}' (${dev.StartAddress:X4}-${dev.EndAddress:X4}) "
                            + $"cannot be mapped — the paging path supports a single base-RAM region and '{baseRam.Name}' already claims it",
                            Logger.LogLevel.Error);
                    }
                }
            }

            if (ramCount > 1)
            {
                throw new InvalidOperationException(
                    $"MachineBuilder: the paging build path supports exactly one base-RAM region, but {ramCount} were declared. "
                    + "Merge them into a single RAM device, or extend PagedMemoryMapper to hold a list of base-RAM regions "
                    + "(its ReadByte / WriteByte / fast-memory paths each assume the single _baseRAM reference).");
            }

            if (baseRam != null) pagedMemory.SetBaseRAM(baseRam);

            // Step 2: Page regions for bankable ROMs (priority 2).
            for (int i = 0; i < _bankableROMs.Count; i++)
            {
                BankableDeviceInfo devInfo = _bankableROMs[i];
                if (devInfo.Controller is not IBankController controller)
                {
                    Logger.Log($"[BuildWithPaging] ERROR: {devInfo.Name} has no valid banking controller", Logger.LogLevel.Error);
                    continue;
                }

                Logger.Log($"[BuildWithPaging] Creating PageRegion for '{devInfo.Name}' (region: {devInfo.RegionName})", Logger.LogLevel.Device);
                PageRegion pageRegion = new PageRegion(devInfo.Name, devInfo.RegionName, controller);

                BankableROM romDevice = new BankableROM(0, (uint)devInfo.RomData.Length, devInfo.RomData, devInfo.Name);

                for (int b = 0; b < devInfo.Banks.Count; b++)
                {
                    BankDefinition bankDef = devInfo.Banks[b];
                    Logger.Log($"[BuildWithPaging]   Bank {bankDef.BankId} '{bankDef.Name}' with {bankDef.Mappings.Count} mapping(s)", Logger.LogLevel.Device);

                    MemoryBank memoryBank = new MemoryBank(bankDef.BankId, bankDef.Name, romDevice, priority: 2);

                    for (int m = 0; m < bankDef.Mappings.Count; m++)
                    {
                        AddressMapping mapping = bankDef.Mappings[m];
                        memoryBank.AddMapping(mapping.CpuStartAddress, mapping.CpuEndAddress, mapping.RomOffset);
                        Logger.Log($"[BuildWithPaging]     Mapping: CPU ${mapping.CpuStartAddress:X4}-${mapping.CpuEndAddress:X4} → ROM offset ${mapping.RomOffset:X4}", Logger.LogLevel.Device);
                    }

                    pageRegion.AddBank(memoryBank);
                }

                pagedMemory.AddPage(pageRegion);
            }

            // Step 2b: ROM-or-RAM toggling regions (priority 2) — bank 0 = ROM body,
            // bank 1 = transparent (yields to base RAM). Controlled live by the
            // region's IBankController (C128 BASIC-LO / BASIC-HI / KERNAL).
            for (int i = 0; i < _bankedRegions.Count; i++)
            {
                BankedRegionDef def = _bankedRegions[i];
                Logger.Log($"[BuildWithPaging] Creating ROM-or-RAM PageRegion '{def.Name}' (region: {def.RegionName}) ${def.StartAddress:X4}-${def.EndAddress:X4}", Logger.LogLevel.Device);

                PageRegion region = new PageRegion(def.Name, def.RegionName, def.Controller);

                // Bank 0 — the ROM body. The bankable ROM is sized to the data; the
                // mapping covers each declared CPU window at the supplied ROM offset.
                BankableROM romDevice = new BankableROM(0, (uint)def.RomData.Length, def.RomData, def.Name);
                MemoryBank romBank = new MemoryBank(BankedRegionDef.RomBankId, def.Name + "_ROM", romDevice, BankKind.Rom, priority: 2);
                for (int w = 0; w < def.Windows.Count; w++)
                {
                    AddressMapping win = def.Windows[w];
                    romBank.AddMapping(win.CpuStartAddress, win.CpuEndAddress, win.RomOffset);
                }
                region.AddBank(romBank);

                // Bank 1 — transparent: covers the same windows but yields to base RAM.
                MemoryBank ramBank = new MemoryBank(BankedRegionDef.RamBankId, def.Name + "_RAM", null, BankKind.Transparent, priority: 2);
                for (int w = 0; w < def.Windows.Count; w++)
                {
                    AddressMapping win = def.Windows[w];
                    ramBank.AddMapping(win.CpuStartAddress, win.CpuEndAddress, 0);
                }
                region.AddBank(ramBank);

                pagedMemory.AddPage(region);
            }

            // Step 2c: page-relocation regions (priority 1.5) — pure address-translation
            // windows driven by an IPageTranslator (C128 zero-page / stack relocation).
            for (int i = 0; i < _relocatableRegions.Count; i++)
            {
                RelocatableRegionDef def = _relocatableRegions[i];
                Logger.Log($"[BuildWithPaging] Creating relocation PageRegion '{def.Name}' (region: {def.RegionName}) ${def.StartAddress:X4}-${def.EndAddress:X4}", Logger.LogLevel.Device);
                PageRegion region = new PageRegion(def.Name, def.RegionName, def.Translator, def.StartAddress, def.EndAddress);
                pagedMemory.AddPage(region);
            }

            // Step 3: MMIO devices (priority 3) — anything registered at or above the promotion
            // threshold auto-promotes. The threshold defaults to the C64/C128 top page and is
            // overridable per machine with WithMmioPromotionThreshold.
            for (int i = 0; i < devices.Count; i++)
            {
                IMemoryDevice dev = devices[i];
                if (dev.StartAddress >= _mmioPromotionThreshold)
                {
                    pagedMemory.AddIODevice(dev);
                    Logger.Log($"[BuildWithPaging] MMIO device {dev.Name} at ${dev.StartAddress:X4}-${dev.EndAddress:X4}", Logger.LogLevel.Device);
                }
            }

            // Step 3b: controller-gated I/O devices (priority 3, conditional) — answer
            // only while their visibility controller says the region is banked in
            // (C128 $D000-$DFFF I/O block). Below $FF00, so they never auto-promote.
            for (int i = 0; i < _gatedIoDevices.Count; i++)
            {
                GatedIoDef def = _gatedIoDevices[i];
                pagedMemory.AddGatedIODevice(def.Device, def.Controller, def.RegionName);
                Logger.Log($"[BuildWithPaging] Gated I/O device {def.Device.Name} at ${def.Device.StartAddress:X4}-${def.Device.EndAddress:X4} (region: {def.RegionName})", Logger.LogLevel.Device);
            }

            // Step 3c: always-visible windowed I/O devices (priority 3, highest) — a
            // device restricted to an explicit window even though its IsMappedAddress
            // claims more (C128 MMU $FF00-$FF04 load-config registers).
            for (int i = 0; i < _windowedIoDevices.Count; i++)
            {
                WindowedIoDef def = _windowedIoDevices[i];
                pagedMemory.AddWindowedIODevice(def.Device, def.StartAddress, def.EndAddress);
                Logger.Log($"[BuildWithPaging] Windowed I/O device {def.Device.Name} at ${def.StartAddress:X4}-${def.EndAddress:X4}", Logger.LogLevel.Device);
            }

            // Step 4: Wrap the paged memory in a conventional MemoryMapper so SystemBus can treat it as a single device.
            MemoryMapper wrapper = new MemoryMapper();
            wrapper.InstallDevice(pagedMemory, "PagedMemory");

            return new SystemBus(wrapper, _ioPortMapper, _scheduledChips, _registeredChips);
        }

        private void InstallMemorySpaces(SystemBus systemBus)
        {
            // Snapshot dictionary contents into arrays so iteration uses index-based for loops (per skill rules).
            int[] namedKeys = new int[_memorySpaces.Count];
            string[] namedValues = new string[_memorySpaces.Count];
            _memorySpaces.Keys.CopyTo(namedKeys, 0);
            _memorySpaces.Values.CopyTo(namedValues, 0);

            int[] fastKeys = new int[_spaceFastMemory.Count];
            List<FastMemoryDef>[] fastValues = new List<FastMemoryDef>[_spaceFastMemory.Count];
            _spaceFastMemory.Keys.CopyTo(fastKeys, 0);
            _spaceFastMemory.Values.CopyTo(fastValues, 0);

            int[] mapperKeys = new int[_spaceMemoryMappers.Count];
            MemoryMapper[] mapperValues = new MemoryMapper[_spaceMemoryMappers.Count];
            _spaceMemoryMappers.Keys.CopyTo(mapperKeys, 0);
            _spaceMemoryMappers.Values.CopyTo(mapperValues, 0);

            int maxSpace = 0;
            for (int i = 0; i < namedKeys.Length; i++) { if (namedKeys[i] > maxSpace) maxSpace = namedKeys[i]; }
            for (int i = 0; i < fastKeys.Length; i++) { if (fastKeys[i] > maxSpace) maxSpace = fastKeys[i]; }
            for (int i = 0; i < mapperKeys.Length; i++) { if (mapperKeys[i] > maxSpace) maxSpace = mapperKeys[i]; }

            int spaceCount = maxSpace + 1;

            // Plumb the fluent-builder space names (SpaceMemoryBuilder.Space(id, name))
            // through ConfigureMemorySpaces so each MemorySpace carries its
            // declared name — surfaces in chip.list, the DAP variable browser,
            // and the Logger output below. A slot without a declared name
            // gets the placeholder "space N" so every slot is named (the bus
            // contract requires it).
            string[] names = new string[spaceCount];
            for (int i = 0; i < spaceCount; i++) names[i] = "space " + i.ToString();
            for (int i = 0; i < namedKeys.Length; i++)
            {
                int idx = namedKeys[i];
                if (idx >= 0 && idx < spaceCount) names[idx] = namedValues[i];
            }
            systemBus.ConfigureMemorySpaces(names);
            Logger.Log($"[MachineBuilder] Configured {spaceCount} memory space(s)", Logger.LogLevel.Device);

            IReadOnlyList<MemorySpace>? finalSpaces = systemBus.MemorySpaces;
            if (finalSpaces != null)
            {
                for (int i = 0; i < finalSpaces.Count; i++)
                {
                    Logger.Log($"  Space {i}: {finalSpaces[i].Name}", Logger.LogLevel.Device);
                }
            }

            for (int k = 0; k < fastKeys.Length; k++)
            {
                int spaceId = fastKeys[k];
                List<FastMemoryDef> ranges = fastValues[k];
                for (int i = 0; i < ranges.Count; i++)
                {
                    FastMemoryDef range = ranges[i];
                    systemBus.InstallSpaceFastMemory(spaceId, range.StartAddress, range.EndAddress, range.Data, range.IsReadOnly, range.Name);
                }
            }

            for (int k = 0; k < mapperKeys.Length; k++)
            {
                int spaceId = mapperKeys[k];
                MemoryMapper sourceMapper = mapperValues[k];
                MemoryMapper targetMapper = systemBus.GetSpaceMapper(spaceId);
                IReadOnlyList<IMemoryDevice> sourceDevices = sourceMapper.GetDevices();
                for (int i = 0; i < sourceDevices.Count; i++)
                {
                    IMemoryDevice dev = sourceDevices[i];
                    string devName = sourceMapper.GetDeviceName(dev) ?? dev.Name;
                    targetMapper.InstallDevice(dev, devName);
                }
            }

        }

        private void ValidateBuild(SystemBus systemBus)
        {
            bool hasDisplay = false;
            bool hasSoundChip = false;
            for (int i = 0; i < _registeredChips.Count; i++)
            {
                if (_registeredChips[i].Chip is IDisplayChip) hasDisplay = true;
                if (_registeredChips[i].Chip is ISoundChip) hasSoundChip = true;
            }

            if (!hasDisplay && !hasSoundChip)
            {
                Logger.Log("[MachineBuilder] NOTE: No display or sound chip registered (headless machine).", Logger.LogLevel.Device);
            }

            for (int i = 0; i < _scheduledChips.Count; i++)
            {
                if (_scheduledChips[i].Chip is IDisplayChip && _scheduledChips[i].Frequency < 1000)
                {
                    Logger.Log($"[MachineBuilder] WARNING: Display chip '{_scheduledChips[i].Name}' scheduled at {_scheduledChips[i].Frequency:F0} Hz — scanline-based displays need CPU-rate clocking. Clock directly in Cpu_OnClockOut instead.", Logger.LogLevel.Warning);
                }
            }

            IReadOnlyList<IMemoryDevice> memDevices = _memoryMapper.GetDevices();
            for (int i = 0; i < memDevices.Count; i++)
            {
                IMemoryDevice dev = memDevices[i];
                if (dev is ISoundChip && dev.Size < 32)
                {
                    Logger.Log($"[MachineBuilder] WARNING: Sound chip '{dev.Name}' installed in MemoryMapper at 0x{dev.StartAddress:X4}-0x{dev.EndAddress:X4} (size {dev.Size}) — this is likely a port-mapped chip; use IOBuilder.Chip or SystemBus.RegisterChip for discovery only.", Logger.LogLevel.Warning);
                }
            }

            if (_cpuArch == CpuArchitecture.Unknown && _ioPortMapper.GetDevices().Count > 0)
            {
                Logger.Log("[MachineBuilder] HINT: I/O port handlers registered but no CPU type set. Call .WithCpuType(CpuArchitecture.Z80) for 8-bit port masking.", Logger.LogLevel.Device);
            }
        }
    }
}
