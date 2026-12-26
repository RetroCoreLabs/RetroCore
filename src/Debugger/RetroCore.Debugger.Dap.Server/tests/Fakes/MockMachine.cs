//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// Ties <see cref="MockMemoryBus"/> + <see cref="MockCpu"/>
    /// together behind a <see cref="MachineBase"/>. Exposes strongly-typed
    /// <see cref="Bus"/> and <see cref="MockCpu"/> accessors so tests
    /// don't need to cast.
    /// </summary>
    public sealed class MockMachine : MachineBase
    {
        /// <summary>The programmable bus.</summary>
        public new MockMemoryBus Bus { get; }

        /// <summary>The programmable CPU.</summary>
        public MockCpu MockCpu { get; }

        private MockMachine(MockMemoryBus bus, MockCpu cpu) : base(bus, cpu)
        {
            Bus = bus;
            MockCpu = cpu;
        }

        /// <summary>Factory — builds a fresh, zeroed machine.</summary>
        public static MockMachine Create()
        {
            MockMemoryBus bus = new MockMemoryBus();
            MockCpu cpu = new MockCpu(bus);
            return new MockMachine(bus, cpu);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            MockCpu.Reset();
            Bus.Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;
    }
}
