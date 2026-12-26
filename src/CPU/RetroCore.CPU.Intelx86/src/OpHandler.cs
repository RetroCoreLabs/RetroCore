//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Delegate signature for every 8086 opcode handler. Takes the CPU state
    /// by reference so handlers can mutate registers / flags / IP without
    /// boxing the struct. Per the project rule "never use <c>event Action</c>",
    /// dispatch is via a strongly-typed named delegate, not a generic Action delegate.
    /// </summary>
    /// <param name="state">CPU state, by reference — the handler reads and writes register / flag / IP fields directly.</param>
    public delegate void OpHandler(ref CpuState8086 state);
}
