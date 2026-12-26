// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Delegate type for instruction handlers.
    /// All handlers are static methods that receive a mutable CpuState ref and the raw opcode word.
    /// </summary>
    public delegate void OpHandler(ref CpuState cpu, ushort opcode);
}
