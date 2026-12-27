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
    /// The interrupt lines of the board: which parts pull which line of the processor.
    /// </summary>
    /// <remarks>
    /// A line is shared: it stays down until the last part lets go. The machine connects the lines to its
    /// processor with one call, <c>MachineBase.ConnectBoard()</c>.
    /// </remarks>
    public sealed class InterruptBuilder
    {
        private readonly MachineBuilder _machineBuilder;

        internal InterruptBuilder(MachineBuilder machineBuilder)
        {
            _machineBuilder = machineBuilder;
        }

        /// <summary>Connects parts to the IRQ line.</summary>
        /// <param name="sources">The parts that can pull it.</param>
        /// <returns>This builder.</returns>
        public InterruptBuilder Irq(params IInterruptSource[] sources)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                _machineBuilder.Wiring.AddIrq(sources[i]);
            }
            return this;
        }

        /// <summary>Connects parts to the NMI line.</summary>
        /// <param name="sources">The parts that can pull it.</param>
        /// <returns>This builder.</returns>
        public InterruptBuilder Nmi(params IInterruptSource[] sources)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                _machineBuilder.Wiring.AddNmi(sources[i]);
            }
            return this;
        }

        /// <summary>Goes back to the memory map.</summary>
        /// <returns>The memory builder.</returns>
        public MemoryBuilder Memory() => _machineBuilder.Memory();

        /// <summary>Builds the bus.</summary>
        /// <returns>The system bus.</returns>
        public SystemBus Build() => _machineBuilder.Build();
    }
}
