//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Bus-side adapter that exposes <see cref="Sun4mIommu"/>'s register window
    /// on the system bus at the canonical Sun-4m IOMMU base (0x10000000).
    /// </summary>
    /// <remarks>
    /// 4 KiB register window. Reads / writes 4-byte aligned; the
    /// adapter buffers byte traffic into 32-bit register accesses.
    /// </remarks>
    [Chip(0,
        Name = "Sun-4m IOMMU",
        Description = "I/O Memory Management Unit — single-level page-table translator for SBus DMA. Routes ESP / LANCE / floppy DMA through SunOS-managed page tables. 4 KiB register window.",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SUNW,iommu",
        Year = 1992)]
    [ChipRegisterMap(typeof(Sun4mIommuRegister), RegionName = IommuRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun4mIommuFaultRegister), RegionName = FaultRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun4mIommuModuleRegister), RegionName = ModuleRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun4mIommuBusAdapter : MmioRegisterAdapter, IRegisterRegionFilter
    {
        private const string IommuRegion = "I/O MMU";
        private const string FaultRegion = "Faults and SBus slots";
        private const string ModuleRegion = "Module";
        private const uint FaultRegisterOffset = 0x1000u;
        private const uint ModuleRegisterOffset = 0x2000u;

        private readonly Sun4mIommu _iommu;

        /// <summary>Construct the adapter bound to <paramref name="iommu"/>, mapped at <paramref name="baseAddress"/> with a 4 KiB window.</summary>
        public Sun4mIommuBusAdapter(Sun4mIommu iommu, uint baseAddress)
            : this(iommu, baseAddress, windowSize: 0x1000u)
        {
        }

        /// <summary>
        /// Construct the adapter with an explicit window size.
        /// </summary>
        /// <param name="iommu">
        /// The IOMMU whose registers the window exposes.
        /// </param>
        /// <param name="baseAddress">
        /// Physical address of the window.
        /// </param>
        /// <param name="windowSize">
        /// Window size in bytes. The microSPARC-I control space of Table 4.18 runs to the MID
        /// register at offset 0x2000, so it needs 0x2004.
        /// </param>
        public Sun4mIommuBusAdapter(Sun4mIommu iommu, uint baseAddress, uint windowSize)
            : base(baseAddress, windowSize)
        {
            _iommu = iommu;
            Name = "IOMMU regs";
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The faults, the SBus slots and the module register are there only in the longer window of the microSPARC.
        /// </remarks>
        public bool HasRegisterRegion(string? regionName) => regionName switch
        {
            FaultRegion => Size > FaultRegisterOffset,
            ModuleRegion => Size > ModuleRegisterOffset,
            _ => true,
        };

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset)
            => _iommu.ReadRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// A peek leaves the AFSR set. The MFSR and MFAR throw: they describe the last memory
        /// request before a CPU load, which a debugger read is not.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset)
            => _iommu.ReadRegister(wordOffset, peek: true);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value)
            => _iommu.WriteRegister(wordOffset, value);
    }
}
