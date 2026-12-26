//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// CPU architecture hint used by <see cref="MachineBuilder"/> to auto-configure
    /// bus-level parameters that depend on the CPU (notably the I/O port
    /// address mask for 8-bit vs 16-bit I/O).
    /// </summary>
    public enum CpuArchitecture
    {
        /// <summary>No CPU type set — manual configuration required.</summary>
        Unknown = 0,
        /// <summary>Zilog Z80: 8-bit I/O ports.</summary>
        Z80 = 1,
        /// <summary>Intel 8080/8085: 8-bit I/O ports.</summary>
        I8080 = 2,
        /// <summary>Intel 8086/8088: 16-bit I/O ports (default mask).</summary>
        X86 = 3,
        /// <summary>MOS 6502/6510: memory-mapped I/O only — no port space.</summary>
        MOS6502 = 4,
        /// <summary>Motorola 6809: memory-mapped I/O only.</summary>
        MC6809 = 5,
        /// <summary>Motorola 68000 family: memory-mapped I/O only.</summary>
        MC68000 = 6,
        /// <summary>SPARC v7/v8/v9: memory-mapped I/O only, big-endian.</summary>
        SPARC = 7,
    }
}
