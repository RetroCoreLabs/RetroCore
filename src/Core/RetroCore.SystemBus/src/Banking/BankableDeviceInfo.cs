//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Banking
{
    /// <summary>
    /// Builder-time description of a bankable ROM. Pre-paging data handed to
    /// <see cref="MachineBuilder"/>, which turns it into a
    /// <see cref="Paging.PageRegion"/> during <see cref="MachineBuilder.Build"/>.
    /// Internal because callers build it through the fluent
    /// <see cref="BankControllerBuilder"/> / <see cref="BankDefinitionBuilder"/> chain.
    /// </summary>
    internal class BankableDeviceInfo
    {
        /// <summary>Banking controller chip (SAM, CPU port, etc.).</summary>
        public IBankController? Controller { get; }

        /// <summary>Declared banks in registration order.</summary>
        public List<BankDefinition> Banks { get; } = new();

        /// <summary>Friendly name used in logs.</summary>
        public string Name { get; }

        /// <summary>Region tag — passed to the controller's <c>GetActiveBankForRegion</c>.</summary>
        public string RegionName { get; }

        /// <summary>ROM data array — banks index into this with per-mapping offsets.</summary>
        public byte[] RomData { get; }

        /// <summary>Construct a device-info record.</summary>
        public BankableDeviceInfo(IBankController? controller, string name, string regionName, byte[] romData)
        {
            Controller = controller;
            Name = name;
            RegionName = regionName;
            RomData = romData;
        }

        /// <summary>Append a bank definition.</summary>
        public void AddBank(BankDefinition bank) => Banks.Add(bank);
    }

    /// <summary>Internal builder-time address-to-ROM-offset mapping. Distinct from the runtime <see cref="Paging.BankAddressMapping"/> so the builder can keep its own vocabulary.</summary>
    internal class AddressMapping
    {
        /// <summary>First CPU address covered (inclusive).</summary>
        public uint CpuStartAddress { get; }

        /// <summary>Last CPU address covered (inclusive).</summary>
        public uint CpuEndAddress { get; }

        /// <summary>Offset into the ROM data array.</summary>
        public uint RomOffset { get; }

        /// <summary>Construct a mapping.</summary>
        public AddressMapping(uint cpuStart, uint cpuEnd, uint romOffset = 0)
        {
            CpuStartAddress = cpuStart;
            CpuEndAddress = cpuEnd;
            RomOffset = romOffset;
        }

        /// <summary>True when <paramref name="address"/> falls inside the mapping.</summary>
        public bool ContainsAddress(uint address) => address >= CpuStartAddress && address <= CpuEndAddress;

        /// <summary>Compute ROM offset for a CPU address.</summary>
        public uint GetRomOffset(uint cpuAddress) => RomOffset + (cpuAddress - CpuStartAddress);
    }

    /// <summary>
    /// Builder-time description of a ROM-or-RAM toggling region: a single CPU
    /// window (or several non-contiguous windows) that the controller switches
    /// live between a ROM body and transparent RAM-passthrough. Distinct from
    /// <see cref="BankableDeviceInfo"/> (which models the Dragon64 multi-bank ROM
    /// remap) — here there are exactly two banks: ROM (id 0) and RAM (id 1).
    /// </summary>
    internal class BankedRegionDef
    {
        /// <summary>Controller bank ID for the ROM body.</summary>
        public const int RomBankId = 0;

        /// <summary>Controller bank ID for transparent RAM-passthrough.</summary>
        public const int RamBankId = 1;

        /// <summary>Instance / ROM name.</summary>
        public string Name { get; }

        /// <summary>Region tag passed to the controller's <c>GetActiveBankForRegion</c>.</summary>
        public string RegionName { get; }

        /// <summary>The bank controller (the MMU).</summary>
        public IBankController Controller { get; }

        /// <summary>First CPU address of the region (inclusive) — informational.</summary>
        public uint StartAddress { get; }

        /// <summary>Last CPU address of the region (inclusive) — informational.</summary>
        public uint EndAddress { get; }

        /// <summary>ROM data backing the ROM bank.</summary>
        public byte[] RomData { get; }

        /// <summary>The CPU windows the ROM body covers (with per-window ROM offsets).</summary>
        public List<AddressMapping> Windows { get; } = new();

        /// <summary>Construct a ROM-or-RAM region description.</summary>
        public BankedRegionDef(string name, string regionName, IBankController controller, uint startAddress, uint endAddress, byte[] romData)
        {
            Name = name;
            RegionName = regionName;
            Controller = controller;
            StartAddress = startAddress;
            EndAddress = endAddress;
            RomData = romData;
        }

        /// <summary>Add a CPU window the ROM body covers.</summary>
        public void AddWindow(uint cpuStart, uint cpuEnd, uint romOffset = 0) => Windows.Add(new AddressMapping(cpuStart, cpuEnd, romOffset));
    }

    /// <summary>
    /// Builder-time description of a page-relocation region — a fixed CPU window
    /// whose accesses are translated to arbitrary physical RAM pages by an
    /// <see cref="IPageTranslator"/> (C128 zero-page / stack relocation).
    /// </summary>
    internal class RelocatableRegionDef
    {
        /// <summary>Instance name.</summary>
        public string Name { get; }

        /// <summary>Region tag passed to <see cref="IPageTranslator.TryTranslatePage"/>.</summary>
        public string RegionName { get; }

        /// <summary>The page-relocation controller (the MMU).</summary>
        public IPageTranslator Translator { get; }

        /// <summary>First CPU address of the window (inclusive).</summary>
        public uint StartAddress { get; }

        /// <summary>Last CPU address of the window (inclusive).</summary>
        public uint EndAddress { get; }

        /// <summary>Construct a relocation-region description.</summary>
        public RelocatableRegionDef(string name, string regionName, IPageTranslator translator, uint startAddress, uint endAddress)
        {
            Name = name;
            RegionName = regionName;
            Translator = translator;
            StartAddress = startAddress;
            EndAddress = endAddress;
        }
    }

    /// <summary>
    /// Builder-time description of a controller-gated I/O device — a device that
    /// answers only while its <see cref="IIoVisibilityController"/> says the
    /// region is banked in (C128 $D000-$DFFF I/O block).
    /// </summary>
    internal class GatedIoDef
    {
        /// <summary>The I/O device.</summary>
        public IMemoryDevice Device { get; }

        /// <summary>The visibility controller (the MMU).</summary>
        public IIoVisibilityController Controller { get; }

        /// <summary>Region tag passed to <see cref="IIoVisibilityController.IsIoVisible"/>.</summary>
        public string RegionName { get; }

        /// <summary>Construct a gated-I/O description.</summary>
        public GatedIoDef(IMemoryDevice device, IIoVisibilityController controller, string regionName)
        {
            Device = device;
            Controller = controller;
            RegionName = regionName;
        }
    }

    /// <summary>
    /// Builder-time description of an always-visible I/O device restricted to an
    /// explicit address window. Used for the C128 MMU's <c>$FF00-$FF04</c>
    /// load-config registers, which must be I/O-priority for that window even
    /// though the MMU's own <c>IsMappedAddress</c> also answers <c>$D500-$D5FF</c>
    /// (which is routed through the I/O block instead).
    /// </summary>
    internal class WindowedIoDef
    {
        /// <summary>The I/O device.</summary>
        public IMemoryDevice Device { get; }

        /// <summary>First address the device answers for (inclusive).</summary>
        public uint StartAddress { get; }

        /// <summary>Last address the device answers for (inclusive).</summary>
        public uint EndAddress { get; }

        /// <summary>Construct a windowed-I/O description.</summary>
        public WindowedIoDef(IMemoryDevice device, uint startAddress, uint endAddress)
        {
            Device = device;
            StartAddress = startAddress;
            EndAddress = endAddress;
        }
    }

    /// <summary>Internal builder-time bank definition — a bank ID, name, and its list of address mappings.</summary>
    internal class BankDefinition
    {
        /// <summary>Unique bank identifier.</summary>
        public int BankId { get; }

        /// <summary>Friendly bank name.</summary>
        public string Name { get; }

        /// <summary>Address mappings declared for this bank.</summary>
        public List<AddressMapping> Mappings { get; } = new();

        /// <summary>Construct a bank definition.</summary>
        public BankDefinition(int bankId, string name)
        {
            BankId = bankId;
            Name = name;
        }

        /// <summary>Append a mapping.</summary>
        public void AddMapping(uint cpuStart, uint cpuEnd, uint romOffset = 0) => Mappings.Add(new AddressMapping(cpuStart, cpuEnd, romOffset));

        /// <summary>Find the mapping that covers <paramref name="address"/>, or null.</summary>
        public AddressMapping? FindMapping(uint address)
        {
            for (int i = 0; i < Mappings.Count; i++)
            {
                if (Mappings[i].ContainsAddress(address)) return Mappings[i];
            }
            return null;
        }
    }
}
