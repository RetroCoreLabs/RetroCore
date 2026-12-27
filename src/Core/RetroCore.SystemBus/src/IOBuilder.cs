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
    /// Fluent I/O-port builder. Attach full <see cref="IIODevice"/> chips with
    /// <see cref="Device"/>, or inline lightweight port handlers with
    /// <see cref="LambdaHandler"/> (ideal for motherboard latches and
    /// ROM-enable toggles that don't justify a dedicated chip class).
    /// </summary>
    public class IOBuilder
    {
        private readonly MachineBuilder _machineBuilder;

        internal IOBuilder(MachineBuilder machineBuilder)
        {
            _machineBuilder = machineBuilder;
        }

        /// <summary>Attach an <see cref="IIODevice"/> chip to the I/O port mapper. If the chip has a <see cref="ChipAttribute"/> with a non-zero frequency it's auto-registered for scheduling.</summary>
        public IOBuilder Device<T>(T device, string name) where T : IIODevice
        {
            _machineBuilder.GetIOPortMapper().InstallDevice(device, name);
            _machineBuilder.RegisterChipForDiscovery(device, name);

            ChipAttribute? chipMeta = device.GetChipMetadata();
            if (chipMeta != null && chipMeta.Frequency > 0)
            {
                _machineBuilder.RegisterScheduledChip(device, chipMeta.Frequency, name, explicitlySet: false);
            }

            return this;
        }

        /// <summary>Fluent-chip registration for true <see cref="IIODevice"/> chips. Returns an <see cref="IOChipBuilder{T}"/> so the caller can chain <c>.WithFrequency()</c>, <c>.Chip()</c>, etc.</summary>
        public IOChipBuilder<T> Chip<T>(T chip) where T : IChip, IIODevice => new IOChipBuilder<T>(chip, _machineBuilder);

        /// <summary>Register an <see cref="IMemoryDevice"/>-based chip that's accessed through I/O port instructions (x86 pattern). Wraps the chip in an adapter that routes <c>IN</c> / <c>OUT</c> to the memory-device interface.</summary>
        public IOMemoryChipBuilder<T> Chip<T>(T chip, string name) where T : IChip, IMemoryDevice => new IOMemoryChipBuilder<T>(chip, name, _machineBuilder);

        /// <summary>Register a chip for scheduling + discovery only, without installing in any mapper. Used when the chip is accessed indirectly through a <see cref="LambdaHandler"/> lambda rather than through its own <see cref="IIODevice"/> / <see cref="IMemoryDevice"/> interface.</summary>
        public IOChipScheduleBuilder<T> ScheduledChip<T>(T chip, string name) where T : IChip
        {
            _machineBuilder.RegisterChipForDiscovery(chip, name);
            ChipAttribute? chipMeta = chip.GetChipMetadata();
            if (chipMeta != null && chipMeta.Frequency > 0)
            {
                _machineBuilder.RegisterScheduledChip(chip, chipMeta.Frequency, name, explicitlySet: false);
            }
            return new IOChipScheduleBuilder<T>(chip, name, _machineBuilder, this);
        }

        /// <summary>Register a chip for lifecycle management (reset) without mapping it to any port range. Use this for chips that are accessed indirectly through a <see cref="LambdaHandler"/> but still need to participate in bus-level <see cref="SystemBus.Reset"/>.</summary>
        public IOBuilder RegisterDevice<T>(T device) where T : IChip
        {
            _machineBuilder.TrackLifecycleDevice(device);
            return this;
        }

        /// <summary>Alias for <see cref="LambdaHandler"/> matching the old fluent API spelling.</summary>
        public IOBuilder Handler(uint startPort, uint endPort, LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler, string name)
            => LambdaHandler(startPort, endPort, readHandler, writeHandler, name);

        /// <summary>Attach a lambda-backed port handler without declaring a full chip class. Ideal for motherboard-side latches, ROM-enable toggles, and other small bits of machine-specific I/O glue.</summary>
        public IOBuilder LambdaHandler(uint startPort, uint endPort, LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler, string name)
        {
            LambdaIOHandler handler = new LambdaIOHandler(startPort, endPort, readHandler, writeHandler, name);
            _machineBuilder.GetIOPortMapper().InstallDevice(handler, name);
            return this;
        }

        /// <summary>Transition the fluent chain back into memory declarations.</summary>
        public MemoryBuilder Memory() => new MemoryBuilder(_machineBuilder);

        /// <summary>Goes on to the parts that run on a clock.</summary>
        /// <param name="clockHz">The clock of the board in Hz.</param>
        /// <returns>The clock builder.</returns>
        public ClockBuilder Clocks(double clockHz) => _machineBuilder.Clocks(clockHz);

        /// <summary>Terminate the chain and materialise the <see cref="SystemBus"/>.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
