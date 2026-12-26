// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Delegate type for PowerPC instruction handlers.
/// All handlers are static methods taking ref CpuState and the 32-bit instruction word.
/// </summary>
public delegate void OpHandler(ref CpuState cpu, uint instr);
