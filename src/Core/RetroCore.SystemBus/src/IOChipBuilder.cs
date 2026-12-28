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
    /// Fluent builder for <see cref="IIODevice"/> chips. Returned by
    /// <see cref="IOBuilder.Chip{T}(T)"/>. The chip auto-registers in the
    /// bus's <see cref="IOPortMapper"/> at construction time (using the port
    /// addresses the chip reports through the interface), then the caller
    /// can chain frequency overrides and additional chips.
    /// </summary>
    public class IOChipBuilder<T> where T : IChip, IIODevice
    {
        private readonly T _chip;
        private readonly MachineBuilder _machineBuilder;
        private bool _registered;

        internal IOChipBuilder(T chip, MachineBuilder machineBuilder)
        {
            _chip = chip;
            _machineBuilder = machineBuilder;
            RegisterChip();
        }

        private void RegisterChip()
        {
            if (!_registered)
            {
                string name = _chip.Name ?? _chip.GetType().Name;
                _machineBuilder.GetIOPortMapper().InstallDevice(_chip, name);
                _registered = true;
            }
        }

        /// <summary>Optional override of the chip's start port. Currently a no-op — the chip is already registered with its built-in addresses. Reserved for future per-device relocation support.</summary>
        public IOBuilder StartAt(uint startPort)
        {
            _ = startPort;
            return new IOBuilder(_machineBuilder);
        }

        /// <summary>Optional end-port hint. Currently a no-op — retained for fluent-API consistency.</summary>
        public IOBuilder EndAt(uint endPort)
        {
            _ = endPort;
            return new IOBuilder(_machineBuilder);
        }

        /// <summary>Register the chip for frequency-based scheduling with an explicit frequency override.</summary>
        public IOBuilder WithFrequency(double frequency)
        {
            string name = _chip.Name ?? _chip.GetType().Name;
            _machineBuilder.RegisterScheduledChip(_chip, frequency, name, explicitlySet: true);
            return new IOBuilder(_machineBuilder);
        }

        /// <summary>Register another I/O chip.</summary>
        public IOChipBuilder<TNext> Chip<TNext>(TNext chip) where TNext : IChip, IIODevice => new IOChipBuilder<TNext>(chip, _machineBuilder);

        /// <summary>Finalise and materialise the bus.</summary>
        public SystemBus Build() => _machineBuilder.Build();

        /// <summary>Return to the parent <see cref="IOBuilder"/> for further fluent chaining.</summary>
        internal IOBuilder GetIOBuilder() => new IOBuilder(_machineBuilder);

        /// <summary>Attach a lightweight port handler via delegates without declaring a full chip class.</summary>
        public IOBuilder LambdaHandler(uint startPort, uint endPort, LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler, string name)
        {
            LambdaIOHandler handler = new LambdaIOHandler(startPort, endPort, readHandler, writeHandler, name);
            _machineBuilder.GetIOPortMapper().InstallDevice(handler, name);
            return new IOBuilder(_machineBuilder);
        }
    }

    /// <summary>
    /// Fluent builder for chips that don't own their own I/O port mapper
    /// entry — they're accessed indirectly via a <see cref="LambdaIOHandler"/>
    /// (common pattern for combined address decoders that multiplex several
    /// chips behind the same port range). Handles registration for chip
    /// discovery + scheduling; the caller must wire the actual I/O port
    /// handler separately.
    /// </summary>
    public class IOChipScheduleBuilder<T> where T : IChip
    {
        private readonly T _chip;
        private readonly string _name;
        private readonly MachineBuilder _machineBuilder;
        private readonly IOBuilder _ioBuilder;

        internal IOChipScheduleBuilder(T chip, string name, MachineBuilder machineBuilder, IOBuilder ioBuilder)
        {
            _chip = chip;
            _name = name;
            _machineBuilder = machineBuilder;
            _ioBuilder = ioBuilder;
        }

        /// <summary>Set an explicit scheduling frequency for this chip.</summary>
        public IOChipScheduleBuilder<T> WithFrequency(double frequency)
        {
            _machineBuilder.RegisterScheduledChip(_chip, frequency, _name, explicitlySet: true);
            return this;
        }

        /// <summary>Chain back to a lambda-backed port handler.</summary>
        public IOBuilder LambdaHandler(uint startPort, uint endPort, LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler, string name)
            => _ioBuilder.LambdaHandler(startPort, endPort, readHandler, writeHandler, name);

        /// <summary>Finalise and materialise the bus.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }

    /// <summary>
    /// Fluent builder for chips that implement <see cref="IMemoryDevice"/>
    /// but are accessed via I/O port instructions on x86-style architectures.
    /// Wraps the chip with a <see cref="MemoryDeviceAsIOPortAdapter{T}"/>
    /// adapter so the I/O port mapper routes <c>IN</c> / <c>OUT</c> to the
    /// chip's memory-device interface.
    /// </summary>
    public class IOMemoryChipBuilder<T> where T : IChip, IMemoryDevice
    {
        private readonly T _chip;
        private readonly string _name;
        private readonly MachineBuilder _machineBuilder;

        internal IOMemoryChipBuilder(T chip, string name, MachineBuilder machineBuilder)
        {
            _chip = chip;
            _name = name;
            _machineBuilder = machineBuilder;
        }

        /// <summary>Wrap the chip and register the adapter.</summary>
        public IOBuilder Register()
        {
            MemoryDeviceAsIOPortAdapter<T> adapter = new MemoryDeviceAsIOPortAdapter<T>(_chip, _name);
            _machineBuilder.GetIOPortMapper().InstallDevice(adapter, _name);
            return new IOBuilder(_machineBuilder);
        }
    }

    /// <summary>
    /// Adapter that surfaces an <see cref="IMemoryDevice"/> as an
    /// <see cref="IIODevice"/> — needed for x86-family machines where some
    /// chips are accessed via I/O ports but internally use memory-device
    /// semantics.
    /// </summary>
    internal class MemoryDeviceAsIOPortAdapter<T> : IChip, IIODevice where T : IChip, IMemoryDevice
    {
        private readonly T _device;
        private readonly string _name;

        public MemoryDeviceAsIOPortAdapter(T device, string name)
        {
            _device = device;
            _name = name;
        }

        public string Name => _name;
        public string ChipType => _device.ChipType;
        public bool IsEnabled { get => _device.IsEnabled; set => _device.IsEnabled = value; }
        public void Reset() => _device.Reset();

        public uint StartPort => _device.StartAddress;
        public uint EndPort => _device.EndAddress;
        public bool IsMappedPort(uint port) => _device.IsMappedAddress(port);
        public byte ReadPort(uint port) => _device.ReadByte(port);
        public byte PeekPort(uint port) => _device.PeekByte(port);
        public void WritePort(uint port, byte value) => _device.WriteByte(port, value);
    }
}
