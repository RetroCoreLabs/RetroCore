//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/trs/gime.cpp
//   license:BSD-3-Clause, copyright-holders:Nathan Woods
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Coco.Chips
{
    /// <summary>
    /// Raised when the GIME's IRQ or FIRQ output line changes level. The machine
    /// wires these to the MC6809's IRQ / FIRQ inputs.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the line is now asserted (active), <c>false</c> when released.</param>
    public delegate void GimeInterruptLineHandler(bool asserted);

    /// <summary>
    /// GIME (TCC1014) — the Tandy Color Computer 3 gate array. This core models
    /// the three non-video subsystems: the banking <b>MMU</b> (eight 8 KB pages
    /// mapping the MC6809's 64 KB into a 512 KB / 2 MB physical RAM array), the
    /// control/<b>register</b> file (<c>$FF90-$FFBF</c>), and the programmable
    /// <b>timer + interrupt</b> controller. The GIME owns the physical RAM, so
    /// the machine installs a thin banked-memory facet over <c>$0000-$FEFF</c>
    /// that delegates here, and the video generator (a later phase) reads the
    /// same RAM array directly via <see cref="ReadPhysical"/>.
    /// </summary>
    /// <remarks>
    /// Banking is fault-free — every CPU address always maps to some physical
    /// block, so there is no <c>IAddressTranslator</c> and no trap path. Clean-
    /// room model from MAME <c>gime.cpp</c> + the CoCo3FPGA Verilog; RetroCore is
    /// MIT.
    ///
    /// ROM gating ($8000-$FEFF reads ROM vs RAM, governed by INIT0 MC1:MC0) is
    /// modelled best-effort here and refined against the real boot in the
    /// machine-integration phase. Writes always fall through to the underlying
    /// RAM bank (you can write to the RAM beneath the ROM window).
    ///
    /// The chip-browser identity (<c>[Chip]</c>) and register map live on the
    /// bus-visible register facet <see cref="GimeRegisters"/> (the GIME's
    /// <c>$FF90-$FFBF</c> face); this core class is not attached to the bus
    /// directly, so it carries no <c>[Chip]</c> attribute of its own.
    /// </remarks>
    public sealed class Gime : ChipBase, IMmuInspectable
    {
        // ── Address-block constants ──────────────────────────────────────────
        private const ushort RegBase = 0xFF90;   // control registers $FF90-$FF9F
        private const ushort RegEnd = 0xFF9F;
        private const ushort MmuBase = 0xFFA0;   // MMU bank registers $FFA0-$FFAF
        private const ushort MmuEnd = 0xFFAF;
        private const ushort PaletteBase = 0xFFB0; // palette $FFB0-$FFBF
        private const ushort PaletteEnd = 0xFFBF;

        private const ushort RomWindowBase = 0x8000; // ROM occupies $8000-$FEFF (under the I/O hole)
        private const int PageShift = 13;            // 8 KB pages
        private const int PageSize = 1 << PageShift; // 0x2000
        private const int PageOffsetMask = PageSize - 1;

        // INIT0 bit masks.
        private const byte Init0CocoCompat = 0x80;
        private const byte Init0MmuEnable = 0x40;
        private const byte Init0IrqEnable = 0x20; // IEN — master IRQ output enable
        private const byte Init0FirqEnable = 0x10; // FEN — master FIRQ output enable
        private const byte Init0Mc3 = 0x08;        // MC3 — $FE00-$FEFF constant-RAM enable
        private const byte Init0RomMapMask = 0x03; // MC1:MC0 — rom_mode (0/1 = 16K int + cart, 2 = 32K int, 3 = 32K cart)

        // The first ROM block of the standard 64 KB map. MAME keys the ROM region
        // off the low 6 bits of the physical block: blocks $3C-$3F (the top 32 KB
        // of the standard map) read ROM; $3E-$3F ($C000-$FFFF) can read cartridge.
        private const int RomBlockFirst = 0x3C;
        private const int CartBlockFirst = 0x3E;
        private const int FeConstantBase = 0xFE00; // $FE00-$FEFF — MC3 constant-RAM page

        // INIT1 bit masks.
        private const byte Init1TimerInput = 0x20; // TINS
        private const byte Init1TaskSelect = 0x01; // TR

        private const byte InterruptSourceMask = 0x3F; // six valid sources

        // ── Physical memory ─────────────────────────────────────────────────
        private readonly byte[] _ram;
        private readonly int _ramMask;     // physical address wrap (ramSize-1)
        private readonly int _blockMask;   // block-number wrap (totalBlocks-1)
        private readonly int _stdMapBase;  // first block of the MMU-off standard map (top 64 KB)

        private byte[]? _rom;
        private int _romMask;

        private byte[]? _cartRom;
        private int _cartRomMask;

        // ── Registers ────────────────────────────────────────────────────────
        private byte _init0;
        private byte _init1;

        // SAM TY (map-type) bit — the ROM-vs-RAM master, driven from the
        // SAM-compat $FFDE/$FFDF register by the machine. false = ROM map (TY=0),
        // true = all-RAM 64K map (TY=1, the NitrOS-9 configuration).
        private bool _samTy;
        private byte _irqEnable;   // $FF92 — per-source IRQ mask
        private byte _firqEnable;  // $FF93 — per-source FIRQ mask

        // MMU: 16 bank registers — task 0 = [0..7], task 1 = [8..15].
        private readonly byte[] _mmuBanks = new byte[16];

        // Video registers $FF98-$FF9F stored verbatim for the later video phase.
        private readonly byte[] _videoRegs = new byte[8];

        // 16-entry 6-bit palette $FFB0-$FFBF.
        private readonly byte[] _palette = new byte[16];

        // ── Timer ────────────────────────────────────────────────────────────
        private ushort _timerReload; // 12-bit reload value
        private int _timerCounter;   // current down-counter

        // ── Interrupt latches + output state ─────────────────────────────────
        private GimeInterruptSource _irqLatch;
        private GimeInterruptSource _firqLatch;
        private bool _irqAsserted;
        private bool _firqAsserted;

        /// <summary>Raised when the IRQ output line changes level.</summary>
        public event GimeInterruptLineHandler? OnIrq;

        /// <summary>Raised when the FIRQ output line changes level.</summary>
        public event GimeInterruptLineHandler? OnFirq;

        /// <summary>
        /// Construct a GIME owning <paramref name="ramSizeBytes"/> of physical
        /// RAM (default 512 KB; 128 KB and 2 MB are also valid CoCo 3 sizes).
        /// </summary>
        /// <param name="ramSizeBytes">Physical RAM size in bytes. Must be a power of two ≥ 64 KB.</param>
        /// <param name="name">Diagnostic instance name.</param>
        public Gime(int ramSizeBytes = 512 * 1024, string name = "GIME")
        {
            if (ramSizeBytes < 0x10000 || (ramSizeBytes & (ramSizeBytes - 1)) != 0)
                throw new System.ArgumentException("RAM size must be a power of two ≥ 64 KB.", nameof(ramSizeBytes));

            Name = name;
            _ram = new byte[ramSizeBytes];
            _ramMask = ramSizeBytes - 1;

            int totalBlocks = ramSizeBytes >> PageShift;
            _blockMask = totalBlocks - 1;
            _stdMapBase = totalBlocks - 8; // MMU-off map = the top 64 KB of physical RAM

            Reset();
        }

        // ── Public state accessors ───────────────────────────────────────────

        /// <summary>The physical RAM array the GIME owns. The video generator reads this directly.</summary>
        public byte[] Ram => _ram;

        /// <summary>
        /// The 32 KB Super Extended Color BASIC ROM (and cartridge image) the GIME
        /// gates into <c>$8000-$FEFF</c>. Set by the machine before reset.
        /// </summary>
        public byte[]? Rom
        {
            get => _rom;
            set
            {
                _rom = value;
                _romMask = (value != null && value.Length > 0) ? value.Length - 1 : 0;
            }
        }

        /// <summary>
        /// The cartridge ROM gated into <c>$C000-$DFFF</c> (e.g. the Disk
        /// Extended Color BASIC controller ROM). When present it shadows the
        /// internal ROM in that window, matching the CoCo's cartridge-select
        /// (CTS) decode. Set by the machine before reset.
        /// </summary>
        public byte[]? CartRom
        {
            get => _cartRom;
            set
            {
                _cartRom = value;
                _cartRomMask = (value != null && value.Length > 0) ? value.Length - 1 : 0;
            }
        }

        /// <summary><c>true</c> when the banking MMU is enabled (INIT0 b6).</summary>
        public bool MmuEnabled => (_init0 & Init0MmuEnable) != 0;

        /// <summary>Active MMU task set selected by INIT1 TR (0 or 1).</summary>
        public int ActiveTask => _init1 & Init1TaskSelect;

        /// <summary><c>true</c> when the timer counts at the fast (~280 ns) rate, <c>false</c> at the ~63.5 µs rate (INIT1 TINS).</summary>
        public bool TimerFastRate => (_init1 & Init1TimerInput) != 0;

        /// <summary>
        /// SAM TY (map-type) bit — the ROM-vs-RAM master. <c>false</c> = ROM map
        /// (TY=0, ROM gated into the top 32 KB of the window); <c>true</c> = the
        /// all-RAM 64 KB map (TY=1, the NitrOS-9 configuration). Driven from the
        /// SAM-compat <c>$FFDE</c> (clear) / <c>$FFDF</c> (set) register by the
        /// machine — faithful to MAME <c>gime.cpp</c> <c>SAM_STATE_TY</c>.
        /// </summary>
        public bool SamTyRam
        {
            get => _samTy;
            set => _samTy = value;
        }

        /// <summary>
        /// <c>true</c> when ROM can be gated into the <c>$8000-$FEFF</c> window — a
        /// ROM image is present and the SAM TY bit selects the ROM map. The actual
        /// ROM-vs-RAM decision is still per-block (only blocks <c>$3C-$3F</c> read
        /// ROM); this is the global gate the legacy video / diagnostics consult.
        /// </summary>
        public bool RomEnabled => _rom != null && !_samTy;

        /// <summary>Current IRQ output line level.</summary>
        public bool IrqAsserted => _irqAsserted;

        /// <summary>Current FIRQ output line level.</summary>
        public bool FirqAsserted => _firqAsserted;

        /// <summary>
        /// The allowed IRQ sources that have fired, as a read of <c>$FF92</c> gives them. Looking clears nothing.
        /// </summary>
        public GimeInterruptSource PendingIrq => _irqLatch & (GimeInterruptSource)_irqEnable;

        /// <summary>
        /// The allowed FIRQ sources that have fired, as a read of <c>$FF93</c> gives them. Looking clears nothing.
        /// </summary>
        public GimeInterruptSource PendingFirq => _firqLatch & (GimeInterruptSource)_firqEnable;

        /// <summary>
        /// The sources that may raise IRQ, as last written to <c>$FF92</c>.
        /// </summary>
        public byte IrqSources => _irqEnable;

        /// <summary>
        /// The sources that may raise FIRQ, as last written to <c>$FF93</c>.
        /// </summary>
        public byte FirqSources => _firqEnable;

        // ── ChipBase ─────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _init0 = 0;
            _init1 = 0;
            _samTy = false; // TY=0 — ROM map is the power-on default.
            _irqEnable = 0;
            _firqEnable = 0;

            // Power-on MMU bank values = the standard top-of-RAM map: each of the 8
            // banks (in BOTH task sets) selects block stdMapBase+bankIndex, so the
            // initial 64 KB window maps to the top 64 KB of physical RAM (blocks
            // 56-63 on a 512 KB machine). This matches the GIME's reset state so code
            // that enables the MMU before reloading every bank still sees a sane map.
            for (int i = 0; i < _mmuBanks.Length; i++)
                _mmuBanks[i] = (byte)(_stdMapBase + (i & 0x07));

            System.Array.Clear(_videoRegs, 0, _videoRegs.Length);
            System.Array.Clear(_palette, 0, _palette.Length);

            _timerReload = 0;
            _timerCounter = 0;

            _irqLatch = GimeInterruptSource.None;
            _firqLatch = GimeInterruptSource.None;
            _irqAsserted = false;
            _firqAsserted = false;
        }

        // ── CPU-visible banked memory ($0000-$FEFF) ──────────────────────────

        /// <summary>
        /// Translate a 16-bit CPU address to a physical RAM address through the
        /// active MMU map (or the standard top-64 KB map when the MMU is off).
        /// </summary>
        /// <param name="address">16-bit CPU address.</param>
        /// <returns>Physical byte offset into <see cref="Ram"/>.</returns>
        public int MapCpuToPhysical(ushort address)
        {
            int block = ResolveBlock(address, out _, out int offset);
            return (((block & _blockMask) << PageShift) | offset) & _ramMask;
        }

        // ── IMmuInspectable — generic MMU debug surface (mmu.* CLI / MCP) ─────

        /// <inheritdoc/>
        public string MmuName => "GIME TCC1014 MMU";

        /// <inheritdoc/>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            int totalBlocks = _blockMask + 1;
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(8)
            {
                new MmuStatusEntry("Enabled", MmuEnabled ? "yes (INIT0 MMUEN)" : "no (standard top-64K map)"),
                new MmuStatusEntry("Active task", ActiveTask + " (INIT1 TR)"),
                new MmuStatusEntry("Page size", "8 KB — 8 pages over the 64 KB CPU window"),
                new MmuStatusEntry("Physical RAM", (totalBlocks * 8) + " KB (" + totalBlocks + " blocks of 8 KB)"),
                new MmuStatusEntry("Standard-map base", "block " + _stdMapBase + " (top 64 KB)"),
                new MmuStatusEntry("SAM TY", _samTy ? "1 — all-RAM (no ROM window)" : "0 — ROM mapped at $C000-$FEFF"),
                new MmuStatusEntry("INIT0", "$" + _init0.ToString("X2")),
                new MmuStatusEntry("INIT1", "$" + _init1.ToString("X2")),
            };
            return lines;
        }

        /// <inheritdoc/>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            List<MmuMappingEntry> map = new List<MmuMappingEntry>(8);
            for (int page = 0; page < 8; page++)
            {
                ushort logical = (ushort)(page << PageShift);
                ClassifyPage(logical, out int _, out string kind, out string detail, out int physical);
                map.Add(new MmuMappingEntry(logical, (ulong)(logical + PageOffsetMask), (ulong)physical, kind, detail));
            }
            return map;
        }

        /// <inheritdoc/>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            ushort addr = (ushort)(logicalAddress & 0xFFFF);
            ClassifyPage(addr, out int _, out string kind, out string detail, out int physical);
            result = new MmuTranslationResult(true, (ulong)physical, kind, detail);
            return true;
        }

        // Classify a CPU page exactly as ReadCpu does (RAM vs internal/cart ROM),
        // returning the resolved block, a Kind string, a human detail, and the
        // underlying physical RAM address (where writes always land + video DMA reads).
        private void ClassifyPage(ushort address, out int block, out string kind, out string detail, out int physical)
        {
            block = ResolveBlock(address, out int page, out int offset);
            physical = (((block & _blockMask) << PageShift) | offset) & _ramMask;

            bool feConst = address >= FeConstantBase && (_init0 & Init0Mc3) != 0;
            if (_rom != null && !_samTy && !feConst && (block & 0x3F) >= RomBlockFirst)
            {
                int romMode = _init0 & Init0RomMapMask;
                bool cart = romMode == 3 || (romMode < 2 && (block & 0x3F) >= CartBlockFirst);
                kind = cart && _cartRom != null ? "CART ROM" : "ROM";
                detail = "block $" + (block & 0x3F).ToString("X2") + " (RAM phys $" + physical.ToString("X5") + " for writes/video)";
                return;
            }

            kind = "RAM";
            string source = MmuEnabled
                ? "task " + ActiveTask + " bank[" + ((ActiveTask << 3) + page) + "]=$" + _mmuBanks[(ActiveTask << 3) + page].ToString("X2")
                : "std-map block " + (_stdMapBase + page);
            detail = "block $" + (block & 0x3F).ToString("X2") + ", " + source;
        }

        /// <summary>
        /// Resolve the physical block number selected for a CPU address through
        /// the active MMU map (or the standard top-64 KB map when the MMU is off).
        /// </summary>
        /// <remarks>
        /// Faithful to MAME <c>gime.cpp</c> <c>update_memory(bank)</c>: the MMU
        /// lookup uses the INIT1 TR task-set select, and <c>$FE00-$FEFF</c> with
        /// INIT0 MC3 set is a constant-RAM page pinned to the top of the standard
        /// map with the MMU bypassed (so the NitrOS-9 vector page stays put across
        /// task switches).
        /// </remarks>
        /// <param name="address">16-bit CPU address.</param>
        /// <param name="page">Output: the CPU page index (0-7) the address falls in.</param>
        /// <param name="offset">Output: the byte offset within the 8 KB page.</param>
        /// <returns>The physical block number (pre-mask).</returns>
        private int ResolveBlock(ushort address, out int page, out int offset)
        {
            page = (address >> PageShift) & 0x07;
            offset = address & PageOffsetMask;

            // $FE00-$FEFF with MC3 set: constant RAM, MMU bypassed, pinned to the
            // top standard block (MAME gime "bank 8" / force_ram path).
            if (address >= FeConstantBase && (_init0 & Init0Mc3) != 0)
                return _stdMapBase + 7;

            return MmuEnabled
                ? _mmuBanks[(ActiveTask << 3) + page]
                : _stdMapBase + page;
        }

        /// <summary>
        /// Read a CPU-visible byte from <c>$0000-$FEFF</c> through the MMU, with
        /// ROM gating over <c>$8000-$FEFF</c>.
        /// </summary>
        /// <param name="address">16-bit CPU address (caller handles the $FF00-$FFFF I/O page).</param>
        /// <returns>The mapped byte (ROM when gated in, otherwise RAM).</returns>
        public byte ReadCpu(ushort address)
        {
            int block = ResolveBlock(address, out int page, out int offset);

            // ── ROM region (MAME gime.cpp update_memory) ─────────────────────
            // ROM reads only when: the block is in $3C-$3F (top 32 KB of the
            // standard map), the SAM TY bit selects the ROM map, and the page is
            // not the MC3 constant-RAM page. NitrOS-9 maps RAM blocks (block <
            // $3C) and/or sets TY → this test fails → all-RAM.
            bool feConst = address >= FeConstantBase && (_init0 & Init0Mc3) != 0;
            if (_rom != null && !_samTy && !feConst && (block & 0x3F) >= RomBlockFirst)
            {
                int romMode = _init0 & Init0RomMapMask;

                // Cartridge select: rom_mode 3 (all-cart) or rom_mode 0/1 for the
                // upper 16 KB ($C000-$FFFF, blocks $3E-$3F). The COCO-compat bit
                // does NOT gate the cart (verified against MAME).
                bool cart = romMode == 3 || (romMode < 2 && (block & 0x3F) >= CartBlockFirst);

                if (cart && _cartRom != null)
                {
                    // The ROM page is pinned to the CPU page through the XOR-2 bank
                    // swap: $C000→cart[0], $E000→cart[$2000], $8000→cart[$4000],
                    // $A000→cart[$6000], each wrapped to the cart size (an 8 KB disk
                    // ROM mirrors across the whole window).
                    int cartPage = (page & 3) ^ 2;
                    int cartOffset = ((cartPage << PageShift) & _cartRomMask) | offset;
                    return _cartRom[cartOffset];
                }

                // Internal ROM — and the fallback when the cart branch is selected
                // but no cart image is loaded (a deliberate deviation from MAME,
                // which shows an open bus there: it keeps Super ECB bootable on a
                // diskless machine, where $C000-$FFFF must still answer from the
                // 32 KB internal ROM).
                int romOffset = (((page & 3) << PageShift) | offset) & _romMask;
                return _rom[romOffset];
            }

            // ── RAM ──────────────────────────────────────────────────────────
            return _ram[(((block & _blockMask) << PageShift) | offset) & _ramMask];
        }

        /// <summary>
        /// A write of the CPU to <c>0x0000</c> to <c>0xFEFF</c>.
        /// </summary>
        /// <remarks>
        /// The byte goes to the RAM block the memory management unit gives for the address, with two exceptions:
        ///  - With MC3 set the page <c>0xFE00</c> to <c>0xFEFF</c> is constant RAM: always the last block the machine uses
        ///    with the memory management unit off (block <c>0x3F</c>), also while ROM is in the map.
        ///  - In ROM mode the blocks <c>0x3C</c> to <c>0x3F</c> are ROM and do not reach the RAM at all, so a write there is
        ///    lost. The ROMs do not take it either: they are only selected on a read.
        /// <para><b>Sources</b></para>
        ///  - Color Computer 3 service manual: page 11 (register <c>0xFF90</c>, bit 3, "DRAM at XFEXX is constant"), page 15
        ///    (the six bits of a task register are address lines A13 to A18), page 36 ("the ROMs are enabled only during
        ///    the E portion of a read cycle") and page 49 (the cartridge select is not active while writing).
        ///  - John Kowalski, "GIME register reference", section on the memory management unit, found on real machines: "In
        ///    ROM/RAM mode, MMU blocks $3C-$3F don't access RAM."
        /// <para><b>Other sizes of RAM</b></para>
        /// The chip compares the six bits of its own register. With more than 512 KB the bits above the sixth, which a latch
        /// beside the chip holds, play no part. With 128 KB the registers here keep only the bits that RAM has, so the block
        /// is compared with the ROM blocks folded the same way: a write to the mirror of a ROM block, <c>0x0C</c> for
        /// example, is lost like one to <c>0x3C</c>, while the real machine would take it.
        /// </remarks>
        /// <param name="address">
        /// Address on the CPU bus.
        /// </param>
        /// <param name="value">
        /// Byte to store.
        /// </param>
        public void WriteCpu(ushort address, byte value)
        {
            // Eight pages of 8 KB in the 64 KB the CPU sees, and eight registers of six bits for each of the two tasks
            // (service manual, page 15). With the unit off page 4 (0x8000) is block 0x3C, the first ROM block.
            const int PagesPerTask = 8;
            const int FirstRomPage = 4;
            const int RegisterMask = 0x3F;

            int block = ResolveBlock(address, out int page, out int offset);

            if (address >= FeConstantBase && (_init0 & Init0Mc3) != 0)
            {
                block = (_stdMapBase + PagesPerTask - 1) & _blockMask;
            }
            else if (!_samTy)
            {
                int register = MmuEnabled ? _mmuBanks[(ActiveTask * PagesPerTask) + page] : RomBlockFirst - FirstRomPage + page;
                int kept = RegisterMask & _blockMask;
                if ((register & kept) >= (RomBlockFirst & kept)) return;
            }

            _ram[((block << PageShift) | offset) & _ramMask] = value;
        }

        /// <summary>Read a byte straight from physical RAM (used by the video DMA path).</summary>
        /// <param name="physicalAddress">Physical byte offset (wrapped to the RAM size).</param>
        /// <returns>The RAM byte at that physical address.</returns>
        public byte ReadPhysical(uint physicalAddress) => _ram[(int)physicalAddress & _ramMask];

        // ── Video state accessors (read by the GimeVideo display chip) ───────

        /// <summary><c>true</c> when INIT0 COCO bit (b7) selects legacy CoCo 1/2-compatible (VDG) video.</summary>
        public bool LegacyVideo => (_init0 & Init0CocoCompat) != 0;

        /// <summary>$FF98 video-mode register — BP graphics/alpha (b7), monochrome (b4), 50 Hz (b3), lines-per-row (b2:0).</summary>
        public byte VideoModeRegister => _videoRegs[0];

        /// <summary>$FF99 video-resolution register — lines-per-field (b6:5), HRES (b4:2), CRES (b1:0).</summary>
        public byte VideoResolutionRegister => _videoRegs[1];

        /// <summary>$FF9A border colour — 6-bit palette value (b5:0).</summary>
        public byte BorderRegister => _videoRegs[2];

        /// <summary>$FF9C vertical-scroll register — fine row offset (b3:0).</summary>
        public byte VerticalScrollRegister => _videoRegs[4];

        /// <summary>$FF9F horizontal-offset register — virtual-enable (b7) + 7-bit offset (b6:0).</summary>
        public byte HorizontalOffsetRegister => _videoRegs[7];

        /// <summary>
        /// Video base address (physical byte offset) from $FF9D/$FF9E:
        /// <c>($FF9E &lt;&lt; 3) | ($FF9D &lt;&lt; 11)</c> — the GIME's 8-byte-granular
        /// frame start (MAME gime.cpp).
        /// </summary>
        public int VideoBaseAddress => (_videoRegs[6] << 3) | (_videoRegs[5] << 11);

        /// <summary>Read one of the 16 palette entries ($FFB0-$FFBF), a 6-bit value (0-63).</summary>
        /// <param name="index">Palette index 0-15 (masked).</param>
        /// <returns>The 6-bit palette value.</returns>
        public byte GetPaletteEntry(int index) => _palette[index & 0x0F];

        // ── Register file ($FF90-$FFBF) ──────────────────────────────────────

        /// <summary>Whether <paramref name="address"/> falls in the GIME register / MMU / palette window.</summary>
        public static bool IsRegisterAddress(uint address)
            => address >= RegBase && address <= PaletteEnd;

        /// <summary>
        /// Read a GIME register. Reading <c>$FF92</c> / <c>$FF93</c> acknowledges
        /// and clears the latched IRQ / FIRQ sources (hardware behaviour); all
        /// other registers read back their stored value for debugger friendliness.
        /// </summary>
        /// <param name="address">Absolute address in <c>$FF90-$FFBF</c>.</param>
        /// <returns>The register value.</returns>
        public byte ReadRegister(uint address)
        {
            if (address >= MmuBase && address <= MmuEnd)
            {
                // Reading an MMU bank register returns the block number masked to the
                // physical RAM's block-address width — i.e. exactly the bits the
                // translation uses (`block & _blockMask`). On the stock 512 KB GIME
                // that is 6 bits ($3F), matching MAME's read_mmu_register (top bits
                // float); on a 2 MB machine it is 8 bits ($FF). Masking to _blockMask
                // (rather than a hard-coded $3F) keeps the read lossless wrt the
                // mapping at EVERY RAM size, so the NitrOS-9 read-modify-restore on a
                // bank register (boot_rom: `lda $FFAx; …; sta $FFAx`) round-trips the
                // same block it read — never silently dropping a high block bit.
                return (byte)(_mmuBanks[address - MmuBase] & _blockMask);
            }
            if (address >= PaletteBase && address <= PaletteEnd)
                return _palette[address - PaletteBase];

            switch ((GimeRegister)(address - RegBase))
            {
                case GimeRegister.Init0: return _init0;
                case GimeRegister.Init1: return _init1;

                case GimeRegister.IrqEnable:
                {
                    // Read-to-acknowledge: report the enabled latched sources, then clear them.
                    byte pending = (byte)(_irqLatch & (GimeInterruptSource)_irqEnable);
                    _irqLatch = GimeInterruptSource.None;
                    ReevaluateInterrupts();
                    return pending;
                }

                case GimeRegister.FirqEnable:
                {
                    byte pending = (byte)(_firqLatch & (GimeInterruptSource)_firqEnable);
                    _firqLatch = GimeInterruptSource.None;
                    ReevaluateInterrupts();
                    return pending;
                }

                case GimeRegister.TimerMsb: return (byte)((_timerReload >> 8) & 0x0F);
                case GimeRegister.TimerLsb: return (byte)(_timerReload & 0xFF);

                default:
                {
                    int vi = (int)(address - RegBase) - (int)GimeRegister.VideoMode;
                    if (vi >= 0 && vi < _videoRegs.Length) return _videoRegs[vi];
                    return 0x00;
                }
            }
        }

        /// <summary>
        /// Write a GIME register, MMU bank, or palette entry.
        /// </summary>
        /// <param name="address">Absolute address in <c>$FF90-$FFBF</c>.</param>
        /// <param name="value">Byte to write.</param>
        public void WriteRegister(uint address, byte value)
        {
            if (address >= MmuBase && address <= MmuEnd)
            {
                // The MMU bank register only holds as many bits as the installed RAM
                // addresses (6 bits / block 0-63 on a 512 KB machine). Bits above the
                // RAM's block-address width are dropped on write, so the stored block
                // number is always a valid physical block.
                _mmuBanks[address - MmuBase] = (byte)(value & _blockMask);
                return;
            }

            if (address >= PaletteBase && address <= PaletteEnd)
            {
                _palette[address - PaletteBase] = (byte)(value & 0x3F);
                return;
            }

            switch ((GimeRegister)(address - RegBase))
            {
                case GimeRegister.Init0:
                    _init0 = value;
                    ReevaluateInterrupts(); // IEN / FEN may have changed
                    break;

                case GimeRegister.Init1:
                    _init1 = value;
                    break;

                case GimeRegister.IrqEnable:
                    _irqEnable = (byte)(value & InterruptSourceMask);
                    ReevaluateInterrupts();
                    break;

                case GimeRegister.FirqEnable:
                    _firqEnable = (byte)(value & InterruptSourceMask);
                    ReevaluateInterrupts();
                    break;

                case GimeRegister.TimerMsb:
                    _timerReload = (ushort)(((value & 0x0F) << 8) | (_timerReload & 0x00FF));
                    ReloadTimer();
                    break;

                case GimeRegister.TimerLsb:
                    // Kept for the next start; the count that is running goes on. "Writing to $FF95
                    // does not restart the timer, but the value does save" (C. Lomont, Color Computer
                    // 1/2/3 Hardware Programming, version 0.82, page 62).
                    _timerReload = (ushort)((_timerReload & 0x0F00) | value);
                    break;

                default:
                {
                    int vi = (int)(address - RegBase) - (int)GimeRegister.VideoMode;
                    if (vi >= 0 && vi < _videoRegs.Length) _videoRegs[vi] = value;
                    break;
                }
            }
        }

        // ── Timer ────────────────────────────────────────────────────────────

        /// <summary>
        /// Advance the GIME programmable timer by <paramref name="ticks"/> timer
        /// units. Each underflow latches a <see cref="GimeInterruptSource.Timer"/>
        /// interrupt and reloads the counter. A count of 0 does not run: "Storing a
        /// zero to both registers stops the timer from operating" (C. Lomont, Color
        /// Computer 1/2/3 Hardware Programming, version 0.82, page 62).
        /// </summary>
        /// <remarks>
        /// Not in that document: whether a timer started with 0 begins to count when only
        /// $FF95 is written afterwards. Here it stays stopped until $FF94 is written, since
        /// $FF94 is the one write the document names as the start.
        /// </remarks>
        /// <param name="ticks">Number of timer units elapsed (the machine derives this from CPU cycles and the TINS rate).</param>
        public void TimerTick(int ticks)
        {
            if (ticks <= 0) return;

            for (int i = 0; i < ticks; i++)
            {
                if (_timerCounter <= 0) return; // stopped: nothing to count down
                _timerCounter--;
                if (_timerCounter <= 0)
                {
                    RaiseInterrupt(GimeInterruptSource.Timer);
                    _timerCounter = _timerReload;
                }
            }
        }

        private void ReloadTimer()
        {
            // A write to $FF94 starts the count again from the value in the two registers ("The timer
            // resets and restarts counting down as soon as a number is written to $FF94", C. Lomont,
            // Color Computer 1/2/3 Hardware Programming, version 0.82, page 62).
            _timerCounter = _timerReload;
        }

        // ── Interrupt controller ─────────────────────────────────────────────

        /// <summary>
        /// Latch an interrupt <paramref name="source"/> into both the IRQ and
        /// FIRQ paths and re-evaluate the output lines. External sources
        /// (keyboard, cartridge) and the video borders call this; the timer
        /// calls it on underflow.
        /// </summary>
        /// <param name="source">The source that fired.</param>
        public void RaiseInterrupt(GimeInterruptSource source)
        {
            _irqLatch |= source;
            _firqLatch |= source;
            ReevaluateInterrupts();
        }

        private void ReevaluateInterrupts()
        {
            bool irq = (_init0 & Init0IrqEnable) != 0
                       && (_irqLatch & (GimeInterruptSource)_irqEnable) != GimeInterruptSource.None;
            if (irq != _irqAsserted)
            {
                _irqAsserted = irq;
                OnIrq?.Invoke(irq);
            }

            bool firq = (_init0 & Init0FirqEnable) != 0
                        && (_firqLatch & (GimeInterruptSource)_firqEnable) != GimeInterruptSource.None;
            if (firq != _firqAsserted)
            {
                _firqAsserted = firq;
                OnFirq?.Invoke(firq);
            }
        }
    }
}
