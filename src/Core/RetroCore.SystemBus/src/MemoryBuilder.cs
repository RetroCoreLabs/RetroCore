//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Common;
using RetroCore.SystemBus.Banking;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Fluent memory-region builder. Obtained from
    /// <see cref="MachineBuilder.Memory"/>; every verb returns the builder so
    /// machine constructors can chain declarations top-to-bottom.
    /// </summary>
    public class MemoryBuilder
    {
        private readonly MachineBuilder _machineBuilder;

        internal MemoryBuilder(MachineBuilder machineBuilder)
        {
            _machineBuilder = machineBuilder;
        }

        /// <summary>Declare a RAM region via the bus's fast path (direct byte[] access). Set <paramref name="useFastPath"/> = false to install via the slow-path <see cref="MemoryMapper"/> (needed when the RAM has side-effects on write or overlaps other devices).</summary>
        public MemoryBuilder Ram(uint startAddress, uint endAddress, string name, bool useFastPath = true)
        {
            uint size = endAddress - startAddress + 1;
            if (useFastPath)
            {
                byte[] ramData = new byte[size];
                _machineBuilder.TrackFastMemory(startAddress, endAddress, ramData, isReadOnly: false, name);
            }
            else
            {
                Memory.RAM ram = new Memory.RAM(startAddress, size, name);
                _machineBuilder.GetMemoryMapper().InstallDevice(ram, name);
            }
            return this;
        }

        /// <summary>Declare a RAM region backed by an externally-owned byte array (useful for DMA targets the machine wants to keep a reference to).</summary>
        public MemoryBuilder Ram(uint startAddress, uint endAddress, byte[] existingData, string name)
        {
            _machineBuilder.TrackFastMemory(startAddress, endAddress, existingData, isReadOnly: false, name);
            return this;
        }

        /// <summary>
        /// Declare a RAM region backed by an externally-owned byte array, with the machine's own
        /// memory type code for it.
        /// </summary>
        /// <param name="startAddress">First address of the region (inclusive).</param>
        /// <param name="endAddress">Last address of the region (inclusive).</param>
        /// <param name="existingData">The byte array that holds the memory.</param>
        /// <param name="name">Name of the region, as the bus reports it for an address in it.</param>
        /// <param name="memoryType">
        /// What <see cref="SystemBus.GetMemoryType"/> answers for an address in the region. The
        /// meaning belongs to the machine (the ND-100 tells local memory, 0x08, from memory it
        /// shares with an ND-500 by it); the bus only keeps the number.
        /// </param>
        /// <returns>This builder, for the next region.</returns>
        public MemoryBuilder Ram(uint startAddress, uint endAddress, byte[] existingData, string name, ushort memoryType)
        {
            _machineBuilder.TrackFastMemory(startAddress, endAddress, existingData, isReadOnly: false, name, memoryType);
            return this;
        }

        /// <summary>Start declaring a ROM region at <paramref name="startAddress"/>..<paramref name="endAddress"/>. Returns a <see cref="ROMBuilder"/> so the caller can chain <c>.LoadArray(data)</c> / <c>.LoadFile(name)</c> / <c>.WithBankController(...)</c>.</summary>
        public ROMBuilder ROM(uint startAddress, uint endAddress, string name) => new ROMBuilder(_machineBuilder, startAddress, endAddress, name);

        /// <summary>Bankable ROM without a fixed address. Banks declare their own address mappings via <see cref="ROMBuilder.WithBankController"/>.</summary>
        public ROMBuilder ROM(string name) => new ROMBuilder(_machineBuilder, 0, 0, name);

        /// <summary>Start declaring banking for a named region (Dragon64-style SAM banking).</summary>
        public BankingBuilder Banking(string name) => new BankingBuilder(_machineBuilder, name);

        /// <summary>
        /// Begin declaring a ROM-or-RAM toggling region — a CPU window that the
        /// banking controller switches live between a ROM body and the transparent
        /// RAM underneath (C128 BASIC-LO / BASIC-HI / KERNAL). Chain
        /// <c>.Rom(bytes).OrRam().ControlledBy(mmu)</c>.
        /// </summary>
        /// <param name="name">Region / ROM name.</param>
        /// <param name="startAddress">First CPU address of the region (inclusive).</param>
        /// <param name="endAddress">Last CPU address of the region (inclusive).</param>
        /// <returns>A <see cref="BankedRegionBuilder"/> to finish the declaration.</returns>
        public BankedRegionBuilder BankedRegion(string name, uint startAddress, uint endAddress)
            => new BankedRegionBuilder(_machineBuilder, name, startAddress, endAddress);

        /// <summary>
        /// Begin declaring a page-relocation region — a fixed CPU window whose
        /// accesses are translated to arbitrary physical RAM pages by an
        /// <see cref="IPageTranslator"/> (C128 zero-page / stack relocation). Chain
        /// <c>.ControlledBy(mmu)</c>.
        /// </summary>
        /// <param name="name">Region name.</param>
        /// <param name="startAddress">First CPU address of the window (inclusive).</param>
        /// <param name="endAddress">Last CPU address of the window (inclusive).</param>
        /// <returns>A <see cref="RelocatableRegionBuilder"/> to finish the declaration.</returns>
        public RelocatableRegionBuilder RelocatableRegion(string name, uint startAddress, uint endAddress)
            => new RelocatableRegionBuilder(_machineBuilder, name, startAddress, endAddress);

        /// <summary>
        /// Begin declaring a controller-gated I/O region — an I/O device that answers
        /// only while its <see cref="IIoVisibilityController"/> says the region is
        /// banked in (C128 $D000-$DFFF I/O block). Chain <c>.ControlledBy(mmu, "IO")</c>.
        /// </summary>
        /// <param name="device">The I/O device.</param>
        /// <returns>A <see cref="GatedIoRegionBuilder"/> to finish the declaration.</returns>
        public GatedIoRegionBuilder GatedIoRegion(IMemoryDevice device)
            => new GatedIoRegionBuilder(_machineBuilder, device);

        /// <summary>
        /// Declare an always-visible I/O device restricted to an explicit window. The
        /// device is I/O-priority (highest) for <paramref name="startAddress"/>..
        /// <paramref name="endAddress"/> even though its own
        /// <see cref="IMemoryDevice.IsMappedAddress"/> may claim more (C128 MMU
        /// $FF00-$FF04 load-config registers — the MMU's $D500-$D5FF window is routed
        /// through the I/O block instead). Requires the banking build path.
        /// </summary>
        /// <param name="device">The I/O device.</param>
        /// <param name="startAddress">First address the device answers for (inclusive).</param>
        /// <param name="endAddress">Last address the device answers for (inclusive).</param>
        /// <returns>This builder, for chaining.</returns>
        public MemoryBuilder AlwaysVisibleIo(IMemoryDevice device, uint startAddress, uint endAddress)
        {
            _machineBuilder.RegisterWindowedIoDevice(new WindowedIoDef(device, startAddress, endAddress));
            return this;
        }

        /// <summary>Begin configuring a named memory space for MMU-based architectures. Each space has its own fast-path RAM/ROM and slow-path I/O device lookup.</summary>
        public SpaceMemoryBuilder Space(int spaceId, string spaceName)
        {
            _machineBuilder.RegisterMemorySpace(spaceId, spaceName);
            return new SpaceMemoryBuilder(_machineBuilder, spaceId, spaceName);
        }

        /// <summary>Register a chip with the bus. If the chip implements <see cref="IMemoryDevice"/> it's installed in the slow-path mapper. Any frequency declared by a <see cref="ChipAttribute"/> auto-registers the chip for scheduling. Returns a <see cref="ChipBuilder{T}"/> so the caller can chain <c>.Mirror()</c>. It gives the chip no clock; that is <see cref="Clocks"/>.</summary>
        public ChipBuilder<T> Chip<T>(T chip, string name) where T : IChip
        {
            Logger.Log($"[MachineBuilder] Adding chip: {name} (Type: {chip.GetType().Name})", Logger.LogLevel.Device);

            if (chip is IMemoryDevice memDevice)
            {
                _machineBuilder.GetMemoryMapper().InstallDevice(memDevice, name);
                _machineBuilder.RecordMirrorable(memDevice, name);
            }

            _machineBuilder.RegisterChipForDiscovery(chip, name);

            ChipAttribute? chipMeta = chip.GetChipMetadata();
            if (chipMeta != null && chipMeta.Frequency > 0)
            {
                _machineBuilder.RegisterScheduledChip(chip, chipMeta.Frequency, name, explicitlySet: false);
            }

            return new ChipBuilder<T>(chip, name, _machineBuilder);
        }

        /// <summary>
        /// Installs a memory-mapped device directly, for callers that don't need the full
        /// chip-discovery plumbing.
        /// </summary>
        /// <remarks>
        /// Chain <see cref="Mirror(uint)"/> immediately after this call to alias the device
        /// across address bits (MAME's <c>map(...).mirror(mask)</c>).
        /// </remarks>
        /// <param name="device">
        /// The memory-mapped device to install on the bus.
        /// </param>
        /// <param name="name">
        /// Name the device is registered under, used by <see cref="Mirror(uint)"/> and diagnostics.
        /// </param>
        /// <returns>
        /// This builder, for fluent chaining.
        /// </returns>
        public MemoryBuilder Device(IMemoryDevice device, string name)
        {
            _machineBuilder.GetMemoryMapper().InstallDevice(device, name);
            _machineBuilder.RecordMirrorable(device, name);
            return this;
        }

        /// <summary>
        /// Mirrors the most recently declared memory-mapped device across the address-bit
        /// aliases implied by <paramref name="mirrorMask"/>.
        /// </summary>
        /// <remarks>
        /// The fluent equivalent of MAME's <c>map(...).mirror(mask)</c> and of
        /// <see cref="SystemBus.AttachMirroredMemoryDevice(IMemoryDevice, uint)"/>.
        /// Address bits set in <paramref name="mirrorMask"/> become don't-care during decode,
        /// so the preceding <see cref="Device(IMemoryDevice, string)"/> or
        /// <see cref="Chip{T}(T, string)"/> answers at every implied alias, each folded back to
        /// its canonical register window.
        /// </remarks>
        /// <param name="mirrorMask">
        /// Address bits to treat as don't-care during decode (the MAME mirror mask).
        /// </param>
        /// <returns>
        /// This builder, for fluent chaining.
        /// </returns>
        /// <exception cref="System.InvalidOperationException">
        /// Thrown when this call does not immediately follow a
        /// <see cref="Device(IMemoryDevice, string)"/> or a memory-mapped
        /// <see cref="Chip{T}(T, string)"/> declaration.
        /// </exception>
        public MemoryBuilder Mirror(uint mirrorMask)
        {
            _machineBuilder.ApplyMirrorToLast(mirrorMask);
            return this;
        }

        /// <summary>Transition the fluent chain into I/O declarations.</summary>
        public IOBuilder IO() => new IOBuilder(_machineBuilder);

        /// <summary>Goes on to the parts that run on a clock.</summary>
        /// <param name="clockHz">The clock of the board in Hz.</param>
        /// <returns>The clock builder.</returns>
        public ClockBuilder Clocks(double clockHz) => _machineBuilder.Clocks(clockHz);

        /// <summary>Terminate the chain and materialise the <see cref="SystemBus"/>.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
