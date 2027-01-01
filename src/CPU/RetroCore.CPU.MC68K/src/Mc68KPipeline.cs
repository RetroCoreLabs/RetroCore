//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Counts the clocks of the instructions of a processor that does several of them at the same time.
    /// </summary>
    /// <remarks>
    /// One is made for each processor that reports its accesses, because it remembers what went before.
    /// </remarks>
    internal abstract class Mc68KPipeline
    {
        /// <summary>
        /// What an interrupt is asked by: its first autovector.
        /// </summary>
        internal const TrapVector Interrupt = (TrapVector)25;

        /// <summary>
        /// Counts the instruction that has just run.
        /// </summary>
        /// <param name="cpu">
        /// The processor after it, with what the instruction left in <see cref="CpuState.InstructionDetail"/> and
        /// <see cref="CpuState.IndexWords"/>.
        /// </param>
        /// <param name="opcode">
        /// Its first word.
        /// </param>
        /// <returns>
        /// The clocks beside its bus cycles.
        /// </returns>
        public abstract int Count(ref CpuState cpu, ushort opcode);

        /// <summary>
        /// Counts the entry into an exception.
        /// </summary>
        /// <param name="vector">
        /// The exception, or <see cref="Interrupt"/>.
        /// </param>
        /// <returns>
        /// The clocks beside its bus cycles.
        /// </returns>
        public abstract int CountException(TrapVector vector);

        /// <summary>
        /// Forgets everything, as after a reset.
        /// </summary>
        public abstract void Reset();
    }
}
