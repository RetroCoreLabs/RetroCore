// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Boundary value test vectors for PowerPC unit tests.
/// From powerpc_cpu_emulation_reference.md Section 8.
/// </summary>
public static class TestVectors
{
    /// <summary>32-bit integer boundary values for ALU, compare, shift tests.</summary>
    public static readonly uint[] U32 =
    {
        0x00000000, // zero
        0x00000001, // one
        0xFFFFFFFF, // -1 / all ones
        0x80000000, // min signed / MSB
        0x7FFFFFFF, // max signed
        0x000000FF, // byte max
        0x0000FFFF, // halfword max
        0x55555555, // alternating bits
        0xAAAAAAAA, // alternating bits (inverse)
        0xDEADBEEF, // recognizable pattern
    };

    /// <summary>Double-precision FP special values.</summary>
    public static readonly double[] FP64 =
    {
        0.0,
        1.0,
        -1.0,
        double.PositiveInfinity,
        double.NegativeInfinity,
        double.NaN,
        double.Epsilon,
        -double.Epsilon,
    };
}
