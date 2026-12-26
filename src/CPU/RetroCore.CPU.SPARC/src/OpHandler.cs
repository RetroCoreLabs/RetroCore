//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Delegate type for SPARC instruction handlers.
/// All handlers are static methods taking ref CpuState and the 32-bit instruction word.
/// </summary>
public delegate void OpHandler(ref CpuState cpu, uint instr);
