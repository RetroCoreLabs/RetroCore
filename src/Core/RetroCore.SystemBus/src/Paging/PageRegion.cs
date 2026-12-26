//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Paging
{
    /// <summary>
    /// A named region of paged memory — holds multiple <see cref="MemoryBank"/>
    /// instances and consults an <see cref="IBankController"/> on every access
    /// to decide which bank is visible.
    ///
    /// <para>Example — Dragon64 ROM region:</para>
    /// <list type="bullet">
    ///   <item><description>Region name: <c>"ROM"</c>, controller: SAM chip.</description></item>
    ///   <item><description>Bank 0 (32K mode): $8000-$BFFF → ROM $0000, $FFF0-$FFFF → ROM $3FF0.</description></item>
    ///   <item><description>Bank 1 (64K mode): $C000-$FFFF → ROM $0000.</description></item>
    /// </list>
    /// </summary>
    public class PageRegion
    {
        /// <summary>Instance name — typically matches the ROM label.</summary>
        public string Name { get; }

        /// <summary>Region tag passed to <see cref="IBankController.GetActiveBankForRegion"/>.</summary>
        public string RegionName { get; }

        private readonly Dictionary<int, MemoryBank> _banks;
        private readonly List<MemoryBank> _banksOrdered;   // parallel list for index-based hot-path iteration
        private readonly IBankController? _controller;

        // Optional page-relocation controller (C128 MOS 8722). When non-null the
        // region carries NO banks — it is a pure address-translation window whose
        // covered range is [TranslateStart, TranslateEnd] and whose accesses are
        // redirected to a physical RAM address supplied by the controller.
        private readonly IPageTranslator? _translator;

        /// <summary>True when this region is a pure page-relocation window (no banks; translation-driven).</summary>
        public bool IsRelocation => _translator != null;

        /// <summary>First CPU address covered by a relocation window (inclusive). Unused for banked regions.</summary>
        public uint TranslateStart { get; }

        /// <summary>Last CPU address covered by a relocation window (inclusive). Unused for banked regions.</summary>
        public uint TranslateEnd { get; }

        /// <summary>Construct a banked region driven by an <see cref="IBankController"/>.</summary>
        public PageRegion(string name, string regionName, IBankController controller)
        {
            Name = name;
            RegionName = regionName;
            _controller = controller;
            _banks = new Dictionary<int, MemoryBank>();
            _banksOrdered = new List<MemoryBank>();
        }

        /// <summary>
        /// Construct a page-relocation region driven by an <see cref="IPageTranslator"/>.
        /// The region covers <paramref name="translateStart"/>..<paramref name="translateEnd"/>
        /// and redirects accesses inside that window to the physical RAM address the
        /// controller supplies (C128 zero-page / stack relocation). It holds no banks.
        /// </summary>
        /// <param name="name">Instance name.</param>
        /// <param name="regionName">Region tag passed to <see cref="IPageTranslator.TryTranslatePage"/>.</param>
        /// <param name="translator">The page-relocation controller (the MMU).</param>
        /// <param name="translateStart">First CPU address covered (inclusive).</param>
        /// <param name="translateEnd">Last CPU address covered (inclusive).</param>
        public PageRegion(string name, string regionName, IPageTranslator translator, uint translateStart, uint translateEnd)
        {
            Name = name;
            RegionName = regionName;
            _translator = translator;
            TranslateStart = translateStart;
            TranslateEnd = translateEnd;
            _banks = new Dictionary<int, MemoryBank>();
            _banksOrdered = new List<MemoryBank>();
        }

        /// <summary>Add <paramref name="bank"/> to the region, keyed by <see cref="MemoryBank.BankID"/>.</summary>
        public void AddBank(MemoryBank bank)
        {
            _banks[bank.BankID] = bank;
            _banksOrdered.Add(bank);
        }

        /// <summary>True when this region covers <paramref name="address"/> (any bank covers it, or it lies in the relocation window).</summary>
        public bool CoversAddress(uint address)
        {
            if (_translator != null)
            {
                return address >= TranslateStart && address <= TranslateEnd;
            }
            for (int i = 0; i < _banksOrdered.Count; i++)
            {
                if (_banksOrdered[i].CoversAddress(address)) return true;
            }
            return false;
        }

        /// <summary>Resolve the currently-active bank via the controller. Returns null for relocation regions, or if the controller names a bank that isn't registered.</summary>
        public MemoryBank? GetActiveBank()
        {
            if (_controller == null) return null;
            int activeBankID = _controller.GetActiveBankForRegion(RegionName);
            _banks.TryGetValue(activeBankID, out MemoryBank? bank);
            return bank;
        }

        /// <summary>
        /// Ask the page-relocation controller whether <paramref name="address"/> is
        /// redirected, and to where. Returns false for banked regions (no relocation).
        /// </summary>
        /// <param name="address">CPU address being accessed.</param>
        /// <param name="physicalAddress">Receives the translated physical RAM address on a hit.</param>
        /// <returns>True when the access should be redirected to <paramref name="physicalAddress"/>.</returns>
        public bool TryTranslate(uint address, out uint physicalAddress)
        {
            if (_translator != null)
            {
                return _translator.TryTranslatePage(RegionName, address, out physicalAddress);
            }
            physicalAddress = address;
            return false;
        }

        /// <summary>
        /// Attempt to read <paramref name="address"/> through the active bank. Returns
        /// true on a ROM-bank hit (value set). Returns FALSE — so the caller falls
        /// through to base RAM — when the active bank is <see cref="BankKind.Transparent"/>
        /// or no bank covers the address. Relocation regions never read here.
        /// </summary>
        public bool TryRead(uint address, out byte value)
        {
            MemoryBank? bank = GetActiveBank();
            if (bank != null && bank.Kind == BankKind.Rom && bank.Device != null)
            {
                BankAddressMapping? mapping = bank.FindMapping(address);
                if (mapping != null)
                {
                    uint romOffset = mapping.GetRomOffset(address);
                    value = bank.Device.ReadByte(bank.Device.StartAddress + romOffset);
                    return true;
                }
            }
            // Transparent bank (RAM banked in) or no covering bank → yield to base RAM.
            value = 0xFF;
            return false;
        }

        /// <summary>Attempt to write <paramref name="address"/> through the active bank. Returns true on a ROM-bank hit (writes to a ROM bank are typically discarded by the device). Transparent banks return false so the write reaches base RAM.</summary>
        public bool TryWrite(uint address, byte value)
        {
            MemoryBank? bank = GetActiveBank();
            if (bank != null && bank.Kind == BankKind.Rom && bank.Device != null)
            {
                BankAddressMapping? mapping = bank.FindMapping(address);
                if (mapping != null)
                {
                    uint romOffset = mapping.GetRomOffset(address);
                    bank.Device.WriteByte(bank.Device.StartAddress + romOffset, value);
                    return true;
                }
            }
            return false;
        }
    }
}
