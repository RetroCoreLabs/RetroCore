//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Answers whether anything is mapped at a physical address, without touching it.
/// </summary>
/// <param name="physicalAddress">
/// The physical address to ask about.
/// </param>
/// <returns>
/// True when memory or a device answers at <paramref name="physicalAddress"/>.
/// </returns>
/// <remarks>
/// The hart asks only when it raises a fault for an access it does not make: a store-conditional
/// that fails still faults as a store (see <see cref="CpuRiscV.MemoryAt"/>). Every access the hart
/// does make learns the same thing from the bus itself, through <see cref="CpuRiscV.SignalNoMemory"/>.
/// </remarks>
public delegate bool PhysicalMemoryQuery(uint physicalAddress);
