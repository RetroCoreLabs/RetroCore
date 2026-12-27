//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One interrupt line of the processor with several parts on it. Any of them can pull it down, and it
    /// is released only when the last one lets go.
    /// </summary>
    /// <remarks>
    /// If each part set the processor's line itself, the part that let go last would wipe an interrupt
    /// another part still asks for. On the C128 that took away the cursor and the keyboard after GO64: the
    /// video chip released the line while CIA 1 still held it.
    /// </remarks>
    public sealed class SharedInterruptLine
    {
        private const int MaxSources = 64;

        private readonly CpuBase _cpu;
        private readonly IrqType _type;
        private int _sources;
        private ulong _asserted;     // one bit per part that pulls the line now

        /// <summary>Initializes a new instance of the <see cref="SharedInterruptLine"/> class.</summary>
        /// <param name="cpu">The processor.</param>
        /// <param name="type">The line of the processor.</param>
        public SharedInterruptLine(CpuBase cpu, IrqType type)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _type = type;
        }

        /// <summary>Connects a part to the line.</summary>
        /// <param name="source">The part.</param>
        /// <exception cref="InvalidOperationException">There are 64 parts on the line already.</exception>
        public void Connect(IInterruptSource source)
        {
            if (_sources == MaxSources)
            {
                throw new InvalidOperationException("A shared interrupt line takes " + MaxSources + " parts.");
            }
            ulong bit = 1UL << _sources;
            _sources++;
            source.OnInterruptChanged += asserted => Set(bit, asserted);
        }

        private void Set(ulong bit, bool asserted)
        {
            bool wasAsserted = _asserted != 0;
            _asserted = asserted ? _asserted | bit : _asserted & ~bit;
            bool isAsserted = _asserted != 0;

            // The processor hears of the line, not of the parts on it.
            if (isAsserted == wasAsserted)
            {
                return;
            }
            if (isAsserted)
            {
                _cpu.RaiseInterrupt(_type);
            }
            else
            {
                _cpu.ClearInterrupt(_type);
            }
        }
    }
}
