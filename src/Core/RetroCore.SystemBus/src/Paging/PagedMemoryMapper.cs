//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus.Memory;

namespace RetroCore.SystemBus.Paging
{
    /// <summary>
    /// Priority-based memory mapper that models ROM/RAM banking. Implements
    /// <see cref="IMemoryDevice"/> so it can be plugged into <see cref="SystemBus"/>
    /// as a single device that covers a whole address range, then routes
    /// reads/writes internally based on banking priority:
    /// <list type="bullet">
    ///   <item><description><b>Priority 3</b> — I/O devices (always visible, highest priority).</description></item>
    ///   <item><description><b>Priority 2</b> — ROM overlays (bank-switched, shadow RAM when active).</description></item>
    ///   <item><description><b>Priority 1</b> — Base RAM (always present, lowest priority).</description></item>
    /// </list>
    /// </summary>
    public class PagedMemoryMapper : IMemoryDevice
    {
        private readonly List<PageRegion> _pages;
        private readonly List<IMemoryDevice> _ioDevices;

        // Always-visible I/O devices restricted to an explicit address window —
        // used so a device whose IsMappedAddress answers multiple windows (the
        // C128 MMU answers BOTH $D500-$D5FF and $FF00-$FF04) can be I/O-priority
        // for ONLY one of them (the always-visible $FF00-$FF04 load-config window),
        // while the other window is routed elsewhere (the I/O block).
        private readonly List<WindowedIoDevice> _windowedIoDevices;

        // Controller-gated I/O devices: each answers only while its visibility
        // controller says the region is banked in (C128 $D000-$DFFF). When the
        // controller hides it, the access falls through to ROM banks / base RAM.
        private readonly List<GatedIoDevice> _gatedIoDevices;

        // Page-relocation regions, cached separately from _pages so the base-RAM
        // tier can apply the address translation cheaply (C128 zero-page / stack).
        private readonly List<PageRegion> _relocationRegions;

        private IMemoryDevice? _baseRAM;

        // Optional RAM-bank selector (C128 MOS 8722). When present, a base-RAM access
        // that no page-relocation region already claimed is routed through this so the
        // active 64 KB RAM bank (CR bits 6-7) + common-RAM windows (RCR) decide which
        // physical block of the >64 KB base-RAM array the address lands on.
        private IRamBankController? _ramBankController;

        private readonly uint _ioStartAddress;

        // ─── Per-page dispatch table (the hot path) ──────────────────────────
        //
        // The CPU address space is treated as 256 pages of 256 bytes (page =
        // address >> 8). Each page is RESOLVED ONCE — at (re)build time — to one of:
        //   • a direct backing byte[] + base offset (RAM or active ROM bank that is
        //     static for the whole page) → reads/writes are a plain array index with
        //     ZERO interface calls (the common case), OR
        //   • "slow" → fall through to the historical ReadByteSlow/WriteByteSlow scan
        //     (gated I/O currently visible, transparent banks, pages that need
        //     per-access logic, or anything the resolver could not prove uniform).
        //
        // The expensive controller calls (GetActiveBankForRegion / IsIoVisible /
        // page translation) therefore happen on a banking change, NOT per access.
        //
        // The table is rebuilt lazily: a banking change marks it dirty (Invalidate)
        // and the next access rebuilds it. The C128 MMU routes EVERY banking-affecting
        // write through this mapper (its $FF00-$FF04 windowed window + the $D500-$D5FF
        // gated I/O block), so a mid-execution $FF00 / $D500 bank switch dirties the
        // table inside WriteByte and is reflected on the very next read.
        private const int PageCount = 256;          // 64 KB / 256-byte pages
        private const int PageShift = 8;            // address >> 8 → page index
        private const uint PageOffsetMask = 0xFF;   // address & 0xFF → byte in page

        // One resolved entry per page. A direct entry has a non-null Array; a slow
        // entry has Array == null and Slow == true. A page that overlaps an
        // always-visible windowed I/O sub-range (the C128 $00/$01 8502 port inside
        // the otherwise-direct relocated zero page) keeps its direct Array but also
        // carries the [WindowStart, WindowEnd] window + device, checked with a single
        // compare on the fast path so the other 254 bytes of the page stay direct.
        private struct PageEntry
        {
            public byte[]? Array;        // backing READ array for a direct page (null = slow)
            public int BaseOffset;       // read-array index for the first byte of the page

            // Write target. For a RAM page this is the same array as the read array. For
            // a ROM page it is the base RAM UNDERNEATH (writes fall through ROM to RAM,
            // matching silicon); WriteArray == null means writes are discarded.
            public byte[]? WriteArray;
            public int WriteBaseOffset;

            public bool Slow;            // true = use the historical scan fallback

            // Optional always-visible windowed I/O carve-out inside a direct page.
            public IMemoryDevice? WindowDevice;
            public uint WindowStart;
            public uint WindowEnd;
        }

        private readonly PageEntry[] _pageTable = new PageEntry[PageCount];
        private bool _tableDirty = true;

        // An always-visible I/O device restricted to an explicit [Start, End] window.
        private readonly struct WindowedIoDevice
        {
            public readonly IMemoryDevice Device;
            public readonly uint Start;
            public readonly uint End;

            public WindowedIoDevice(IMemoryDevice device, uint start, uint end)
            {
                Device = device;
                Start = start;
                End = end;
            }
        }

        // A controller-gated I/O device + the visibility controller that decides,
        // live, whether it currently answers. Used for the C128 $D000-$DFFF window.
        private readonly struct GatedIoDevice
        {
            public readonly IMemoryDevice Device;
            public readonly IIoVisibilityController Controller;
            public readonly string RegionName;

            public GatedIoDevice(IMemoryDevice device, IIoVisibilityController controller, string regionName)
            {
                Device = device;
                Controller = controller;
                RegionName = regionName;
            }
        }

        /// <inheritdoc/>
        public string Name => "PagedMemoryMapper";

        /// <inheritdoc/>
        public string ChipType => "Memory";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => 0;

        /// <inheritdoc/>
        public uint EndAddress => 0xFFFFFFFF;

        /// <inheritdoc/>
        public uint Size => 0;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; } = 0;

        /// <summary>True when the most recent <see cref="ReadByte"/> / <see cref="WriteByte"/> missed every tier — useful for bus-error generation.</summary>
        public bool MemoryUnavailable { get; private set; }

        /// <summary>Construct with the I/O devices placed at <paramref name="ioStartAddress"/> and above (default: 0xFF00 — matches Dragon64 / C64).</summary>
        public PagedMemoryMapper(uint ioStartAddress = 0xFF00)
        {
            _pages = new List<PageRegion>();
            _ioDevices = new List<IMemoryDevice>();
            _windowedIoDevices = new List<WindowedIoDevice>();
            _gatedIoDevices = new List<GatedIoDevice>();
            _relocationRegions = new List<PageRegion>();
            _ioStartAddress = ioStartAddress;
        }

        /// <summary>Set the base RAM (Priority 1).</summary>
        public void SetBaseRAM(IMemoryDevice ram) => _baseRAM = ram;

        /// <summary>
        /// Empties the base RAM, all banks of it, as a power cycle does. ROM and I/O devices are left alone.
        /// </summary>
        public void ClearBaseRam()
        {
            if (_baseRAM is Memory.RAM ram)
            {
                ram.ClearMemory();
            }
            else if (_baseRAM is Memory.RAM32 ram32)
            {
                ram32.ClearMemory();
            }
        }

        /// <summary>
        /// Install the RAM-bank selector (C128 MOS 8722). Base-RAM accesses not
        /// claimed by a page-relocation region are then routed through
        /// <see cref="IRamBankController.MapRamAddress"/>, so the active RAM bank
        /// (configuration-register bits 6-7) and common-RAM windows decide which
        /// physical block of the &gt;64 KB base RAM the address resolves to. Invalidate
        /// the page-dispatch table after changing this (the owning machine already
        /// invalidates on every MMU configuration change).
        /// </summary>
        /// <param name="controller">The RAM-bank controller, or <c>null</c> to disable banking.</param>
        public void SetRamBankController(IRamBankController? controller)
        {
            _ramBankController = controller;
            _tableDirty = true;
        }

        /// <summary>Add a paged region (Priority 2). Relocation regions are also cached for the base-RAM translation step.</summary>
        public void AddPage(PageRegion page)
        {
            _pages.Add(page);
            if (page.IsRelocation) _relocationRegions.Add(page);
        }

        /// <summary>Add an I/O device (Priority 3 — always visible).</summary>
        public void AddIODevice(IMemoryDevice device) => _ioDevices.Add(device);

        /// <summary>
        /// Add an always-visible I/O device restricted to an explicit address window
        /// <paramref name="start"/>..<paramref name="end"/>. The device answers
        /// (priority 3) only for that window, even though its own
        /// <see cref="IMemoryDevice.IsMappedAddress"/> may claim more — used for the
        /// C128 MMU's always-visible <c>$FF00-$FF04</c> load-config registers (the
        /// MMU's other window, <c>$D500-$D5FF</c>, is routed via the I/O block).
        /// </summary>
        /// <param name="device">The I/O device.</param>
        /// <param name="start">First address the device answers for (inclusive).</param>
        /// <param name="end">Last address the device answers for (inclusive).</param>
        public void AddWindowedIODevice(IMemoryDevice device, uint start, uint end)
            => _windowedIoDevices.Add(new WindowedIoDevice(device, start, end));

        /// <summary>
        /// Add a controller-gated I/O device (Priority 3, but conditional). The
        /// device answers only while <paramref name="controller"/>'s
        /// <see cref="IIoVisibilityController.IsIoVisible"/> returns true for
        /// <paramref name="regionName"/>; otherwise the access falls through to the
        /// ROM-bank and base-RAM tiers. Used for the C128 $D000-$DFFF window.
        /// </summary>
        /// <param name="device">The I/O device (e.g. the C128 I/O block).</param>
        /// <param name="controller">The visibility controller (the MMU).</param>
        /// <param name="regionName">Region tag passed to the controller.</param>
        public void AddGatedIODevice(IMemoryDevice device, IIoVisibilityController controller, string regionName)
            => _gatedIoDevices.Add(new GatedIoDevice(device, controller, regionName));

        private PageRegion? FindPageForAddress(uint address)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].CoversAddress(address)) return _pages[i];
            }
            return null;
        }

        /// <summary>
        /// Mark the page-dispatch table dirty so it is rebuilt on the next access.
        /// Call this whenever banking / page-relocation state changes (the owning
        /// machine wires the banking controller's change event here, and any write
        /// that routes through this mapper to an I/O register also invalidates).
        /// </summary>
        public void Invalidate() => _tableDirty = true;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadByte(uint address)
        {
            // Hot path: a direct page is a single array index — no interface calls.
            if (_tableDirty) RebuildPageTable();

            int page = (int)(address >> PageShift);
            if (page < PageCount)
            {
                ref PageEntry e = ref _pageTable[page];
                if (e.Array != null)
                {
                    // Always-visible windowed I/O carve-out (C128 $00/$01 port) — a
                    // single range compare; the 254 other bytes of the page stay direct.
                    if (e.WindowDevice != null && address >= e.WindowStart && address <= e.WindowEnd)
                    {
                        MemoryUnavailable = false;
                        return e.WindowDevice.ReadByte(address);
                    }
                    MemoryUnavailable = false;
                    return e.Array[e.BaseOffset + (int)(address & PageOffsetMask)];
                }
            }

            // Slow page (gated I/O visible, transparent bank, etc.) → historical scan.
            return ReadByteSlow(address);
        }

        /// <summary>
        /// Reads a byte for a debugger, by the same map as <see cref="ReadByte"/>. A device is asked for its own
        /// peek, so a look clears no interrupt flag, and <see cref="MemoryUnavailable"/> stays as the last access
        /// of the processor left it.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
        {
            bool unavailable = MemoryUnavailable;
            byte value = ReadByteSlow(address, peek: true);
            MemoryUnavailable = unavailable;
            return value;
        }

        private static byte ReadDevice(IMemoryDevice device, uint address, bool peek)
            => peek ? device.PeekByte(address) : device.ReadByte(address);

        // The historical priority-based scan — used as the fallback for "slow" pages
        // and as the authority the page-table rebuild consults to resolve each page.
        private byte ReadByteSlow(uint address, bool peek = false)
        {
            MemoryUnavailable = false;

            // Priority 3 (windowed): always-visible I/O devices restricted to an
            // explicit window — the C128 MMU $FF00-$FF04 load-config registers.
            for (int i = 0; i < _windowedIoDevices.Count; i++)
            {
                WindowedIoDevice win = _windowedIoDevices[i];
                if (address >= win.Start && address <= win.End)
                {
                    return ReadDevice(win.Device, address, peek);
                }
            }

            // Priority 3a: always-visible I/O devices (auto-promoted >= ioStart).
            if (address >= _ioStartAddress)
            {
                for (int i = 0; i < _ioDevices.Count; i++)
                {
                    IMemoryDevice device = _ioDevices[i];
                    if (device.IsMappedAddress(address))
                    {
                        return ReadDevice(device, address, peek);
                    }
                }
            }

            // Priority 3b: controller-gated I/O devices — answer only while visible.
            for (int i = 0; i < _gatedIoDevices.Count; i++)
            {
                GatedIoDevice gated = _gatedIoDevices[i];
                if (gated.Device.IsMappedAddress(address) && gated.Controller.IsIoVisible(gated.RegionName))
                {
                    return ReadDevice(gated.Device, address, peek);
                }
            }

            // Priority 2: ROM overlays via paging (Transparent banks yield to RAM).
            PageRegion? page = FindPageForAddress(address);
            if (page != null && !page.IsRelocation)
            {
                if (page.TryRead(address, out byte value)) return value;
            }

            // Priority 1: Base RAM — last resort. A page-relocation region may
            // redirect this access to a different physical RAM page first.
            if (_baseRAM != null)
            {
                uint physical = ResolveRamAddress(address);
                if (_baseRAM.IsMappedAddress(physical))
                {
                    return ReadDevice(_baseRAM, physical, peek);
                }
            }

            MemoryUnavailable = true;
            return 0xFF;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteByte(uint address, byte value)
        {
            if (_tableDirty) RebuildPageTable();

            int page = (int)(address >> PageShift);
            if (page < PageCount)
            {
                ref PageEntry e = ref _pageTable[page];
                if (e.Array != null)
                {
                    // Always-visible windowed I/O carve-out (C128 $00/$01 port). A write
                    // to an MMU/CPU-port register can change banking, so after routing it
                    // we invalidate the table — the next access rebuilds (mid-execution
                    // bank switch stays correct).
                    if (e.WindowDevice != null && address >= e.WindowStart && address <= e.WindowEnd)
                    {
                        MemoryUnavailable = false;
                        e.WindowDevice.WriteByte(address, value);
                        _tableDirty = true;
                        return;
                    }
                    MemoryUnavailable = false;
                    // Writes hit the WriteArray: for a RAM page that is the page itself;
                    // for a ROM page it is the base RAM underneath (writes fall through
                    // the read-only ROM to DRAM, matching silicon). Null = discard.
                    if (e.WriteArray != null)
                    {
                        e.WriteArray[e.WriteBaseOffset + (int)(address & PageOffsetMask)] = value;
                    }
                    return;
                }
            }

            WriteByteSlow(address, value);
        }

        // The historical priority-based write scan — used as the fallback for "slow"
        // pages. A slow page is where the MMU $D500-$D5FF / $FF00-$FF04 registers, the
        // gated $D000-$DFFF I/O block, etc. live, so this path invalidates the table
        // after any I/O-routed write so a banking change is seen on the next access.
        private void WriteByteSlow(uint address, byte value)
        {
            MemoryUnavailable = false;

            // Windowed always-visible I/O (C128 MMU $FF00-$FF04 load-config window).
            for (int i = 0; i < _windowedIoDevices.Count; i++)
            {
                WindowedIoDevice win = _windowedIoDevices[i];
                if (address >= win.Start && address <= win.End)
                {
                    win.Device.WriteByte(address, value);
                    _tableDirty = true;   // a windowed register write can change banking
                    return;
                }
            }

            if (address >= _ioStartAddress)
            {
                for (int i = 0; i < _ioDevices.Count; i++)
                {
                    IMemoryDevice device = _ioDevices[i];
                    if (device.IsMappedAddress(address))
                    {
                        device.WriteByte(address, value);
                        _tableDirty = true;   // an I/O register write can change banking
                        return;
                    }
                }
            }

            // Controller-gated I/O devices — accept the write only while visible.
            for (int i = 0; i < _gatedIoDevices.Count; i++)
            {
                GatedIoDevice gated = _gatedIoDevices[i];
                if (gated.Device.IsMappedAddress(address) && gated.Controller.IsIoVisible(gated.RegionName))
                {
                    gated.Device.WriteByte(address, value);
                    _tableDirty = true;   // the gated I/O block holds the MMU $D500 registers
                    return;
                }
            }

            // ROM overlays are read-only — writes fall through to RAM underneath (matches silicon behaviour).

            if (_baseRAM != null)
            {
                uint physical = ResolveRamAddress(address);
                if (_baseRAM.IsMappedAddress(physical))
                {
                    _baseRAM.WriteByte(physical, value);
                    return;
                }
            }

            MemoryUnavailable = true;
        }

        // ─── Page-dispatch table rebuild ─────────────────────────────────────

        /// <summary>
        /// Rebuild the 256-entry page-dispatch table from the current banking state.
        /// Called lazily on the first access after <see cref="Invalidate"/>. Each page
        /// is resolved to a direct (byte[] + offset) source where possible, or marked
        /// "slow" so the access falls back to the historical priority scan. All the
        /// expensive controller calls happen HERE — once per banking change — never on
        /// the per-access path.
        /// </summary>
        private void RebuildPageTable()
        {
            _tableDirty = false;

            for (int page = 0; page < PageCount; page++)
            {
                uint pageStart = (uint)(page << PageShift);
                ResolvePage(page, pageStart);
            }
        }

        // Resolve one page to a dispatch-table entry. Mirrors the priority order of
        // ReadByteSlow but snapshots the RESULT (array + offset) so the per-access path
        // does no scanning. A page that cannot be proven a single contiguous direct
        // source for all 256 bytes is marked slow.
        private void ResolvePage(int page, uint pageStart)
        {
            ref PageEntry e = ref _pageTable[page];
            e.Array = null;
            e.Slow = false;
            e.WindowDevice = null;
            e.BaseOffset = 0;
            e.WriteArray = null;
            e.WriteBaseOffset = 0;
            e.WindowStart = 0;
            e.WindowEnd = 0;

            uint pageEnd = pageStart + PageOffsetMask;   // inclusive last byte of the page

            // (1) A controller-gated I/O device that is CURRENTLY visible and overlaps
            // this page forces the whole page slow (the dynamic gate decides per access,
            // and a visibility flip invalidates the table). When not visible the gated
            // device yields, so we fall through to the lower tiers below.
            for (int i = 0; i < _gatedIoDevices.Count; i++)
            {
                GatedIoDevice gated = _gatedIoDevices[i];
                if (DeviceOverlapsPage(gated.Device, pageStart, pageEnd) &&
                    gated.Controller.IsIoVisible(gated.RegionName))
                {
                    e.Slow = true;
                    return;
                }
            }

            // (2) An always-visible I/O device (auto-promoted >= ioStart) overlapping
            // the page forces it slow.
            if (pageEnd >= _ioStartAddress)
            {
                for (int i = 0; i < _ioDevices.Count; i++)
                {
                    if (DeviceOverlapsPage(_ioDevices[i], pageStart, pageEnd))
                    {
                        e.Slow = true;
                        return;
                    }
                }
            }

            // (3) Determine any always-visible windowed I/O carve-out inside this page.
            // If a windowed device covers the WHOLE page → slow; if it covers only a
            // sub-range (C128 $00/$01 inside page $00, $FF00-$FF04 inside page $FF) we
            // record it as a carve-out on top of the page's direct source so the other
            // bytes stay direct. (At most one windowed device per page in practice.)
            IMemoryDevice? windowDevice = null;
            uint windowStart = 0;
            uint windowEnd = 0;
            for (int i = 0; i < _windowedIoDevices.Count; i++)
            {
                WindowedIoDevice win = _windowedIoDevices[i];
                if (win.End < pageStart || win.Start > pageEnd) continue;   // no overlap

                if (win.Start <= pageStart && win.End >= pageEnd)
                {
                    // Whole page is the windowed device → slow.
                    e.Slow = true;
                    return;
                }

                // Sub-page carve-out — clamp to the page bounds.
                windowDevice = win.Device;
                windowStart = win.Start < pageStart ? pageStart : win.Start;
                windowEnd = win.End > pageEnd ? pageEnd : win.End;
                break;   // first overlapping windowed device wins (priority order)
            }

            // (4) ROM-bank tier: a non-relocation page region whose ACTIVE bank is a
            // ROM that contiguously covers the whole page → direct ROM (read), with the
            // base RAM underneath as the write target.
            //   0 = no ROM region claims the page → fall to the RAM tier.
            //   1 = resolved as a direct ROM page.
            //   2 = a ROM region covers the page but not uniformly (e.g. only the
            //       $FFF0-$FFFF vector mirror) → must be slow (mixed ROM/RAM page).
            int romResult = TryResolveRomPage(pageStart, pageEnd, ref e);
            if (romResult == 1)
            {
                e.WindowDevice = windowDevice;
                e.WindowStart = windowStart;
                e.WindowEnd = windowEnd;
                return;
            }
            if (romResult == 2)
            {
                e.Slow = true;
                return;
            }

            // (5) Base-RAM tier (the common case): the page resolves to base RAM, with
            // any page-relocation translation applied at the page granularity. We
            // require the relocation (if any) to be a clean 256-byte page move so the
            // whole page is a single contiguous slice of the RAM array.
            if (TryResolveRamPage(pageStart, pageEnd, ref e))
            {
                e.WindowDevice = windowDevice;
                e.WindowStart = windowStart;
                e.WindowEnd = windowEnd;
                return;
            }

            // (6) Nothing claims the page as a uniform direct source → slow.
            e.Slow = true;
        }

        // True when the device's mapped range intersects [pageStart, pageEnd].
        private static bool DeviceOverlapsPage(IMemoryDevice device, uint pageStart, uint pageEnd)
        {
            // Probe the page bounds; IsMappedAddress is the device's own decode. We
            // check both ends plus rely on contiguous device ranges (the C128 I/O
            // devices are contiguous), which is enough to detect any overlap of a
            // device that owns a contiguous window crossing the page.
            if (device.IsMappedAddress(pageStart) || device.IsMappedAddress(pageEnd)) return true;
            // A device window entirely inside the page (start>pageStart && end<pageEnd):
            // detect via StartAddress/EndAddress bounds.
            uint ds = device.StartAddress;
            uint de = device.EndAddress;
            return ds <= pageEnd && de >= pageStart;
        }

        // Try to resolve the page to a direct ROM slice.
        //   Returns 0 when no ROM region claims the page (caller falls to the RAM tier).
        //   Returns 1 and fills e (read = ROM array, write = base RAM underneath) when
        //     the active bank of a covering region is a ROM that maps the whole page
        //     contiguously into its backing array.
        //   Returns 2 when a ROM region COVERS the page but cannot serve it as a single
        //     uniform direct slice (partial vector-mirror page, non-BankableROM device,
        //     out-of-range offset) — the page is then mixed ROM/RAM and must be slow.
        private int TryResolveRomPage(uint pageStart, uint pageEnd, ref PageEntry e)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                PageRegion region = _pages[i];
                if (region.IsRelocation) continue;
                if (!region.CoversAddress(pageStart) && !region.CoversAddress(pageEnd)) continue;

                MemoryBank? bank = region.GetActiveBank();
                if (bank == null) continue;

                if (bank.Kind != BankKind.Rom || bank.Device == null)
                {
                    // Transparent (RAM-passthrough) active bank → not a ROM page; let
                    // the RAM tier resolve it (but only if the transparent bank covers
                    // the WHOLE page; otherwise the page is mixed → slow).
                    if (bank.CoversAddress(pageStart) && bank.CoversAddress(pageEnd))
                    {
                        return 0;   // whole page is transparent RAM → RAM tier
                    }
                    return 2;       // partially covered transparent bank → mixed → slow
                }

                // The active bank is a ROM. It must map the WHOLE page contiguously
                // into a BankableROM backing array for a direct entry; otherwise the
                // page is mixed (e.g. only $FFF0-$FFFF is the vector mirror) → slow.
                BankAddressMapping? mapStart = bank.FindMapping(pageStart);
                BankAddressMapping? mapEnd = bank.FindMapping(pageEnd);
                if (mapStart == null || mapEnd == null || mapStart != mapEnd) return 2;

                if (bank.Device is BankableROM rom)
                {
                    uint romOffsetAtStart = mapStart.GetRomOffset(pageStart);
                    // BankableROM.ReadByte reads _data[address - BaseAddress]; the bank
                    // read uses Device.StartAddress + romOffset, and StartAddress ==
                    // BaseAddress, so the backing index is exactly romOffset.
                    long endIndex = (long)romOffsetAtStart + PageOffsetMask;
                    if (romOffsetAtStart <= int.MaxValue && endIndex < rom.RawData.Length)
                    {
                        e.Array = rom.RawData;
                        e.BaseOffset = (int)romOffsetAtStart;
                        // Writes fall through the read-only ROM to the base RAM
                        // underneath (silicon behaviour). Resolve that write target now.
                        ResolveRamWriteUnderneath(pageStart, pageEnd, ref e);
                        return 1;
                    }
                }
                return 2;   // ROM region covers the page but cannot be a direct slice
            }
            return 0;
        }

        // Resolve the base-RAM write target underneath a (ROM) page and store it in the
        // entry's WriteArray/WriteBaseOffset. Leaves WriteArray null (writes discarded)
        // when the RAM cannot be expressed as a contiguous page slice.
        private void ResolveRamWriteUnderneath(uint pageStart, uint pageEnd, ref PageEntry e)
        {
            if (_baseRAM is not RAM ram || ram.HasDataMask) return;

            uint physStart = ResolveRamAddress(pageStart);
            uint physEnd = ResolveRamAddress(pageEnd);
            if (physEnd != physStart + PageOffsetMask) return;
            if (!ram.IsMappedAddress(physStart) || !ram.IsMappedAddress(physEnd)) return;

            uint indexStart = ram.IndexFor(physStart);
            uint indexEnd = ram.IndexFor(physEnd);
            if (indexEnd != indexStart + PageOffsetMask) return;
            if (indexStart > int.MaxValue || (long)indexEnd >= ram.RawLength) return;

            e.WriteArray = ram.RawData;
            e.WriteBaseOffset = (int)indexStart;
        }

        // Try to resolve the page to a direct base-RAM slice (with page relocation
        // applied at page granularity). Returns true and fills e with a read/write
        // direct entry (read and write share the same RAM array) on success.
        private bool TryResolveRamPage(uint pageStart, uint pageEnd, ref PageEntry e)
        {
            if (_baseRAM is not RAM ram) return false;      // only the byte[]-backed RAM is fast-pathable
            if (ram.HasDataMask) return false;              // narrow chip → must mask, stay slow

            // Apply any relocation. We require a clean per-byte translation that keeps
            // the page contiguous: translate the page start, and verify the page end
            // translates to start+0xFF. (C128 page-0/1 relocation moves whole 256-byte
            // pages, so this holds; anything else stays slow for safety.)
            uint physStart = ResolveRamAddress(pageStart);
            uint physEnd = ResolveRamAddress(pageEnd);
            if (physEnd != physStart + PageOffsetMask) return false;

            if (!ram.IsMappedAddress(physStart) || !ram.IsMappedAddress(physEnd)) return false;

            uint indexStart = ram.IndexFor(physStart);
            uint indexEnd = ram.IndexFor(physEnd);
            // The 256 bytes must be a contiguous slice of the backing array.
            if (indexEnd != indexStart + PageOffsetMask) return false;
            if (indexStart > int.MaxValue) return false;
            if ((long)indexEnd >= ram.RawLength) return false;

            e.Array = ram.RawData;
            e.BaseOffset = (int)indexStart;
            e.WriteArray = ram.RawData;       // RAM page → read and write the same slice
            e.WriteBaseOffset = (int)indexStart;
            return true;
        }

        /// <summary>
        /// Read a byte for a VIDEO / DMA fetch — bypasses the I/O devices, the ROM
        /// banks AND the page-relocation translation, reading the base DRAM directly.
        /// On real C128 hardware the VIC fetches DRAM and never follows the CPU's
        /// MMU banking or the page-0/1 relocation (C128 Programmer's Reference Guide, page 470:
        /// addresses from the VIC are not translated back).
        /// </summary>
        /// <param name="address">Video memory address (already fetcher-resolved).</param>
        /// <returns>The DRAM byte, or 0xFF when no base RAM covers the address.</returns>
        public byte ReadVideoByte(uint address)
        {
            if (_baseRAM != null && _baseRAM.IsMappedAddress(address))
            {
                return _baseRAM.ReadByte(address);
            }
            return 0xFF;
        }

        /// <summary>
        /// Write a byte straight into the base RAM at a physical address: the write partner of
        /// <see cref="ReadVideoByte"/>. For a device that owns the bus while it writes (a DMA
        /// device such as a RAM expansion unit on the expansion port) and for a machine's own
        /// I/O block reaching the RAM under it. Like the read it goes past the I/O devices, the
        /// ROM banks and the page relocation; the caller has already chosen the RAM block.
        /// </summary>
        /// <param name="address">Physical base-RAM address.</param>
        /// <param name="value">The byte to store. Dropped when no base RAM covers the address.</param>
        public void WriteDmaByte(uint address, byte value)
        {
            if (_baseRAM != null && _baseRAM.IsMappedAddress(address))
            {
                _baseRAM.WriteByte(address, value);
            }
        }

        /// <summary>
        /// Resolve a CPU address to its physical base-RAM index. First honours any
        /// page-relocation region (C128 zero-page / stack), which carries its own RAM
        /// bank via the block pointers; then, for every other address, applies the
        /// RAM-bank selector (C128 CR bits 6-7 + RCR common RAM) when one is installed.
        /// Returns <paramref name="address"/> unchanged when neither claims it.
        /// </summary>
        private uint ResolveRamAddress(uint address)
        {
            // Page-relocation regions win — page 0 / page 1 carry their own bank via
            // the MMU block pointers, so the flat RAM-bank select must NOT apply there.
            for (int i = 0; i < _relocationRegions.Count; i++)
            {
                PageRegion region = _relocationRegions[i];
                if (region.CoversAddress(address))
                {
                    if (region.TryTranslate(address, out uint physical))
                    {
                        return physical;
                    }
                    // Identity relocation (e.g. zero page / stack, bank 0) — unchanged.
                    return address;
                }
            }

            // Plain RAM access: apply the active RAM-bank offset + common-RAM windows.
            if (_ramBankController != null)
            {
                return _ramBankController.MapRamAddress(address);
            }
            return address;
        }

        /// <summary>True when a paged region's active bank currently serves <paramref name="address"/>.</summary>
        public bool IsROM(uint address)
        {
            PageRegion? page = FindPageForAddress(address);
            if (page != null)
            {
                MemoryBank? bank = page.GetActiveBank();
                if (bank != null && bank.CoversAddress(address)) return true;
            }
            return false;
        }

        /// <summary>Device-name lookup for debugger displays.</summary>
        public string GetMemoryName(uint address)
        {
            if (address >= _ioStartAddress)
            {
                for (int i = 0; i < _ioDevices.Count; i++)
                {
                    IMemoryDevice device = _ioDevices[i];
                    if (device.IsMappedAddress(address)) return device.Name;
                }
            }
            PageRegion? page = FindPageForAddress(address);
            if (page != null)
            {
                MemoryBank? bank = page.GetActiveBank();
                if (bank != null && bank.CoversAddress(address)) return bank.Name;
            }
            if (_baseRAM != null && _baseRAM.IsMappedAddress(address)) return _baseRAM.Name;
            return "Unmapped";
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => true;   // Covers the whole address space.

        /// <summary>Clock every registered I/O device by invoking its <c>Reset</c>-related clocking path. Intentionally minimal — devices that need per-cycle ticks register with the bus scheduler, not this method.</summary>
        public void Clock(InterruptInfo ii)
        {
            // Most I/O devices clock themselves through their base classes; nothing to do here.
        }

        /// <inheritdoc/>
        public void Reset()
        {
            for (int i = 0; i < _ioDevices.Count; i++) _ioDevices[i].Reset();
            _baseRAM?.Reset();
        }

        /// <summary>Return (priority, device, region, bank) for the device currently serving <paramref name="address"/>. Used by the debugger to explain banking state.</summary>
        public (int priority, IMemoryDevice? device, PageRegion? region, MemoryBank? bank) GetMemoryDeviceInfo(uint address)
        {
            if (address >= _ioStartAddress)
            {
                for (int i = 0; i < _ioDevices.Count; i++)
                {
                    IMemoryDevice device = _ioDevices[i];
                    if (device.IsMappedAddress(address)) return (3, device, null, null);
                }
            }

            PageRegion? page = FindPageForAddress(address);
            if (page != null)
            {
                MemoryBank? activeBank = page.GetActiveBank();
                if (activeBank != null)
                {
                    BankAddressMapping? mapping = activeBank.FindMapping(address);
                    if (mapping != null) return (2, activeBank.Device, page, activeBank);
                }
            }

            if (_baseRAM != null && _baseRAM.IsMappedAddress(address)) return (1, _baseRAM, null, null);

            return (0, null, null, null);
        }

        /// <summary>All registered page regions — used by the debugger.</summary>
        public List<PageRegion> GetPages() => _pages;

        /// <summary>All registered I/O devices — used by the debugger.</summary>
        public List<IMemoryDevice> GetIODevices() => _ioDevices;

        /// <summary>Current base RAM device, or null.</summary>
        public IMemoryDevice? GetBaseRAM() => _baseRAM;
    }
}
