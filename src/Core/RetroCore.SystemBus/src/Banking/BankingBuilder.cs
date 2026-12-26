//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Banking
{
    /// <summary>
    /// Coarser banking-builder for declaring the banking controller chip in
    /// one statement. For machines with simple SAM-style banking (Dragon64):
    /// <c>.Memory().Banking("ROM").ControlledBy(samChip)</c>. For richer
    /// multi-region banking, declare via <see cref="BankControllerBuilder"/>
    /// on each ROM.
    /// </summary>
    public class BankingBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly string _name;

        internal BankingBuilder(MachineBuilder machineBuilder, string name)
        {
            _machineBuilder = machineBuilder;
            _name = name;
        }

        /// <summary>Declare a ROM-switching region that toggles between a default and an alternate address based on the banking controller.</summary>
        public BankingBuilder WithROMSwitch(uint defaultAddress, uint alternateAddress, string romName)
        {
            // Placeholder hook — the real wiring lives in BankControllerBuilder.
            return this;
        }

        /// <summary>Register the banking controller chip. When it implements <see cref="IMemoryDevice"/> it's also installed in the slow-path mapper.</summary>
        public BankingBuilder ControlledBy<T>(T bankController) where T : IChip
        {
            if (bankController is IMemoryDevice memDevice)
            {
                _machineBuilder.GetMemoryMapper().InstallDevice(memDevice, $"{_name}_Controller");
            }
            return this;
        }

        /// <summary>Return to memory declarations.</summary>
        public MemoryBuilder Memory() => new MemoryBuilder(_machineBuilder);

        /// <summary>Finalise and materialise the bus.</summary>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
