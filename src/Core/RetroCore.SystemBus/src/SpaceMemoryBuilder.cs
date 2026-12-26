//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Fluent builder for a single memory space on an MMU-based machine.
    /// Each space gets its own fast-path byte[] ranges and slow-path
    /// <see cref="MemoryMapper"/> — the MMU translates virtual addresses
    /// into <c>(physicalAddress, space)</c> and the bus dispatches through
    /// <see cref="SystemBus.ReadPhysical"/> / <see cref="SystemBus.WritePhysical"/>.
    ///
    /// <code>
    /// .Space(0, "OBMEM").Ram(0, 0x6FFFFF, "Main RAM")
    /// .Space(1, "OBIO").Device(scc, "SCC2").Device(timer, "Timer")
    /// .Space(2, "MBMEM").Device(scsi, "SCSI1")
    /// .Space(3, "MBIO")   // empty — bus error on access
    /// </code>
    /// </summary>
    public class SpaceMemoryBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly int _spaceId;
        private readonly string _spaceName;

        internal SpaceMemoryBuilder(MachineBuilder machineBuilder, int spaceId, string spaceName)
        {
            _machineBuilder = machineBuilder;
            _spaceId = spaceId;
            _spaceName = spaceName;
        }

        /// <summary>Declare fast-path RAM in this space.</summary>
        public SpaceMemoryBuilder Ram(uint startAddress, uint endAddress, string name)
        {
            uint size = endAddress - startAddress + 1;
            byte[] ramData = new byte[size];
            _machineBuilder.TrackSpaceFastMemory(_spaceId, startAddress, endAddress, ramData, isReadOnly: false, name);
            return this;
        }

        /// <summary>Declare fast-path RAM in this space using an externally-owned byte array.</summary>
        public SpaceMemoryBuilder Ram(uint startAddress, uint endAddress, byte[] existingData, string name)
        {
            _machineBuilder.TrackSpaceFastMemory(_spaceId, startAddress, endAddress, existingData, isReadOnly: false, name);
            return this;
        }

        /// <summary>Declare fast-path ROM in this space.</summary>
        public SpaceMemoryBuilder Rom(uint startAddress, uint endAddress, byte[] romData, string name)
        {
            _machineBuilder.TrackSpaceFastMemory(_spaceId, startAddress, endAddress, romData, isReadOnly: true, name);
            return this;
        }

        /// <summary>Register a memory-mapped device in this space's slow-path mapper. The device is located by its own <see cref="IMemoryDevice.StartAddress"/> / <see cref="IMemoryDevice.EndAddress"/>.</summary>
        public SpaceMemoryBuilder Device<T>(T device, string name) where T : IMemoryDevice
        {
            _machineBuilder.GetSpaceMemoryMapper(_spaceId).InstallDevice(device, name);
            return this;
        }

        /// <summary>Register a chip in this space. If it implements <see cref="IMemoryDevice"/> it's installed in the space's slow-path mapper. Frequency from <see cref="ChipAttribute"/> is auto-registered for scheduling.</summary>
        public SpaceMemoryBuilder Chip<T>(T chip, string name) where T : IChip
        {
            if (chip is IMemoryDevice memDevice)
            {
                _machineBuilder.GetSpaceMemoryMapper(_spaceId).InstallDevice(memDevice, name);
            }

            ChipAttribute? chipMeta = chip.GetChipMetadata();
            if (chipMeta != null && chipMeta.Frequency > 0)
            {
                _machineBuilder.RegisterScheduledChip(chip, chipMeta.Frequency, name, explicitlySet: false);
            }

            return this;
        }

        /// <summary>Register a chip with an explicit frequency override.</summary>
        public SpaceMemoryBuilder Chip<T>(T chip, string name, double frequency) where T : IChip
        {
            if (chip is IMemoryDevice memDevice)
            {
                _machineBuilder.GetSpaceMemoryMapper(_spaceId).InstallDevice(memDevice, name);
            }
            _machineBuilder.RegisterScheduledChip(chip, frequency, name, explicitlySet: true);
            return this;
        }

        /// <summary>Move on to configuring a different memory space.</summary>
        public SpaceMemoryBuilder Space(int spaceId, string spaceName)
        {
            _machineBuilder.RegisterMemorySpace(spaceId, spaceName);
            return new SpaceMemoryBuilder(_machineBuilder, spaceId, spaceName);
        }

        /// <summary>Finalise and materialise the bus.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
