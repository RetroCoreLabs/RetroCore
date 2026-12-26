//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A CPU that never runs, for window tests that only need a machine around a bus.
    /// </summary>
    internal sealed class StubCpu : CpuBase
    {
        /// <summary>
        /// Builds the CPU on <paramref name="bus"/>.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        public StubCpu(ISystemBus bus) : base(bus)
        {
        }
    }

    /// <summary>
    /// A machine that never runs, for window tests: the shared stand-in every UI test builds on.
    /// </summary>
    /// <remarks>
    /// Derive from it to add what one test needs (a debug bus, a cartridge slot), so no test file
    /// carries its own copy of the do-nothing machine.
    /// </remarks>
    internal class StubMachine : MachineBase
    {
        /// <summary>
        /// Builds the machine on <paramref name="bus"/> with a <see cref="StubCpu"/>.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        public StubMachine(ISystemBus bus) : base(bus, new StubCpu(bus))
        {
        }

        /// <summary>
        /// Builds the machine on <paramref name="bus"/> with <paramref name="cpu"/>.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="cpu">
        /// The CPU, for tests that need one with extra abilities.
        /// </param>
        public StubMachine(ISystemBus bus, CpuBase cpu) : base(bus, cpu)
        {
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;

        /// <inheritdoc/>
        public override void Reset()
        {
        }
    }
}
