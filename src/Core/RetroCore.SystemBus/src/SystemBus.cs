//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Canonical three-tier <see cref="ISystemBus"/> implementation.
    /// <list type="bullet">
    ///   <item><description><b>Tier 0 (Overlays)</b>: runtime-toggleable ROM/GFX regions checked BEFORE the fast path.</description></item>
    ///   <item><description><b>Tier 1 (Fast Path)</b>: direct byte[] array access for RAM and ROM — handles 99% of accesses without virtual dispatch.</description></item>
    ///   <item><description><b>Tier 2 (Slow Path)</b>: per-device <see cref="MemoryMapper"/> / <see cref="IOPortMapper"/> dispatch — covers memory-mapped chipset registers and I/O ports.</description></item>
    /// </list>
    ///
    /// <para>The search goes in that order, but only once for each run of addresses: the answers of tiers 0 and 1 are kept in a
    /// <see cref="MemoryAreaTable"/> and those of the memory devices in a <see cref="DeviceMap"/>, until the map changes.</para>
    ///
    /// <para><b>How machines use it</b> (per PACKAGE-STANDARD.md — never subclass):</para>
    /// <list type="number">
    ///   <item><description>Create a <see cref="SystemBus"/> instance.</description></item>
    ///   <item><description>Install contiguous memory with <see cref="InstallFastMemory"/> (RAM / ROM regions).</description></item>
    ///   <item><description>Install toggleable regions with <see cref="InstallOverlay(uint, uint, byte[], bool, string, bool)"/> and flip at runtime via <see cref="SetOverlayEnabled"/> (e.g., CP/M ROM-at-0x0000 toggled by an I/O port).</description></item>
    ///   <item><description>Attach peripheral chips via <see cref="AttachMemoryDevice"/> / <see cref="AttachIODevice"/> / <see cref="AttachIODevice16"/>.</description></item>
    ///   <item><description>Wire any custom port-level behaviour as an <see cref="IIODevice"/> — a <see cref="LambdaIOHandler"/> is usually the right pick.</description></item>
    /// </list>
    /// </summary>
    public class SystemBus : ISystemBus, IBusTraceProvider, IWordIoAccessSource
    {
        // The line of a SuperSPARC (TryReadPhysicalLine).
        private const uint LineBytes = 32;

        // TIER 0 — memory overlays (runtime-toggleable regions, checked before fast path)
        private MemoryOverlay[] _overlays;
        private int _overlayCount;

        // TIER -1 — pre-overlay memory intercept for banked / paged expansions
        // (e.g. the Dragon NX32 512KB cartridge). Checked BEFORE overlays so a
        // banked window can override even ROM overlays + base RAM. Null = none
        // (one null check on the hot path when unset).
        private IMemoryIntercept? _memoryIntercept;

        // TIER 1 — fast-path RAM / ROM ranges
        private FastMemoryRange[] _fastRanges;
        private int _fastRangeCount;

        // Names of the fast ranges, index-parallel to _fastRanges. Kept beside the
        // array rather than inside FastMemoryRange so the hot-path struct stays free
        // of a reference field; only GetMemoryRegions reads them.
        private string[] _fastRangeNames;

        // TIER 2 — slow-path device mappers
        private readonly MemoryMapper _memoryMapper;
        private readonly IOPortMapper _ioPortMapper;
        private IOPortMapper16? _ioPortMapper16;

        private uint _addressMask = 0xFFFFFFFF;   // Default: no masking (32-bit)
        private ushort _ioPortMask = 0xFFFF;      // Default: 16-bit I/O ports (x86). Set to 0xFF for Z80/8080.
        private IMemoryStreamer? _memoryStreamer; // Opt-in: null until the UI attaches one
        private MemoryBusTrace? _trace;           // the bus's one trace for bus.* / MCP; built on first ask, in the streamer slot only while recording
        private readonly List<ScheduledChipInfo> _scheduledChips;
        private readonly List<ScheduledChipInfo> _registeredChips;
        private readonly List<IChip> _lifecycleDevices = new();

        private Endian _endian = Endian.LittleEndian;

        // Per-space memory (MMU-based architectures like 68010/Sun-2 with
        // multiple function codes / address spaces). One canonical owner per
        // slot — see MemorySpace for the per-space hot path. The five parallel
        // arrays this used to maintain (_spaceFastRanges / _spaceFastRangeCounts
        // / _spaceMappers / _spaceUnmappedHandlers / _spaceUnmappedDefaults)
        // are gone — every concern is now a field on MemorySpace at the same
        // slot index.
        private MemorySpace[]? _spaces;

        // Flat-path (non-space) unmapped-access policy. Mirrors the per-space
        // MemorySpace.UnmappedHandler / UnmappedDefault, but for machines whose
        // CPU reads through the flat ReadMemory / WriteMemory path (no
        // IAddressTranslator routing to ReadPhysical). Default: null handler +
        // 0xFF bus-float, which preserves the historical "unmapped reads return
        // 0xFF" behaviour for every machine that does not opt in.
        private UnmappedAccessCallback? _unmappedHandler;
        private byte _unmappedDefault = 0xFF;

        // RAM ranges a CPU reads and writes directly (OpenDirectWindow), and the subscribers of
        // MemoryAccessed: subscribing closes those windows, so the lock covers both.
        private readonly object _windowLock = new object();
        private DirectMemoryWindow[] _windows = Array.Empty<DirectMemoryWindow>();
        // Page tables of paged memory devices a CPU reads and writes plain memory through (OpenPagedMemoryWindow),
        // under the same lock and the same rules as the windows above.
        private PagedMemoryWindow[] _pagedWindows = Array.Empty<PagedMemoryWindow>();
        private MemoryAccessedHandler? _memoryAccessed;

        // What answers each address, found before, so the overlays and ranges are not searched for each access. There is
        // one table for each setting of the overlays, so a machine that switches banks finds its tables again.
        private readonly List<MemoryAreaTable> _areaTables = new List<MemoryAreaTable>();
        // The places of the table in use.
        private MemoryArea[] _areas;
        private int _areaShift;
        // True while an intercept, a streamer or a listener wants to know of each access.
        private bool _isObserved;

        /// <summary>Construct an empty bus. Pass optional chip lists (usually left to default) for frequency-based scheduling metadata.</summary>
        public SystemBus(List<ScheduledChipInfo>? scheduledChips = null, List<ScheduledChipInfo>? registeredChips = null)
            : this(new MemoryMapper(), new IOPortMapper(), scheduledChips, registeredChips)
        {
        }

        /// <summary>Construct with pre-built mappers — used by advanced scenarios (paged memory, custom dispatchers).</summary>
        public SystemBus(MemoryMapper memoryMapper, IOPortMapper ioPortMapper,
            List<ScheduledChipInfo>? scheduledChips = null,
            List<ScheduledChipInfo>? registeredChips = null)
        {
            _overlays = new MemoryOverlay[4];
            _overlayCount = 0;

            _fastRanges = new FastMemoryRange[8];
            _fastRangeNames = new string[8];
            _fastRangeCount = 0;

            _memoryMapper = memoryMapper ?? throw new ArgumentNullException(nameof(memoryMapper));
            _ioPortMapper = ioPortMapper ?? throw new ArgumentNullException(nameof(ioPortMapper));

            _scheduledChips = scheduledChips ?? new List<ScheduledChipInfo>();
            _registeredChips = registeredChips ?? new List<ScheduledChipInfo>(_scheduledChips);

            // A device added or removed, or the mapper's per-access logging switched, changes
            // whether a paged read window may stay open.
            _memoryMapper.Changed = RefreshDirectWindows;
            _areaShift = MemoryAreaTable.ShiftFor(_addressMask);
            _areas = AreaTableInUse().Places;
        }

        // ── Fast-memory install (RAM / ROM) ─────────────────────────────────

        /// <summary>
        /// Install a contiguous fast-path RAM or ROM region. Address masking
        /// enables authentic ROM mirroring when the data is smaller than the
        /// mapped region (e.g., 8KB ROM in a 64KB window).
        /// </summary>
        public void InstallFastMemory(uint startAddr, uint endAddr, byte[] data, bool isReadOnly, string name, ushort memoryType = 0)
        {
            if (_fastRangeCount >= _fastRanges.Length)
            {
                Array.Resize(ref _fastRanges, _fastRanges.Length * 2);
                Array.Resize(ref _fastRangeNames, _fastRanges.Length);
            }

            _fastRangeNames[_fastRangeCount] = name ?? string.Empty;

            uint regionSize = endAddr - startAddr + 1;
            uint addressMask;
            if (data.Length < regionSize)
            {
                addressMask = (uint)(data.Length - 1);
                Logger.Log($"[SystemBus] {name}: mirroring mask 0x{addressMask:X} (data.Length={data.Length:X}, regionSize={regionSize:X})", Logger.LogLevel.Device);
                if ((data.Length & addressMask) != 0)
                {
                    Logger.Log($"[SystemBus] WARNING: ROM/RAM size {data.Length} is not power of 2 — masking may not work correctly", Logger.LogLevel.Warning);
                }
            }
            else
            {
                addressMask = 0xFFFFFFFF;
            }

            _fastRanges[_fastRangeCount++] = new FastMemoryRange(
                startAddr,
                endAddr,
                data,
                addressMask,
                isReadOnly,
                memoryType
            );

            string mirrorInfo = data.Length < regionSize
                ? $" (mirrored {regionSize / data.Length}x via address masking)"
                : string.Empty;
            Logger.Log($"[SystemBus] Installed fast {(isReadOnly ? "ROM" : "RAM")}: {name} at 0x{startAddr:X5}-0x{endAddr:X5} ({data.Length} bytes){mirrorInfo}",
                Logger.LogLevel.Device);
            ChangeMemoryMap();
        }

        /// <summary>
        /// Remove every fast-path range whose start address equals <paramref name="startAddr"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Cold path; the default-space twin of <see cref="RemoveSpaceFastMemory"/>. Used to
        /// change a region installed at a fixed base at run time, for example a PC/AT's extended
        /// RAM when its size is changed by a machine option. Without removal a second
        /// <see cref="InstallFastMemory"/> at the same base only appends a shadowed range: the
        /// linear scan returns the first match, so the old region keeps answering.
        /// </para>
        /// <para>
        /// A <see cref="DirectMemoryWindow"/> on a removed range is closed for good (its
        /// <see cref="DirectMemoryWindow.Data"/> becomes null), so a CPU never keeps reading
        /// the old array.
        /// </para>
        /// </remarks>
        /// <param name="startAddr">Start address of the range(s) to remove.</param>
        /// <returns>The number of ranges removed (0 when none matched).</returns>
        public int RemoveFastMemory(uint startAddr)
        {
            int removed = 0;
            int write = 0;
            for (int read = 0; read < _fastRangeCount; read++)
            {
                if (_fastRanges[read].StartAddress == startAddr)
                {
                    removed++;
                    continue;
                }
                if (write != read)
                {
                    _fastRanges[write] = _fastRanges[read];
                    _fastRangeNames[write] = _fastRangeNames[read];
                }
                write++;
            }
            for (int i = write; i < _fastRangeCount; i++)
            {
                // Drop the reference so the removed array can be collected.
                _fastRanges[i] = default;
                _fastRangeNames[i] = string.Empty;
            }
            _fastRangeCount = write;
            if (removed > 0)
            {
                Logger.Log($"[SystemBus] Removed {removed} fast range(s) at 0x{startAddr:X5}", Logger.LogLevel.Device);
                ChangeMemoryMap();
            }
            return removed;
        }

        // ── Overlay install / toggle ────────────────────────────────────────

        /// <summary>
        /// Install a toggleable memory overlay. Overlays are checked BEFORE
        /// the fast path so the machine can switch ROM in/out at runtime
        /// (e.g., CP/M RAM configuration written to I/O port 0/1).
        /// </summary>
        public void InstallOverlay(uint startAddress, uint endAddress, byte[] data, bool readOnly, string name, bool enabled = false)
        {
            InstallOverlay(startAddress, endAddress, data, readOnly, name, enabled, disableOnWrite: false);
        }

        /// <summary>
        /// Install a toggleable memory overlay that can also switch itself off on the first write
        /// into its range (<paramref name="disableOnWrite"/>), the way the Macintosh SE leaves its
        /// power-on ROM overlay.
        /// </summary>
        /// <param name="startAddress">
        /// First address covered.
        /// </param>
        /// <param name="endAddress">
        /// Last address covered.
        /// </param>
        /// <param name="data">
        /// Backing bytes.
        /// </param>
        /// <param name="readOnly">
        /// True for a ROM overlay; writes then pass through to the memory underneath.
        /// </param>
        /// <param name="name">
        /// Name used by <see cref="SetOverlayEnabled"/>.
        /// </param>
        /// <param name="enabled">
        /// Whether the overlay starts enabled.
        /// </param>
        /// <param name="disableOnWrite">
        /// True to switch the overlay off on the first write into its range while enabled.
        /// </param>
        /// <param name="dropsWrites">
        /// True when a write into the range of a read-only overlay is lost while it is enabled.
        /// </param>
        public void InstallOverlay(uint startAddress, uint endAddress, byte[] data, bool readOnly, string name, bool enabled, bool disableOnWrite, bool dropsWrites = false)
        {
            if (_overlayCount >= _overlays.Length)
            {
                Array.Resize(ref _overlays, _overlays.Length * 2);
            }

            _overlays[_overlayCount] = new MemoryOverlay
            {
                StartAddress = startAddress,
                EndAddress = endAddress,
                Data = data,
                ReadOnly = readOnly,
                Enabled = enabled,
                DisableOnWrite = disableOnWrite,
                DropsWrites = dropsWrites,
                Name = name
            };
            _overlayCount++;
            ChangeMemoryMap();

            Logger.Log($"[SystemBus] Installed overlay '{name}' at 0x{startAddress:X4}-0x{endAddress:X4} " +
                $"({(readOnly ? "ROM" : "RAM")}, {(enabled ? "enabled" : "disabled")})", Logger.LogLevel.Device);
        }

        /// <summary>Toggle an installed overlay by name. Returns false if no overlay with that name exists.</summary>
        public bool SetOverlayEnabled(string name, bool enabled)
        {
            for (int i = 0; i < _overlayCount; i++)
            {
                if (_overlays[i].Name == name)
                {
                    // Machines that bank by overlay set all of them at each change of bank.
                    if (_overlays[i].Enabled == enabled) return true;
                    _overlays[i].Enabled = enabled;
                    RefreshDirectWindows();
                    return true;
                }
            }
            return false;
        }

        /// <summary>Current enabled state of an overlay, or false if no overlay with that name exists.</summary>
        public bool IsOverlayEnabled(string name)
        {
            for (int i = 0; i < _overlayCount; i++)
            {
                if (_overlays[i].Name == name)
                    return _overlays[i].Enabled;
            }
            return false;
        }

        /// <summary>
        /// Install (or clear) a pre-overlay memory intercept. It is consulted
        /// before overlays, fast ranges and the mapper, so a banked expansion
        /// (e.g. the Dragon NX32 512KB cartridge) can override ROM overlays and
        /// base RAM within its active window. Pass <c>null</c> to remove it.
        /// </summary>
        public void SetMemoryIntercept(IMemoryIntercept? intercept)
        {
            _memoryIntercept = intercept;
            RefreshDirectWindows();
        }

        /// <summary>
        /// Opens a <see cref="DirectMemoryWindow"/> on the RAM range that starts at
        /// <paramref name="start"/>, for a CPU to read and write directly while that is the same
        /// as going through the bus.
        /// </summary>
        /// <param name="start">
        /// Start address of a writable, unmirrored fast range installed with
        /// <see cref="InstallFastMemory"/>.
        /// </param>
        /// <returns>
        /// The window; the bus sets and clears its <see cref="DirectMemoryWindow.Data"/> from
        /// now on.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// No writable, unmirrored fast range starts at <paramref name="start"/>.
        /// </exception>
        public DirectMemoryWindow OpenDirectWindow(uint start)
        {
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (range.StartAddress == start && !range.IsReadOnly && range.AddressMask == 0xFFFFFFFF)
                {
                    DirectMemoryWindow window = new DirectMemoryWindow(range.StartAddress, range.EndAddress, range.Data);
                    lock (_windowLock)
                    {
                        DirectMemoryWindow[] grown = new DirectMemoryWindow[_windows.Length + 1];
                        Array.Copy(_windows, grown, _windows.Length);
                        grown[_windows.Length] = window;
                        _windows = grown;
                        RefreshDirectWindows();
                    }
                    return window;
                }
            }
            throw new ArgumentException($"No writable, unmirrored fast memory range starts at 0x{start:X8}.", nameof(start));
        }

        /// <summary>
        /// <see cref="OpenDirectWindow"/> for a caller that can do without one.
        /// </summary>
        /// <param name="start">Start address of the fast range.</param>
        /// <param name="length">How many bytes from there the window must cover.</param>
        /// <returns>The window, or null when no writable, unmirrored fast range starts there and covers them.</returns>
        public DirectMemoryWindow? TryOpenDirectWindow(uint start, uint length)
        {
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (range.StartAddress == start && !range.IsReadOnly && range.AddressMask == 0xFFFFFFFF
                    && range.EndAddress - range.StartAddress >= length - 1 && (uint)range.Data.Length >= length)
                {
                    return OpenDirectWindow(start);
                }
            }

            return null;
        }

        /// <summary>
        /// Opens a <see cref="PagedMemoryWindow"/> on the page table of a paged memory device
        /// attached to this bus, for a CPU to read plain memory from straight while that is the
        /// same as reading through the bus.
        /// </summary>
        /// <remarks>
        /// The window is open only while the device is on and the first device in the memory mapper and
        /// nothing in front of it (an intercept, an overlay, a fast range) or watching the bus
        /// (a streamer, a <see cref="MemoryAccessed"/> subscriber, the mapper's logging) would
        /// make a straight access differ from a bus access; see <see cref="PagedMemoryWindow"/>.
        /// </remarks>
        /// <param name="device">
        /// A paged device attached with <see cref="AttachMemoryDevice"/>.
        /// </param>
        /// <returns>
        /// The window; the bus sets and clears its <see cref="PagedMemoryWindow.ReadPages"/> and
        /// <see cref="PagedMemoryWindow.WritePages"/> from now on.
        /// </returns>
        public PagedMemoryWindow OpenPagedMemoryWindow(IPagedMemoryDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            device.EnabledChanged += RefreshDirectWindows;
            return AddPagedWindow(new PagedMemoryWindow(device));
        }

        /// <summary>
        /// Opens a <see cref="PagedMemoryWindow"/> on the bus's own memory (the ranges of
        /// <see cref="InstallFastMemory"/>), for a CPU on a board without a paged memory device.
        /// </summary>
        /// <remarks>
        /// A page is in the window while one unmirrored range holds all of it and no enabled overlay
        /// touches it; a page of ROM only for reads. Everything else - a memory device, a page two
        /// ranges share - goes over the bus. The window follows each change of the ranges and
        /// overlays, and is closed while anything watches the bus.
        /// </remarks>
        /// <param name="lastAddress">
        /// The last address to cover; it is rounded up to the end of its page of 4 KB. The tables
        /// take 24 bytes for each page.
        /// </param>
        /// <returns>The window.</returns>
        public PagedMemoryWindow OpenPagedMemoryWindow(uint lastAddress)
        {
            return AddPagedWindow(new PagedMemoryWindow(lastAddress | (PagedMemoryWindow.OwnPageBytes - 1u)));
        }

        private PagedMemoryWindow AddPagedWindow(PagedMemoryWindow window)
        {
            lock (_windowLock)
            {
                PagedMemoryWindow[] grown = new PagedMemoryWindow[_pagedWindows.Length + 1];
                Array.Copy(_pagedWindows, grown, _pagedWindows.Length);
                grown[_pagedWindows.Length] = window;
                _pagedWindows = grown;
                RefreshDirectWindows();
            }
            return window;
        }

        // ── Bus mask configuration ──────────────────────────────────────────

        /// <summary>Configure the I/O port address width. Z80/8080 = 8; x86 = 16; no-I/O architectures ignore this.</summary>
        public void SetIOPortMask(int portBits)
        {
            if (portBits <= 0 || portBits > 16)
            {
                _ioPortMask = 0xFFFF;
                return;
            }
            _ioPortMask = (ushort)((1 << portBits) - 1);
        }

        /// <inheritdoc/>
        public void SetAddressBusMask(int addressBits)
        {
            _addressMask = addressBits <= 0 || addressBits > 32 ? 0xFFFFFFFF : (uint)((1UL << addressBits) - 1);
            _areaShift = MemoryAreaTable.ShiftFor(_addressMask);
            ChangeMemoryMap();
        }

        // ── Memory read / write (three-tier) ────────────────────────────────

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadMemory(uint address) => ReadByteCore(address, true);

        // The byte read. report = false for the bytes of a 16- or 32-bit access on the slow
        // path, which reports itself once, whole (IMemoryStreamer: exactly one record per CPU
        // access, at its own width). The access event (watchpoints) still sees every byte.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadByteCore(uint address, bool report)
        {
            address &= _addressMask;
            if (_isObserved) return ReadObservedByte(address, report);
            MemoryArea area = AreaAt(address);
            byte[]? data = area.ReadData;
            return data != null ? data[(address - area.ReadBase) & area.ReadMask] : ReadDevice(address);
        }

        // The byte read while somebody wants to know of it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private byte ReadObservedByte(uint address, bool report)
        {
            // Pre-overlay intercept: a banked expansion (e.g. Dragon NX32) can
            // override ROM overlays AND base RAM in its active window.
            if (_memoryIntercept != null && _memoryIntercept.TryReadMemory(address, out byte interceptValue))
            {
                if (report) _memoryStreamer?.RecordMemoryAccess(address, interceptValue, MemoryAccessType.Read);
                _memoryAccessed?.Invoke(address, 0, interceptValue, isWrite: false, "intercept", MemoryAccessType.Read);
                return interceptValue;
            }

            // Found only now: the intercept may have changed the map.
            MemoryArea area = AreaAt(address);
            byte[]? data = area.ReadData;
            byte value = data != null ? data[(address - area.ReadBase) & area.ReadMask] : ReadDevice(address);
            if (report) _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            _memoryAccessed?.Invoke(address, 0, value, isWrite: false, data != null ? area.ReadBy : "mapper", MemoryAccessType.Read);
            return value;
        }

        // The byte read of an address that no overlay and no range has.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private byte ReadDevice(uint address)
        {
            if (_memoryMapper.TryRead(address, out byte value)) return value;
            // Unmapped: consult the flat-path unmapped-access policy. The
            // handler may latch a cause register and/or throw (e.g. MC68K
            // BusErrorException, which propagates to the CPU's exception
            // handler). If it returns normally (or is null) the read
            // yields the configured default byte (0xFF bus-float default).
            _unmappedHandler?.Invoke(address, 0, isRead: true);
            return _unmappedDefault;
        }

        /// <summary>
        /// Read a byte for a VIDEO / DMA fetch, BYPASSING the CPU's ROM overlays.
        /// </summary>
        /// <remarks>
        /// On real hardware the video DMA reads the DRAM directly and never sees the
        /// ROM the address decoder maps into the CPU's view. The Dragon 64 is the
        /// canonical case: in 64K mode OS-9 points the SAM video base at $8000, where
        /// the CPU reads the BASIC ROM but the VDG must fetch the DRAM underneath
        /// (writes already fall through the read-only overlay to that DRAM — see
        /// <see cref="WriteMemory(uint,byte)"/>). Using the normal
        /// <see cref="ReadMemory(uint)"/> for video would render the ROM (the BASIC
        /// keyword table) instead of the screen. Mirrors MAME's sam6883 video fetch
        /// reading <c>m_ram</c> directly. Overlays are skipped; fast RAM ranges and
        /// slow-path RAM/devices are read exactly as <see cref="ReadMemory(uint)"/>
        /// would after the overlay step.
        /// </remarks>
        /// <param name="address">Video memory address (already SAM-resolved).</param>
        /// <returns>The DRAM byte at <paramref name="address"/>.</returns>
        public byte ReadVideoMemory(uint address)
        {
            address &= _addressMask;

            // NOTE: overlays are deliberately NOT consulted — the whole point is to
            // see the DRAM under any ROM the CPU has mapped over this region.
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                    return range.Read(address);
            }

            if (_memoryMapper.TryRead(address, out byte value))
                return value;

            return _unmappedDefault;
        }

        /// <summary>
        /// Write a byte as a device that holds the bus (DMA): the write partner of
        /// <see cref="ReadVideoMemory"/>. Overlays and the memory intercept are not consulted;
        /// the byte goes to the first writable fast RAM range that covers the address, else to
        /// the slow-path device mapped there. With neither, the write is dropped.
        /// </summary>
        /// <param name="address">The address to write.</param>
        /// <param name="value">The byte to store.</param>
        public void WriteVideoMemory(uint address, byte value)
        {
            address &= _addressMask;

            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (!range.IsReadOnly && address >= range.StartAddress && address <= range.EndAddress)
                {
                    range.Write(address, value);
                    return;
                }
            }

            _memoryMapper.TryWrite(address, value);
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteMemory(uint address, byte value) => WriteByteCore(address, value, true);

        // The byte write; report as for ReadByteCore.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteByteCore(uint address, byte value, bool report)
        {
            address &= _addressMask;
            if (_isObserved)
            {
                WriteObservedByte(address, value, report);
                return;
            }
            MemoryArea area = AreaAt(address);
            byte[]? data = area.WriteData;
            if (data != null) data[(address - area.WriteBase) & area.WriteMask] = value;
            else if (area.IsForDevices) WriteDevice(address, value);
            else WriteBySearch(address, value);
        }

        // The byte write while somebody wants to know of it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteObservedByte(uint address, byte value, bool report)
        {
            if (report) _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);

            // Pre-overlay intercept (banked expansion). Returns true when it
            // consumes the write (base path suppressed); false to let the write
            // also reach the normal path (e.g. snooping a register a chip needs).
            if (_memoryIntercept != null && _memoryIntercept.TryWriteMemory(address, value))
            {
                _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "intercept", MemoryAccessType.Write);
                return;
            }

            // Found only now: the intercept may have changed the map.
            MemoryArea area = AreaAt(address);
            byte[]? data = area.WriteData;
            if (data != null)
            {
                data[(address - area.WriteBase) & area.WriteMask] = value;
                _memoryAccessed?.Invoke(address, 0, value, isWrite: true, area.WriteBy, MemoryAccessType.Write);
            }
            else if (area.IsForDevices) WriteDevice(address, value);
            else WriteBySearch(address, value);
        }

        // The byte write that does more than store: it falls on a read-only overlay or range.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteBySearch(uint address, byte value)
        {
            if (_overlayCount > 0)
            {
                for (int i = 0; i < _overlayCount; i++)
                {
                    ref MemoryOverlay overlay = ref _overlays[i];
                    if (overlay.Enabled && address >= overlay.StartAddress && address <= overlay.EndAddress)
                    {
                        if (!overlay.ReadOnly)
                        {
                            overlay.Data[address - overlay.StartAddress] = value;
                            _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "overlay", MemoryAccessType.Write);
                            return;
                        }
                        if (overlay.DisableOnWrite)
                        {
                            // A write into the range ends the overlay (Macintosh SE power-on ROM
                            // overlay); the write itself goes on to the memory underneath.
                            overlay.Enabled = false;
                            RefreshDirectWindows();
                            Logger.Log($"[SystemBus] Overlay '{overlay.Name}' switched off by a write to 0x{address:X6}", Logger.LogLevel.Device);
                        }
                        if (overlay.DropsWrites)
                        {
                            _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "overlay", MemoryAccessType.Write);
                            return;
                        }
                        // ROM overlay: writes fall through to the underlying device (silicon decodes ROM for reads only).
                        break;
                    }
                }
            }

            bool fastRomMatched = false;
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                {
                    if (range.IsReadOnly)
                    {
                        // ROM range -- silicon decodes for reads only.
                        // Continue scanning so a writable (RAM) range that
                        // also covers this address (e.g. a Sun-3 vector ROM
                        // layered on top of bulk RAM) gets the byte.
                        fastRomMatched = true;
                        continue;
                    }
                    range.Write(address, value);
                    _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "ram", MemoryAccessType.Write);
                    return;
                }
            }

            if (fastRomMatched)
            {
                // ROM-only address: write silently dropped, never reaches
                // the slow-path bus-error handler. Still surfaces as an
                // attempted write to the watchpoint manager so the IDE can
                // see ROM-write-attempted events.
                _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "rom-dropped", MemoryAccessType.Write);
                return;
            }

            WriteDevice(address, value);
        }

        // The byte write to an address that no overlay and no range takes.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteDevice(uint address, byte value)
        {
            if (!_memoryMapper.TryWrite(address, value))
            {
                // Unmapped: same flat-path policy as reads. The handler may throw
                // BusErrorException (propagates to the CPU); if it returns (or is
                // null) the write is silently dropped (bus-float).
                _unmappedHandler?.Invoke(address, 0, isRead: false);
            }
            _memoryAccessed?.Invoke(address, 0, value, isWrite: true, "mapper", MemoryAccessType.Write);
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address) => ReadHalfCore(address, true);

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value) => WriteHalfCore(address, value, true);

        /// <inheritdoc/>
        public uint ReadMemory32(uint address)
        {
            address &= _addressMask;
            int offset = ReadOffset(address, 4, out byte[] data);
            if (offset >= 0)
            {
                return _endian == Endian.LittleEndian
                    ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4))
                    : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
            }
            ushort low = ReadHalfCore(address, false);
            ushort high = ReadHalfCore((address + 2) & _addressMask, false);
            uint value = _endian == Endian.LittleEndian
                ? (uint)((high << 16) | low)
                : (uint)((low << 16) | high);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
            address &= _addressMask;
            int offset = WriteOffset(address, 4, out byte[] data);
            if (offset >= 0)
            {
                if (_endian == Endian.LittleEndian)
                    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset, 4), value);
                else
                    BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset, 4), value);
                return;
            }
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);

            if (_endian == Endian.LittleEndian)
            {
                WriteHalfCore(address, (ushort)(value & 0xFFFF), false);
                WriteHalfCore((address + 2) & _addressMask, (ushort)(value >> 16), false);
            }
            else
            {
                WriteHalfCore(address, (ushort)(value >> 16), false);
                WriteHalfCore((address + 2) & _addressMask, (ushort)(value & 0xFFFF), false);
            }
        }

        // The 16-bit read. report = false for the halves of a 32-bit access, which reports
        // itself once, whole; the bytes of the slow path never report on their own.
        private ushort ReadHalfCore(uint address, bool report)
        {
            address &= _addressMask;
            int offset = ReadOffset(address, 2, out byte[] data);
            if (offset >= 0)
            {
                return _endian == Endian.LittleEndian
                    ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2))
                    : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
            }
            IWordBusDevice? device = WordDeviceAt(address);
            if (device != null)
            {
                ushort word = device.Read16(address, _endian != Endian.LittleEndian);
                if (report) _memoryStreamer?.RecordMemoryAccess(address, word, MemoryAccessType.Read);
                ReportWord(address, word, isWrite: false, MemoryAccessType.Read);
                return word;
            }
            byte lo = ReadByteCore(address, false);
            byte hi = ReadByteCore((address + 1) & _addressMask, false);
            ushort value = _endian == Endian.LittleEndian
                ? (ushort)((hi << 8) | lo)
                : (ushort)((lo << 8) | hi);
            if (report) _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read);
            return value;
        }

        // The 16-bit write; report as for ReadHalfCore.
        private void WriteHalfCore(uint address, ushort value, bool report)
        {
            address &= _addressMask;
            int offset = WriteOffset(address, 2, out byte[] data);
            if (offset >= 0)
            {
                if (_endian == Endian.LittleEndian)
                    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset, 2), value);
                else
                    BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset, 2), value);
                return;
            }
            if (report) _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write);

            IWordBusDevice? device = WordDeviceAt(address);
            if (device != null)
            {
                device.Write16(address, value, _endian != Endian.LittleEndian);
                ReportWord(address, value, isWrite: true, MemoryAccessType.Write);
                return;
            }

            if (_endian == Endian.LittleEndian)
            {
                WriteByteCore(address, (byte)(value & 0xFF), false);
                WriteByteCore((address + 1) & _addressMask, (byte)((value >> 8) & 0xFF), false);
            }
            else
            {
                WriteByteCore(address, (byte)((value >> 8) & 0xFF), false);
                WriteByteCore((address + 1) & _addressMask, (byte)(value & 0xFF), false);
            }
        }

        // Enhanced-access-type overloads delegate to the base implementations — classification is recorded via the streamer, not branched on.
        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);

        // Legacy ReadFlags overloads. ReadFlags.Debugger is a peek (see PeekMemory); the other
        // flags read the same data as the plain overloads.
        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags)
            => flags == ReadFlags.Debugger ? PeekMemory(address) : ReadMemory(address);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags)
        {
            if (flags != ReadFlags.Debugger) return ReadMemory16(address);
            address &= _addressMask;
            byte lo = PeekMemory(address);
            byte hi = PeekMemory((address + 1) & _addressMask);
            return _endian == Endian.LittleEndian
                ? (ushort)((hi << 8) | lo)
                : (ushort)((lo << 8) | hi);
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags)
        {
            if (flags != ReadFlags.Debugger) return ReadMemory32(address);
            address &= _addressMask;
            ushort low = ReadMemory16(address, ReadFlags.Debugger);
            ushort high = ReadMemory16((address + 2) & _addressMask, ReadFlags.Debugger);
            return _endian == Endian.LittleEndian
                ? (uint)((high << 16) | low)
                : (uint)((low << 16) | high);
        }

        /// <summary>
        /// Reads one byte for a debugger, without the side effects a guest read has.
        /// </summary>
        /// <remarks>
        /// The same three tiers as <see cref="ReadMemory(uint)"/>, with three differences:
        ///  - a device behind the mapper is asked for its <c>PeekByte</c>, so a status register
        ///    is not cleared, a FIFO is not popped and an interrupt is not claimed;
        ///  - no access is recorded and no access event fires, so a data breakpoint or a memory
        ///    trace never sees the debugger's own look;
        ///  - an unmapped address returns the unmapped default without calling the unmapped-access
        ///    handler, which may latch a bus-error cause or throw.
        /// Reached through <see cref="ReadMemory(uint, ReadFlags)"/> with
        /// <see cref="ReadFlags.Debugger"/>, which is what <c>CpuBase.ReadByteForDebugger</c> uses.
        /// Before this, the flag was ignored and a memory dump over a device read it for real.
        /// </remarks>
        /// <param name="address">
        /// The bus address to read.
        /// </param>
        /// <returns>
        /// The byte a read would return.
        /// </returns>
        public byte PeekMemory(uint address)
        {
            address &= _addressMask;

            if (_memoryIntercept != null && _memoryIntercept.TryPeekMemory(address, out byte interceptValue))
            {
                return interceptValue;
            }

            for (int i = 0; i < _overlayCount; i++)
            {
                ref readonly MemoryOverlay overlay = ref _overlays[i];
                if (overlay.Enabled && address >= overlay.StartAddress && address <= overlay.EndAddress)
                {
                    return overlay.Data[address - overlay.StartAddress];
                }
            }

            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                {
                    return range.Read(address);
                }
            }

            return _memoryMapper.TryPeek(address, out byte slowValue) ? slowValue : _unmappedDefault;
        }

        // ── I/O port read / write ──────────────────────────────────────────

        /// <inheritdoc/>
        public byte ReadIO(ushort port)
        {
            port &= _ioPortMask;
            byte value = _ioPortMapper.ReadPort(port);
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IORead);
            // Low-level I/O observability hook (bus-debug). Null-guarded → zero cost
            // when no debugger/sniffer is attached. Lets a passive sniffer see exactly
            // which device the CPU/BIOS touched at each port.
            IOAccessed?.Invoke(port, value, false, string.Empty);
            return value;
        }

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value)
        {
            port &= _ioPortMask;
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IOWrite);
            // A write is reported BEFORE the device takes it, as the streamer above is: the
            // write is the cause, and whatever the device does about it (raise an interrupt,
            // ask for DMA) is the effect, so a trace must show the write first. Reporting it
            // afterwards put "IRQ 3 raised" ahead of the IER write that raised it in the ISA
            // bus trace (found 2026-11-15). A read is still reported after, since its value
            // only exists once the device has answered.
            IOAccessed?.Invoke(port, value, true, string.Empty);
            _ioPortMapper.WritePort(port, value);
        }

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port)
        {
            byte low = _ioPortMapper.ReadPort(port);
            byte high = _ioPortMapper.ReadPort((ushort)(port + 1));
            ushort value = (ushort)(low | (high << 8));
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IORead);
            // The devices see two byte reads (port, then port + 1), so the hook reports both:
            // the delegate carries one byte, and reporting only the low one hid the high
            // byte's port from every trace (an 8-bit card's data register at port + 1 never
            // showed up).
            IOAccessed?.Invoke(port, low, false, string.Empty);
            IOAccessed?.Invoke((ushort)(port + 1), high, false, string.Empty);
            return value;
        }

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value)
        {
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IOWrite);
            // Reported as the two byte writes the devices see. A 16-bit OUT to an index /
            // data port pair (the VGA's OUT 3CEh, AX: index in AL to 3CEh, data in AH to
            // 3CFh) used to show only the index write, so a trace of the VGA's graphics
            // controller showed no data writes at all (measured 2026-11-05, QNX Photon).
            // Each byte is reported just before the device takes it, as in WriteIO.
            IOAccessed?.Invoke(port, (byte)(value & 0xFF), true, string.Empty);
            _ioPortMapper.WritePort(port, (byte)(value & 0xFF));
            IOAccessed?.Invoke((ushort)(port + 1), (byte)(value >> 8), true, string.Empty);
            _ioPortMapper.WritePort((ushort)(port + 1), (byte)(value >> 8));
        }

        // ── 16-bit word-oriented IO (ND-100 style) ──────────────────────────

        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value)
        {
            value = 0xFFFF;
            if (_ioPortMapper16 == null) return false;
            IIODevice16? device = _ioPortMapper16.FindDevice(port);
            if (device == null) return false;
            value = device.ReadPort16(port);
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IORead);
            IOWordAccessed?.Invoke(port, value, false);
            return true;
        }

        /// <inheritdoc/>
        public bool WriteIOWord(uint port, ushort value)
        {
            if (_ioPortMapper16 == null) return false;
            IIODevice16? device = _ioPortMapper16.FindDevice(port);
            if (device == null) return false;
            _memoryStreamer?.RecordMemoryAccess(port, value, MemoryAccessType.IOWrite);
            // Reported just before the device takes it, as in WriteIO.
            IOWordAccessed?.Invoke(port, value, true);
            device.WritePort16(port, value);
            return true;
        }

        /// <inheritdoc/>
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null)
        {
            _ioPortMapper16 ??= new IOPortMapper16();
            _ioPortMapper16.InstallDevice(device, device.Name, deviceType);
        }

        /// <inheritdoc/>
        public IIODevice16? FindIODeviceByType(string deviceType) => _ioPortMapper16?.FindDeviceByType(deviceType);

        /// <inheritdoc/>
        public IReadOnlyList<IIODevice16> GetIODevices16() => _ioPortMapper16?.GetDevices() ?? Array.Empty<IIODevice16>();

        /// <inheritdoc/>
        public IReadOnlyList<IMemoryDevice> GetMemoryDevices() => _memoryMapper.GetDevices();

        /// <inheritdoc/>
        public IReadOnlyList<IIODevice> GetIODevices() => _ioPortMapper.GetDevices();

        /// <inheritdoc/>
        /// <remarks>
        /// Order: overlays (tier 0), the flat bus's fast ranges (tier 1), the flat bus's devices
        /// (tier 2), then for each memory space its fast ranges and its devices. That is the order
        /// the bus consults them in, so a tool that lists them as-is shows which region wins where
        /// two overlap. Cold path: allocates a fresh list on every call.
        /// </remarks>
        public IReadOnlyList<MemoryRegionInfo> GetMemoryRegions()
        {
            List<MemoryRegionInfo> result = new List<MemoryRegionInfo>(_overlayCount + _fastRangeCount + _memoryMapper.GetDevices().Count);

            for (int i = 0; i < _overlayCount; i++)
            {
                ref readonly MemoryOverlay overlay = ref _overlays[i];
                result.Add(new MemoryRegionInfo(
                    overlay.Name,
                    overlay.StartAddress,
                    overlay.EndAddress,
                    MemoryRegionKind.Overlay,
                    overlay.ReadOnly,
                    overlay.Enabled,
                    overlay.Data?.Length ?? 0,
                    spaceName: null));
            }

            AddFastRanges(result, _fastRanges, _fastRangeNames, _fastRangeCount, spaceName: null);
            AddDevices(result, _memoryMapper.GetDevices(), spaceName: null);

            if (_spaces != null)
            {
                for (int s = 0; s < _spaces.Length; s++)
                {
                    MemorySpace space = _spaces[s];
                    AddFastRanges(result, space.FastRanges, space.FastRangeNames, space.FastRangeCount, space.Name);
                    AddDevices(result, space.SlowMapper.GetDevices(), space.Name);
                }
            }

            return result;
        }

        /// <summary>Append fast RAM / ROM ranges to a region list.</summary>
        /// <param name="into">The list being built.</param>
        /// <param name="ranges">The ranges.</param>
        /// <param name="names">Names index-parallel to <paramref name="ranges"/>.</param>
        /// <param name="count">Live entries in <paramref name="ranges"/>.</param>
        /// <param name="spaceName">Owning memory space, or null for the flat bus.</param>
        private static void AddFastRanges(List<MemoryRegionInfo> into, FastMemoryRange[] ranges, string[] names, int count, string? spaceName)
        {
            for (int i = 0; i < count; i++)
            {
                ref readonly FastMemoryRange range = ref ranges[i];
                into.Add(new MemoryRegionInfo(
                    i < names.Length ? names[i] ?? string.Empty : string.Empty,
                    range.StartAddress,
                    range.EndAddress,
                    range.IsReadOnly ? MemoryRegionKind.Rom : MemoryRegionKind.Ram,
                    range.IsReadOnly,
                    isEnabled: true,
                    range.Data?.Length ?? 0,
                    spaceName));
            }
        }

        /// <summary>Append memory-mapped devices to a region list.</summary>
        /// <param name="into">The list being built.</param>
        /// <param name="devices">The devices.</param>
        /// <param name="spaceName">Owning memory space, or null for the flat bus.</param>
        private static void AddDevices(List<MemoryRegionInfo> into, IReadOnlyList<IMemoryDevice> devices, string? spaceName)
        {
            for (int i = 0; i < devices.Count; i++)
            {
                IMemoryDevice device = devices[i];
                into.Add(new MemoryRegionInfo(
                    device.Name,
                    device.StartAddress,
                    device.EndAddress,
                    MemoryRegionKind.Device,
                    isReadOnly: false,
                    device.IsEnabled,
                    device.Size,
                    spaceName));
            }
        }

        // ── Metadata ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string GetDeviceName(uint address)
        {
            address &= _addressMask;

            // Fast RAM and ROM first, in the same order GetMemoryType and the read path look:
            // they are not memory devices, so the loop below never saw them and every address
            // in them was reported as "Unmapped".
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                    return _fastRangeNames[i];
            }

            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedAddress(address))
                    return devices[i].Name;
            }
            return "Unmapped";
        }

        /// <inheritdoc/>
        public string GetIODeviceName(ushort port)
        {
            IReadOnlyList<IIODevice> devices = _ioPortMapper.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedPort(port))
                    return devices[i].Name;
            }
            return "Unmapped";
        }

        /// <inheritdoc/>
        public bool IsROM(uint address)
        {
            address &= _addressMask;

            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                    return range.IsReadOnly;
            }

            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedAddress(address))
                    return devices[i].ChipType.Contains("ROM", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        /// <inheritdoc/>
        public bool IsMemoryMapped => true;

        /// <inheritdoc/>
        public virtual ushort GetMemoryType(uint address)
        {
            address &= _addressMask;

            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress)
                    return range.MemoryType;
            }

            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedAddress(address))
                    return devices[i].MemoryType;
            }
            return 0;
        }

        // ── Device management ───────────────────────────────────────────────

        /// <inheritdoc/>
        public void AttachMemoryDevice(IMemoryDevice device) => _memoryMapper.InstallDevice(device, device.Name);

        /// <summary>
        /// Attach <paramref name="device"/> together with every mirror alias
        /// implied by <paramref name="mirrorMask"/> — the generic equivalent of
        /// MAME's <c>map(...).mirror(mask)</c>. The device is wrapped in a
        /// <see cref="MirrorDecoder"/> so the bits set in
        /// <paramref name="mirrorMask"/> become don't-care during address decode,
        /// making the chip answer at all <c>2^popcount(mask)</c> aliased windows
        /// while still only ever seeing its canonical register window.
        /// </summary>
        /// <param name="device">Device (or further decoder) at its canonical window.</param>
        /// <param name="mirrorMask">Address bits to treat as don't-care (the MAME mirror mask).</param>
        public void AttachMirroredMemoryDevice(IMemoryDevice device, uint mirrorMask)
            => _memoryMapper.InstallDevice(new MirrorDecoder(device, mirrorMask), device.Name);

        /// <inheritdoc/>
        public void AttachIODevice(IIODevice device) => _ioPortMapper.InstallDevice(device, device.Name);

        /// <summary>
        /// Attach an I/O device with PRECEDENCE over already-attached devices for any
        /// overlapping ports (installed at the front of the dispatch list). Use for a narrow
        /// special-case handler that must shadow a broad range owned by an earlier device —
        /// e.g. the IBM AT IDE device-control register at 0x3F6, which overlaps the floppy
        /// controller's 0x3F0-0x3F7 window but belongs to the IDE channel.
        /// </summary>
        /// <param name="device">The higher-priority I/O device.</param>
        public void AttachIODeviceFirst(IIODevice device) => _ioPortMapper.InstallDeviceFirst(device, device.Name);

        /// <inheritdoc/>
        public void RegisterDevice(IChip device)
        {
            _lifecycleDevices.Add(device);
            Logger.Log($"[BUS] Registered lifecycle device {device.Name} ({device.ChipType})", Logger.LogLevel.Device);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IChip> GetRegisteredDevices() => _lifecycleDevices;

        /// <inheritdoc/>
        public void DetachDevice(string deviceName)
        {
            _memoryMapper.RemoveDevice(deviceName);
            _ioPortMapper.RemoveDevice(deviceName);
        }

        /// <summary>Enable a memory device by name (participates in address decoding again).</summary>
        public bool EnableMemoryDevice(string name) => _memoryMapper.EnableDevice(name);

        /// <summary>Disable a memory device by name (skipped during address decoding, letting lower-priority overlapping devices become visible).</summary>
        public bool DisableMemoryDevice(string name) => _memoryMapper.DisableDevice(name);

        // ── I/O port logging + events ───────────────────────────────────────

        /// <inheritdoc/>
        public void EnableIOPortLogging(bool enabled = true)
        {
            _ioPortMapper.DebuggingEnabled = enabled;
        }

        /// <inheritdoc/>
        public event IOPortLogHandler? IOPortAccessed
        {
            add => _ioPortMapper.PortAccessed += value;
            remove => _ioPortMapper.PortAccessed -= value;
        }

        // ── Graphics chips + scheduling ─────────────────────────────────────

        /// <inheritdoc/>
        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet)
        {
            _scheduledChips.Add(new ScheduledChipInfo
            {
                Chip = chip,
                Frequency = frequency,
                Name = name,
                FrequencyExplicitlySet = frequencyExplicitlySet
            });
        }

        /// <summary>Register a chip for discovery without scheduling (display chips clocked directly by the machine, not via the frequency scheduler).</summary>
        public void RegisterChip(IChip chip, string name)
        {
            _registeredChips.Add(new ScheduledChipInfo
            {
                Chip = chip,
                Frequency = 0,
                Name = name,
                FrequencyExplicitlySet = false
            });
        }

        /// <summary>
        /// Takes a chip out of the list that <see cref="RegisterChip"/> put it in, as when its card is pulled.
        /// </summary>
        /// <param name="chip">
        /// The chip. One that is not in the list does nothing.
        /// </param>
        public void UnregisterChip(IChip chip)
        {
            for (int i = _registeredChips.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_registeredChips[i].Chip, chip)) _registeredChips.RemoveAt(i);
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => _registeredChips;

        /// <inheritdoc/>
        public BoardWiring? Wiring { get; internal set; }

        // ── Cartridge / banking (not implemented in basic SystemBus) ───────

        /// <inheritdoc/>
        public void InsertCartridge(ICartridge cartridge) => throw new NotImplementedException("Cartridge support not implemented in basic SystemBus");
        /// <inheritdoc/>
        public void RemoveCartridge() => throw new NotImplementedException("Cartridge support not implemented in basic SystemBus");
        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => null;

        /// <inheritdoc/>
        public void SetMemoryBank(string bankName, int bankNumber) => throw new NotImplementedException("Banking support not implemented in basic SystemBus");
        /// <inheritdoc/>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => throw new NotImplementedException("Memory view support not implemented in basic SystemBus");

        // ── Debugger / breakpoint events ───────────────────────────────────
        // All four events are part of the ISystemBus contract. The basic bus
        // doesn't raise MemoryAccessed / IOAccessed on every access (the
        // streamer is the preferred hook for that) — subscribers get events
        // only when an overlay / fast-path / device path explicitly raises
        // them via RaiseMemoryAccessed / RaiseIOAccessed. Cartridge events
        // fire from InsertCartridge / RemoveCartridge when a cartridge
        // implementation lands.

        /// <inheritdoc/>
        /// <remarks>
        /// While anyone subscribes, every <see cref="DirectMemoryWindow"/> is closed, so the
        /// CPU's RAM accesses go through the bus and raise the event.
        /// </remarks>
        public event MemoryAccessedHandler? MemoryAccessed
        {
            add
            {
                lock (_windowLock)
                {
                    _memoryAccessed += value;
                    RefreshDirectWindows();
                }
            }
            remove
            {
                lock (_windowLock)
                {
                    _memoryAccessed -= value;
                    RefreshDirectWindows();
                }
            }
        }

        /// <inheritdoc/>
        public event IOAccessedHandler? IOAccessed;

        /// <inheritdoc/>
        public event IOWordAccessedHandler? IOWordAccessed;

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeInserted;

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeRemoved;

        /// <summary>Invoke <see cref="MemoryAccessed"/>. Exposed to subclasses / debugger helpers that want to raise the event from a custom path. The <paramref name="space"/> discriminates multi-space buses; pass <c>0</c> on flat machines.</summary>
        protected void RaiseMemoryAccessed(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            => _memoryAccessed?.Invoke(address, space, value, isWrite, deviceName, accessType);

        /// <summary>Invoke <see cref="IOAccessed"/>.</summary>
        protected void RaiseIOAccessed(ushort port, byte value, bool isWrite, string deviceName)
            => IOAccessed?.Invoke(port, value, isWrite, deviceName);

        /// <summary>Invoke <see cref="CartridgeInserted"/> from a derived cartridge-aware bus.</summary>
        protected void RaiseCartridgeInserted(ICartridge cartridge) => CartridgeInserted?.Invoke(cartridge);

        /// <summary>Invoke <see cref="CartridgeRemoved"/> from a derived cartridge-aware bus.</summary>
        protected void RaiseCartridgeRemoved(ICartridge cartridge) => CartridgeRemoved?.Invoke(cartridge);

        // ── System control ──────────────────────────────────────────────────

        /// <inheritdoc/>
        public void Reset()
        {
            _memoryMapper.Reset();
            _ioPortMapper.Reset();
            for (int i = 0; i < _lifecycleDevices.Count; i++)
            {
                _lifecycleDevices[i].Reset();
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Cold power-cycle: zero every writable (non read-only) backing store so RAM-resident
        /// code cannot survive a power-off. We blank, in order:
        ///  1. the top-level fast-memory RAM ranges (flat-memory machines like the C64),
        ///  2. writable overlays (RAM overlays such as the Apple II language card),
        ///  3. the per-space fast-memory RAM ranges (MMU machines that use memory spaces),
        ///  4. the RAM behind the paging (machines with banked regions, like the C128), all of it,
        ///     also the banks the processor does not see at the moment.
        /// Read-only ROM ranges/overlays are skipped — a power cycle does not wipe ROM.
        /// Note: several machines share ONE byte[] between two aliased ranges (e.g. the C64
        /// $E000-$FFFF KERNAL overlay over the RAM_high range), so a given buffer may be
        /// cleared more than once; that is harmless (it is just zeroed again).
        /// </remarks>
        public void ClearVolatileMemory()
        {
            // 1) Top-level fast-memory RAM ranges.
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (!range.IsReadOnly && range.Data != null)
                {
                    Array.Clear(range.Data, 0, range.Data.Length);
                }
            }

            // 2) Writable (RAM) overlays — ROM overlays (KERNAL/BASIC/CHARGEN) are left intact.
            for (int i = 0; i < _overlayCount; i++)
            {
                ref readonly MemoryOverlay overlay = ref _overlays[i];
                if (!overlay.ReadOnly && overlay.Data != null)
                {
                    Array.Clear(overlay.Data, 0, overlay.Data.Length);
                }
            }

            // 3) Per-space fast-memory RAM ranges (MMU machines: Sun, Mac, ND-100, …).
            if (_spaces != null)
            {
                for (int s = 0; s < _spaces.Length; s++)
                {
                    MemorySpace space = _spaces[s];
                    if (space == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < space.FastRangeCount; i++)
                    {
                        ref readonly FastMemoryRange range = ref space.FastRanges[i];
                        if (!range.IsReadOnly && range.Data != null)
                        {
                            Array.Clear(range.Data, 0, range.Data.Length);
                        }
                    }
                }
            }

            // 4) RAM behind the paging: it is a device of the mapper, so none of the ranges above has it.
            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is Paging.PagedMemoryMapper paged)
                {
                    paged.ClearBaseRam();
                }
            }
        }

        /// <inheritdoc/>
        public void SetEndian(Endian bigEndian) { _endian = bigEndian; }
        /// <inheritdoc/>
        public Endian GetEndian() => _endian;

        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer
        {
            get => _memoryStreamer;
            set
            {
                _memoryStreamer = value;
                RefreshDirectWindows();
            }
        }

        /// <summary>
        /// Gets the bus's one trace for the <c>bus.*</c> commands and the MCP tools, building it
        /// on the first call. It costs nothing until it is switched on: only then does it take
        /// the streamer slot (see <see cref="MemoryBusTrace"/>).
        /// </summary>
        /// <param name="name">The bus's registered name, normally "Memory".</param>
        /// <param name="clock">What stamps each record; null stamps 0.</param>
        /// <returns>The trace.</returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            return _trace ??= new MemoryBusTrace(name, this, clock);
        }

        // ── ND-100 32W convention (not implemented in basic SystemBus) ─────

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => throw new NotImplementedException("ND-100 word-addressed memory not implemented in basic SystemBus");

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => throw new NotImplementedException("ND-100 word-addressed memory not implemented in basic SystemBus");

        // ── Per-space memory (MMU-based architectures) ────────────────────

        /// <summary>
        /// Pre-allocate memory spaces. Every space must be named — the names
        /// surface in <c>chip.list</c> and the DAP variable browser, so a
        /// debugger session shows <c>OBIO 0xFE0000</c> instead of
        /// <c>space 4 0xFE0000</c>. Tests + adapter scaffolds that genuinely
        /// don't care can pass <c>"space N"</c> explicitly; there is no
        /// silent default. Call before <see cref="InstallSpaceFastMemory"/>
        /// or <see cref="GetSpaceMapper"/>.
        /// </summary>
        /// <param name="names">One name per space, in slot-index order. Length determines the configured space count.</param>
        public void ConfigureMemorySpaces(params string[] names)
        {
            _spaces = new MemorySpace[names.Length];
            for (int i = 0; i < names.Length; i++) _spaces[i] = new MemorySpace(i, names[i]);
        }

        /// <summary>Look up a memory space by slot index. Returns null when no spaces are configured or the index is out of range.</summary>
        /// <param name="space">Slot index.</param>
        /// <returns>The space, or null.</returns>
        public MemorySpace? GetSpace(int space)
        {
            if (_spaces == null || space < 0 || space >= _spaces.Length) return null;
            return _spaces[space];
        }

        /// <summary>Enumerable snapshot of all configured spaces. Used by <c>chip.list</c> and DAP scopes. Returns null before <see cref="ConfigureMemorySpaces"/> runs.</summary>
        public IReadOnlyList<MemorySpace>? MemorySpaces => _spaces;

        // Explicit interface implementation: the interface declares
        // IReadOnlyList<IMemorySpace>?, the concrete property above returns
        // IReadOnlyList<MemorySpace>?. C# does NOT treat the concrete
        // property as an automatic interface implementation when the
        // interface has a default implementation — so without this explicit
        // forward, ISystemBus.MemorySpaces would return the default null
        // and chip.list / DAP would never see the per-space chips.
        IReadOnlyList<IMemorySpace>? ISystemBus.MemorySpaces => _spaces;

        /// <summary>
        /// Install a per-space unmapped-access handler. Called from
        /// <see cref="ReadPhysical"/> / <see cref="WritePhysical"/> (and their
        /// 16/32-bit siblings) when neither the space's fast-path ranges nor
        /// its slow-path <see cref="MemoryMapper"/> claim the address. The
        /// handler may inspect / latch the access and, if appropriate, throw
        /// (e.g. <c>BusErrorException</c> on MC68K machines) -- in which case
        /// the throw propagates out of <c>ReadPhysical</c> / <c>WritePhysical</c>
        /// to the CPU's exception handler. If the handler returns normally
        /// (or no handler is installed), the read returns
        /// <paramref name="defaultByte"/> and the write is silently discarded.
        /// </summary>
        /// <param name="space">Memory-space discriminator (0..spaceCount-1).</param>
        /// <param name="handler">Callback invoked on unmapped access; <c>null</c> clears any prior handler.</param>
        /// <param name="defaultByte">Byte returned from unmapped reads when the handler does not throw. Defaults to <c>0xFF</c> (bus-float convention) when this overload's optional parameter is omitted.</param>
        public void SetSpaceUnmappedAccessHandler(int space, UnmappedAccessCallback? handler, byte defaultByte = 0xFF)
        {
            MemorySpace ms = RequireSpace(space);
            ms.SetUnmappedPolicy(handler, defaultByte);
        }

        /// <summary>
        /// Install the flat-path (non-space) unmapped-access policy used by the
        /// byte <see cref="ReadMemory(uint)"/> / <see cref="WriteMemory(uint,byte)"/>
        /// path — i.e. machines whose CPU reads the bus directly without an
        /// <c>IAddressTranslator</c> routing through <see cref="ReadPhysical"/>.
        /// </summary>
        /// <remarks>
        /// The flat-path analogue of <see cref="SetSpaceUnmappedAccessHandler"/>.
        /// The handler fires when neither the overlay, the fast ranges, nor the
        /// slow-path <see cref="MemoryMapper"/> claim the address. It may latch a
        /// machine-specific cause register and/or throw a CPU-specific
        /// <c>BusErrorException</c>, in which case the throw propagates to the
        /// CPU's exception handler. If it returns normally (or is null) unmapped
        /// reads yield <paramref name="defaultByte"/> and unmapped writes are
        /// discarded. 16/32-bit accesses compose from the byte path, so they
        /// honour this policy too. Installed devices always win — the policy is
        /// only the fall-through.
        /// </remarks>
        /// <param name="handler">Callback for unmapped access; <c>null</c> restores the silent ReturnDefault policy.</param>
        /// <param name="defaultByte">Byte returned from unmapped reads when the handler does not throw. Default <c>0xFF</c> (bus-float).</param>
        public void SetUnmappedAccessHandler(UnmappedAccessCallback? handler, byte defaultByte = 0xFF)
        {
            _unmappedHandler = handler;
            _unmappedDefault = defaultByte;
        }

        /// <summary>Current unmapped-access handler for <paramref name="space"/>, or <c>null</c> if no handler is installed (default ReturnDefault policy).</summary>
        public UnmappedAccessCallback? GetSpaceUnmappedAccessHandler(int space)
        {
            MemorySpace? ms = GetSpace(space);
            return ms?.UnmappedHandler;
        }

        /// <summary>Current default byte returned from unmapped reads in <paramref name="space"/> when the handler (if any) does not throw. Default <c>0xFF</c>.</summary>
        public byte GetSpaceUnmappedDefaultByte(int space)
        {
            MemorySpace? ms = GetSpace(space);
            return ms != null ? ms.UnmappedDefault : (byte)0xFF;
        }

        /// <summary>Install a fast-memory region in a specific memory space.</summary>
        public void InstallSpaceFastMemory(int space, uint startAddr, uint endAddr, byte[] data, bool isReadOnly, string name, ushort memoryType = 0)
        {
            RequireSpace(space).InstallFastMemory(startAddr, endAddr, data, isReadOnly, name, memoryType);
        }

        /// <summary>
        /// Remove every fast-memory range that starts at <paramref name="startAddr"/>
        /// from a specific memory space, so a region can be hot-swapped (a later
        /// <see cref="InstallSpaceFastMemory"/> at the same base wins instead of
        /// being shadowed by the original).
        /// </summary>
        /// <param name="space">Memory-space discriminator.</param>
        /// <param name="startAddr">Start address of the range(s) to remove.</param>
        /// <returns>The number of ranges removed (0 when none matched).</returns>
        public int RemoveSpaceFastMemory(int space, uint startAddr)
        {
            return RequireSpace(space).RemoveFastMemory(startAddr);
        }

        /// <summary>Return the <see cref="MemoryMapper"/> that owns slow-path devices for a specific memory space.</summary>
        public MemoryMapper GetSpaceMapper(int space) => RequireSpace(space).SlowMapper;

        /// <summary>True when per-space memory has been configured via <see cref="ConfigureMemorySpaces"/>.</summary>
        public bool HasMemorySpaces => _spaces != null;

        /// <summary>Validate that the caller has configured spaces AND that <paramref name="space"/> is in range. Returns the canonical owner; throws otherwise.</summary>
        /// <param name="space">Slot index.</param>
        /// <returns>The requested space.</returns>
        /// <exception cref="InvalidOperationException">Thrown when ConfigureMemorySpaces was never called.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is outside the configured range.</exception>
        private MemorySpace RequireSpace(int space)
        {
            if (_spaces == null) throw new InvalidOperationException("Call ConfigureMemorySpaces() first.");
            if (space < 0 || space >= _spaces.Length) throw new ArgumentOutOfRangeException(nameof(space));
            return _spaces[space];
        }

        /// <summary>Read a byte from a specific memory space (post-MMU physical address). Thin delegator to <see cref="MemorySpace.Read"/>; folds into one direct call after JIT.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadPhysical(uint address, int space)
        {
            byte value = _spaces![space].Read(address);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read, space);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 1, isWrite: false);
            return value;
        }

        /// <summary>Write a byte to a specific memory space. Thin delegator to <see cref="MemorySpace.Write"/>. Streamer fires BEFORE the write so a bus-error throw out of the unmapped handler still records the attempted access (preserves legacy slow-path ordering).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePhysical(uint address, int space, byte value)
        {
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write, space);
            _spaces![space].Write(address, value);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 1, isWrite: true);
        }

        /// <summary>Read a 16-bit word from a specific memory space — fused fast-path lives on <see cref="MemorySpace.Read16"/>; SystemBus only adds the streamer hook.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort ReadPhysical16(uint address, int space)
        {
            ushort value = _spaces![space].Read16(address, _endian == Endian.BigEndian);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read, space);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 2, isWrite: false);
            return value;
        }

        /// <summary>Write a 16-bit word to a specific memory space. Streamer fires BEFORE write — see <see cref="WritePhysical"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePhysical16(uint address, int space, ushort value)
        {
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write, space);
            _spaces![space].Write16(address, value, _endian == Endian.BigEndian);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 2, isWrite: true);
        }

        /// <summary>Read a 32-bit long from a specific memory space — two 16-bit bus cycles handled by <see cref="MemorySpace.Read32"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ReadPhysical32(uint address, int space)
        {
            uint value = _spaces![space].Read32(address, _endian == Endian.BigEndian);
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Read, space);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 4, isWrite: false);
            return value;
        }

        /// <summary>Write a 32-bit long to a specific memory space — two 16-bit bus cycles handled by <see cref="MemorySpace.Write32"/>. Streamer fires BEFORE write — see <see cref="WritePhysical"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePhysical32(uint address, int space, uint value)
        {
            _memoryStreamer?.RecordMemoryAccess(address, value, MemoryAccessType.Write, space);
            _spaces![space].Write32(address, value, _endian == Endian.BigEndian);
            if (_memoryAccessed != null) TellOfPhysical(address, space, value, 4, isWrite: true);
        }

        /// <summary>
        /// Reads a cache line of eight words from one memory range of a space. The range is looked up once; a recorder and
        /// the listeners get the same eight word reads as from <see cref="ReadPhysical32"/>.
        /// </summary>
        /// <param name="address">
        /// An address in the line. The doubleword it lies in comes first, the others follow in address order and round
        /// from the end of the line to its start.
        /// </param>
        /// <param name="space">
        /// The number of the space.
        /// </param>
        /// <param name="words">
        /// Room for eight words, in address order.
        /// </param>
        /// <returns>
        /// <c>false</c>, with nothing read, when the line is not in one RAM or ROM: the caller reads the words.
        /// </returns>
        public bool TryReadPhysicalLine(uint address, int space, Span<uint> words)
        {
            uint line = address & ~(LineBytes - 1);
            if (!_spaces![space].TryFindLine(line, LineBytes, isWrite: false, out Span<byte> memory) || words.Length != LineBytes / 4)
            {
                return false;
            }
            bool bigEndian = _endian == Endian.BigEndian;
            for (uint i = 0; i < LineBytes; i += 4)
            {
                uint at = ((address & 0x18) + i) & (LineBytes - 1);
                Span<byte> cell = memory.Slice((int)at, 4);
                uint value = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(cell) : BinaryPrimitives.ReadUInt32LittleEndian(cell);
                words[(int)at / 4] = value;
                _memoryStreamer?.RecordMemoryAccess(line + at, value, MemoryAccessType.Read, space);
                if (_memoryAccessed != null) TellOfPhysical(line + at, space, value, 4, isWrite: false);
            }
            return true;
        }

        /// <summary>
        /// Writes a cache line of eight words to one memory range of a space, as <see cref="TryReadPhysicalLine"/> reads it.
        /// </summary>
        /// <param name="address">
        /// The address of the line, a multiple of 32.
        /// </param>
        /// <param name="space">
        /// The number of the space.
        /// </param>
        /// <param name="words">
        /// The eight words, in address order. They go out in that order.
        /// </param>
        /// <returns>
        /// <c>false</c>, with nothing written, when the line is not in one RAM: the caller writes the words.
        /// </returns>
        public bool TryWritePhysicalLine(uint address, int space, ReadOnlySpan<uint> words)
        {
            if (!_spaces![space].TryFindLine(address, LineBytes, isWrite: true, out Span<byte> memory) || words.Length != LineBytes / 4)
            {
                return false;
            }
            bool bigEndian = _endian == Endian.BigEndian;
            for (int i = 0; i < words.Length; i++)
            {
                uint at = address + ((uint)i * 4), value = words[i];
                _memoryStreamer?.RecordMemoryAccess(at, value, MemoryAccessType.Write, space);
                Span<byte> cell = memory.Slice(i * 4, 4);
                if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(cell, value);
                else BinaryPrimitives.WriteUInt32LittleEndian(cell, value);
                if (_memoryAccessed != null) TellOfPhysical(at, space, value, 4, isWrite: true);
            }
            return true;
        }

        /// <summary>
        /// Whether somebody hears the accesses: a recorder (<see cref="MemoryStreamer"/>) or a listener of
        /// <see cref="MemoryAccessed"/>.
        /// </summary>
        public bool IsWatched => _memoryStreamer != null || _memoryAccessed != null;

        // Listeners hear an access to a space as they hear one on the flat bus: byte by byte from the lowest address up,
        // after it was done. The debugger's physical data breakpoints depend on it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TellOfPhysical(uint address, int space, uint value, int bytes, bool isWrite)
        {
            MemorySpace memory = _spaces![space];
            MemoryAccessType type = isWrite ? MemoryAccessType.Write : MemoryAccessType.Read;
            for (int i = 0; i < bytes; i++)
            {
                int shift = 8 * (_endian == Endian.BigEndian ? bytes - 1 - i : i);
                uint at = address + (uint)i;
                _memoryAccessed?.Invoke(at, space, (byte)(value >> shift), isWrite, memory.NameOfAnswer(at, isWrite), type);
            }
        }

        /// <summary>
        /// Reads one byte of a memory space for a debugger, without the side effects a read has.
        /// </summary>
        /// <remarks>
        /// The physical-space counterpart of <see cref="PeekMemory"/>, for a CPU whose debugger
        /// read goes through its MMU (the 68K and SPARC translators hand back a physical address
        /// and a space). Unlike <see cref="ReadPhysical"/> it records nothing in the memory
        /// streamer, asks a device for its <c>PeekByte</c>, and does not call the space's
        /// unmapped handler, which on the Sun machines latches the bus-error register or throws.
        /// </remarks>
        /// <param name="address">
        /// Physical address inside the space.
        /// </param>
        /// <param name="space">
        /// The memory space index.
        /// </param>
        /// <returns>
        /// The byte a read would return; the space's unmapped default when nothing claims it.
        /// </returns>
        public byte PeekPhysical(uint address, int space)
        {
            return _spaces![space].Peek(address);
        }

        /// <summary>
        /// Reads a 16-bit word of a memory space for a debugger, as two byte peeks in the bus's
        /// byte order.
        /// </summary>
        /// <param name="address">
        /// Physical address of the first byte.
        /// </param>
        /// <param name="space">
        /// The memory space index.
        /// </param>
        /// <returns>
        /// The word a read would return.
        /// </returns>
        public ushort PeekPhysical16(uint address, int space)
        {
            MemorySpace ms = _spaces![space];
            byte b0 = ms.Peek(address);
            byte b1 = ms.Peek(address + 1);
            return _endian == Endian.BigEndian ? (ushort)((b0 << 8) | b1) : (ushort)((b1 << 8) | b0);
        }

        /// <summary>
        /// Reads a 32-bit long of a memory space for a debugger, as two word peeks in the bus's
        /// byte order.
        /// </summary>
        /// <param name="address">
        /// Physical address of the first byte.
        /// </param>
        /// <param name="space">
        /// The memory space index.
        /// </param>
        /// <returns>
        /// The long a read would return.
        /// </returns>
        public uint PeekPhysical32(uint address, int space)
        {
            ushort w0 = PeekPhysical16(address, space);
            ushort w1 = PeekPhysical16(address + 2, space);
            return _endian == Endian.BigEndian ? (uint)((w0 << 16) | w1) : (uint)((w1 << 16) | w0);
        }

        /// <summary>
        /// True when something answers at <paramref name="address"/> on the flat (non-space)
        /// path: an enabled overlay, a fast memory range, or an enabled device. The flat-path
        /// counterpart of <see cref="IsAddressMapped(uint, int)"/>; nothing is read, so no device
        /// sees an access. The banked-window intercept is not consulted: it overrides addresses
        /// that already have memory behind them.
        /// </summary>
        /// <param name="address">
        /// The bus address to ask about.
        /// </param>
        /// <returns>
        /// False exactly where a read or write would go to the unmapped-access handler.
        /// </returns>
        public bool IsAddressMapped(uint address)
        {
            address &= _addressMask;
            for (int i = 0; i < _overlayCount; i++)
            {
                ref readonly MemoryOverlay overlay = ref _overlays[i];
                if (overlay.Enabled && address >= overlay.StartAddress && address <= overlay.EndAddress) return true;
            }
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (address >= range.StartAddress && address <= range.EndAddress) return true;
            }
            return _memoryMapper.IsAddressMapped(address);
        }

        /// <summary>Check if <paramref name="address"/> is mapped in memory space <paramref name="space"/>. Used for bus-error generation on MMU-based machines.</summary>
        public bool IsAddressMapped(uint address, int space)
        {
            MemorySpace? ms = GetSpace(space);
            return ms != null && ms.IsAddressMapped(address);
        }

        // What answers an address, found before or searched now. The address is masked already.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private MemoryArea AreaAt(uint address)
        {
            MemoryArea area = _areas[MemoryAreaTable.PlaceOf(address, _areaShift)];
            return address - area.Start < area.Bytes ? area : area.Table.Find(address);
        }

        // A 16- or 32-bit read in one step, when all its bytes lie side by side in the memory of one area and nobody
        // wants to know of the access: the offset of the first byte in data, or -1 to go byte by byte.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadOffset(uint address, int size, out byte[] data)
        {
            MemoryArea area = AreaAt(address);
            data = area.ReadData!;
            if (_isObserved || data == null || address - area.Start >= (size == 2 ? area.Words : area.Longs)) return -1;
            uint offset = (address - area.ReadBase) & area.ReadMask;
            return offset + (ulong)size <= (ulong)data.Length ? (int)offset : -1;
        }

        // The same for a write.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int WriteOffset(uint address, int size, out byte[] data)
        {
            MemoryArea area = AreaAt(address);
            data = area.WriteData!;
            if (_isObserved || data == null || address - area.Start >= (size == 2 ? area.Words : area.Longs)) return -1;
            uint offset = (address - area.WriteBase) & area.WriteMask;
            return offset + (ulong)size <= (ulong)data.Length ? (int)offset : -1;
        }

        // A run of bytes that a window may read or write past the bus, when doing it byte by byte would read or write
        // exactly the same bytes of one fast range and nothing else would see it: no intercept,
        // no memory streamer, no MemoryAccessed subscriber, no enabled overlay over any of the
        // bytes, no wrap past the address mask, and the first fast range that holds any of the
        // bytes holds all of them, inside one of its repeats (and, for a write, is RAM: a ROM range
        // hands its bytes on to a later range or the slow path, which only the byte path does).
        // mayRepeat = false for a window: that is told once where its pages are, and stays out of repeating memory.
        // Returns the offset of the first byte in data, or -1 to take the byte path.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int WholeInOneRange(uint address, int size, bool forWrite, bool mayRepeat, out byte[] data)
        {
            data = null!;
            if (_memoryIntercept != null || _memoryStreamer != null || _memoryAccessed != null) return -1;
            uint last = address + (uint)(size - 1);
            if (last < address || (last & _addressMask) != last) return -1;
            for (int i = 0; i < _overlayCount; i++)
            {
                ref readonly MemoryOverlay overlay = ref _overlays[i];
                if (overlay.Enabled && last >= overlay.StartAddress && address <= overlay.EndAddress) return -1;
            }
            for (int i = 0; i < _fastRangeCount; i++)
            {
                ref readonly FastMemoryRange range = ref _fastRanges[i];
                if (last < range.StartAddress || address > range.EndAddress) continue;
                uint mask = range.AddressMask;
                if (address < range.StartAddress || last > range.EndAddress || (forWrite && range.IsReadOnly)) return -1;
                if (mask != 0xFFFFFFFF && (!mayRepeat || (mask & (mask + 1)) != 0)) return -1;
                uint offset = (address - range.StartAddress) & mask;
                if (offset + (uint)(size - 1) > mask) return -1;
                data = range.Data;
                return (int)offset;
            }
            return -1;
        }

        // The 16-bit device that answers an aligned word, or null when the word goes byte by byte:
        // an intercept, an enabled overlay or a fast range comes before any device.
        private IWordBusDevice? WordDeviceAt(uint address)
        {
            if ((address & 1) != 0 || _memoryIntercept != null) return null;
            MemoryArea area = AreaAt(address);
            return area.IsForDevices && address - area.Start < area.Words ? _memoryMapper.WordDeviceAt(address) : null;
        }

        // Watchpoints work on bytes, so a word is told as its two bytes.
        private void ReportWord(uint address, ushort value, bool isWrite, MemoryAccessType type)
        {
            if (_memoryAccessed == null) return;
            byte high = (byte)(value >> 8);
            byte low = (byte)value;
            bool little = _endian == Endian.LittleEndian;
            _memoryAccessed.Invoke(address, 0, little ? low : high, isWrite, "mapper", type);
            _memoryAccessed.Invoke(address + 1, 0, little ? high : low, isWrite, "mapper", type);
        }

        // The table for the overlays as they are switched now.
        private MemoryAreaTable AreaTableInUse()
        {
            for (int i = 0; i < _areaTables.Count; i++)
            {
                if (_areaTables[i].IsFor(_overlays, _overlayCount)) return _areaTables[i];
            }
            // Enough for the banks a program switches between; one that uses more starts again.
            if (_areaTables.Count == 16) _areaTables.Clear();
            MemoryAreaTable table = new MemoryAreaTable(_addressMask, _overlays, _overlayCount, _fastRanges, _fastRangeCount);
            _areaTables.Add(table);
            return table;
        }

        // An overlay or a range came or went, or the address lines changed.
        private void ChangeMemoryMap()
        {
            _areaTables.Clear();
            RefreshDirectWindows();
        }

        // Takes the table of what answers each address, and opens or closes each DirectMemoryWindow and PagedMemoryWindow, after anything that decides
        // what answers an address, or whether a direct access is the same as a bus access, has changed (see the
        // two classes for the lists).
        private void RefreshDirectWindows()
        {
            DirectMemoryWindow[] windows = _windows;
            bool observed = _memoryIntercept != null || _memoryStreamer != null || _memoryAccessed != null;
            _isObserved = observed;
            _areas = AreaTableInUse().Places;
            for (int w = 0; w < windows.Length; w++)
            {
                DirectMemoryWindow window = windows[w];
                bool open = !observed && (window.End & _addressMask) == window.End;
                for (int i = 0; open && i < _overlayCount; i++)
                {
                    ref readonly MemoryOverlay overlay = ref _overlays[i];
                    if (overlay.Enabled && overlay.EndAddress >= window.Start && overlay.StartAddress <= window.End) open = false;
                }
                // Another fast range over any byte: whichever comes first in the list answers
                // there, and a write skips a ROM range; only the bus's own walk gets that right.
                // The window's own range must still be installed: after RemoveFastMemory its
                // array is no longer the bus's memory.
                bool present = false;
                for (int i = 0; open && i < _fastRangeCount; i++)
                {
                    ref readonly FastMemoryRange range = ref _fastRanges[i];
                    bool same = range.StartAddress == window.Start && range.EndAddress == window.End && ReferenceEquals(range.Data, window.Range);
                    if (same) present = true;
                    if (!same && range.EndAddress >= window.Start && range.StartAddress <= window.End) open = false;
                }
                window.Data = open && present ? window.Range : null;
            }

            PagedMemoryWindow[] paged = _pagedWindows;
            IReadOnlyList<IMemoryDevice> devices = _memoryMapper.GetDevices();
            for (int w = 0; w < paged.Length; w++)
            {
                PagedMemoryWindow window = paged[w];
                window.BusMask = _addressMask;
                if (window.Device == null)
                {
                    RefreshOwnMemoryWindow(window, observed);
                    continue;
                }
                uint last = window.LastAddress;
                // The device must answer before any other: first in the mapper, which the bus
                // asks only after its overlays and fast ranges.
                bool open = !observed && window.Device.IsEnabled && !_memoryMapper.DebuggingEnabled
                    && devices.Count > 0 && ReferenceEquals(devices[0], window.Device);
                for (int i = 0; open && i < _overlayCount; i++)
                {
                    ref readonly MemoryOverlay overlay = ref _overlays[i];
                    if (overlay.Enabled && overlay.StartAddress <= last) open = false;
                }
                for (int i = 0; open && i < _fastRangeCount; i++)
                {
                    if (_fastRanges[i].StartAddress <= last) open = false;
                }
                window.ReadPages = open ? window.ReadTable : null;
                window.WritePages = open ? window.WriteTable : null;
            }
        }

        // The window on the bus's own memory. Whether a page is plain is asked of WholeInOneRange,
        // the rule the bus itself uses for its 16-bit and 32-bit accesses, but for repeating memory.
        private void RefreshOwnMemoryWindow(PagedMemoryWindow window, bool observed)
        {
            window.ReadPages = null;
            window.WritePages = null;
            if (observed) return;
            for (int page = 0; page < window.ReadTable.Length; page++)
            {
                uint address = (uint)page << PagedMemoryWindow.OwnPageShift;
                int readBase = WholeInOneRange(address, PagedMemoryWindow.OwnPageBytes, forWrite: false, mayRepeat: false, out byte[] read);
                int writeBase = WholeInOneRange(address, PagedMemoryWindow.OwnPageBytes, forWrite: true, mayRepeat: false, out byte[] write);
                window.SetPage(page, readBase >= 0 ? read : null, readBase, writeBase >= 0 ? write : null, writeBase);
            }
            window.ReadPages = window.ReadTable;
            window.WritePages = window.WriteTable;
        }
    }
}
