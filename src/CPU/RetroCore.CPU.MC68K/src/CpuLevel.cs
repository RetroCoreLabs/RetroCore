// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>Ordered MC68K CPU variant — selects which dispatch table and instruction subset to use.</summary>
    /// <remarks>Values are ordinal (not flags); higher values inherit instructions from lower ones unless explicitly disabled.</remarks>
    public enum CpuLevel
    {
        /// <summary>Original 68000 (1979) — base instruction set, 16-bit external bus, no MMU, no on-chip cache.</summary>
        M68000 = 0,
        /// <summary>68010 (1982) — adds <c>MOVEC</c>, <c>MOVES</c>, <c>RTD</c>, virtual-memory bus-error rerun, loop mode.</summary>
        M68010 = 1,
        /// <summary>68020 (1984) — full 32-bit external bus, on-chip 256-byte instruction cache, bit-field instructions, optional 68851 PMMU, coprocessor interface.</summary>
        M68020 = 2,
        /// <summary>68030 (1987) — integrated MMU + on-chip 256-byte data cache; superset of 68020 instructions.</summary>
        M68030 = 3,
        /// <summary>68040 (1990) — integrated FPU and MMU, 4 KB on-chip caches, dropped 68020 coprocessor interface, added <c>MOVE16</c>.</summary>
        M68040 = 4,
        /// <summary>68060 (1994) — superscalar pipeline, branch prediction, FPU stripped of trig (LIB68040 traps), top of the 68K line.</summary>
        M68060 = 5,
    }
}
