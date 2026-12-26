//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.SystemBus
{
    /// <summary>Named delegate for the <see cref="ChipBuilder{T}.ConnectTo"/> callback — invoked to wire this chip to another by name.</summary>
    public delegate void ChipConnectionHandler();

    /// <summary>
    /// Fluent chip configuration builder. Returned by
    /// <see cref="MemoryBuilder.Chip{T}"/> — lets the caller chain frequency
    /// overrides, inter-chip connections, and nested chip registrations.
    /// </summary>
    public class ChipBuilder<T> where T : IChip
    {
        private readonly T _chip;
        private readonly string _name;
        private readonly MachineBuilder _machineBuilder;

        internal ChipBuilder(T chip, string name, MachineBuilder machineBuilder)
        {
            _chip = chip;
            _name = name;
            _machineBuilder = machineBuilder;
        }

        /// <summary>Register the chip for frequency-based scheduling with an explicit <paramref name="frequency"/> override (takes precedence over the chip's <see cref="ChipAttribute"/>).</summary>
        public ChipBuilder<T> WithFrequency(double frequency)
        {
            _machineBuilder.RegisterScheduledChip(_chip, frequency, _name, explicitlySet: true);
            return this;
        }

        /// <summary>
        /// Mirrors this chip across the address-bit aliases implied by
        /// <paramref name="mirrorMask"/> — MAME's <c>map(...).mirror(mask)</c>.
        /// </summary>
        /// <remarks>
        /// Re-installs the chip wrapped in a <see cref="MirrorDecoder"/>; the chip stays
        /// registered for discovery and scheduling as itself. Only meaningful when the chip is
        /// an <see cref="IMemoryDevice"/> (otherwise it was never mapped).
        /// </remarks>
        /// <param name="mirrorMask">
        /// Address bits to treat as don't-care during decode (the MAME mirror mask).
        /// </param>
        /// <returns>
        /// This builder, for fluent chaining.
        /// </returns>
        /// <exception cref="System.InvalidOperationException">
        /// Thrown when this call does not immediately follow a memory-mapped chip declaration.
        /// </exception>
        public ChipBuilder<T> Mirror(uint mirrorMask)
        {
            _machineBuilder.ApplyMirrorToLast(mirrorMask);
            return this;
        }

        /// <summary>Placeholder for per-device relocation (future enhancement). Currently a no-op — chips stay at the addresses declared by the chip itself.</summary>
        public ChipBuilder<T> At(uint address)
        {
            // Intentional no-op: device implementations may be extended later to honour relocation.
            _ = address;
            return this;
        }

        /// <summary>Wire this chip to another by invoking <paramref name="connectionAction"/> after both are registered.</summary>
        public ChipBuilder<T> ConnectTo<U>(string targetName, ChipConnectionHandler connectionAction) where U : IChip
        {
            _ = targetName;
            connectionAction?.Invoke();
            return this;
        }

        /// <summary>Register another chip in the same pipeline. Delegates to the shared chip-registration logic so the new chip is installed in the memory mapper (when it's an <see cref="IMemoryDevice"/>) and scheduled when <see cref="ChipAttribute"/> declares a frequency.</summary>
        public ChipBuilder<U> Chip<U>(U chip, string? name = null) where U : IChip
        {
            string chipName = name ?? string.Empty;
            if (string.IsNullOrEmpty(chipName))
            {
                ChipAttribute? chipConfig = chip.GetChipMetadata();
                if (chipConfig != null && !string.IsNullOrEmpty(chipConfig.Description))
                {
                    chipName = chipConfig.Description;
                }
                else if (!string.IsNullOrEmpty(chip.Name))
                {
                    chipName = chip.Name;
                }
                else
                {
                    chipName = chip.GetType().Name;
                }
            }

            Logger.Log($"[ChipBuilder.Chip] Adding chip: {chipName} (Type: {chip.GetType().Name})", Logger.LogLevel.Device);

            if (chip is IMemoryDevice memDevice)
            {
                _machineBuilder.GetMemoryMapper().InstallDevice(memDevice, chipName);
                _machineBuilder.RecordMirrorable(memDevice, chipName);
            }

            _machineBuilder.RegisterChipForDiscovery(chip, chipName);

            ChipAttribute? cfg = chip.GetChipMetadata();
            if (cfg != null && cfg.Frequency > 0)
            {
                _machineBuilder.RegisterScheduledChip(chip, cfg.Frequency, chipName, explicitlySet: false);
            }

            return new ChipBuilder<U>(chip, chipName, _machineBuilder);
        }

        /// <summary>Transition into I/O declarations.</summary>
        public IOBuilder IO() => new IOBuilder(_machineBuilder);

        /// <summary>Transition back into memory declarations — lets callers mix RAM regions and memory-mapped chips in a single fluent chain (e.g. <c>.Memory().Ram(...).Chip(display).Memory().Ram(...)</c>).</summary>
        public MemoryBuilder Memory() => new MemoryBuilder(_machineBuilder);

        /// <summary>Finalise and materialise the bus.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
