//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Instruction-cycle accumulate helpers for the "good-enough" timing model.
// See docs/cycle-timing-good-enough.md. Handlers call these to add their slot
// cost (and, for memory-operand forms, the decoded effective-address cost) to
// the per-instruction accumulator that Cpu8086.ExecuteOne returns.
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// Hot-path helpers that add a <see cref="CycleSlot"/>'s base cost — and
    /// optionally the decoded effective-address cost — to the current
    /// instruction's cycle accumulator (<see cref="CpuState8086.Cycles"/>).
    /// All methods are <see cref="MethodImplOptions.AggressiveInlining"/>-
    /// decorated so they fold into the calling handler.
    /// </summary>
    public static class Timing
    {
        /// <summary>
        /// Add the base cycle cost of <paramref name="slot"/> to the current
        /// instruction's accumulator. Used for register-form and no-operand
        /// instructions (no effective-address cost).
        /// </summary>
        /// <param name="s">CPU state carrying the per-level timing table and the accumulator.</param>
        /// <param name="slot">The timing slot for this instruction form.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Add(ref CpuState8086 s, CycleSlot slot)
        {
            byte[]? t = s.DispatchTable?.Timing;
            if (t != null)
            {
                s.Cycles += t[(int)slot];
            }
        }

        /// <summary>
        /// Add the base cycle cost of <paramref name="slot"/> plus the decoded
        /// effective-address cost (<see cref="CpuState8086.EaCycles"/>) to the
        /// accumulator. Used for memory-operand instruction forms;
        /// <see cref="CpuState8086.EaCycles"/> was set by the ModR/M decoder.
        /// </summary>
        /// <param name="s">CPU state carrying the timing table, EA cost, and accumulator.</param>
        /// <param name="slot">The timing slot for the memory-operand form.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void AddMem(ref CpuState8086 s, CycleSlot slot)
        {
            byte[]? t = s.DispatchTable?.Timing;
            if (t != null)
            {
                s.Cycles += t[(int)slot] + s.EaCycles;
            }
        }

        /// <summary>
        /// Add <paramref name="extra"/> raw cycles to the accumulator — for the
        /// variable-cost instructions (shift-by-CL per-bit, REP per-iteration,
        /// branch-taken penalties) whose cost is not a single slot lookup.
        /// </summary>
        /// <param name="s">CPU state carrying the accumulator.</param>
        /// <param name="extra">Additional cycles to add.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void AddRaw(ref CpuState8086 s, int extra)
        {
            s.Cycles += extra;
        }
    }
}
